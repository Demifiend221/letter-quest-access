// Installer for the Letter Quest Remastered accessibility mod. Everything it installs is inside this program (payload.zip).
// Command line: [/install | /uninstall] ["game folder"] [/silent]. Exit code 0 means success.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Letter Quest Remastered accessibility mod setup")]
[assembly: AssemblyProduct("Letter Quest Accessibility")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]

class SetupException : Exception { public SetupException(string m) : base(m) { } }

static class Game
{
    public const string AppId = "373970", FolderName = "Letter Quest Remastered", Exe = "letterquestremastered.exe";

    public static bool IsGame(string dir)
    {
        try { return File.Exists(Path.Combine(dir, Exe)) && Directory.Exists(Path.Combine(dir, "letterquestremastered_Data")); }
        catch (ArgumentException) { return false; }
    }

    // Accepts the game folder itself, or a Steam or library folder that contains it.
    public static string Resolve(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        dir = dir.Trim().Trim('"');
        if (dir.Length == 0) return null;
        try
        {
            dir = Path.GetFullPath(dir);
            if (File.Exists(dir)) dir = Path.GetDirectoryName(dir);
            foreach (string sub in new[] { "", FolderName, @"common\" + FolderName, @"steamapps\common\" + FolderName })
                if (IsGame(Path.Combine(dir, sub))) return Path.Combine(dir, sub).TrimEnd('\\');
        }
        catch (Exception e) { if (!(e is ArgumentException || e is NotSupportedException || e is IOException || e is System.Security.SecurityException)) throw; }
        return null;
    }

    public static string Find()
    {
        List<string> steam = new List<string>();
        Add(steam, Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null));
        Add(steam, Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null));
        Add(steam, Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null));
        Add(steam, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        foreach (string s in steam) { string g = FindInSteam(s); if (g != null) return g; }
        return Resolve(AppDomain.CurrentDomain.BaseDirectory);
    }

    static void Add(List<string> l, object o)
    {
        string s = o as string;
        if (!string.IsNullOrEmpty(s)) l.Add(s.Replace('/', '\\'));
    }

