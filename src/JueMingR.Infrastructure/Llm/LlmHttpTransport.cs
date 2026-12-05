using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Platform.Llm;
using static JueMingR.Infrastructure.Llm.LlmJson;

namespace JueMingR.Infrastructure.Llm
{
    public sealed class LlmHttpTransport : ILlmTransport, ILlmRequestMeter, ILlmConnectionValidator, IDisposable
    {
        private readonly HttpClient system = MakeClient(true);
        private readonly HttpClient direct = MakeClient(false);
        private readonly Func<LlmConnectionSnapshot, HttpMessageHandler> handlerFactory;
        private readonly SemaphoreSlim slots = new SemaphoreSlim(4);
        private sealed class PreparedRequest
        {
            internal LlmConnectionSnapshot Connection;
            internal string Body;
            internal int Utf8Length;
        }
        private readonly ConditionalWeakTable<LlmRequest, PreparedRequest> measuredBodies =
            new ConditionalWeakTable<LlmRequest, PreparedRequest>();

        public LlmHttpTransport() : this(null) { }

        public LlmHttpTransport(Func<LlmConnectionSnapshot, HttpMessageHandler> handlerFactory)
        {
            this.handlerFactory = handlerFactory;
        }

        public void Validate(LlmConnectionSnapshot connection)
        {
            LlmConnectionSettings settings = connection.CopySettings();
            _ = new LlmHttpOptions(connection, settings);
        }

        public Task<LlmTurn> CompleteAsync(LlmConnectionSnapshot connection, LlmRequest request,
            Action<string> onText, CancellationToken cancellation) =>
            Task.Run(() => CompleteCoreAsync(connection, request, onText, cancellation), cancellation);

        public long MeasureRequest(LlmConnectionSnapshot connection, LlmRequest request) =>
            Prepare(connection, request).Body.Length;

        private PreparedRequest Prepare(LlmConnectionSnapshot connection, LlmRequest request)
        {
            var prepared = measuredBodies.GetValue(request, draft => EncodeRequest(connection, draft));
            // Reusing a DTO with a different connection must never borrow
            // the first connection's model or advanced request parameters.
            if (!ReferenceEquals(prepared.Connection, connection)) prepared = EncodeRequest(connection, request);
            if (connection.ContextWindowTokens is int window)
            {
                // Use the complete JSON's bytes and a framing margin as a
                // conservative local guard for the official text model.
                long guarded = (long)prepared.Utf8Length + 64 + 16L * request.Messages.Count;
                request.MarkModelWindowExceeded(guarded > window - connection.ReservedOutputTokens);
            }
            else request.MarkModelWindowExceeded(false);
            return prepared;
        }

        private static PreparedRequest EncodeRequest(LlmConnectionSnapshot connection, LlmRequest request)
        {
            if (connection.Preset.Policy == "reference_only" || connection.Endpoint == null)
                throw LlmHttpOptions.Configuration("此连接无法发起推理请求。");
            LlmConnectionSettings settings = connection.CopySettings();
            var options = new LlmHttpOptions(connection, settings);
            string json;
            try
            {
                Dictionary<string, object> body = LlmProtocol.For(settings.Protocol).Encode(connection, settings, request);
                foreach (var parameter in options.Parameters) body.Add(parameter.Key, parameter.Value);
                var choice = Get(body, "tool_choice");
                int count = Array(Get(body, "tools")).Length;
                request.ReportWireToolCapability(count, count == 0 || Equals(choice, "none") || Text(choice, "type") == "none");
                json = Write(body);
            }
            catch (Exception exception) when (LlmHttpOptions.IsJsonError(exception))
            {
                throw new LlmException(LlmFailure.Protocol, "本轮上下文或工具结构无法编码。请新开会话后重试。");
            }
            return new PreparedRequest { Connection = connection, Body = json, Utf8Length = Encoding.UTF8.GetByteCount(json) };
        }

