using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MdViewer
{
    internal sealed class ViewerForm : Form
    {
        private const string LocalHost = "md.local";
        private const string MdExtensions = ".md;.markdown;.mdown;.mkd;.txt";

        private readonly WebView2 _webView;
        private string _currentPath;
        private string _mappedFolder;
        private string _tempFile;
        private bool _ready;

        private Task<CoreWebView2Environment> _envTask;
        private Task<MdRenderer.RenderedDoc> _docTask;
        private Task<CoreWebView2> _coreTask;
        private string _pendingPath;
        private string _fallbackDir;

        // 兜底数据目录和临时 html 共用的父目录。放 exe 旁边而不是 %TEMP%：
        // 会话进程是 Low 完整性，写用户 Temp 会被拒（UnauthorizedAccessException）。
        internal static string TempDir
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-temp"); }
        }

        public ViewerForm(string path) : this(path, null) { }

        public ViewerForm(string path, Task<CoreWebView2Environment> envTask)
        {
            Text = "md-viewer";
            _envTask = envTask;
            ClientSize = new Size(1024, 768);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            KeyPreview = true;

            // 图标解析要 60ms 上下，不挡住窗口出现：后台取，取回来再换
            LoadIconAsync();

            _webView = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(_webView);

            // 内核启动（约 300ms）不等窗口显示才开始：句柄一建好就并行跑起来
            KickCoreInit();

            // 读文件 + 渲染在后台先跑，WebView2 起来时正文往往已经备好
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                _pendingPath = Path.GetFullPath(path);
                _docTask = Task.Run(() => MdRenderer.PrepareFile(_pendingPath));
            }

            // 窗口立即显示（允许闪一下）；大文件额外先挂「正在渲染」页
            Load += async (s, e) =>
            {
#pragma warning disable 4014 // 故意不等待：后台预热，失败无所谓
                Task.Run(() => MdRenderer.Warmup());
#pragma warning restore 4014
                await InitializeAsync(path);
            };
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            KeyDown += OnKeyDown;
            FormClosed += (s, e) => CleanupTemp();

            // 上次被强杀/崩溃留下的临时文件和兜底数据目录，趁启动顺手扫掉。
            // 放后台：删不掉也无所谓，不能拖慢窗口出现。
#pragma warning disable 4014
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(TempDir);
                    CleanStaleTemp(TempDir);
                }
                catch { }
            });
