using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MdViewer
{
    internal static class Program
    {
        private static string _runtimeDir;
        internal static readonly System.Diagnostics.Stopwatch Boot = System.Diagnostics.Stopwatch.StartNew();

        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog(e.ExceptionObject as Exception);
            Application.ThreadException += (s, e) => CrashLog(e.Exception);

            if (Verbose) BootLog("main-enter args=" + string.Join("|", args));

            try { SetProcessDPIAware(); } catch { }
            if (Verbose) BootLog("dpi-aware");

            // 单文件分发：把内嵌的 8 个 dll 解包到本地运行时目录，再从那里加载
            _runtimeDir = PrepareRuntime();
            if (_runtimeDir != null)
                SetDllDirectory(_runtimeDir);
            AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
            if (Verbose) BootLog("runtime-ready");

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Verbose) BootLog("visual-styles");

            RunApp(args);
        }

        // 诊断开关：exe 旁边放一个 verbose 文件才写详细启动日志（缓存一次，别每条日志都碰磁盘）
        private static int _verboseState;
        internal static bool Verbose
        {
            get
            {
                if (_verboseState != 0) return _verboseState > 0;
                bool v = false;
                try { v = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "verbose")); }
                catch { }
                _verboseState = v ? 1 : -1;
                return v;
            }
        }

        private static void BootLog(string s)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-boot.log"),
                    "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] t=" + Boot.ElapsedMilliseconds + "ms " + s + Environment.NewLine);
            }
            catch { }
        }

        // 单独一个方法，确保 Main 的 JIT 不提前解析 ViewerForm（否则会在
        // AssemblyResolve 注册前就找 WebView2 程序集，直接崩溃）
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunApp(string[] args)
        {
            string path = args.Length > 0 ? args[0] : null;
            if (!string.IsNullOrEmpty(path) && !Path.IsPathRooted(path))
                path = Path.GetFullPath(path);

            // WebView2 环境与窗口/Load 事件并行预热：窗口出来时环境可能已就绪
            var envTask = ViewerForm.CreateEnvironmentAsync();
            if (Verbose) BootLog("env-started");
            Application.Run(new ViewerForm(path, envTask));
        }

        private static void CrashLog(Exception ex)
        {
            try
            {
                string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-crash.log");
                File.AppendAllText(log,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " +
                    (ex == null ? "unknown" : ex.ToString()) + Environment.NewLine);
            }
            catch { }
        }

        private static Assembly OnResolve(object sender, ResolveEventArgs e)
        {
            if (Verbose)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-resolve.log"),
                        "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] name=" + e.Name + " dir=" + (_runtimeDir ?? "NULL") + Environment.NewLine);
                }
                catch { }
            }
            if (_runtimeDir == null) return null;
            try
            {
                string name = new AssemblyName(e.Name).Name + ".dll";
                string candidate = Path.Combine(_runtimeDir, name);
                if (File.Exists(candidate))
                {
                    // LoadFrom 会被 Low IL 拒绝（0x80131515），改字节加载；依赖仍走本 resolver
                    return Assembly.Load(File.ReadAllBytes(candidate));
                }
            }
            catch { }
            return null;
        }

        private static string PrepareRuntime()
        {
            string stamp = "";
            try
            {
                stamp = File.GetLastWriteTimeUtc(Assembly.GetExecutingAssembly().Location).Ticks.ToString();
            }
            catch { }

            string dir = null;
            try
            {
                dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MdViewer", "runtime-" + stamp);
                Directory.CreateDirectory(dir);
            }
            catch
            {
                try
                {
                    dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".runtime");
                    Directory.CreateDirectory(dir);
                }
                catch { return null; }
            }

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (string res in asm.GetManifestResourceNames())
                {
                    if (!res.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string target = Path.Combine(dir, res);
                    if (File.Exists(target))
                        continue;
                    using (var input = asm.GetManifestResourceStream(res))
                    using (var output = File.Create(target))
                        input.CopyTo(output);
                }
            }
            catch { }
            return dir;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }
}