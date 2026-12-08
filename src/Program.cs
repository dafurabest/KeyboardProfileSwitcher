using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Keyboard Profile Switcher")]
[assembly: AssemblyDescription("Selects an onboard keyboard profile for the foreground application")]
[assembly: AssemblyVersion(Shine60Switcher.Program.Version + ".0")]
[assembly: AssemblyFileVersion(Shine60Switcher.Program.Version + ".0")]
[assembly: AssemblyInformationalVersion(Shine60Switcher.Program.PreviewVersion)]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Shine60Switcher
{
    internal static class Program
    {
        internal const string Version = "0.4.0";
        internal const string PreviewVersion = Version + "-preview";

        [STAThread]
        private static int Main(string[] args)
        {
            bool selfTest = args.Length == 1 && args[0] == "--self-test-startup-failure";
            try
            {
                StartupTrace.Initialize(selfTest);
                StartupTrace.Write("ENTRY v" + Version);
                StartupTrace.Write("OS=" + Environment.OSVersion.VersionString + " CLR=" + Environment.Version);
                StartupTrace.Write("64bitOS=" + Environment.Is64BitOperatingSystem + " 64bitProcess=" + Environment.Is64BitProcess);
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs error)
                {
                    StartupTrace.Write("UNHANDLED " + error.ExceptionObject);
                };
                if (selfTest)
                    throw new InvalidOperationException("Intentional startup diagnostic self-test.");
                RunWindowsUi();
                StartupTrace.Write("EXIT normal");
                return 0;
            }
            catch (Exception error)
            {
                StartupTrace.Write("STARTUP FAILURE " + error);
                if (!selfTest)
                {
                    try { ShowStartupFailure(error); }
                    catch { /* The separate Windows launcher can still report loader/UI failures. */ }
                }
                return 1;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunWindowsUi()
        {
            StartupTrace.Write("Loading Windows Forms");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs args)
            {
                StartupTrace.Write("UI FAILURE " + args.Exception);
                MessageBox.Show("既定に戻すには、sharkfinのKeysで設定していた既定のプロファイルを選んでください。\r\n\r\n" +
                    args.Exception.Message + "\r\n\r\n起動ログ: " + StartupTrace.FilePath,
                    "Keyboard Profile Switcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            StartupTrace.Write("Visual styles initialized");
            bool created;
            using (Mutex instance = new Mutex(true, @"Local\Shine60Switcher", out created))
            {
                if (!created)
                {
                    StartupTrace.Write("Another instance already owns the mutex");
                    MessageBox.Show("Switcherがすでに起動しています。通知領域のアイコンを確認してください。", "Keyboard Profile Switcher");
                    return;
                }
                StartupTrace.Write("Constructing the main window");
                using (MainForm form = new MainForm(new HidProfileClient(), false))
                {
                    StartupTrace.Write("Main window constructed");
                    form.Shown += delegate { StartupTrace.Write("Main window SHOWN"); };
                    Application.Run(form);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowStartupFailure(Exception error)
        {
            MessageBox.Show("起動処理でエラーが発生しました。\r\n\r\n" + error.GetType().Name + ": " + error.Message +
                "\r\n\r\n起動ログ: " + StartupTrace.FilePath,
                "Keyboard Profile Switcher 起動エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static class StartupTrace
    {
        public static string FilePath { get; private set; }

        public static void Initialize(bool selfTest)
        {
            string directory;
            if (selfTest)
                directory = Path.GetTempPath();
            else
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProfileSettings.DataFolderName);
            string version = "v" + Program.Version;
            FilePath = Path.Combine(directory, selfTest ? "KeyboardProfileSwitcher-" + version + "-selftest.log" : "startup-" + version + ".log");
            try
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 256 * 1024)
                    File.WriteAllText(FilePath, "", new UTF8Encoding(false));
            }
            catch
            {
                FilePath = Path.Combine(Path.GetTempPath(), "KeyboardProfileSwitcher-" + version + "-startup.log");
            }
        }

        public static void Write(string text)
        {
            try
            {
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + text +
                    Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
