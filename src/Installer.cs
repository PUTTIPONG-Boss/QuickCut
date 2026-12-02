using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace QuickCut;

/// <summary>
/// Per-user install / uninstall, no admin rights needed.
///   QuickCut.exe --install            copy to %LOCALAPPDATA%\Programs\QuickCut, shortcuts, "Open with", Apps entry
///   QuickCut.exe --uninstall [--quiet] remove all of the above (shown in Settings → Apps → Installed apps)
/// </summary>
static class Installer
{
    const string AppName = "QuickCut";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\QuickCut";
    const string AppKey = @"Software\Classes\Applications\QuickCut.exe";
    static readonly string[] MediaTypes =
        { ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".flac", ".mp4", ".mkv", ".mov", ".m4v", ".webm" };

    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string InstallDir => Path.Combine(LocalAppData, "Programs", AppName);
    static string InstalledExe => Path.Combine(InstallDir, "QuickCut.exe");
    static string DataDir => Path.Combine(LocalAppData, AppName);
    static string StartMenuDir => Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    static string[] Shortcuts => new[]
    {
        Path.Combine(StartMenuDir, "QuickCut.lnk"),
        Path.Combine(StartMenuDir, "Uninstall QuickCut.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "QuickCut.lnk"),
    };
    static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static void Install(bool quiet)
    {
        string self = Environment.ProcessPath!;
        Directory.CreateDirectory(InstallDir);
        if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase))
        {
            foreach (var p in Process.GetProcessesByName(AppName).Where(p => p.Id != Environment.ProcessId))
                try { if (string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); } } catch { }
            File.Copy(self, InstalledExe, overwrite: true);
        }

        // shortcuts
        Shortcut(Shortcuts[0], InstalledExe, "", "Fast audio & video trimmer");
        Shortcut(Shortcuts[1], InstalledExe, "--uninstall", "Remove QuickCut from this PC");
        Shortcut(Shortcuts[2], InstalledExe, "", "Fast audio & video trimmer");

        // "Open with" for media files (does not change the default app)
        using (var k = Registry.CurrentUser.CreateSubKey(AppKey))
        {
            k.SetValue("FriendlyAppName", AppName);
            using var cmd = k.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{InstalledExe}\" \"%1\"");
            using var st = k.CreateSubKey("SupportedTypes");
            foreach (var e in MediaTypes) st.SetValue(e, "");
        }
        foreach (var e in MediaTypes)
            Registry.CurrentUser.CreateSubKey($@"Software\Classes\{e}\OpenWithList\QuickCut.exe")?.Dispose();

        // Settings → Apps → Installed apps entry
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", AppName);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "PUTTIPONG-Boss");
            k.SetValue("DisplayIcon", $"{InstalledExe},0");
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{InstalledExe}\" --uninstall --quiet");
            k.SetValue("URLInfoAbout", "https://github.com/PUTTIPONG-Boss/QuickCut");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        if (!quiet)
        {
            var r = MessageBox.Show($"QuickCut {Version} is installed.\n\nYou can find it in the Start menu and on your Desktop.\nLaunch it now?",
                "QuickCut setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true });
        }
    }

    public static void Uninstall(bool quiet)
    {
        if (!quiet && MessageBox.Show("Remove QuickCut and its settings from this PC?\n\nYour exported files are not touched.",
                "Uninstall QuickCut", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        // close any running QuickCut windows (not this process)
        foreach (var p in Process.GetProcessesByName(AppName).Where(p => p.Id != Environment.ProcessId))
            try { p.Kill(true); p.WaitForExit(3000); } catch { }

        foreach (var s in Shortcuts) TryDelete(() => File.Delete(s));
        TryDelete(() => Registry.CurrentUser.DeleteSubKeyTree(AppKey, false));
        foreach (var e in MediaTypes)
            TryDelete(() => Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{e}\OpenWithList\QuickCut.exe", false));
        TryDelete(() => Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false));
        TryDelete(() => Directory.Delete(DataDir, true));       // extracted UI + WebView2 cache

        // the running exe can't delete itself: let a hidden cmd remove the folder after we exit
        string self = Environment.ProcessPath!;
        bool runningFromInstall = self.StartsWith(InstallDir, StringComparison.OrdinalIgnoreCase);
        if (runningFromInstall)
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{InstallDir}\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
        else TryDelete(() => Directory.Delete(InstallDir, true));

        if (!quiet)
            MessageBox.Show("QuickCut has been removed.", "Uninstall QuickCut", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static void Shortcut(string lnk, string target, string args, string desc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var t = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(t)!;
        try
        {
            dynamic s = shell.CreateShortcut(lnk);
            s.TargetPath = target;
            s.Arguments = args;
            s.WorkingDirectory = Path.GetDirectoryName(target);
            s.IconLocation = $"{target},0";
            s.Description = desc;
            s.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    static void TryDelete(Action a) { try { a(); } catch { } }
}
