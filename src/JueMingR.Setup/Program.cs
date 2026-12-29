using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace JueMingR.Setup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 0 || (args.Length == 3 && args[0] == "--ui" && args[1] == "--game-dir"))
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SetupForm(args.Length == 3 ? args[2] : null)); return 0;
            }
            AttachConsole(unchecked((uint)-1));
            SetupResult result;
            try
            {
                if (args.Length == 2 && args.Contains("--payload-info") && args.Contains("--json"))
                {
                    SetupPayload payload = SetupPayload.Read();
                    Console.WriteLine(new JavaScriptSerializer().Serialize(new { schema = "JueMingR.Setup.Payload.1", dll = new { name = "JueMingR.dll", length = payload.Dll.Length, sha256 = payload.DllHash }, config = new { name = "Terraria.exe.config", length = payload.Config.Length, sha256 = payload.ConfigHash } }));
                    return 0;
                }
                string operation = null, directory = null; bool json = false;
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--json" && !json) json = true;
                    else if ((args[i] == "--install" || args[i] == "--uninstall" || args[i] == "--clear-config") && operation == null) operation = args[i].Substring(2);
                    else if (args[i] == "--game-dir" && directory == null && ++i < args.Length) directory = args[i];
                    else throw new ArgumentException("参数无效。用法：--install、--uninstall 或 --clear-config --game-dir <游戏目录> [--json]");
                }
                if (operation == null || directory == null) throw new ArgumentException("请指定 --install、--uninstall 或 --clear-config，以及 --game-dir <游戏目录>。");
                result = new InstallService().Execute(operation, directory);
                bool details = operation == "install" && (result.retained.Count != 0 ||
                    result.completed.Any(step => step.StartsWith("旧组件 ", StringComparison.Ordinal)));
                Console.WriteLine(json ? new JavaScriptSerializer().Serialize(result) :
                    details ? SetupResultPresentation.Details(result, directory) : result.message);
                return result.exitCode;
            }
            catch (Exception error)
            {
                result = new SetupResult { status = "failure", exitCode = 2, message = error.Message, failedStep = "arguments-or-payload" };
                Console.WriteLine(args.Contains("--json") ? new JavaScriptSerializer().Serialize(result) : result.message); return 2;
            }
        }
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AttachConsole(uint processId);
    }
}
