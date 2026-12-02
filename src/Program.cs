using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace QuickCut;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool quiet = args.Contains("--quiet");
        if (args.Contains("--install")) { Installer.Install(quiet); return; }
        if (args.Contains("--uninstall")) { Installer.Uninstall(quiet); return; }
        Application.Run(new MainForm(args.FirstOrDefault(File.Exists)));
    }
}

sealed class MainForm : Form
{
    const string AppHost = "app.quickcut";
    const string OpenHost = "open.quickcut";
    static readonly Color Bg = Color.FromArgb(10, 13, 10);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Bg };
    readonly string? startFile;
    readonly string dataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickCut");
    readonly string outDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    readonly string? ffmpeg = Ffmpeg.Find();
    string? currentPath;          // real path of the file loaded in the editor
    string? lastOutput;           // last file ffmpeg wrote
    Process? job;

    public MainForm(string? file)
    {
        startFile = currentPath = file;
        Text = "quickcut";
        BackColor = Bg;
        ClientSize = new Size(1100, 650);
        MinimumSize = new Size(640, 400);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Controls.Add(web);
        Load += async (_, _) => await InitAsync();
        FormClosing += (_, _) => { try { job?.Kill(true); } catch { } };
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

        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(AppHost, webDir, CoreWebView2HostResourceAccessKind.Allow);
        core.DocumentTitleChanged += (_, _) => Text = core.DocumentTitle;
        core.NewWindowRequested += (_, a) => a.Handled = true;
        core.WebMessageReceived += OnMessage;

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
            await QC.load(new File([b], {JsonSerializer.Serialize(name)}, {{ type: b.type }}), true);
        }})()";
        await web.CoreWebView2.ExecuteScriptAsync(js);
    }

    // ---------- page <-> host messages ----------
    void Send(object msg) => BeginInvoke(() => web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(msg)));
    void Reply(int id, object body)
    {
        var node = JsonSerializer.SerializeToNode(body)!.AsObject();
        node["id"] = id;
        BeginInvoke(() => web.CoreWebView2?.PostWebMessageAsJson(node.ToJsonString()));
    }

    async void OnMessage(object? s, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? m;
        try { m = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        int id = m?["id"]?.GetValue<int>() ?? 0;
        string type = m?["type"]?.GetValue<string>() ?? "";
        try
        {
            switch (type)
            {
                case "caps":
                    Reply(id, new { type = "caps", ffmpeg = ffmpeg != null, outDir });
                    break;

                case "register":   // page hands over the dropped File; WebView2 exposes its real path
                    var f = e.AdditionalObjects?.OfType<CoreWebView2File>().FirstOrDefault();
                    if (f != null) currentPath = f.Path;
                    Reply(id, new { type = "registered", ok = f != null });
                    break;

                case "cut":
                    var r = await Cut(m!);
                    Reply(id, r);
                    break;

                case "cancel":
                    cancelled = true;
                    try { job?.Kill(true); } catch { }
                    break;

                case "reveal":
                    if (lastOutput != null && File.Exists(lastOutput))
                        Process.Start("explorer.exe", $"/select,\"{lastOutput}\"");
                    Reply(id, new { type = "ok" });
                    break;

                case "dragout":    // native drag of the exported file into Explorer / Desktop
                    if (lastOutput != null && File.Exists(lastOutput))
                        DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { lastOutput }), DragDropEffects.Copy);
                    break;
            }
        }
        catch (Exception ex) { Reply(id, new { type = "error", msg = ex.Message }); }
    }

    // ---------- ffmpeg ----------
    async Task<object> Cut(JsonNode m)
    {
        if (ffmpeg == null) throw new Exception("ffmpeg not found");
        if (currentPath == null || !File.Exists(currentPath)) throw new Exception("source path unknown - re-open the file");
        if (job != null) throw new Exception("another export is running");

        string mode = m["mode"]!.GetValue<string>();               // "copy" | "exact"
        double start = m["start"]!.GetValue<double>(), end = m["end"]!.GetValue<double>();
        double dur = end - start;
        bool fadeIn = m["fadeIn"]?.GetValue<bool>() ?? false, fadeOut = m["fadeOut"]?.GetValue<bool>() ?? false;
        bool hasAudio = m["hasAudio"]?.GetValue<bool>() ?? true;
        string baseName = m["name"]!.GetValue<string>();

        string ext = mode == "copy" ? Path.GetExtension(currentPath) : ".mp4";
        string outPath = Unique(Path.Combine(outDir, baseName + ext));
        string T(double v) => v.ToString("0.###", Inv);

        var a = new List<string> { "-hide_banner", "-nostats", "-y", "-progress", "pipe:1",
            "-ss", T(start), "-i", currentPath, "-t", T(dur), "-map", "0:v?", "-map", "0:a?" };

        bool ok;
        if (mode == "copy")
        {
            a.AddRange(new[] { "-c", "copy", "-avoid_negative_ts", "make_zero", outPath });
            ok = await Run(a, dur);
        }
        else
        {
            var vf = new List<string>(); var af = new List<string>();
            double fd = Math.Min(1, dur / 2);
            if (fadeIn) { vf.Add($"fade=t=in:st=0:d={T(fd)}"); af.Add($"afade=t=in:st=0:d={T(fd)}"); }
            if (fadeOut) { vf.Add($"fade=t=out:st={T(dur - fd)}:d={T(fd)}"); af.Add($"afade=t=out:st={T(dur - fd)}:d={T(fd)}"); }
            var filters = new List<string>();
            if (vf.Count > 0) filters.AddRange(new[] { "-vf", string.Join(",", vf) });
            if (af.Count > 0 && hasAudio) filters.AddRange(new[] { "-af", string.Join(",", af) });
            var tail = new List<string>(filters) { "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outPath };

            // GPU encoders first, CPU x264 as the always-works fallback
            ok = false;
            foreach (var enc in new[] {
                new[] { "-c:v", "h264_nvenc", "-preset", "p5", "-cq", "19", "-pix_fmt", "yuv420p" },
                new[] { "-c:v", "h264_qsv", "-global_quality", "20", "-pix_fmt", "nv12" },
                new[] { "-c:v", "h264_amf", "-quality", "balanced", "-rc", "cqp", "-qp_i", "19", "-qp_p", "21", "-pix_fmt", "yuv420p" },
                new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p" } })
            {
                if (await Run(a.Concat(enc).Concat(tail).ToList(), dur)) { ok = true; break; }
                if (cancelled) break;
            }
        }

        if (!ok)
        {
            try { File.Delete(outPath); } catch { }
            throw new Exception(cancelled ? "cancelled" : "ffmpeg failed: " + lastErr);
        }
        lastOutput = outPath;
        return new { type = "done", path = outPath, name = Path.GetFileName(outPath), size = new FileInfo(outPath).Length };
    }

    bool cancelled;
    string lastErr = "";

    async Task<bool> Run(List<string> args, double dur)
    {
        cancelled = false;
        var psi = new ProcessStartInfo(ffmpeg!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var x in args) psi.ArgumentList.Add(x);
        using var p = new Process { StartInfo = psi };
        var err = new System.Text.StringBuilder();
        p.OutputDataReceived += (_, d) =>
        {
            // -progress lines: out_time_us=1234567
            if (d.Data?.StartsWith("out_time_us=") == true && long.TryParse(d.Data[12..], out long us) && dur > 0)
                Send(new { type = "progress", p = Math.Clamp(us / 1e6 / dur, 0, 1) });
        };
        p.ErrorDataReceived += (_, d) => { if (d.Data != null) { err.AppendLine(d.Data); if (err.Length > 8000) err.Remove(0, 4000); } };
        p.Start();
        job = p;
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        await p.WaitForExitAsync();
        job = null;
        if (p.ExitCode != 0)
            lastErr = err.ToString().Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
        return p.ExitCode == 0;
    }

    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 1; ; i++)
        {
            string p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(p)) return p;
        }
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

static class Ffmpeg
{
    // Looks next to the exe, then on PATH (fresh from the registry, so a just-installed ffmpeg is seen),
    // then in the WinGet package folder.
    public static string? Find()
    {
        var dirs = new List<string> { AppContext.BaseDirectory };
        foreach (var scope in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH", scope) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        string pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(pk))
            foreach (var d in Directory.GetDirectories(pk, "*FFmpeg*"))
                dirs.AddRange(Directory.GetDirectories(d, "bin", SearchOption.AllDirectories));
        foreach (var d in dirs)
        {
            try
            {
                string p = Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim('"')), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }
}