        private async Task<LlmTurn> CompleteCoreAsync(LlmConnectionSnapshot connection, LlmRequest request,
            Action<string> onText, CancellationToken cancellation)
        {
            var settings = connection.CopySettings();
            var options = new LlmHttpOptions(connection, settings);
            string userText = request.PlayerText ?? request.Messages.LastOrDefault(message => message.Kind == LlmMessageKind.User)?.Text;
            var protocol = LlmProtocol.For(settings.Protocol, LlmDsmlText.IsDiscussion(userText));
            var prepared = Prepare(connection, request);
            measuredBodies.Remove(request);
            if (request.ExceedsModelWindow)
                throw new LlmException(LlmFailure.Configuration, "为回复预留空间后，本轮输入超过模型窗口。");
            if (prepared.Utf8Length > MaximumBytes)
                throw new LlmException(LlmFailure.Protocol, "本轮上下文超过连接可发送的大小，请新开会话。");
            var redactor = new LlmPublicText(options.SensitiveValues);
            void Visible(string text)
            {
                if (onText == null || cancellation.IsCancellationRequested) return;
                string safe = redactor.Next(text);
                if (safe.Length != 0) onText(safe);
            }

            LlmTurn result;
            try
            {
                result = await WithClientAsync(connection, settings, cancellation, (client, total) =>
                    ExchangeAsync(client, connection, settings, options, connection.Endpoint, prepared.Body, total, async reader =>
                    {
                        if (settings.Stream) return await reader.ReadEventsAsync(protocol, Visible).ConfigureAwait(false);
                        return protocol.Decode(Parse(await reader.ReadBodyAsync().ConfigureAwait(false)));
                    }, request, protocol.ReadResponseUsage)).ConfigureAwait(false);
            }
            finally
            {
                request.ReportUsage(protocol.ObservedUsage);
                request.ReportSuppressedToolMarkup(protocol.SuppressedToolMarkup);
                request.ReportCompletion(protocol.Completion);
            }
            cancellation.ThrowIfCancellationRequested();
            if (settings.Stream && onText != null)
            {
                string tail = redactor.Flush();
                if (tail.Length != 0) onText(tail);
            }
            return new LlmTurn(redactor.Final(result.Text), result.ToolCalls, result.WireJson,
                usage: result.Usage, suppressedToolMarkup: result.SuppressedToolMarkup);
        }

        public Task<IReadOnlyList<LlmModelInfo>> DiscoverAsync(LlmConnectionSnapshot connection, CancellationToken cancellation) =>
            Task.Run(() => DiscoverCoreAsync(connection, cancellation), cancellation);

        private async Task<IReadOnlyList<LlmModelInfo>> DiscoverCoreAsync(LlmConnectionSnapshot connection, CancellationToken cancellation)
        {
            Uri url = connection.DiscoveryEndpoint;
            if (url == null || connection.Preset.Policy == "reference_only")
                throw new LlmException(LlmFailure.DiscoveryUnavailable, "此方案未提供当前可用的模型列表，请手工填写模型 ID。");
            if (connection.Endpoint == null || url.Scheme != connection.Endpoint.Scheme || url.IdnHost != connection.Endpoint.IdnHost ||
                url.Port != connection.Endpoint.Port)
                throw new LlmException(LlmFailure.DiscoveryUnavailable, "模型列表地址与此连接来源不同，请手工填写模型 ID。");
            LlmConnectionSettings settings = connection.CopySettings();
            var options = new LlmHttpOptions(connection, settings);
            var redactor = new LlmPublicText(options.SensitiveValues);
            return await WithClientAsync<IReadOnlyList<LlmModelInfo>>(connection, settings, cancellation, async (client, total) =>
            {
                var models = new Dictionary<string, LlmModelInfo>(StringComparer.Ordinal);
                string format = connection.Preset.DiscoveryFormat ?? "openai_models";
                string cursor = null;
                var visited = new HashSet<string>(StringComparer.Ordinal);
                const int pageSize = 100;
                for (int page = 1; page <= 12; page++)
                {
                    Uri endpoint = url;
                    if (format == "bailian_native_models")
                        endpoint = AppendQuery(url, "page_no=" + page + "&page_size=" + pageSize);
                    else if (format == "anthropic_models" && cursor != null)
                        endpoint = AppendQuery(url, "after_id=" + Uri.EscapeDataString(cursor));

                    object response = await ExchangeAsync(client, connection, settings, options, endpoint, null, total,
                        async reader => Parse(await reader.ReadBodyAsync().ConfigureAwait(false))).ConfigureAwait(false);
                    ProtocolError(response);
                    object output = Get(response, "output");
                    object records = format == "bailian_native_models" ? Get(output, "models") : Get(response, "data");
                    if (!(records is System.Collections.IList)) throw Protocol();
                    foreach (object model in Array(records))
                    {
                        string id = Text(model, "id") ?? Text(model, "model_id") ?? Text(model, "model_name") ?? Text(model, "name");
                        if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Any(char.IsControl) || redactor.Final(id) != id) continue;
                        bool deepSeek = LlmConnectionSnapshot.IsOfficialDeepSeekChat(connection.Endpoint, connection.Preset);
                        if (!models.ContainsKey(id)) models.Add(id, new LlmModelInfo(id, Capabilities(model),
                            deepSeek ? PositiveInt(model, "context_window") : null,
                            deepSeek ? PositiveInt(model, "max_output_tokens") : null));
                        if (models.Count >= 1200) break;
                    }

                    if (models.Count >= 1200) break;
                    if (format == "bailian_native_models" && page * pageSize < Number(output, "total")) continue;
                    if (format == "anthropic_models" && Flag(response, "has_more"))
                    {
                        cursor = Text(response, "last_id");
                        if (string.IsNullOrEmpty(cursor) || cursor.Length > 300 || !visited.Add(cursor)) throw Protocol();
                        continue;
                    }
                    break;
                }
                return models.Values.OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            }).ConfigureAwait(false);
        }

