using System.Drawing;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class TopInfo
    {
        public static void Show(string title, string text)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.MinimizeBox = false; f.MaximizeBox = false; f.TopMost = true;
                f.ClientSize = new Size(520, 190);
                f.BackColor = Color.FromArgb(24, 26, 38);
                f.ForeColor = Color.White;
                var font = new Font("Microsoft YaHei UI", 10f);
                var label = new Label { Text = text, Font = font, ForeColor = Color.FromArgb(220, 220, 220), Location = new Point(20, 20), Size = new Size(480, 100) };
                var ok = new Button { Text = "知道了", Font = font, Location = new Point(390, 135), Size = new Size(110, 36), BackColor = Color.FromArgb(137, 180, 250), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };
                f.Controls.Add(label); f.Controls.Add(ok);
                f.AcceptButton = ok;
                f.ShowDialog();
            }
        }
    }
}
