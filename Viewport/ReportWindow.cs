// ORE - Other Route Editor
// File: Viewport/ReportWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 20:49 UTC  Created. A small window that shows a report beside the 3D view without blocking it. A
//                         MessageBox on the 3D window stops its drawing and update threads for as long as it is open,
//                         and the Open Rails watchdog then closes ORE as "hung"; this window does not.

using System.Drawing;
using System.Windows.Forms;

namespace Orts.Viewer3D
{
    public static class ReportWindow
    {
        /// <summary>Show text in a window owned by (and centred on) owner. Returns at once.</summary>
        public static void Show(Form owner, string title, string text, MessageBoxIcon icon = MessageBoxIcon.Information)
        {
            var form = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.SizableToolWindow,
                StartPosition = FormStartPosition.CenterParent,
                ShowInTaskbar = false,
                Size = new Size(720, 360),
                MinimumSize = new Size(360, 180),
            };
            var iconBox = new PictureBox
            {
                Image = IconFor(icon).ToBitmap(),
                SizeMode = PictureBoxSizeMode.CenterImage,
                Dock = DockStyle.Left,
                Width = 48,
            };
            var textBox = new TextBox
            {
                Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Dock = DockStyle.Fill,
                Font = new Font(FontFamily.GenericMonospace, 9f),
                BackColor = SystemColors.Window,
            };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right | AnchorStyles.Bottom, Width = 80 };
            ok.Click += (s, e) => form.Close();
            var buttons = new Panel { Dock = DockStyle.Bottom, Height = 36 };
            ok.Location = new Point(buttons.Width - ok.Width - 10, 6);
            buttons.Controls.Add(ok);
            buttons.Resize += (s, e) => ok.Location = new Point(buttons.Width - ok.Width - 10, 6);
            form.Controls.Add(textBox);
            form.Controls.Add(iconBox);
            form.Controls.Add(buttons);
            form.AcceptButton = ok;
            form.CancelButton = ok;
            form.Show(owner);
            if (owner != null)
                form.Location = new Point(owner.Left + (owner.Width - form.Width) / 2, owner.Top + (owner.Height - form.Height) / 2);
            textBox.SelectionStart = 0;
            textBox.SelectionLength = 0;
            ok.Focus();
        }

        static Icon IconFor(MessageBoxIcon icon)
        {
            switch (icon)
            {
                case MessageBoxIcon.Error: return SystemIcons.Error;
                case MessageBoxIcon.Warning: return SystemIcons.Warning;
                default: return SystemIcons.Information;
            }
        }
    }
}