        private static void ProtocolError(object response)
        {
            if (Get(response, "error") != null)
                throw LlmProviderFailure.Classify(response) ??
                    new LlmException(LlmFailure.Service, "服务未返回有效数据，请检查当前连接。");
        }

        private static string Capabilities(object model)
        {
            string[] parameters = Strings(Get(model, "supported_parameters"));
            string[] outputs = Strings(Get(model, "output_modalities") ?? Get(Get(model, "architecture"), "output_modalities"));
            if (parameters.Contains("tools")) return outputs.Contains("text") ? "文字 · 工具" : "工具";
            if (outputs.Contains("text")) return "文字";
            return "能力未知";
        }

        private static int? PositiveInt(object model, string name)
        {
            object value = Get(model, name);
            return value is int count && count > 0 ? count : (int?)null;
        }

        private static Uri AppendQuery(Uri url, string query)
        {
            var builder = new UriBuilder(url) { Query = url.Query.Length == 0 ? query : url.Query.Substring(1) + "&" + query };
            return builder.Uri;
        }

        private async Task<T> WithClientAsync<T>(LlmConnectionSnapshot connection, LlmConnectionSettings settings,
            CancellationToken cancellation, Func<HttpClient, CancellationToken, Task<T>> handler)
        {
            using (var total = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                total.CancelAfter(TimeSpan.FromSeconds(settings.RunTimeoutSeconds));
                bool acquired = false;
                HttpClient owned = null;
                try
                {
                    await slots.WaitAsync(total.Token).ConfigureAwait(false);
                    acquired = true;
                    HttpClient client = settings.ProxyMode == "direct" ? direct : system;
                    if (handlerFactory != null) client = owned = new HttpClient(handlerFactory(connection), true) { Timeout = Timeout.InfiniteTimeSpan };
                    else if (settings.ProxyMode == "custom")
                    {
                        var proxy = new WebProxy(settings.ProxyUrl);
                        string credentials = connection.Secrets.ProxyCredentials;
                        int separator = credentials.IndexOf(':');
                        if (separator >= 1) proxy.Credentials = new NetworkCredential(credentials.Substring(0, separator), credentials.Substring(separator + 1));
                        client = owned = MakeClient(true, proxy);
                    }
                    T result = await handler(client, total.Token).ConfigureAwait(false);
                    total.Token.ThrowIfCancellationRequested();
                    return result;
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    throw new LlmException(LlmFailure.Timeout, "本次模型请求超时，未提交新的工具动作。");
                }
                catch (Exception exception) when (LlmHttpOptions.IsJsonError(exception))
                {
                    throw Protocol();
                }
                finally
                {
                    owned?.Dispose();
                    if (acquired) slots.Release();
                }
            }
        }

