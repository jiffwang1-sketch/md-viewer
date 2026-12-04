using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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

        private readonly Task<CoreWebView2Environment> _envTask;
        private Task<MdRenderer.RenderedDoc> _docTask;
        private Task<CoreWebView2> _coreTask;
        private string _pendingPath;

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
        }

        // 退出时删掉自己那份临时 html（大文件才会有）
        private void CleanupTemp()
        {
            if (_tempFile == null) return;
            try { File.Delete(_tempFile); } catch { }
            _tempFile = null;
        }

        private void LoadIconAsync()
        {
            string exe = Application.ExecutablePath;
            Task.Run(() =>
            {
                try
                {
                    using (var ico = Icon.ExtractAssociatedIcon(exe))
                    {
                        if (ico == null) return;
                        var copy = (Icon)ico.Clone();
                        BeginInvoke((Action)(() =>
                        {
                            try { if (!IsDisposed) Icon = copy; }
                            catch { }
                        }));
                    }
                }
                catch { }
            });
        }

        internal static Task<CoreWebView2Environment> CreateEnvironmentAsync()
        {
            string dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MdViewer", "WebView2");
            try
            {
                Directory.CreateDirectory(dataDir);
            }
            catch
            {
                dataDir = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, ".data", "WebView2");
                Directory.CreateDirectory(dataDir);
            }
            return CoreWebView2Environment.CreateAsync(null, dataDir);
        }

        private async Task InitializeAsync(string path)
        {
            try
            {
                Log("timing", new Exception("init-start t=" + Program.Boot.ElapsedMilliseconds));
                var core = await EnsureCoreAsync();
                Log("timing", new Exception("ensure-done t=" + Program.Boot.ElapsedMilliseconds));

                var settings = core.Settings;
                settings.IsStatusBarEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsZoomControlEnabled = true;
                settings.AreDefaultContextMenusEnabled = true;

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
                    Log("nav-done", new Exception("status=" + e.WebErrorStatus + " ok=" + e.IsSuccess + " t=" + Program.Boot.ElapsedMilliseconds));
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
            Log("timing", new Exception("env-ready t=" + Program.Boot.ElapsedMilliseconds));
            await _webView.EnsureCoreWebView2Async(environment);
            return _webView.CoreWebView2;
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

        private void Navigate(string html)
        {
            try
            {
                // NavigateToString 的 HTML 有 2MB 上限，超过会白屏；大文件写临时文件再导航。
                if (html.Length < 1500000)
                {
                    _webView.NavigateToString(html);
                    return;
                }

                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-temp");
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
        }

        private static void Log(string tag, Exception ex)
        {
            // 只记错误；启动计时这类诊断日志放到 verbose 模式下
            bool verbose = Program.Verbose;
            if (!verbose && tag == "timing") return;
            if (!verbose && tag == "nav-start") return;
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