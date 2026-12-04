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
        private bool _ready;

        public ViewerForm(string path)
        {
            Text = "md-viewer";
            ClientSize = new Size(1024, 768);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            KeyPreview = true;

            try
            {
                this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            _webView = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(_webView);

            Load += async (s, e) => await InitializeAsync(path);
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            KeyDown += OnKeyDown;
        }

        private async Task InitializeAsync(string path)
        {
            try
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

                var environment = await CoreWebView2Environment.CreateAsync(null, dataDir);
                await _webView.EnsureCoreWebView2Async(environment);

                var core = _webView.CoreWebView2;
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
                    Log("nav-done", new Exception("status=" + e.WebErrorStatus + " ok=" + e.IsSuccess));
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

        private void LoadFile(string path)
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
                string text;
                using (var reader = new StreamReader(full, new UTF8Encoding(false, false), true))
                    text = reader.ReadToEnd();

                _currentPath = full;
                Text = Path.GetFileName(full) + " — md-viewer";

                MapFolder(Path.GetDirectoryName(full));
                Navigate(MdRenderer.Render(text));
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

            if (_mappedFolder != null)
                _webView.CoreWebView2.ClearVirtualHostNameToFolderMapping(LocalHost);

            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                LocalHost, folder, CoreWebView2HostResourceAccessKind.Allow);
            _mappedFolder = folder;
        }

        private void Navigate(string html)
        {
            try { _webView.NavigateToString(html); }
            catch (Exception ex) { Log("navigate", ex); }
        }

        private static void Log(string tag, Exception ex)
        {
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
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return MdExtensions.Contains(ext);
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