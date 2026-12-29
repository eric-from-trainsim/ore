// ORE - Other Route Editor
// File: Viewport/RouteLockQuestion.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 21:59 UTC  Created (user 2026-12-28: editing lock). The questions about a route that another ORE has: at opening, and at a save.

using System;
using System.Drawing;
using System.Windows.Forms;
using ORE.Formats;

namespace ORE
{
    public static class RouteLockQuestion
    {
        /// <summary>Lock a route before it opens. False = don't open it. A route opened read-only needs no lock.</summary>
        public static bool Open(IWin32Window owner, string routePath, bool readOnly)
        {
            RouteLock.Log = OreLog.Write;
            if (readOnly || !RouteAccess.WriteEnabled() || !RouteLock.Wanted()) return true;
            if (RouteLock.Take(routePath, false)) return true;
            var holder = RouteLock.Holder;
            var answer = Ask(owner, RouteLock.Describe(holder), "Open read-only", "Take over editing");
            if (answer == DialogResult.No) RouteLock.Take(routePath, true);
            if (answer == DialogResult.Cancel) RouteLock.Release();
            return answer != DialogResult.Cancel;
        }

        /// <summary>Before a save, when the lock was lost while the route was open. True = taken back, go on saving.</summary>
        public static bool TakeBack(IWin32Window owner, string routePath)
        {
            var holder = RouteLock.Holder;
            var text = (holder != null ? holder.Who + " has taken over editing this route (last sign of life " + RouteLock.Ago(holder.Seen) + ")." : "The editing lock of this route was removed while you had it open.")
                + "\n\nThe route's files may have changed since you opened it. Saving now can overwrite those changes; the versions there now are kept as .bak backups.";
            if (Ask(owner, text, "Don't save", "Take back and save", false) != DialogResult.No) return false;
            return RouteLock.Take(routePath, true);
        }

        /// <summary>Yes = the first, safe button (also Enter); No = the second; Cancel.</summary>
        static DialogResult Ask(IWin32Window owner, string text, string safe, string over, bool cancel = true)
        {
            using (var form = new Form
            {
                Text = "ORE - route in use", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = owner == null, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12),
            })
            {
                var panel = new FlowLayoutPanel { Location = new Point(12, 12), FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(440, 0), Text = text, UseMnemonic = false });
                var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
                Button Add(string caption, DialogResult result)
                {
                    var button = new Button { Text = caption, AutoSize = true, DialogResult = result };
                    row.Controls.Add(button);
                    return button;
                }
                form.AcceptButton = Add(safe, DialogResult.Yes);
                Add(over, DialogResult.No);
                form.CancelButton = cancel ? Add("Cancel", DialogResult.Cancel) : form.AcceptButton;
                panel.Controls.Add(row);
                form.Controls.Add(panel);
                return owner == null ? form.ShowDialog() : form.ShowDialog(owner);
            }
        }
    }
}