        private static async Task<T> ExchangeAsync<T>(HttpClient client, LlmConnectionSnapshot connection,
            LlmConnectionSettings settings, LlmHttpOptions options, Uri uri, string body,
            CancellationToken total, Func<LlmResponseReader, Task<T>> consume, LlmRequest inference = null, Action<object> errorUsage = null)
        {
            bool discovery = body == null;
            for (int attempt = 0; ; attempt++)
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(total))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(settings.FirstByteSeconds));
                    bool gotHeaders = false;
                    try
                    {
                        using (var request = new HttpRequestMessage(discovery ? HttpMethod.Get : HttpMethod.Post, uri))
                        {
                            options.Apply(request, connection, settings, discovery);
                            if (!discovery) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(
                                !discovery && settings.Stream ? "text/event-stream" : "application/json"));
                            Task<HttpResponseMessage> StartSend()
                            {
                                deadline.Token.ThrowIfCancellationRequested();
                                var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                                inference?.MarkSent();
                                return pending;
                            }
                            var responseTask = inference == null ? StartSend() : inference.StartSend(StartSend);
                            using (HttpResponseMessage response = await responseTask.ConfigureAwait(false))
                            {
                                gotHeaders = true;
                                int status = (int)response.StatusCode;
                                if (discovery && attempt < settings.RetryCount && (status == 502 || status == 503 || status == 504))
                                {
                                    await Backoff(attempt, total).ConfigureAwait(false);
                                    continue;
                                }
                                if (!response.IsSuccessStatusCode)
                                {
                                    if (status >= 400 && status < 500)
                                    {
                                        LlmException classified = await ClassifyHttpErrorAsync(response, status, deadline, settings.IdleSeconds, errorUsage).ConfigureAwait(false);
                                        if (classified != null) throw classified;
                                    }
                                    throw Status(status, discovery, connection.Preset.Provider);
                                }
                                if (response.Content == null) throw Incomplete();
                                string contentType = response.Content.Headers.ContentType?.MediaType;
                                Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                                using (var reader = new LlmResponseReader(stream, deadline.Token, deadline, settings.IdleSeconds))
                                {
                                    if (!discovery && settings.Stream && string.Equals(contentType, "application/json", StringComparison.OrdinalIgnoreCase))
                                    {
                                        object error = Parse(await reader.ReadBodyAsync().ConfigureAwait(false));
                                        errorUsage?.Invoke(error);
                                        ProtocolError(error);
                                        throw new LlmException(LlmFailure.Protocol, "服务没有按配置返回流式事件。");
                                    }
                                    return await consume(reader).ConfigureAwait(false);
                                }
                            }
                        }
                    }
                    catch (Exception exception) when (exception is HttpRequestException || exception is IOException ||
                        exception is ObjectDisposedException || exception is OperationCanceledException)
                    {
                        total.ThrowIfCancellationRequested();
                        if (discovery && !gotHeaders && attempt < settings.RetryCount)
                        {
                            await Backoff(attempt, total).ConfigureAwait(false);
                            continue;
                        }
                        if (deadline.IsCancellationRequested)
                            throw new LlmException(LlmFailure.Timeout, gotHeaders
                                ? "等待模型回复超时，本次未提交新工具动作。" : "连接服务超时，请检查地址、网络或代理。");
                        throw new LlmException(LlmFailure.Network, "与模型服务的连接中断，请检查地址、网络或代理。");
                    }
                }
            }
        }

        private static async Task<LlmException> ClassifyHttpErrorAsync(HttpResponseMessage response, int status,
            CancellationTokenSource deadline, int idleSeconds, Action<object> usage)
        {
            if (response.Content == null) return null;
            try
            {
                Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using (var reader = new LlmResponseReader(stream, deadline.Token, deadline, idleSeconds))
                {
                    string body = await reader.ReadBodyAsync(16384).ConfigureAwait(false);
                    if (body == null) return null;
                    object error = Parse(body);
                    usage?.Invoke(error);
                    return LlmProviderFailure.Classify(error, status);
                }
            }
            catch (Exception exception) when (exception is LlmException || LlmHttpOptions.IsJsonError(exception))
            {
                // Malformed or unknown error envelopes retain the accurate HTTP status fallback.
                return null;
            }
        }

        // Only safe enumeration is retried. A POST may have incurred charges before a local transport failure.
        private static Task Backoff(int attempt, CancellationToken token) => Task.Delay(300 * (attempt + 1), token);

        private static LlmException Status(int status, bool discovery, string provider)
        {
            if (status >= 300 && status < 400)
                return new LlmException(LlmFailure.Configuration, "服务地址发生重定向。请在当前连接确认正确地址后重试。", status);
            switch (status)
            {
                case 401: case 403:
                    return new LlmException(LlmFailure.Authentication, "服务拒绝当前凭据或权限，请核对站点、计费方案和工作空间。", status);
                case 402:
                    return new LlmException(LlmFailure.Balance, "服务要求检查当前账户的付款或余额状态。", status);
                case 429:
                    return provider == "deepseek"
                        ? new LlmException(LlmFailure.RateLimited, "当前连接的请求频率或并发触发限流，请稍后重试。", status)
                        : new LlmException(LlmFailure.RateLimited, "服务返回 HTTP 429，请查看当前方案的频率限制和额度。", status);
                case 404: case 405:
                    return discovery
                        ? new LlmException(LlmFailure.DiscoveryUnavailable, "服务未提供当前模型列表入口，可手工填写模型 ID。", status)
                        : new LlmException(LlmFailure.ModelUnavailable, "该模型或所选推理入口不可用，请检查模型 ID、协议和地址。", status);
                case 400: case 422:
                    return new LlmException(LlmFailure.Configuration, "服务拒绝了请求参数。请检查所选模型、协议和高级选项。", status);
                default:
                    return new LlmException(LlmFailure.Service, "模型服务暂时未能处理请求。", status);
            }
        }

        private static HttpClient MakeClient(bool useProxy, IWebProxy proxy = null)
        {
            // Credentials and headers are set on each request. Never forward them through a redirect.
            var handler = new HttpClientHandler
            {
                UseProxy = useProxy, Proxy = proxy, UseCookies = false,
                AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            return new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan };
        }

        public void Dispose() { system.Dispose(); direct.Dispose(); }
    }
}
