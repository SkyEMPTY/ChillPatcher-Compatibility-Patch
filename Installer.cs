using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

public class Installer
{
    private const string GameFolderName = "Chill with You Lo-Fi Story";
    private const string GameExe = "Chill With You.exe";
    private const string ResourceName = "payload.zip";

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--install")
        {
            bool force = args.Length >= 3 && args[2] == "--force";
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), Install(args[1], null, force)); }
            catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), "ERROR: " + e); }
            return;
        }
        if (args.Length >= 2 && args[0] == "--uninstall")
        {
            bool force = args.Length >= 3 && args[2] == "--force";
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), Uninstall(args[1], null, force)); }
            catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), "ERROR: " + e); }
            return;
        }
        if (args.Length >= 1 && args[0] == "--clear-cache")
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), ClearNeteaseLogin(null)); }
            catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_install.log"), "ERROR: " + e); }
            return;
        }
        if (args.Length >= 2 && args[0] == "--diag")
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_diag.txt"), BuildDiagnostics(args[1]), new UTF8Encoding(true)); }
            catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ChillPatcher_diag.txt"), "ERROR: " + e); }
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new InstallForm());
    }

    public static string DetectSteamGame()
    {
        var candidates = new System.Collections.Generic.List<string>();
        try
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!string.IsNullOrEmpty(steam)) candidates.Add(steam.Replace('/', '\\'));
        }
        catch { }
        try
        {
            string steam64 = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (!string.IsNullOrEmpty(steam64)) candidates.Add(steam64.Replace('/', '\\'));
        }
        catch { }

        foreach (string steam in new System.Collections.Generic.List<string>(candidates))
        {
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                string text = File.ReadAllText(vdf);
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    string lib = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (!candidates.Contains(lib)) candidates.Add(lib);
                }
            }
            catch { }
        }

        candidates.Add(@"F:\SteamLibrary");
        candidates.Add(@"E:\SteamLibrary");
        candidates.Add(@"D:\SteamLibrary");
        candidates.Add(@"C:\Program Files (x86)\Steam");

        foreach (string lib in candidates)
        {
            try
            {
                string p = Path.Combine(lib, "steamapps", "common", GameFolderName);
                if (File.Exists(Path.Combine(p, GameExe))) return p;
            }
            catch { }
        }
        return "";
    }

    public static bool IsInstalled(string target)
    {
        try
        {
            return File.Exists(Path.Combine(target, @"BepInEx\plugins\ChillPatcher\ChillPatcher.dll"))
                || File.Exists(Path.Combine(target, "version.dll"));
        }
        catch { return false; }
    }

    public static string Install(string target, Action<string> log, bool force)
    {
        if (string.IsNullOrEmpty(target)) throw new Exception("请选择游戏目录");
        target = Path.GetFullPath(target.Trim('"'));
        if (!File.Exists(Path.Combine(target, GameExe)))
            throw new Exception("所选目录里没有 " + GameExe + "，请选择 Chill With You Lo-Fi Story 的游戏根目录。");
        if (!force && Process.GetProcessesByName("Chill With You").Length > 0)
            throw new Exception("游戏正在运行，请先完全退出游戏再安装。");

        if (log != null) log("解压安装包...");
        string temp = Path.Combine(Path.GetTempPath(), "ChillPatcherInstall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string zip = Path.Combine(temp, "payload.zip");
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
        {
            if (s == null) throw new Exception("安装包资源缺失");
            using (FileStream fs = File.Create(zip)) s.CopyTo(fs);
        }
        string payload = Path.Combine(temp, "payload");
        ZipFile.ExtractToDirectory(zip, payload);

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string backup = Path.Combine(target, "ChillPatcher_backup_" + stamp);
        Directory.CreateDirectory(backup);

        if (log != null) log("备份现有模组文件...");
        BackupFile(target, "winhttp.dll", backup);
        BackupFile(target, @"BepInEx\plugins\ChillPatcher\ChillPatcher.dll", backup);
        BackupFile(target, @"BepInEx\plugins\ChillPatcher\Modules\com.chillpatcher.netease\ChillPatcher.Module.Netease.dll", backup);
        BackupFile(target, @"BepInEx\config\com.chillpatcher.plugin.cfg", backup);

        string oldWinhttp = Path.Combine(target, "winhttp.dll");
        if (File.Exists(oldWinhttp))
        {
            try { File.Move(oldWinhttp, Path.Combine(target, "winhttp.dll.off")); } catch { }
        }

        string cfgPath = Path.Combine(target, @"BepInEx\config\com.chillpatcher.plugin.cfg");
        byte[] cfgOriginal = File.Exists(cfgPath) ? File.ReadAllBytes(cfgPath) : null;

        if (log != null) log("写入模组文件...");
        CopyDirectory(payload, target);

        if (!File.Exists(Path.Combine(target, @"BepInEx\core\BepInEx.Preloader.dll")))
            throw new Exception("安装不完整：BepInEx\\core\\BepInEx.Preloader.dll 没有写入成功。\r\n可能是杀毒软件拦截、权限不足或文件被占用；请把游戏目录加入杀软排除项，右键安装器“以管理员身份运行”后重试。");

        if (cfgOriginal != null)
        {
            // 覆盖安装：保留用户原有设置（歌单、天气、路径等），只更新模组文件
            try { File.WriteAllBytes(cfgPath, cfgOriginal); } catch { }
        }
        else if (File.Exists(cfgPath))
        {
            try
            {
                string t = File.ReadAllText(cfgPath);
                t = Regex.Replace(t, "(?m)^WorkingDir\\s*=.*$", "WorkingDir = ");
                File.WriteAllText(cfgPath, t);
            }
            catch { }
        }

        try { Directory.Delete(temp, true); } catch { }

        string done = "安装完成：" + target + "\r\n备份目录：" + backup + "\r\n请从 Steam 启动游戏。";
        if (log != null) log(done);
        return done;
    }

    public static string Uninstall(string target, Action<string> log, bool force)
    {
        if (string.IsNullOrEmpty(target)) throw new Exception("请选择游戏目录");
        target = Path.GetFullPath(target.Trim('"'));
        if (!File.Exists(Path.Combine(target, GameExe)))
            throw new Exception("所选目录里没有 " + GameExe + "。");
        if (!force && Process.GetProcessesByName("Chill With You").Length > 0)
            throw new Exception("游戏正在运行，请先完全退出游戏再卸载。");

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string trash = Path.Combine(target, "ChillPatcher_uninstalled_" + stamp);
        Directory.CreateDirectory(trash);

        string bep = Path.Combine(target, "BepInEx");
        if (Directory.Exists(bep))
        {
            if (log != null) log("移动 BepInEx 到回收目录...");
            Directory.Move(bep, Path.Combine(trash, "BepInEx"));
        }
        MoveIfExists(Path.Combine(target, "version.dll"), Path.Combine(trash, "version.dll"), log);
        MoveIfExists(Path.Combine(target, "doorstop_config.ini"), Path.Combine(trash, "doorstop_config.ini"), log);
        MoveIfExists(Path.Combine(target, "winhttp.dll.off"), Path.Combine(trash, "winhttp.dll.off"), log);

        string done = "已卸载模组。\r\n原有文件已移到：" + trash + "\r\n如需彻底删除，确认游戏正常后手动删除该目录。";
        if (log != null) log(done);
        return done;
    }

    private static void MoveIfExists(string src, string dst, Action<string> log)
    {
        if (!File.Exists(src)) return;
        try { File.Move(src, dst); }
        catch (Exception e) { if (log != null) log("跳过 " + Path.GetFileName(src) + "：" + e.Message); }
    }

    public static string ClearNeteaseLogin(Action<string> log)
    {
        if (Process.GetProcessesByName("Chill With You").Length > 0)
            throw new Exception("游戏正在运行，请先完全退出游戏再清缓存。");

        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "go-musicfox");
        if (!Directory.Exists(root)) return "没有找到网易云登录缓存目录：\r\n" + root + "\r\n（如果模组显示未登录，可以忽略）";

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string bak = root + "_backup_" + stamp;
        Directory.CreateDirectory(bak);
        int moved = 0;

        string cookie = Path.Combine(root, "cookie");
        if (File.Exists(cookie))
        {
            if (log != null) log("清除登录 cookie...");
            File.Move(cookie, Path.Combine(bak, "cookie"));
            moved++;
        }
        string db = Path.Combine(root, "db");
        if (Directory.Exists(db))
        {
            if (log != null) log("清除登录数据库...");
            Directory.Move(db, Path.Combine(bak, "db"));
            moved++;
        }

        string msg = moved > 0
            ? "网易云登录缓存已清除（备份在 " + bak + "）。\r\n重启游戏后会重新出现扫码登录。"
            : "没有找到需要清除的登录缓存。";
        if (log != null) log(msg);
        return msg;
    }

    public static string BuildDiagnostics(string target)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ChillPatcher 诊断报告  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("系统: " + Environment.OSVersion + "  64位系统=" + Environment.Is64BitOperatingSystem);
        sb.AppendLine("游戏目录: " + target);
        sb.AppendLine("目录存在: " + Directory.Exists(target));
        sb.AppendLine("已安装标记: " + IsInstalled(target));
        sb.AppendLine("游戏进程运行中: " + (Process.GetProcessesByName("Chill With You").Length > 0));
        sb.AppendLine();

        sb.AppendLine("== 关键文件 ==");
        string[] files =
        {
            "version.dll",
            "winhttp.dll",
            "winhttp.dll.off",
            "doorstop_config.ini",
            @"BepInEx\core\BepInEx.Preloader.dll",
            @"BepInEx\plugins\ChillPatcher\ChillPatcher.dll",
            @"BepInEx\plugins\ChillPatcher\Modules\com.chillpatcher.netease\ChillPatcher.Module.Netease.dll",
            @"BepInEx\plugins\00_NeteaseFix\ChillPatcher.NeteaseFix.dll",
            @"BepInEx\LogOutput.log"
        };
        foreach (string rel in files)
        {
            string p = Path.Combine(target, rel);
            if (File.Exists(p))
            {
                var fi = new FileInfo(p);
                sb.AppendLine("[存在] " + rel + "  大小=" + fi.Length + "  修改=" + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            else sb.AppendLine("[缺失] " + rel);
        }
        sb.AppendLine();

        sb.AppendLine("== 歌词诊断 ==");
        sb.AppendLine(BuildLyricDiagnostics(target));
        sb.AppendLine();

        sb.AppendLine("== BepInEx 日志（最后 200 行） ==");
        sb.AppendLine(ReadTail(Path.Combine(target, @"BepInEx\LogOutput.log"), 200));
        sb.AppendLine();

        sb.AppendLine("== Unity Player.log（最后 100 行） ==");
        string localLow = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "..", "LocalLow"));
        string playerLog = Path.Combine(localLow, "Nestopi", "Chill With You", "Player.log");
        sb.AppendLine("路径: " + playerLog);
        sb.AppendLine(ReadTail(playerLog, 100));
        return sb.ToString();
    }

    private static string BuildLyricDiagnostics(string target)
    {
        var sb = new StringBuilder();
        string log = Path.Combine(target, @"BepInEx\LogOutput.log");
        if (!File.Exists(log))
        {
            sb.AppendLine("(没有 BepInEx 日志，模组未启动)");
            return sb.ToString();
        }

        string[] lines;
        try { lines = File.ReadAllLines(log, Encoding.UTF8); }
        catch (Exception e) { return "(读取日志失败: " + e.Message + ")"; }

        var lyricLines = lines.Where(l =>
            l.IndexOf("lyric", StringComparison.OrdinalIgnoreCase) >= 0 ||
            l.IndexOf("歌词", StringComparison.OrdinalIgnoreCase) >= 0 ||
            l.IndexOf("暂无", StringComparison.OrdinalIgnoreCase) >= 0 ||
            l.IndexOf("GetSongLyric", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

        string lastPlay = lines.LastOrDefault(l =>
            l.IndexOf("Now playing:", StringComparison.OrdinalIgnoreCase) >= 0 ||
            l.IndexOf("Playing:", StringComparison.OrdinalIgnoreCase) >= 0);

        sb.AppendLine("日志中 lyric/歌词 相关行数: " + lyricLines.Count);
        sb.AppendLine("最近播放: " + (lastPlay == null ? "(日志里没有播放记录)" : lastPlay.Trim()));
        sb.AppendLine();

        if (lyricLines.Count == 0)
        {
            sb.AppendLine("没有找到任何歌词请求。常见原因：");
            sb.AppendLine("  1) 没有播放歌曲（或播放的是“扫码登录”/专辑标题）；");
            sb.AppendLine("  2) 歌词窗口没有打开；");
            sb.AppendLine("  3) 播放的是本地导入/其他来源，没有走 lyric_netease。");
        }
        else
        {
            sb.AppendLine("---- 歌词相关日志（最多最后 120 行） ----");
            int start = Math.Max(0, lyricLines.Count - 120);
            for (int i = start; i < lyricLines.Count; i++) sb.AppendLine(lyricLines[i]);
        }

        string jsLog = Path.Combine(target, @"BepInEx\plugins\ChillPatcher\ui\window-manager\oneJS.log");
        if (File.Exists(jsLog))
        {
            try
            {
                var jsLines = File.ReadAllLines(jsLog, Encoding.UTF8)
                    .Where(l => l.IndexOf("lyric", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                l.IndexOf("歌词", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                sb.AppendLine();
                sb.AppendLine("歌词窗口 JS 日志行数: " + jsLines.Count);
                if (jsLines.Count > 0)
                {
                    sb.AppendLine("---- 歌词窗口 JS 日志（最多最后 40 行） ----");
                    int s = Math.Max(0, jsLines.Count - 40);
                    for (int i = s; i < jsLines.Count; i++) sb.AppendLine(jsLines[i]);
                }
            }
            catch { }
        }
        return sb.ToString();
    }

    private static string ReadTail(string path, int lines)
    {
        try
        {
            if (!File.Exists(path)) return "(文件不存在)";
            string[] all = File.ReadAllLines(path, Encoding.UTF8);
            int start = Math.Max(0, all.Length - lines);
            var sb = new StringBuilder();
            for (int i = start; i < all.Length; i++) sb.AppendLine(all[i]);
            return sb.ToString();
        }
        catch (Exception e) { return "(读取失败: " + e.Message + ")"; }
    }

    private static void BackupFile(string target, string rel, string backup)
    {
        string src = Path.Combine(target, rel);
        if (!File.Exists(src)) return;
        string dst = Path.Combine(backup, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        try { File.Copy(src, dst, true); } catch { }
    }

    private static void CopyDirectory(string src, string dst)
    {
        foreach (string dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dst, dir.Substring(src.Length).TrimStart('\\')));
        foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string rel = file.Substring(src.Length).TrimStart('\\');
            string dest = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            try { File.SetAttributes(dest, FileAttributes.Normal); } catch { }
            File.Copy(file, dest, true);
        }
    }
}

public class InstallForm : Form
{
    private TextBox _path;
    private TextBox _log;
    private Button _install;
    private Button _uninstall;
    private Button _clear;
    private Button _diag;
    private Label _status;

    public InstallForm()
    {
        Text = "ChillPatcher 一键安装 / 卸载";
        Width = 760;
        Height = 520;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        var lbl = new Label();
        lbl.Text = "游戏目录（Chill With You Lo-Fi Story）：";
        lbl.SetBounds(16, 16, 400, 22);
        Controls.Add(lbl);

        _path = new TextBox();
        _path.SetBounds(16, 42, 600, 24);
        _path.Text = Installer.DetectSteamGame();
        _path.TextChanged += delegate { RefreshStatus(); };
        Controls.Add(_path);

        var browse = new Button();
        browse.Text = "浏览...";
        browse.SetBounds(626, 40, 100, 26);
        browse.Click += delegate
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 Chill With You Lo-Fi Story 游戏根目录";
                if (dlg.ShowDialog() == DialogResult.OK) _path.Text = dlg.SelectedPath;
            }
        };
        Controls.Add(browse);

        _status = new Label();
        _status.SetBounds(16, 74, 710, 22);
        Controls.Add(_status);

        _install = new Button();
        _install.SetBounds(16, 104, 170, 34);
        _install.Click += delegate { DoInstall(); };
        Controls.Add(_install);

        _clear = new Button();
        _clear.Text = "清除网易云登录缓存";
        _clear.SetBounds(196, 104, 170, 34);
        _clear.Click += delegate { DoClear(); };
        Controls.Add(_clear);

        _uninstall = new Button();
        _uninstall.Text = "卸载模组";
        _uninstall.SetBounds(376, 104, 120, 34);
        _uninstall.Click += delegate { DoUninstall(); };
        Controls.Add(_uninstall);

        _diag = new Button();
        _diag.Text = "读取日志 / 诊断";
        _diag.SetBounds(506, 104, 140, 34);
        _diag.Click += delegate { DoDiag(); };
        Controls.Add(_diag);

        _log = new TextBox();
        _log.Multiline = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.ReadOnly = true;
        _log.SetBounds(16, 150, 710, 320);
        Controls.Add(_log);

        RefreshStatus();
    }

    private void RefreshStatus()
    {
        try
        {
            string p = _path.Text.Trim().Trim('"');
            bool installed = Directory.Exists(p) && Installer.IsInstalled(p);
            _install.Text = installed ? "修复 / 重新安装" : "安装 ChillPatcher";
            _status.Text = installed
                ? "状态：已安装 ChillPatcher（可修复/重装，或清除网易云缓存、卸载）"
                : "状态：未安装";
        }
        catch { _status.Text = "状态：未知"; }
    }

    private void Append(string s) { _log.AppendText(s + "\r\n"); }

    private void DoInstall()
    {
        try
        {
            _install.Enabled = false;
            Append("开始安装...");
            MessageBox.Show(Installer.Install(_path.Text, Append, false), "ChillPatcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshStatus();
        }
        catch (Exception e) { MessageBox.Show(e.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { _install.Enabled = true; }
    }

    private void DoClear()
    {
        if (MessageBox.Show("将清除网易云本地登录缓存（cookie 和数据库会先备份），重启游戏后会重新扫码登录。继续吗？", "清除网易云登录", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { MessageBox.Show(Installer.ClearNeteaseLogin(Append), "ChillPatcher", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        catch (Exception e) { MessageBox.Show(e.Message, "清除失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void DoUninstall()
    {
        if (MessageBox.Show("将把 BepInEx、version.dll、doorstop_config.ini 移到游戏目录下的回收文件夹，游戏恢复原版。继续吗？", "卸载模组", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try
        {
            MessageBox.Show(Installer.Uninstall(_path.Text, Append, false), "ChillPatcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshStatus();
        }
        catch (Exception e) { MessageBox.Show(e.Message, "卸载失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void DoDiag()
    {
        try
        {
            string p = _path.Text.Trim().Trim('"');
            string report = Installer.BuildDiagnostics(p);
            using (var f = new DiagForm(report, p)) f.ShowDialog(this);
        }
        catch (Exception e) { MessageBox.Show(e.Message, "诊断失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}

public class DiagForm : Form
{
    private string _report;
    private string _target;

    public DiagForm(string report, string target)
    {
        _report = report;
        _target = target;
        Text = "ChillPatcher 日志 / 诊断";
        Width = 1000;
        Height = 720;
        StartPosition = FormStartPosition.CenterParent;

        var box = new TextBox();
        box.Multiline = true;
        box.ReadOnly = true;
        box.ScrollBars = ScrollBars.Both;
        box.WordWrap = false;
        box.Font = new Font("Consolas", 9f);
        box.Text = report;
        box.SetBounds(12, 12, 960, 610);
        box.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(box);

        var save = new Button();
        save.Text = "保存报告...";
        save.SetBounds(12, 634, 120, 34);
        save.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        save.Click += delegate
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.FileName = "ChillPatcher_diag_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                dlg.Filter = "文本文件|*.txt|所有文件|*.*";
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    try { File.WriteAllText(dlg.FileName, _report, new UTF8Encoding(true)); MessageBox.Show("已保存：" + dlg.FileName); }
                    catch (Exception e) { MessageBox.Show(e.Message); }
                }
            }
        };
        Controls.Add(save);

        var open = new Button();
        open.Text = "打开 BepInEx 目录";
        open.SetBounds(142, 634, 140, 34);
        open.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        open.Click += delegate
        {
            try
            {
                string dir = Path.Combine(_target, "BepInEx");
                if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
                else MessageBox.Show("BepInEx 目录不存在：" + dir);
            }
            catch (Exception e) { MessageBox.Show(e.Message); }
        };
        Controls.Add(open);

        var close = new Button();
        close.Text = "关闭";
        close.SetBounds(852, 634, 120, 34);
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.Click += delegate { Close(); };
        Controls.Add(close);
    }
}

