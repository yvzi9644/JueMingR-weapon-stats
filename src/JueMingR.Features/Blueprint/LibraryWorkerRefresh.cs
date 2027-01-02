using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Threading;
using JueMingR.Features.Text;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.Blueprint
{
    internal sealed partial class LibraryWorker
    {
        private IBlueprintLibraryCatalog Catalog => files as IBlueprintLibraryCatalog;
        private string CatalogNotice(PreferenceWriteResult result) =>
            result.Error == "blueprint-catalog-refresh" ? Catalog?.RefreshNotice ?? "蓝图文件已更改，请刷新蓝图库。" : null;

        // NameTaken checks the catalog and the exact destination. A copied
        // file not yet indexed still reserves its leaf. Creation itself is
        // no-replace, since a new file could arrive after this suggestion.
        private string UniqueName(string name, Guid exceptId)
        {
            for (int n = 1; ; n = checked(n + 1))
            {
                string suffix = n == 1 ? "" : " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                string candidate = LibraryName.Safe(name, suffix);
                try
                {
                    if (Catalog?.NameTaken(candidate, exceptId) != true) return candidate;
                }
                catch (PathTooLongException)
                {
                    string stem = candidate.Substring(0, candidate.Length - suffix.Length);
                    int[] ends = TextElements.Boundaries(stem);
                    if (ends.Length < 3) throw;
                    name = stem.Substring(0, ends[ends.Length - 2]);
                    n--;
                }
                if (IsStopping()) throw new OperationCanceledException();
            }
        }

        // The ordinary command slot excludes writes for the duration of this
        // single manual pass. Reuse preview scheduling so projections and
        // material reads can continue against the last committed catalog.
        private IEnumerable<bool> RefreshLibrary(LibraryCommand command)
        {
            if (Catalog == null) throw new InvalidOperationException("blueprint-catalog-unavailable");
            CheckRead(command);
            var buffer = new byte[65536];
            foreach (int ignored in Catalog.RefreshSteps(RefreshMetadata, (id, bytes) =>
                ValidateExchange(buffer, id, false, LibraryCodec.DecodeRoot(bytes))))
            {
                Interlocked.Increment(ref processed);
                yield return true;
                CheckRead(command);
            }
            // After publication even a late page cancellation must not leave
            // old construction consumers attached to an absent template.
            var names = new Dictionary<BlueprintTemplateKey, string>();
            previewReceipt = List(command, names);
            foreach (var owner in new List<ProjectionOwner>(projectionOwners.Values))
            {
                string name;
                if (names.TryGetValue(owner.Identity.TemplateKey, out name)) owner.Name = name;
                else FailProjectionAsset(owner, new InvalidDataException("blueprint-template-missing-after-refresh"), BlueprintProjectionFailureStage.Open);
            }
            previewReceipt.Refreshed = true;
            previewReceipt.RefreshSession = command.RefreshSession;
            previewReceipt.RefreshedTemplates = new ReadOnlyDictionary<BlueprintTemplateKey, string>(names);
        }

        private byte[] RefreshMetadata(Guid id, string name, byte[] rootBytes, byte[] prior)
        {
            LibraryRoot root = LibraryCodec.DecodeRoot(rootBytes);
            var summary = root.Summary;
            if (id == Guid.Empty || !BlueprintPlacementCatalog.SupportsVersion(summary.TargetVersion) || summary.UnreliableObjectCount != 0)
                throw new InvalidDataException("blueprint-refresh-version-or-unreliable");
            string hash = LibraryCodec.HashString(rootBytes);
            long now = DateTime.UtcNow.Ticks;
            LibraryMetadata value;
            if (prior == null)
            {
                if (name == null) throw new InvalidDataException("blueprint-legacy-metadata-missing");
                value = new LibraryMetadata { AssetId = id, ContentRevision = root.ContentRevision, ContentHash = hash,
                    Width = summary.Width, Height = summary.Height, ContentCount = summary.ContentCount, BlockCount = root.BlockCount,
                    MissingSummary = String.Join("；", summary.MissingPayloads), CreatedTicks = now };
            }
            else
            {
                value = LibraryCodec.DecodeMetadata(prior, id);
                if (value.Deleted) return null;
                if (value.ContentHash != hash || value.ContentRevision != root.ContentRevision || value.BlockCount != root.BlockCount ||
                    value.Width != summary.Width || value.Height != summary.Height || value.ContentCount != summary.ContentCount ||
                    value.MissingSummary != String.Join("；", summary.MissingPayloads))
                    throw new InvalidDataException("blueprint-refresh-identity");
                if (name == null) name = UniqueName(value.Name, id);
                if (name == value.Name && LibraryName.TryValidate(name, out _)) return prior;
            }
            value.Name = name;
            value.UpdatedTicks = Math.Max(value.CreatedTicks, now);
            return LibraryCodec.EncodeMetadata(value);
        }
    }
}
