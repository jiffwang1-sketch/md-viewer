using System;
using System.IO;
using System.Reflection;
using Markdig;

namespace MdViewer
{
    internal static class MdRenderer
    {
        private static readonly MarkdownPipeline Pipeline =
            new MarkdownPipelineBuilder()
                .UseAdvancedExtensions()
                .Build();

        public static string Render(string markdown)
        {
            string body = Markdown.ToHtml(markdown ?? "", Pipeline);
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

        private static string Wrap(string body)
        {
            string css = LoadCss();
            return
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
                "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                "<base href=\"https://md.local/\">" +
                "<script>try{if(localStorage.getItem('mdviewer-theme')==='dark')document.documentElement.className='dark';}catch(e){}</script>" +
                "<style>" + css + "</style></head>" +
                "<body><main class=\"md-body\">" + body + "</main>" +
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
                "<script>" + LoadPrism() + "</script>" +
                "</body></html>";
        }

        private const string FindScript = @"(function () {
  var bar = document.getElementById('md-find');
  var input = document.getElementById('md-find-input');
  var count = document.getElementById('md-find-count');
  var main = document.querySelector('main.md-body');
  var hits = [];
  var active = -1;
  var saved = null;

  function esc(s) { return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'); }

  function restore() {
    if (saved === null) return;
    main.innerHTML = saved.html;
    window.scrollTo(0, saved.scrollY);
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
    if (saved === null) saved = { html: main.innerHTML, scrollY: window.scrollY };
    restore();
    hits = []; active = -1;
    if (!input.value) { count.textContent = ''; return; }
    highlight(input.value);
    if (hits.length) activate(0, true);
  }

  function show() {
    if (saved === null) saved = { html: main.innerHTML, scrollY: window.scrollY };
    bar.hidden = false;
    input.focus();
    input.select();
  }

  function hide() {
    bar.hidden = true;
    restore();
    saved = null;
    hits = []; active = -1; count.textContent = '';
    input.value = '';
  }

  input.addEventListener('input', run);
  input.addEventListener('keydown', function (e) {
    if (e.key === 'Enter') {
      e.preventDefault();
      if (e.shiftKey) activate(active - 1, true); else activate(active + 1, true);
    } else if (e.key === 'Escape') {
      e.preventDefault();
      hide();
    }
  });
  document.getElementById('md-find-next').addEventListener('click', function () { activate(active + 1, true); });
  document.getElementById('md-find-prev').addEventListener('click', function () { activate(active - 1, true); });
  document.getElementById('md-find-close').addEventListener('click', hide);
  document.addEventListener('keydown', function (e) {
    if (e.ctrlKey && (e.key === 'f' || e.key === 'F')) {
      e.preventDefault();
      show();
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