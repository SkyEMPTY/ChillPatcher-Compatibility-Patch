using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using QRCoder;

namespace ChillPatcher.NeteaseFix
{
    internal static class NeteaseLoginDialog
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
                        f.Text = "网易云扫码登录";
                        f.FormBorderStyle = FormBorderStyle.FixedDialog;
                        f.StartPosition = FormStartPosition.CenterScreen;
                        f.MinimizeBox = false; f.MaximizeBox = false; f.TopMost = true;
                        f.ClientSize = new Size(360, 460);
                        f.BackColor = Color.FromArgb(24, 26, 38);
                        f.ForeColor = Color.White;
                        var font = new Font("Microsoft YaHei UI", 10f);
                        var pic = new PictureBox { Location = new Point(40, 40), Size = new Size(280, 280), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
                        var status = new Label { Text = "正在获取二维码...", Font = font, ForeColor = Color.FromArgb(220, 220, 220), Location = new Point(30, 330), Size = new Size(300, 50), TextAlign = ContentAlignment.MiddleCenter };
                        var close = new Button { Text = "关闭", Font = font, Location = new Point(120, 390), Size = new Size(120, 36), BackColor = Color.FromArgb(60, 64, 82), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
                        close.Click += (s, e) => f.Close();

                        Type bridge = null;
                        object state = null;
                        try
                        {
                            bridge = Type.GetType("ChillPatcher.Module.Netease.NeteaseBridge, ChillPatcher.Module.Netease");
                            try { var sc = bridge == null ? null : bridge.GetMethod("NeteaseSetCookie", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic); if (sc != null) sc.Invoke(null, new object[] { "" }); } catch { }
                            var start = bridge == null ? null : bridge.GetMethod("StartQRLogin", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                            if (start != null) state = start.Invoke(null, null);
                        }
                        catch (Exception ex) { status.Text = "获取二维码失败: " + ex.Message; }

                        string url = null;
                        if (state != null)
                        {
                            try { var p = state.GetType().GetProperty("QRCodeURL"); url = p == null ? null : p.GetValue(state, null) as string; } catch { }
                        }
                        if (!string.IsNullOrEmpty(url))
                        {
                            try
                            {
                                using (var gen = new QRCodeGenerator())
                                using (var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q))
                                using (var png = new PngByteQRCode(data))
                                {
                                    var bytes = png.GetGraphic(10);
                                    using (var ms = new System.IO.MemoryStream(bytes)) pic.Image = Image.FromStream(ms);
                                }
                                status.Text = "请用网易云音乐 App 扫码";
                            }
                            catch (Exception ex) { status.Text = "二维码生成失败: " + ex.Message; }
                        }
                        else if (state != null) status.Text = "无法获取二维码 URL";

                        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
                        timer.Tick += (s, e) =>
                        {
                            try
                            {
                                if (bridge == null) return;
                                var check = bridge.GetMethod("CheckQRLoginStatus", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                                if (check == null) return;
                                var st = check.Invoke(null, null);
                                if (st == null) return;
                                var tp = st.GetType();
                                var succ = tp.GetProperty("IsSuccess");
                                if (succ != null && (bool)succ.GetValue(st, null))
                                {
                                    timer.Stop();
                                    status.Text = "登录成功";
                                    MessageBox.Show("网易云登录成功。请重启游戏或重新打开歌单以刷新。", "登录成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                    f.Close();
                                    return;
                                }
                                var msg = tp.GetProperty("StatusMsg");
                                var m = msg == null ? null : msg.GetValue(st, null) as string;
                                if (!string.IsNullOrEmpty(m)) status.Text = m;
                            }
                            catch { }
                        };
                        timer.Start();
                        f.FormClosed += (s, e) => timer.Stop();

                        f.Controls.Add(pic); f.Controls.Add(status); f.Controls.Add(close);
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