    public static string FindInSteam(string steam)
    {
        List<string> libs = new List<string>(); libs.Add(steam);
        foreach (string f in new[] { @"steamapps\libraryfolders.vdf", @"config\libraryfolders.vdf" })
        {
            string text = Read(Path.Combine(steam, f));
            // New format: "path" "D:\\Games". Old format: "1" "D:\\Games".
            foreach (Match m in Regex.Matches(text, "\"(?:path|\\d+)\"\\s+\"([A-Za-z]:[^\"]*|\\\\\\\\[^\"]*)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        foreach (string lib in libs)
        {
            Match m = Regex.Match(Read(Path.Combine(lib, @"steamapps\appmanifest_" + AppId + ".acf")), "\"installdir\"\\s+\"([^\"]+)\"");
            string g = m.Success ? Resolve(Path.Combine(lib, @"steamapps\common\" + m.Groups[1].Value)) : null;
            if (g == null) g = Resolve(lib);
            if (g != null) return g;
        }
        return null;
    }

    static string Read(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : ""; } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; }
    }

    public static bool Running()
    {
        foreach (string n in new[] { "letterquestremastered", "PrismSpeaker" })
        {
            Process[] p = Process.GetProcessesByName(n);
            foreach (Process x in p) x.Dispose();
            if (p.Length > 0) return true;
        }
        return false;
    }

    public static bool CanWrite(string dir)
    {
        string t = Path.Combine(dir, "lqa-setup-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { File.WriteAllText(t, ""); File.Delete(t); return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

static class Mod
{
    const string Plugin = @"BepInEx\plugins\LetterQuestAccess", Core = @"BepInEx\core\", Config = @"BepInEx\config\BepInEx.cfg", Loader = "winhttp.dll";
    static readonly string[] LoaderFiles = { Loader, "doorstop_config.ini", ".doorstop_version" };

    public static bool Installed(string dir) { return File.Exists(Path.Combine(dir, Plugin, "LetterQuestAccess.dll")); }

    public static void Install(string dir)
    {
        string loader = Path.Combine(dir, Loader);
        if (File.Exists(loader) && Encoding.ASCII.GetString(File.ReadAllBytes(loader)).Replace("\0", "").IndexOf("doorstop", StringComparison.OrdinalIgnoreCase) < 0)
            throw new SetupException("The game folder already has a winhttp.dll that belongs to a different mod or tool, so nothing was changed. Remove that file first, then run this setup again.");

        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (ZipArchive zip = new ZipArchive(s))
        {
            bool keepLoader = NewerBepInEx(dir, zip);
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string name = e.FullName.Replace('/', '\\');
                if (name.EndsWith("\\")) continue;
                if (keepLoader && (name.StartsWith(Core) || Array.IndexOf(LoaderFiles, name) >= 0)) continue;
                string target = Path.Combine(dir, name);
                if (name == Config && File.Exists(target)) { FixEntrypoint(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
                using (Stream from = e.Open()) using (FileStream to = File.Create(target)) from.CopyTo(to);
            }
        }
    }

    // Another mod may already have brought a newer BepInEx 5; leave that one alone.
    static bool NewerBepInEx(string dir, ZipArchive zip)
    {
        string dll = Path.Combine(dir, Core + "BepInEx.dll");
        if (!File.Exists(dll))
        {
            if (File.Exists(Path.Combine(dir, Core + "BepInEx.Core.dll"))) throw new SetupException("The game folder contains BepInEx 6, but this mod needs BepInEx 5. Nothing was changed.");
            return false;
        }
        if (!File.Exists(Path.Combine(dir, Loader))) return false;
        string tmp = Path.GetTempFileName();
        try
        {
            using (Stream from = zip.GetEntry("BepInEx/core/BepInEx.dll").Open()) using (FileStream to = File.Create(tmp)) from.CopyTo(to);
            Version mine, theirs;
            return Version.TryParse(FileVersionInfo.GetVersionInfo(tmp).FileVersion, out mine) && Version.TryParse(FileVersionInfo.GetVersionInfo(dll).FileVersion, out theirs) && theirs > mine;
        }
        finally { File.Delete(tmp); }
    }

    // This game crashes with BepInEx's default entry point, so set ours and keep every other setting.
    static void FixEntrypoint(string file)
    {
        List<string> lines = new List<string>(File.ReadAllLines(file));
        string[,] want = { { "Assembly", "UnityEngine.dll" }, { "Type", "MonoBehaviour" }, { "Method", ".cctor" } };
        int start = lines.FindIndex(delegate(string l) { return l.Trim() == "[Preloader.Entrypoint]"; });
        if (start < 0) { lines.Add(""); lines.Add("[Preloader.Entrypoint]"); start = lines.Count - 1; }
        for (int i = 0; i < 3; i++)
        {
            int at = -1;
            for (int k = start + 1; k < lines.Count && !lines[k].TrimStart().StartsWith("["); k++) if (Regex.IsMatch(lines[k], @"^\s*" + want[i, 0] + @"\s*=")) at = k;
            string v = want[i, 0] + " = " + want[i, 1];
            if (at >= 0) lines[at] = v; else lines.Insert(start + 1, v);
        }
        File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(false));
    }

    // Returns true if BepInEx was removed too, false if it was kept for other mods.
    public static bool Uninstall(string dir)
    {
        string bep = Path.Combine(dir, "BepInEx"), own = Path.Combine(dir, Plugin);
        if (Directory.Exists(own)) Directory.Delete(own, true);
        Delete(Path.Combine(bep, @"config\letterquest.access.cfg"));
        Delete(Path.Combine(dir, "Accessibility readme.txt"));
        foreach (string d in new[] { "plugins", "patchers", "monomod", "scripts" })
        {
            string p = Path.Combine(bep, d);
            if (Directory.Exists(p) && Directory.GetFiles(p, "*", SearchOption.AllDirectories).Length > 0) return false;
        }
        foreach (string f in LoaderFiles) Delete(Path.Combine(dir, f));
        string log = Path.Combine(dir, "changelog.txt"); // came with the zip version of this mod
        if (File.Exists(log) && File.ReadAllText(log).Contains("UnityDoorstop")) Delete(log);
        foreach (string d in new[] { "core", "cache" }) if (Directory.Exists(Path.Combine(bep, d))) Directory.Delete(Path.Combine(bep, d), true);
        if (Directory.Exists(bep)) foreach (string f in Directory.GetFiles(bep, "LogOutput*.log*")) Delete(f);
        Delete(Path.Combine(dir, Config));
        // Only folders that are now empty are removed, so files from anything else stay.
        foreach (string d in new[] { "plugins", "patchers", "monomod", "scripts", "config", "" }) RemoveEmpty(Path.Combine(bep, d));
        return true;
    }

    static void Delete(string f) { if (File.Exists(f)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } }
    static void RemoveEmpty(string d)
    {
        if (!Directory.Exists(d)) return;
        foreach (string s in Directory.GetDirectories(d)) RemoveEmpty(s);
        if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d);
    }
}

class SetupForm : Form
{
    const string Name_ = "Letter Quest Remastered accessibility mod setup";
    readonly TextBox path = new TextBox(); readonly Button install = new Button(), uninstall = new Button();

    public SetupForm()
    {
        string found = Game.Find();
        Text = Name_; Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        string intro = found != null ? "The game was found. Choose Install to add screen reader support."
            : "The game was not found automatically. Choose Browse and select the folder that contains letterquestremastered.exe.";
        AccessibleRole = AccessibleRole.Dialog; AccessibleDescription = intro;

        TableLayoutPanel t = new TableLayoutPanel(); t.AutoSize = true; t.AutoSizeMode = AutoSizeMode.GrowAndShrink; t.Padding = new Padding(12); t.ColumnCount = 2;
        Label l1 = new Label(); l1.Text = intro; l1.AutoSize = true; l1.MaximumSize = new Size(520, 0); l1.Margin = new Padding(3, 3, 3, 12);
        Label l2 = new Label(); l2.Text = "&Game folder:"; l2.AutoSize = true;
        path.Width = 420; path.Text = found ?? ""; path.AccessibleName = "Game folder";
        Button browse = MakeButton("&Browse...", delegate { Browse(); });
        FlowLayoutPanel row = new FlowLayoutPanel(); row.AutoSize = true; row.Margin = new Padding(0, 12, 0, 0); row.AccessibleName = "Actions";
        Setup(install, "&Install", delegate { Run(true); }); Setup(uninstall, "&Uninstall", delegate { Run(false); });
        Button close = MakeButton("Close", delegate { Close(); });
        install.AccessibleDescription = intro;
        row.Controls.AddRange(new Control[] { install, uninstall, close });
        t.Controls.Add(l1, 0, 0); t.SetColumnSpan(l1, 2); t.Controls.Add(l2, 0, 1); t.SetColumnSpan(l2, 2);
        t.Controls.Add(path, 0, 2); t.Controls.Add(browse, 1, 2); t.Controls.Add(row, 0, 3); t.SetColumnSpan(row, 2);
        l1.TabIndex = 0; l2.TabIndex = 1; path.TabIndex = 2; browse.TabIndex = 3; row.TabIndex = 4;
        Controls.Add(t); AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AcceptButton = install; CancelButton = close; ActiveControl = found != null ? (Control)install : browse;
        path.TextChanged += delegate { RefreshState(); }; RefreshState();
    }

    void RefreshState() { string g = Game.Resolve(path.Text); uninstall.Enabled = g != null && Mod.Installed(g); }
    static Button MakeButton(string text, EventHandler click) { Button b = new Button(); Setup(b, text, click); return b; }
    static void Setup(Button b, string text, EventHandler click) { b.Text = text; b.AutoSize = true; b.Click += click; }

    void Browse()
    {
        using (FolderBrowserDialog d = new FolderBrowserDialog())
        {
            d.Description = "Select the Letter Quest Remastered folder. Your Steam folder also works."; d.ShowNewFolderButton = false;
            if (Directory.Exists(path.Text)) d.SelectedPath = path.Text;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string g = Game.Resolve(d.SelectedPath);
            path.Text = g ?? d.SelectedPath;
            if (g == null) Say(NotGame, MessageBoxIcon.Warning); else install.Focus();
        }
    }

    public const string NotGame = "Letter Quest Remastered was not found in that folder. Choose the folder that contains letterquestremastered.exe. In Steam you can find it from the game's Properties, Installed Files, Browse.";

    void Run(bool doInstall)
    {
        string g = Game.Resolve(path.Text);
        if (g == null) { Say(NotGame, MessageBoxIcon.Warning); path.Focus(); return; }
        path.Text = g;
        if (!doInstall && MessageBox.Show(this, "Remove the accessibility mod and its settings from this folder?\n\n" + g + "\n\nThe game and your saved progress are not changed.", Name_, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        while (Game.Running()) if (MessageBox.Show(this, "Letter Quest Remastered is running. Close the game, then choose Retry.", Name_, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return;
        string message; bool ok = Program.Do(doInstall, g, true, out message);
        Say(message, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        RefreshState(); if (ok && doInstall) Close();
    }

    void Say(string s, MessageBoxIcon icon) { MessageBox.Show(this, s, Name_, MessageBoxButtons.OK, icon); }
}

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool silent = false; string action = null, dir = null;
        foreach (string a in args)
        {
            string l = a.ToLowerInvariant();
            if (l == "/silent") silent = true; else if (l == "/install" || l == "/uninstall") action = l; else dir = a;
        }
        if (action == null) { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new SetupForm()); return 0; }
        string g = dir != null ? Game.Resolve(dir) : Game.Find(), message; bool ok = false;
        if (g == null) message = SetupForm.NotGame;
        else if (Game.Running()) message = "Letter Quest Remastered is running. Close the game and try again.";
        else ok = Do(action == "/install", g, false, out message);
        if (!silent) MessageBox.Show(message, "Letter Quest Remastered accessibility mod setup", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        return ok ? 0 : 1;
    }

    public static bool Do(bool install, string dir, bool mayElevate, out string message)
    {
        try
        {
            bool removedAll = true;
            if (mayElevate && !Game.CanWrite(dir))
            {
                // Same program again, with administrator rights, only when the folder needs them.
                ProcessStartInfo i = new ProcessStartInfo(Application.ExecutablePath, (install ? "/install" : "/uninstall") + " \"" + dir + "\" /silent"); i.Verb = "runas"; i.UseShellExecute = true;
                using (Process p = Process.Start(i)) { p.WaitForExit(); if (p.ExitCode != 0) throw new SetupException("Setup could not change the game folder, even with administrator rights."); }
                removedAll = !File.Exists(Path.Combine(dir, "winhttp.dll"));
            }
            else if (install) Mod.Install(dir); else removedAll = Mod.Uninstall(dir);
            message = install ? "The accessibility mod is installed.\n\nStart your screen reader, then start the game from Steam. You will hear \"Letter Quest accessibility ready\". Press F9 in the game to hear the keys."
                : "The accessibility mod was removed." + (removedAll ? "" : " BepInEx was kept, because other mods in this folder use it.");
            return true;
        }
        catch (SetupException e) { message = e.Message; }
        catch (System.ComponentModel.Win32Exception) { message = "Setup needs administrator permission to change this folder. Nothing was changed."; }
        catch (Exception e)
        {
            if (!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)) throw;
            message = "Setup could not finish: " + e.Message + "\n\nMake sure the game is closed, then run this setup again.";
        }
        return false;
    }
}
