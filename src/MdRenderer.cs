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
                "<style>" + css + "</style></head>" +
                "<body><main class=\"md-body\">" + body + "</main></body></html>";
        }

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
    }
}