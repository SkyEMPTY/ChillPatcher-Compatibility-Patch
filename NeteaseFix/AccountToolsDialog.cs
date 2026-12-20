using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class AccountToolsDialog
    {
        private static bool _showing;

        public static void Show()
        {
            if (_showing) return;
            _showing = true;
            var t = new Thread(() =>
            {
                try
                {
                    using (var f = new Form())
                    {
                        f.Text = "音乐账号工具";
                        f.FormBorderStyle = FormBorderStyle.FixedDialog;
                        f.StartPosition = FormStartPosition.CenterScreen;
                        f.MinimizeBox = false; f.MaximizeBox = false; f.TopMost = true;
                        f.ClientSize = new Size(520, 290);
                        f.BackColor = Color.FromArgb(24, 26, 38);
                        f.ForeColor = Color.White;
                        var font = new Font("Microsoft YaHei UI", 10f);
                        var title = new Label { Text = "账号登录状态异常？", Font = new Font(font.FontFamily, 14f, FontStyle.Bold), ForeColor = Color.White, AutoSize = true, Location = new Point(24, 20) };
                        var body = new Label
                        {
                            Text = "会员权益不同步或登录失效时，可退出对应账号。\r\n退出后请重启游戏，在音乐面板重新扫码登录。",
                            Font = font, ForeColor = Color.FromArgb(220, 220, 220), Location = new Point(24, 60), Size = new Size(460, 70)
                        };
                        var netease = new Button { Text = "退出网易云账号", Font = font, Location = new Point(24, 155), Size = new Size(200, 40), BackColor = Color.FromArgb(250, 120, 120), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat };
                        var qq = new Button { Text = "退出 QQ 音乐账号", Font = font, Location = new Point(240, 155), Size = new Size(200, 40), BackColor = Color.FromArgb(137, 180, 250), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat };
                        var login = new Button { Text = "扫码登录网易云", Font = font, Location = new Point(24, 205), Size = new Size(200, 36), BackColor = Color.FromArgb(166, 227, 161), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat };
                        var close = new Button { Text = "关闭", Font = font, Location = new Point(400, 240), Size = new Size(94, 32), BackColor = Color.FromArgb(60, 64, 82), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };

                        netease.Click += (s, e) =>
                        {
                            try
                            {
                                var bt = Type.GetType("ChillPatcher.Module.Netease.NeteaseBridge, ChillPatcher.Module.Netease");
                                var m = bt == null ? null : bt.GetMethod("NeteaseSetCookie", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                                if (m != null) m.Invoke(null, new object[] { "" });
                            }
                            catch { }
                            try
                            {
                                var cf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "go-musicfox", "cookie");
                                if (File.Exists(cf)) File.Delete(cf);
                            }
                            catch { }
                            MessageBox.Show("已退出网易云账号。\r\n请重启游戏后重新扫码登录。", "已退出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            f.Close();
                        };
                        qq.Click += (s, e) =>
                        {
                            try
                            {
                                var bt = Type.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge, ChillPatcher.Module.QQMusic");
                                var m = bt == null ? null : bt.GetMethod("QQMusicLogout", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                                if (m != null) m.Invoke(null, null);
                            }
                            catch { }
                            try
                            {
                                var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BepInEx", "plugins", "ChillPatcher", "Modules", "com.chillpatcher.qqmusic", "data");
                                var f2 = Path.Combine(dir, "qqmusic_cookie.json");
                                if (File.Exists(f2)) File.Delete(f2);
                            }
                            catch { }
                            MessageBox.Show("已退出 QQ 音乐账号。\r\n请重启游戏后重新扫码登录。", "已退出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            f.Close();
                        };
                        login.Click += (s, e) => NeteaseLoginDialog.Show();
                        close.Click += (s, e) => f.Close();

                        f.Controls.Add(title); f.Controls.Add(body); f.Controls.Add(netease); f.Controls.Add(qq); f.Controls.Add(login); f.Controls.Add(close);
                        f.ShowDialog();
                    }
                }
                catch { }
                finally { _showing = false; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }
    }
}

