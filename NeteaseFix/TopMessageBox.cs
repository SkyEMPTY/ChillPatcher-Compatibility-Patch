using System.Drawing;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class TopMessageBox
    {
        public static DialogResult Show(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            using (var owner = new Form())
            {
                owner.Text = title;
                owner.FormBorderStyle = FormBorderStyle.None;
                owner.StartPosition = FormStartPosition.CenterScreen;
                owner.Size = new Size(1, 1);
                owner.TopMost = true;
                owner.ShowInTaskbar = false;
                owner.Opacity = 0;
                owner.Show();
                owner.Activate();
                return MessageBox.Show(owner, text, title, buttons, icon);
            }
        }

        public static void Info(string text, string title)
        {
            Show(text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
