using System.Drawing;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class TopConfirm
    {
        public static bool Ask(string title, string text)
        {
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.MinimizeBox = false; f.MaximizeBox = false; f.TopMost = true;
                f.ClientSize = new Size(520, 220);
                f.BackColor = Color.FromArgb(24, 26, 38);
                f.ForeColor = Color.White;
                var font = new Font("Microsoft YaHei UI", 10f);
                var label = new Label { Text = text, Font = font, ForeColor = Color.FromArgb(220, 220, 220), Location = new Point(20, 20), Size = new Size(480, 120) };
                var yes = new Button { Text = "退出并重启", Font = font, Location = new Point(20, 160), Size = new Size(150, 38), BackColor = Color.FromArgb(250, 120, 120), ForeColor = Color.FromArgb(10, 12, 20), FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.Yes };
                var no = new Button { Text = "取消", Font = font, Location = new Point(390, 160), Size = new Size(110, 38), BackColor = Color.FromArgb(60, 64, 82), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.No };
                f.Controls.Add(label); f.Controls.Add(yes); f.Controls.Add(no);
                f.AcceptButton = yes; f.CancelButton = no;
                return f.ShowDialog() == DialogResult.Yes;
            }
        }
    }
}
