using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace QuickCut;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.FirstOrDefault(File.Exists)));
    }
}

sealed class MainForm : Form
{
    const string AppHost = "app.quickcut";
    const string OpenHost = "open.quickcut";
    static readonly Color Bg = Color.FromArgb(10, 13, 10);

    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Bg };
    readonly string? startFile;
    readonly string dataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickCut");

    public MainForm(string? file)
    {
        startFile = file;
        Text = "quickcut";
        BackColor = Bg;
        ClientSize = new Size(1100, 650);
        MinimumSize = new Size(640, 400);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Controls.Add(web);
        Load += async (_, _) => await InitAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;   // dark title bar (Win10 20H1+ / Win11)
        DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));
    }

    async Task InitAsync()
    {
        string webDir = ExtractWeb();
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataDir, "wv2"));
        await web.EnsureCoreWebView2Async(env);
        var core = web.CoreWebView2;

        core.Settings.AreBrowserAcceleratorKeysEnabled = false;   // no F5 / Ctrl+F / Ctrl+P etc.
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(AppHost, webDir, CoreWebView2HostResourceAccessKind.Allow);
        core.DocumentTitleChanged += (_, _) => Text = core.DocumentTitle;
        core.NewWindowRequested += (_, a) => a.Handled = true;

        if (startFile != null)
        {
            core.SetVirtualHostNameToFolderMapping(OpenHost, Path.GetDirectoryName(startFile)!,
                CoreWebView2HostResourceAccessKind.Allow);
            core.NavigationCompleted += OpenStartFile;
        }
        core.Navigate($"https://{AppHost}/index.html");
    }

    // "Open with" / drag a file onto QuickCut.exe -> load it straight away
    async void OpenStartFile(object? s, CoreWebView2NavigationCompletedEventArgs e)
    {
        web.CoreWebView2.NavigationCompleted -= OpenStartFile;
        string name = Path.GetFileName(startFile!);
        string url = $"https://{OpenHost}/{Uri.EscapeDataString(name)}";
        string js = $@"(async () => {{
            const b = await fetch({JsonSerializer.Serialize(url)}).then(r => r.blob());
            await QC.load(new File([b], {JsonSerializer.Serialize(name)}, {{ type: b.type }}));
        }})()";
        await web.CoreWebView2.ExecuteScriptAsync(js);
    }

    // Copy the UI baked into the exe to %LOCALAPPDATA%\QuickCut\web
    string ExtractWeb()
    {
        string dir = Path.Combine(dataDir, "web");
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetExecutingAssembly();
        foreach (string res in asm.GetManifestResourceNames().Where(n => n.StartsWith("web/")))
        {
            string dest = Path.Combine(dir, res["web/".Length..].Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var src = asm.GetManifestResourceStream(res)!;
            using var dst = File.Create(dest);
            src.CopyTo(dst);
        }
        return dir;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
