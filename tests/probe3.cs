using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

class Probe3
{
    static Stopwatch Sw;
    static readonly System.Text.StringBuilder Log = new System.Text.StringBuilder();

    static void M(string s)
    {
        Log.AppendLine(s + " @ " + Sw.ElapsedMilliseconds + "ms");
        Dump();
    }

    static void Dump()
    {
        try
        {
            File.WriteAllText(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe3.log"),
                Log.ToString());
        }
        catch { }
    }

    [STAThread]
    static void Main()
    {
        Sw = Stopwatch.StartNew();
        M("main-enter");

        var asm = Assembly.GetExecutingAssembly();
        var names = asm.GetManifestResourceNames();
        M("resource-names(" + names.Length + ")");

        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests");
        int n = 0;
        foreach (string res in names)
        {
            if (!res.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(Path.Combine(dir, res))) n++;
        }
        M("file-exists(" + n + ")");

        try
        {
            var ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            M("icon(" + (ico != null) + ")");
        }
        catch (Exception ex) { M("icon-fail:" + ex.GetType().Name); }

        Application.EnableVisualStyles();
        M("enable-visual-styles");

        Application.SetCompatibleTextRenderingDefault(false);
        M("compat-text");

        var f = new Form();
        f.Text = "probe3";
        f.ClientSize = new Size(1024, 768);
        f.StartPosition = FormStartPosition.CenterScreen;
        M("form-ctor");

        f.Load += (s, e) => M("form-load");

        Application.Run(f);
    }
}
