using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class QQErrorDialog
    {
        private static int _lastShowTick;
        private static bool _showing;

        public static void Show(string detail)
        {
            if (_showing) return;
            if (Environment.TickCount - _lastShowTick < 60000) return;
            _lastShowTick = Environment.TickCount;
            _showing = true;
            var t = new Thread(() =>
            {
                try
                {
                    using (var f = new Form())
                    {
                        f.Text = "QQ 音乐播放失败";
                        f.FormBorderStyle = FormBorderStyle.FixedDialog;
                        f.StartPosition = FormStartPosition.CenterScreen;
                        f.MinimizeBox = false;
                        f.MaximizeBox = false;
                        f.TopMost = true;
                        f.ClientSize = new Size(560, 300);
                        f.BackColor = Color.FromArgb(24, 26, 38);
                        f.ForeColor = Color.White;
                        var font = new Font("Microsoft YaHei UI", 10f);

                        var title = new Label { Text = "无法获取 QQ 音乐播放地址", Font = new Font(font.FontFamily, 14f, FontStyle.Bold), ForeColor = Color.White, AutoSize = true, Location = new Point(24, 20) };
                        var body = new Label
                        {
                            Text = "可能原因：\r\n" +
                                   "1. 登录 Cookie 已过期，或会员权益未同步到插件；\r\n" +
                                   "2. 该歌曲是付费专辑/版权/区域限制；\r\n" +
                                   "3. 看广告领取的限时会员只在官方 App 内有效。\r\n\r\n" +
                                   detail,
                            Font = font,
                            ForeColor = Color.FromArgb(220, 220, 220),
                            Location = new Point(24, 62),
                            Size = new Size(510, 150)
                        };

                        var logout = new Button { Text = "退出账号并重新登录", Font = font, Location = new Point(24, 238), Size = new Size(190, 38), BackColor = Color.FromArgb(137, 180, 250), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat };
                        var close = new Button { Text = "关闭", Font = font, Location = new Point(430, 238), Size = new Size(104, 38), BackColor = Color.FromArgb(60, 64, 82), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };

                        logout.Click += (s, e) =>
                        {
                            try
                            {
                                var t2 = Type.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge, ChillPatcher.Module.QQMusic");
                                var m = t2 == null ? null : t2.GetMethod("QQMusicLogout", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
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
                            MessageBox.Show("已退出 QQ 音乐账号。\r\n请重启游戏，在音乐面板重新扫码登录。", "已退出账号", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            f.Close();
                        };
                        close.Click += (s, e) => f.Close();

                        f.Controls.Add(title); f.Controls.Add(body); f.Controls.Add(logout); f.Controls.Add(close);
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
