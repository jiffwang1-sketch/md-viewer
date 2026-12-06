using System;
using System.IO;
using System.Reflection;
using Markdig;

namespace MdViewer
{
    internal static class MdRenderer
    {
        // 走大文件管线（关掉 AutoIdentifiers、按需高亮）的阈值：按字符算
        public const int LargeCharThreshold = 1000000;

        // DisableHtml：md 里的原始 HTML 一律降级成文本。
        // 不加的话，别人发来的 .md 里塞个 <script> 就能在打开时执行——而 MapFolder 把
        // 文件所在目录整个映射成了 md.local 且给了 Allow 读权限，等于把那个目录
        // 交给页面里的脚本随便读。README 说「不联网、不上传」指的是程序自己，
        // 文档内容必须同样可信才行，所以这里在解析层就掐掉。
        // 代价：md 里手写的 <br> / <sub> / <img> 会变成纯文本（标准 md 语法不受影响）。
        private static readonly MarkdownPipeline StandardPipeline =
            new MarkdownPipelineBuilder()
                .UsePipeTables()
                .UseAutoIdentifiers()
                .UseEmphasisExtras()
                .UseTaskLists()
                .UseAutoLinks()
                .UseFootnotes()
                .DisableHtml()
                .Build();

        // AutoIdentifiers 对大量标题是 O(n²) 级别（实测 1.5 万标题 11 秒），
        // 大文件关闭它换速度；目录用 UiScript 的 fallback id 即可。
        // DisableHtml 的理由同 StandardPipeline。
        private static readonly MarkdownPipeline LargePipeline =
            new MarkdownPipelineBuilder()
                .UsePipeTables()
                .UseEmphasisExtras()
                .UseTaskLists()
                .UseAutoLinks()
                .UseFootnotes()
                .DisableHtml()
                .Build();

        public static void Warmup()
        {
            try
            {
                Markdown.ToHtml("# warmup\n\nHello **world** and `code`.", StandardPipeline);
            }
            catch { }
        }

        public sealed class RenderedDoc
        {
            public string FullPath;
            public string Html;
            // 走的是不是大文件管线。之前算了没人读，Render 内部又按 text.Length 重算一遍，
            // 两处口径一旦分家就会「关了大文件特性却没开」或反过来。现在统一由这里给。
            public bool Large;
            public long RenderMs;
        }

        // 启动即开工：读文件 + 渲染都在后台线程跑，等 WebView2 起来时正文已经好了
        public static RenderedDoc PrepareFile(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            string text;
            using (var reader = new StreamReader(full, new System.Text.UTF8Encoding(false, false), true))
                text = reader.ReadToEnd();

            bool large = text.Length > LargeCharThreshold;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string html = Render(text, large);
            return new RenderedDoc
            {
                FullPath = full,
                Html = html,
                Large = large,
                RenderMs = sw.ElapsedMilliseconds
            };
        }

