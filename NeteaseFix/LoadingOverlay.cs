using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class LoadingOverlay
    {
        private static LoadingForm _form;
        private static Thread _thread;
        private static int _progress;
        private static string _status = "正在启动";
        private static readonly object _lock = new object();

        public static void Show()
        {
            return;
            try
            {
                if (_thread != null) return;
                _thread = new Thread(() =>
                {
                    try
                    {
                        Application.EnableVisualStyles();
                        _form = new LoadingForm();
                        Application.Run(_form);
                    }
                    catch { }
                });
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.IsBackground = true;
                _thread.Start();
            }
            catch { }
        }

        public static void Report(int progress, string status)
        {
            lock (_lock) { _progress = Math.Max(0, Math.Min(100, progress)); _status = status ?? ""; }
            var f = _form;
            if (f != null)
            {
                try { f.BeginInvoke(new Action(() => f.Invalidate())); } catch { }
            }
        }

        public static void Hide()
        {
            var f = _form;
            if (f != null)
            {
                try { f.BeginInvoke(new Action(() => f.Close())); } catch { }
            }
            _form = null;
        }

        public static int Progress { get { lock (_lock) return _progress; } }
        public static string Status { get { lock (_lock) return _status; } }

        private sealed class LoadingForm : Form
        {
            private int _display;
            private System.Windows.Forms.Timer _timer;
            public LoadingForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Location = new Point(24, 24);
                Size = new Size(560, 170);
                BackColor = Color.FromArgb(24, 26, 38);
                TopMost = true;
                ShowInTaskbar = false;
                Opacity = 0.94;
                DoubleBuffered = true;
                _timer = new System.Windows.Forms.Timer { Interval = 450 };
                _timer.Tick += (s, e) =>
                {
                    var target = Math.Max(Progress, 90);
                    if (_display < target) _display++;
                    else if (_display > target) _display = target;
                    Invalidate();
                };
                _timer.Start();
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000020 | 0x00000080; // NOACTIVATE | TRANSPARENT | TOOLWINDOW
                    return cp;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                using (var titleFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold))
                using (var subFont = new Font("Microsoft YaHei UI", 10f))
                using (var pctFont = new Font("Consolas", 10f, FontStyle.Bold))
                {
                    g.DrawString("Chill with You", titleFont, Brushes.White, 28, 24);
                    g.DrawString("Mod 正在加载", subFont, new SolidBrush(Color.FromArgb(160, 255, 255, 255)), 28, 56);

                    var bar = new Rectangle(28, 92, 504, 10);
                    using (var bg = new LinearGradientBrush(bar, Color.FromArgb(45, 48, 66), Color.FromArgb(45, 48, 66), 0f))
                        g.FillRectangle(bg, bar);
                    var fillW = (int)(bar.Width * (_display / 100f));
                    if (fillW > 0)
                    {
                        var fg = new Rectangle(bar.X, bar.Y, fillW, bar.Height);
                        using (var brush = new LinearGradientBrush(fg, Color.FromArgb(137, 180, 250), Color.FromArgb(203, 166, 247), 0f))
                            g.FillRectangle(brush, fg);
                    }

                    g.DrawString(_display + "%", pctFont, Brushes.White, 28, 112);
                    g.DrawString(_status, subFont, new SolidBrush(Color.FromArgb(180, 255, 255, 255)), 84, 112);
                }
            }
        }
    }
}