#pragma warning restore 4014
        }

        // 退出时删掉自己那份临时 html（大文件才会有），以及兜底数据目录
        private void CleanupTemp()
        {
            if (_tempFile != null)
            {
                try { File.Delete(_tempFile); } catch { }
                _tempFile = null;
            }
            if (_fallbackDir != null)
            {
                try { Directory.Delete(_fallbackDir, true); } catch { }
                _fallbackDir = null;
            }
        }

        // 后台取到的图标先放这里，UI 线程拿到就设上。后台线程只写 _icon，
        // 不直接碰窗口：句柄还没建时 BeginInvoke 会抛，异常一吞图标就永远没了。
        private volatile Icon _icon;
        private bool _iconApplied;

        private void LoadIconAsync()
        {
            string exe = Application.ExecutablePath;
            Task.Run(() =>
            {
                Icon ico = null;
                try { ico = Icon.ExtractAssociatedIcon(exe); }
                catch { }
                if (ico == null) return;

                _icon = ico;
                // 句柄已经建好的话立刻交回 UI 线程；没建的话由 OnHandleCreated 兜底
                try { BeginInvoke((Action)ApplyIconIfReady); }
                catch { }
            });
        }

        private void ApplyIconIfReady()
        {
            if (_iconApplied || IsDisposed) return;
            Icon ico = _icon;
            if (ico == null) return;
            _iconApplied = true;
            try { Icon = ico; }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyIconIfReady();
        }

        // 数据目录：正常情况用 LocalAppData；传 overrideDir 时走指定目录（磁盘被占用时的兜底）
        internal static Task<CoreWebView2Environment> CreateEnvironmentAsync(string overrideDir = null)
        {
            if (overrideDir != null)
            {
                Directory.CreateDirectory(overrideDir);
                return CoreWebView2Environment.CreateAsync(null, overrideDir);
            }

            string dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MdViewer", "WebView2");
            if (!CanWrite(dataDir))
            {
                // 写不进 %LocalAppData% 不是异常，是权限规则：本程序常被放在
                // Low 完整性目录（如带沙箱标签的盘）里启动，Windows 的
                // no-write-up 规则让低完整性进程写不了 Medium 的 LocalAppData。
                // 这时退到 exe 旁边——那棵树自己能写。
                dataDir = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, ".data", "WebView2");
                Directory.CreateDirectory(dataDir);
            }
            return CoreWebView2Environment.CreateAsync(null, dataDir);
        }

        // 能不能真写进去。不能只靠 CreateDirectory 判断：目录已存在时它对
        // 低完整性进程也「静默成功」，而写文件才抛 UnauthorizedAccessException。
        // 判错了会把 WebView2 指向一个写不了的 profile，最终报 0x8000FFFF。
        private static bool CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".wtest-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        private async Task InitializeAsync(string path)
        {
            try
            {
                Log("timing", new Exception("init-start t=" + Program.Boot.ElapsedMilliseconds));
                var core = await EnsureCoreWithFallbackAsync();
                Log("timing", new Exception("ensure-done t=" + Program.Boot.ElapsedMilliseconds));

                var settings = core.Settings;
                settings.IsStatusBarEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsZoomControlEnabled = true;
                settings.AreDefaultContextMenusEnabled = true;
                // 页面按 Esc 时靠 postMessage 通知宿主关窗口。默认就是 true，
                // 显式写出来是因为这条链路一断 Esc 就静默失效，注释里点明依赖关系。
                settings.IsWebMessageEnabled = true;

                _webView.DefaultBackgroundColor = Color.White;

                core.NavigationStarting += (s, e) =>
                {
                    string shortUri = e.Uri.Length > 90 ? e.Uri.Substring(0, 90) + "..." : e.Uri;
                    Log("nav-start", new Exception(shortUri));
                    if (!e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                        !e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        return;
                    if (e.Uri.StartsWith("https://" + LocalHost + "/", StringComparison.OrdinalIgnoreCase))
                        return;

                    e.Cancel = true;
                    OpenExternal(e.Uri);
                };
                core.NavigationCompleted += (s, e) =>
                {
                    // 正常导航每次都会成功，全记下来会把日志刷满、埋掉真错误。
                    // 成功只在 verbose 下记，失败一定记。
                    if (!e.IsSuccess)
                        Log("nav-fail", new Exception("status=" + e.WebErrorStatus + " t=" + Program.Boot.ElapsedMilliseconds));
                    else if (Program.Verbose)
                        Log("nav-done", new Exception("t=" + Program.Boot.ElapsedMilliseconds));
                    if (e.IsSuccess)
                        core.ExecuteScriptAsync("window.scrollTo(0, 0);");
                };
                core.ProcessFailed += (s, e) =>
                    Log("proc-fail", new Exception(
                        e.ProcessFailedKind + " reason=" + e.Reason + " exit=" + e.ExitCode));
                core.NewWindowRequested += (s, e) =>
                {
                    e.Handled = true;
                    OpenExternal(e.Uri);
                };
                // 页面按 Esc 时发 'md-close' 过来（搜索框开着时它会先收搜索框，不会发）。
                // 不在 Form 的 KeyDown 里关窗口：KeyPreview 会抢在 WebView2 之前拿到按键，
                // 那样搜索框开着时按 Esc 也直接把窗口关了。
                core.WebMessageReceived += (s, e) =>
                {
                    string msg;
                    try { msg = e.TryGetWebMessageAsString(); } catch { return; }
                    if (msg == "md-close") Close();
                };

                _ready = true;
                if (!string.IsNullOrEmpty(path)) LoadFile(path);
                else ShowWelcome();
            }
            catch (Exception ex)
            {
                Log("init", ex);
                ShowError("WebView2 初始化失败：" + ex.Message);
            }
        }

        // 内核启动约 300ms，不跟着 Load 事件走：句柄一建好就开始，和窗口显示并行
        private void KickCoreInit()
        {
            if (IsHandleCreated) _coreTask = EnsureCoreAsync();
            else HandleCreated += (s, e) =>
            {
                if (_coreTask == null) _coreTask = EnsureCoreAsync();
            };
        }

        private Task<CoreWebView2> EnsureCoreAsync()
        {
            return _coreTask ?? (_coreTask = DoEnsureCoreAsync());
        }

        private async Task<CoreWebView2> DoEnsureCoreAsync()
        {
            var environment = await (_envTask ?? CreateEnvironmentAsync());

            // 强杀/崩溃会留下孤儿 msedgewebview2 进程，它仍锁着数据目录，
            // 这时创建控制器会抛 ERROR_BUSY(0x800700AA)。孤儿通常几秒内自己退完，
            // 等一等比直接弹框友好得多。
            // 注：csc 是 C# 5，catch 块里不能 await，所以 Delay 放在 try 外面。
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await _webView.EnsureCoreWebView2Async(environment);
                    return _webView.CoreWebView2;
                }
                catch (COMException ex)
                {
                    if (attempt > RetryLimit || !IsTransient(ex)) throw;
                    Log("init-busy", new Exception("hr=" + ((uint)ex.HResult).ToString("X8") +
                        " attempt=" + attempt + " t=" + Program.Boot.ElapsedMilliseconds));
                }
                await Task.Delay(500 * attempt);
            }
        }

        // 目录被占用：等一会儿再来就行，不是真错误
        private const int RetryLimit = 4;

        private static bool IsTransient(COMException ex)
        {
            return (uint)ex.HResult == 0x800700AA;   // ERROR_BUSY：目录被占
        }

        // 重试用尽还是占用：换一个一次性临时目录重新来过。
        // 对只读查看器来说丢掉缓存没有任何损失，总比停在错误页强。
        private async Task<CoreWebView2> EnsureCoreWithFallbackAsync()
        {
            try
            {
                return await EnsureCoreAsync();
            }
            catch (COMException ex)
            {
                if (!IsTransient(ex)) throw;
                Log("init-fallback", ex);
            }

            // 兜底目录不能放 %TEMP%：会话进程是 Low 完整性，写用户 Temp 会被拒
            // （UnauthorizedAccessException）。exe 目录旁的 mdviewer-temp 已验证可写，
            // 和临时 html 用同一个父目录，退出时一起清。
            try { Directory.CreateDirectory(TempDir); CleanStaleTemp(TempDir); } catch { }
            _fallbackDir = Path.Combine(TempDir,
                "data-" + Process.GetCurrentProcess().Id);
            var env = await CreateEnvironmentAsync(_fallbackDir);
            _envTask = Task.FromResult(env);
            _coreTask = null;
            return await EnsureCoreAsync();
        }

        private void ShowWelcome()
        {
            Text = "md-viewer";
            Navigate(MdRenderer.Welcome());
        }

        private void ShowError(string message)
        {
            Text = "md-viewer — 错误";
            if (_webView.CoreWebView2 == null)
            {
                MessageBox.Show(this, message, "md-viewer",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Navigate(MdRenderer.Error(message));
        }

        private async void LoadFile(string path)
        {
            if (!_ready) return;

            if (!File.Exists(path))
            {
                ShowError("文件不存在：" + path);
                return;
            }

            try
            {
                string full = Path.GetFullPath(path);
                bool firstLoad = _currentPath == null &&
                                 string.Equals(full, _pendingPath, StringComparison.OrdinalIgnoreCase);

                MdRenderer.RenderedDoc doc;
                if (firstLoad && _docTask != null)
                {
                    // 启动时已在后台渲染的那份，直接用
                    doc = await _docTask;
                    Log("timing", new Exception("doc-ready t=" + Program.Boot.ElapsedMilliseconds +
                        " render=" + doc.RenderMs + "ms"));
                }
                else
                {
                    _currentPath = full;
                    Text = Path.GetFileName(full) + " — md-viewer";
                    MapFolder(Path.GetDirectoryName(full));

                    // 此时还没读文件，只能按字节数估。UTF-8 下一个字符最多 3 字节，
                    // 所以「字节数 > 阈值」只会多挂加载页（无害），不会漏挂。
                    bool largeHint = new FileInfo(full).Length > MdRenderer.LargeCharThreshold;
                    if (largeHint)
                        Navigate(MdRenderer.Loading(Path.GetFileName(full)));

                    var sw = Stopwatch.StartNew();
                    doc = await Task.Run(() => MdRenderer.PrepareFile(full));
                    Log("markdig-ms", new Exception("render in " + sw.ElapsedMilliseconds + "ms"));
                }

                _currentPath = doc.FullPath;
                Text = Path.GetFileName(doc.FullPath) + " — md-viewer";
                MapFolder(Path.GetDirectoryName(doc.FullPath));

                Navigate(doc.Html);
            }
            catch (Exception ex)
            {
                Log("open", ex);
                ShowError("打开失败：" + ex.Message);
            }
        }

        private void MapFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) folder = Environment.CurrentDirectory;
            folder = Path.GetFullPath(folder);
            if (string.Equals(_mappedFolder, folder, StringComparison.OrdinalIgnoreCase)) return;

            if (_mappedFolder != null && _webView.CoreWebView2 != null)
                _webView.CoreWebView2.ClearVirtualHostNameToFolderMapping(LocalHost);

            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                LocalHost, folder, CoreWebView2HostResourceAccessKind.Allow);
            _mappedFolder = folder;
        }

        // NavigateToString 的 HTML 上限是 2MB，按 UTF-8 字节算，不是字符数。
        // 留一截余量，别顶着上限跑。
        private const int NavigateStringByteLimit = 1500000;

        private void Navigate(string html)
        {
            try
            {
                // 超限会直接抛异常。不能只靠长度预判：这里万一抛了也不能停在白屏，
                // 所以 NavigateToString 单独包一层，失败照样落到下面的临时文件路径。
                // 不能用 html.Length 估：中文 1 个字符 = 3 个 UTF-8 字节，
                // 70 万字的纯中文文档按字符看才 0.7M，按字节已经 2M 出头了。
                // 快速通道：1 个 UTF-16 字符最多编码成 3 个 UTF-8 字节（代理对是 2 字符 4 字节），
                // 所以字符数不到上限的 1/3 时必然安全，省掉一次全串扫描。
                bool fitsInString = html.Length * 3 <= NavigateStringByteLimit ||
                                    Encoding.UTF8.GetByteCount(html) < NavigateStringByteLimit;
                if (fitsInString)
                {
                    try
                    {
                        _webView.NavigateToString(html);
                        return;
                    }
                    catch (Exception ex)
                    {
                        Log("navigate-string", ex);   // 预判没拦住（比如上限口径和文档不一样），继续走兜底
                    }
                }

                string dir = TempDir;
                Directory.CreateDirectory(dir);
                CleanStaleTemp(dir);

                string file = Path.Combine(dir, "doc-" + Process.GetCurrentProcess().Id + ".html");
                File.WriteAllText(file, html, new UTF8Encoding(false));
                _tempFile = file;
                _webView.Source = new Uri(file);
            }
            catch (Exception ex) { Log("navigate", ex); }
        }

        // 只清没人用的临时文件：别的 MdViewer 进程正在显示的那份不能删
        private static void CleanStaleTemp(string dir)
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (string old in Directory.GetFiles(dir, "doc-*.html"))
            {
                string name = Path.GetFileNameWithoutExtension(old);
                int pid;
                if (!int.TryParse(name.Substring(4), out pid)) continue;
                if (pid == self) continue;

                bool alive;
                try { using (Process.GetProcessById(pid)) { alive = true; } }
                catch { alive = false; }
                if (alive) continue;

                try { File.Delete(old); } catch { }
            }

            // 兜底数据目录同理：强杀/崩溃过的进程会留下 mdviewer-temp\data-<pid>。
            // 退出时删不掉是常态（WebView2 子进程还锁着），所以下次启动顺手扫掉。
            foreach (string old in Directory.GetDirectories(dir, "data-*"))
            {
                string name = Path.GetFileName(old).Substring(5);
                int pid;
                if (!int.TryParse(name, out pid)) continue;
                if (pid == self) continue;

                bool alive;
                try { using (Process.GetProcessById(pid)) { alive = true; } }
                catch { alive = false; }
                if (alive) continue;

                try { Directory.Delete(old, true); } catch { }
            }
        }

        private static void Log(string tag, Exception ex)
        {
            // 只记错误；启动计时、正常导航这类诊断日志放到 verbose 模式下
            bool verbose = Program.Verbose;
            if (!verbose && tag == "timing") return;
            if (!verbose && tag == "nav-start") return;
            if (!verbose && tag == "nav-done") return;
            if (!verbose && tag == "markdig-ms") return;
            try
            {
                File.AppendAllText(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + tag + "]\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }

        private void OpenFileDialog()
        {
            using (var dialog = new OpenFileDialog
                   {
                       Title = "打开 Markdown 文件",
                       Filter = "Markdown (*.md;*.markdown)|*.md;*.markdown|所有文件 (*.*)|*.*"
                   })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    LoadFile(dialog.FileName);
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            var files = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.Data.GetData(DataFormats.FileDrop) as string[]
                : null;

            e.Effect = files != null && files.Length > 0 && IsMarkdown(files[0])
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0 && IsMarkdown(files[0]))
                LoadFile(files[0]);
        }

        private void ShowFindBar()
        {
            if (_webView.CoreWebView2 != null)
                _webView.CoreWebView2.ExecuteScriptAsync("window.mdFind && window.mdFind.show();");
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.O)
            {
                e.SuppressKeyPress = true;
                OpenFileDialog();
            }
            else if (e.Control && e.KeyCode == Keys.F)
            {
                e.SuppressKeyPress = true;
                ShowFindBar();
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.SuppressKeyPress = true;
                if (!string.IsNullOrEmpty(_currentPath)) LoadFile(_currentPath);
            }
        }

        private static bool IsMarkdown(string path)
        {
            // 不能用 Contains：空字符串对任何串都返回 true，无扩展名的文件会被误收
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext.Length == 0) return false;
            foreach (string one in MdExtensions.Split(';'))
            {
                if (one.Length > 0 && one == ext) return true;
            }
            return false;
        }

        private static void OpenExternal(string uri)
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
    }
}