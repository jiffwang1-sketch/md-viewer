using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Markdig;

class Bench
{
    static string text;
    static void Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : @"C:\Users\Administrator\Desktop\大文件测试.md";
        text = File.ReadAllText(path, Encoding.UTF8);
        Console.WriteLine("chars=" + text.Length);

        Test("bare", new MarkdownPipelineBuilder());
        Test("PipeTables", new MarkdownPipelineBuilder().UsePipeTables());
        Test("AutoIdentifiers", new MarkdownPipelineBuilder().UseAutoIdentifiers());
        Test("EmphasisExtras", new MarkdownPipelineBuilder().UseEmphasisExtras());
        Test("TaskLists", new MarkdownPipelineBuilder().UseTaskLists());
        Test("AutoLinks", new MarkdownPipelineBuilder().UseAutoLinks());
        Test("Footnotes", new MarkdownPipelineBuilder().UseFootnotes());
    }

    static void Test(string name, MarkdownPipelineBuilder b)
    {
        try
        {
            var pipe = b.Build();
            var sw = Stopwatch.StartNew();
            string html = Markdown.ToHtml(text, pipe);
            Console.WriteLine(name + ": " + sw.ElapsedMilliseconds + "ms, html=" + html.Length);
        }
        catch (Exception ex) { Console.WriteLine(name + " EX: " + ex.GetType().FullName + ": " + ex.Message); }
    }

    
}
