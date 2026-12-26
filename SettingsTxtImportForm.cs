// ORE - Other Route Editor
// File: SettingsTxtImportForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:01 UTC  Created (user request). What Settings > General > Import TSRE settings found: a tick per value, the value
//                         now and the new one, and what was left out.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>Choose which values of a TSRE settings.txt go onto the Settings page. Nothing is saved here.</summary>
    public sealed class SettingsTxtImportForm : Form
    {
        readonly ListView List;

        /// <summary>The ticked rows' tags: SettingsTxtImport.Found, SettingsTxtImport.FoundService or the content folder (string).</summary>
        public IEnumerable<object> Chosen => List.CheckedItems.Cast<ListViewItem>().Select(i => i.Tag);

        /// <param name="current">The text on the Settings page now, by key.</param>
        /// <param name="label">A setting's name on the page, by key.</param>
        public SettingsTxtImportForm(string path, SettingsTxtImport import, Func<string, string> current, Func<string, string> label)
        {
            Text = "Import TSRE settings";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9F);
            Size = new Size(900, 640);
            MinimumSize = new Size(600, 400);
            ShowInTaskbar = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 70F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 30F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            List = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, ShowItemToolTips = true };
            List.Columns.Add("ORE setting", 200);
            List.Columns.Add("Now", 110);
            List.Columns.Add("New", 110);
            List.Columns.Add("In settings.txt", 200);
            List.Columns.Add("Note", 220);

            var same = 0;
            foreach (var found in import.Settings)
            {
                var now = current(found.Key) ?? "";
                if (string.Equals(now, found.Text, StringComparison.OrdinalIgnoreCase)) { same++; continue; }
                Add(found, label(found.Key), now, found.Text, found.Source, found.Note);
            }
            foreach (var service in import.Services)
                Add(service, "Map service: " + service.Name, "", string.Join(", ", new[]
                {
                    service.Url != null ? "address" : null, service.Key != null ? "key" : null, service.ZoomOffset != null ? "zoom offset " + service.ZoomOffset : null,
                }.Where(s => s != null)), service.Url ?? "", "for all routes");
            if (import.ContentFolder != null)
            {
                if (Directory.Exists(import.ContentFolder))
                    Add(import.ContentFolder, "Folder list of the launcher", "", import.ContentFolder, "gameRoot", "for all routes");
                else
                    import.NotUsed.Add("gameRoot = " + import.ContentFolder + ": this folder is not there");
            }

            root.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 0, 3, 6),
                Text = path + "\n" + (List.Items.Count == 0 ? "Nothing in it differs from the settings here." : "Ticked values go onto the Settings page. They are kept when you press Save there.") +
                       (same > 0 ? " " + same + (same == 1 ? " value is" : " values are") + " the same already." : ""),
            }, 0, 0);
            root.Controls.Add(List, 0, 1);

            var left = import.NotUsed.Count > 0 ? "Not used:\r\n" + string.Join("\r\n", import.NotUsed) + "\r\n\r\n" : "";
            if (import.NoCounterpart.Count > 0) left += "Nothing like it in ORE: " + string.Join(", ", import.NoCounterpart.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            root.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = left, TabStop = false }, 0, 2);

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
            var ok = new Button { Text = "Use ticked values", AutoSize = true, DialogResult = DialogResult.OK, Enabled = List.Items.Count > 0 };
            var all = new Button { Text = "Tick all", AutoSize = true };
            all.Click += (s, e) => TickAll(true);
            var none = new Button { Text = "Untick all", AutoSize = true };
            none.Click += (s, e) => TickAll(false);
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.AddRange(new Control[] { all, none, ok, cancel });
            root.Controls.Add(buttons, 0, 3);

            Controls.Add(root);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        void Add(object tag, string setting, string now, string text, string source, string note)
        {
            var item = new ListViewItem(setting) { Tag = tag, Checked = true, ToolTipText = source };
            item.SubItems.AddRange(new[] { now, text, source, note ?? "" });
            List.Items.Add(item);
        }

        void TickAll(bool tick)
        {
            foreach (ListViewItem item in List.Items) item.Checked = tick;
        }
    }
}