        // large 传 null 时自己按长度判断；PrepareFile 已经算过的话直接传，省一次比较
        public static string Render(string markdown, bool? large = null)
        {
            string text = markdown ?? "";
            bool isLarge = large ?? (text.Length > LargeCharThreshold);
            var pipe = isLarge ? LargePipeline : StandardPipeline;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string body = Markdown.ToHtml(text, pipe);
            long parseMs = sw.ElapsedMilliseconds;
            sw.Restart();
            string html = Wrap(body, isLarge);
            long wrapMs = sw.ElapsedMilliseconds;
            if (Program.Verbose)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mdviewer-error.log"),
                        "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] render-split: body=" + body.Length +
                        " parse=" + parseMs + "ms wrap=" + wrapMs + "ms" + Environment.NewLine);
                }
                catch { }
            }
            return html;
        }

        public static string Loading(string name)
        {
            string body =
                "<div style=\"max-width:640px;margin:16vh auto 0;padding:0 32px\">" +
                "<p style=\"font-size:14px;color:#8a8f98;margin-bottom:8px\">正在渲染</p>" +
                "<p style=\"font-size:15px;font-weight:600;word-break:break-all\">" +
                System.Net.WebUtility.HtmlEncode(name) + "</p>" +
                "</div>";
            return Wrap(body);
        }

        public static string Welcome()
        {
            string body =
                "<h1>md-viewer</h1>" +
                "<p>把 <strong>.md</strong> 文件拖进窗口，或按 <kbd>Ctrl</kbd> + <kbd>O</kbd> 打开。</p>" +
                "<p>按 <kbd>F5</kbd> 可重新渲染当前文件。</p>";
            return Wrap(body);
        }

        public static string Error(string message)
        {
            string safe = System.Net.WebUtility.HtmlEncode(message ?? "");
            string body =
                "<h1>打不开</h1>" +
                "<blockquote><p>" + safe + "</p></blockquote>";
            return Wrap(body);
        }

        private static string Wrap(string body, bool large = false)
        {
            string css = LoadCss();
            // 大文件：Prism 改成按需高亮（全量高亮 1.5 万代码块会卡），并给块加
            // content-visibility 让浏览器跳过屏幕外布局。
            string lazyHead = large ? "<script>window.Prism={manual:true};</script>" : "";
            string lazyTail = large
                ? "<script>(function(){var codes=document.querySelectorAll('pre code[class*=\"language-\"]');" +
                  "if(!window.Prism||!('IntersectionObserver' in window))return;" +
                  "var io=new IntersectionObserver(function(es){es.forEach(function(en){if(en.isIntersecting){" +
                  "io.unobserve(en.target);try{Prism.highlightElement(en.target);}catch(e){}}});},{rootMargin:'400px'});" +
                  "for(var i=0;i<codes.length;i++)io.observe(codes[i]);})();</script>"
                : "";
            return
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
                "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                "<base href=\"https://md.local/\">" +
                "<script>try{if(localStorage.getItem('mdviewer-theme')==='dark')document.documentElement.className='dark';}catch(e){}</script>" +
                "<style>" + css + "</style></head>" +
                "<body><main class=\"md-body" + (large ? " large" : "") + "\">" + body + "</main>" +
                "<div class=\"md-tools\">" +
                "<button id=\"md-toc-toggle\" type=\"button\" title=\"目录\">&#9776;</button>" +
                "<button id=\"md-theme\" type=\"button\" title=\"切换深浅色\">&#9789;</button>" +
                "</div>" +
                "<div id=\"md-toc\" class=\"md-toc\" hidden></div>" +
                "<div id=\"md-find\" class=\"md-find\" hidden>" +
                "<input id=\"md-find-input\" type=\"text\" placeholder=\"搜索…\" spellcheck=\"false\" />" +
                "<span id=\"md-find-count\"></span>" +
                "<button id=\"md-find-prev\" type=\"button\" title=\"上一个\">&#8593;</button>" +
                "<button id=\"md-find-next\" type=\"button\" title=\"下一个\">&#8595;</button>" +
                "<button id=\"md-find-close\" type=\"button\" title=\"关闭\">&#215;</button>" +
                "</div>" +
                "<script>" + FindScript + "</script>" +
                "<script>" + UiScript + "</script>" +
                lazyHead +
                "<script>" + LoadPrism() + "</script>" +
                lazyTail +
                "</body></html>";
        }

        private const string FindScript = @"(function () {
  var bar = document.getElementById('md-find');
  var input = document.getElementById('md-find-input');
  var count = document.getElementById('md-find-count');
  var main = document.querySelector('main.md-body');
  var hits = [];
  var active = -1;
  var savedScroll = null;
  var timer = null;

  function esc(s) { return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'); }

  // 只把高亮的 mark 换回文本，别重建整个 DOM：7.9MB 文件重建一次要好几秒
  function restore() {
    var marks = main.querySelectorAll('mark.md-find-hit');
    for (var i = marks.length - 1; i >= 0; i--) {
      var m = marks[i];
      if (!m.parentNode) continue;
      m.parentNode.replaceChild(document.createTextNode(m.textContent), m);
    }
    if (savedScroll !== null) { window.scrollTo(0, savedScroll); savedScroll = null; }
  }

  function highlight(query) {
    var re = query ? new RegExp(esc(query), 'gi') : null;
    var walker = document.createTreeWalker(main, NodeFilter.SHOW_TEXT, {
      acceptNode: function (n) {
        if (!n.nodeValue || !n.nodeValue.trim()) return NodeFilter.FILTER_REJECT;
        var tag = n.parentNode && n.parentNode.nodeName;
        if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT' || tag === 'TEXTAREA') return NodeFilter.FILTER_REJECT;
        return NodeFilter.FILTER_ACCEPT;
      }
    });
    var nodes = [];
    while (walker.nextNode()) nodes.push(walker.currentNode);
    hits = [];
    if (!re) { count.textContent = ''; return; }
    nodes.forEach(function (node) {
      var text = node.nodeValue;
      re.lastIndex = 0;
      if (!re.test(text)) return;
      re.lastIndex = 0;
      var frag = document.createDocumentFragment();
      var last = 0, m;
      while ((m = re.exec(text)) !== null) {
        if (m.index > last) frag.appendChild(document.createTextNode(text.slice(last, m.index)));
        var mark = document.createElement('mark');
        mark.className = 'md-find-hit';
        mark.textContent = m[0];
        frag.appendChild(mark);
        hits.push(mark);
        last = m.index + m[0].length;
        if (m[0].length === 0) re.lastIndex++;
      }
      if (last < text.length) frag.appendChild(document.createTextNode(text.slice(last)));
      node.parentNode.replaceChild(frag, node);
    });
    count.textContent = hits.length ? '1/' + hits.length : '0';
    active = hits.length ? 0 : -1;
  }

  function activate(i, scroll) {
    if (!hits.length) return;
    if (active >= 0 && hits[active]) hits[active].classList.remove('md-find-active');
    active = (i + hits.length) % hits.length;
    var el = hits[active];
    el.classList.add('md-find-active');
    count.textContent = (active + 1) + '/' + hits.length;
    if (scroll) el.scrollIntoView({ block: 'center', inline: 'nearest' });
  }

  function run() {
    restore();
    hits = []; active = -1;
    if (!input.value) { count.textContent = ''; return; }
    highlight(input.value);
    if (hits.length) activate(0, true);
  }

  // 打字时别每敲一个键就全文档重扫（7.9MB 会卡），停手 180ms 再搜
  function schedule() {
    if (timer) clearTimeout(timer);
    timer = setTimeout(function () { timer = null; run(); }, 180);
  }

  function show() {
    if (savedScroll === null) savedScroll = window.scrollY;
    bar.hidden = false;
    input.focus();
    input.select();
  }

  function hide() {
    bar.hidden = true;
    if (timer) { clearTimeout(timer); timer = null; }
    restore();
    hits = []; active = -1; count.textContent = '';
    input.value = '';
  }

  input.addEventListener('input', schedule);
  input.addEventListener('keydown', function (e) {
    if (e.key === 'Enter') {
      e.preventDefault();
      if (e.shiftKey) activate(active - 1, true); else activate(active + 1, true);
    }
    // Escape 不在这里处理：交给下面 document 级的监听统一判断，
    // 免得「搜索框开着按 Esc」先被输入框吞掉、关不掉窗口。
  });
  document.getElementById('md-find-next').addEventListener('click', function () { activate(active + 1, true); });
  document.getElementById('md-find-prev').addEventListener('click', function () { activate(active - 1, true); });
  document.getElementById('md-find-close').addEventListener('click', hide);
  document.addEventListener('keydown', function (e) {
    if (e.ctrlKey && (e.key === 'f' || e.key === 'F')) {
      e.preventDefault();
      show();
      return;
    }
    if (e.key === 'Escape') {
      // 搜索框开着：先收搜索框。关着：整个窗口关掉（README 承诺的「按 Esc 就没了」）。
      // 放页面里判断是因为 Form 的 KeyPreview 会抢在 WebView2 前面拿到按键，
      // 在宿主那边关窗口的话，搜索框开着时也会直接把窗口关了。
      e.preventDefault();
      if (!bar.hidden) { hide(); return; }
      try { window.chrome.webview.postMessage('md-close'); } catch (err) {}
    }
  });
  window.mdFind = { show: show, hide: hide };
})();";

        private const string UiScript = @"(function () {
  var root = document.documentElement;
  var themeBtn = document.getElementById('md-theme');
  function applyTheme(theme) {
    if (theme === 'dark') root.classList.add('dark');
    else root.classList.remove('dark');
    themeBtn.textContent = theme === 'dark' ? '\u2600' : '\u263e';
    try { localStorage.setItem('mdviewer-theme', theme); } catch (e) {}
  }
  var saved = null;
  try { saved = localStorage.getItem('mdviewer-theme'); } catch (e) {}
  if (saved !== 'dark' && saved !== 'light') {
    saved = (window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches) ? 'dark' : 'light';
  }
  applyTheme(saved);
  themeBtn.addEventListener('click', function () {
    applyTheme(root.classList.contains('dark') ? 'light' : 'dark');
  });

  var tocBtn = document.getElementById('md-toc-toggle');
  var toc = document.getElementById('md-toc');
  var main = document.querySelector('main.md-body');
  var heads = main ? main.querySelectorAll('h1, h2, h3, h4, h5, h6') : [];
  if (!heads.length) {
    tocBtn.style.display = 'none';
    return;
  }
  var links = [];
  for (var i = 0; i < heads.length; i++) {
    var h = heads[i];
    if (!h.id) h.id = 'md-h-' + i;
    var a = document.createElement('a');
    a.href = '#' + h.id;
    a.textContent = h.textContent;
    a.className = 'lv' + h.tagName.charAt(1);
    a.addEventListener('click', function (ev) {
      ev.preventDefault();
      var target = document.getElementById(this.getAttribute('href').slice(1));
      if (target) {
        var top = target.getBoundingClientRect().top + window.scrollY - 16;
        window.scrollTo({ top: top, behavior: 'smooth' });
      }
    });
    links.push(a);
    toc.appendChild(a);
  }
  tocBtn.addEventListener('click', function () {
    toc.hidden = !toc.hidden;
    tocBtn.classList.toggle('on', !toc.hidden);
    document.documentElement.classList.toggle('toc-open', !toc.hidden);
  });
  function spy() {
    var current = null;
    for (var j = 0; j < heads.length; j++) {
      if (heads[j].getBoundingClientRect().top <= 96) current = links[j];
    }
    for (var k = 0; k < links.length; k++)
      links[k].classList.toggle('active', links[k] === current);
  }
  window.addEventListener('scroll', spy, { passive: true });
  spy();
})();";

        private static string LoadCss()
        {
            string external = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "md-viewer.css");
            if (File.Exists(external))
            {
                try { return File.ReadAllText(external); } catch { }
            }

            using (var stream = Assembly.GetExecutingAssembly()
                       .GetManifestResourceStream("MdViewer.style.css"))
            {
                if (stream == null) return "";
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }

        private static string LoadPrism()
        {
            using (var stream = Assembly.GetExecutingAssembly()
                       .GetManifestResourceStream("MdViewer.prism.js"))
            {
                if (stream == null) return "";
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }
    }
}