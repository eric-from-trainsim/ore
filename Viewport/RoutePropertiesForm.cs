// ORE - Other Route Editor
// File: Viewport/RoutePropertiesForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:49 UTC  Created (P6 Route > Properties). One tab per group of .trk fields (General, Track,
//                         Electrification, Tunnels and forest, Sounds) plus a read-only tab with the nested blocks
//                         (Environment, ORTSSuperElevation...). Empty box = field left out of the file. RouteID read-only,
//                         Name and Description editable (user). Route start has "Use camera position". Save checks every
//                         value, asks before making a read-only .trk writable, writes only the changed fields
//                         (RouteTrkFile: .bak + temp file) and says how many changed. Open Rails reads the file when a
//                         route opens, so the changes apply in ORE and the simulator from the next open.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORE.Formats;

namespace ORE
{
    public sealed class RoutePropertiesForm : Form
    {
        readonly RouteTrkFile trk;
        readonly Dictionary<string, Control> editors = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> original = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 15000 };
        public string Result { get; private set; }

        public RoutePropertiesForm(string trkPath, Func<string> cameraRouteStart)
        {
            trk = RouteTrkFile.Read(trkPath);
            Text = "Route properties - " + Path.GetFileName(trkPath);
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(700, 560);
            MinimumSize = new Size(560, 420);
            ShowInTaskbar = false;

            var tabs = new TabControl { Dock = DockStyle.Fill };
            foreach (var group in RouteTrkFile.Fields.GroupBy(f => f.Tab))
            {
                var page = new TabPage(group.Key) { AutoScroll = true, Padding = new Padding(8) };
                var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                foreach (var field in group)
                {
                    var value = trk.Get(field.Token);
                    original[field.Token] = value ?? "";
                    var label = new Label { Text = field.Label, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
                    Control editor;
                    if (field.Type == TrkFieldType.Bool || field.Type == TrkFieldType.Flag)
                    {
                        var box = new CheckBox { AutoSize = true, ThreeState = field.Type == TrkFieldType.Bool, Margin = new Padding(3, 6, 3, 3) };
                        box.CheckState = value == null ? (field.Type == TrkFieldType.Bool ? CheckState.Indeterminate : CheckState.Unchecked)
                            : (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)) ? CheckState.Checked : CheckState.Unchecked;
                        if (field.Type == TrkFieldType.Bool) tips.SetToolTip(box, field.Help + "\n(Square = not in the file, Open Rails' default.)");
                        editor = box;
                    }
                    else
                    {
                        var multi = field.Token.Equals("Description", StringComparison.OrdinalIgnoreCase);
                        var box = new TextBox { Text = (value ?? "").Replace("\n", "\r\n"), Dock = DockStyle.Fill, Multiline = multi, Height = multi ? 90 : 23, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, ReadOnly = field.ReadOnly };
                        editor = box;
                    }
                    tips.SetToolTip(label, field.Help);
                    tips.SetToolTip(editor, field.Help + (field.ReadOnly ? "" : "\nEmpty = leave the field out of the file."));
                    editors[field.Token] = editor;
                    table.Controls.Add(label);
                    table.Controls.Add(editor);
                    if (field.Token.Equals("RouteStart", StringComparison.OrdinalIgnoreCase) && cameraRouteStart != null)
                    {
                        var use = new Button { Text = "Use camera position", AutoSize = true };
                        use.Click += (s, e) => editor.Text = cameraRouteStart();
                        table.Controls.Add(use);
                    }
                    else
                        table.Controls.Add(new Label { Text = field.Unit, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 7, 3, 3) });
                }
                page.Controls.Add(table);
                tabs.TabPages.Add(page);
            }
            var other = new TabPage("Environment and other blocks") { Padding = new Padding(8) };
            var text = string.Join("\r\n\r\n", trk.OtherBlocks().Select(name => trk.BlockText(name)));
            other.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font(FontFamily.GenericMonospace, 9f),
                Text = "Shown as they are in the file; ORE keeps them unchanged.\r\n\r\n" + (text.Length > 0 ? text : "(none)") });
            tabs.TabPages.Add(other);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(6) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var save = new Button { Text = "Save", AutoSize = true };
            save.Click += (s, e) => SaveAndClose();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(save);
            buttons.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 8, 20, 3), ForeColor = SystemColors.GrayText,
                Text = "Open Rails reads the .trk when a route opens: changes apply from the next open." });
            Controls.Add(tabs);
            Controls.Add(buttons);
            CancelButton = cancel;
        }

        string Typed(TrkField field)
        {
            var editor = editors[field.Token];
            if (editor is CheckBox box)
                return box.CheckState == CheckState.Indeterminate ? "" : box.Checked ? "1" : (field.Type == TrkFieldType.Flag ? "" : "0");
            return field.Type == TrkFieldType.Text ? editor.Text.Replace("\r\n", "\n") : editor.Text.Trim();
        }

        void SaveAndClose()
        {
            var problems = new List<string>();
            var changes = new List<TrkField>();
            foreach (var field in RouteTrkFile.Fields)
            {
                if (field.ReadOnly) continue;
                var typed = Typed(field);
                if (typed == original[field.Token]) continue;
                var problem = RouteTrkFile.Check(field, typed);
                if (problem != null) problems.Add(problem);
                else changes.Add(field);
            }
            if (problems.Count > 0)
            {
                MessageBox.Show(this, string.Join("\n", problems), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (changes.Count == 0) { DialogResult = DialogResult.Cancel; return; }
            if (ORE.Formats.RouteAccess.ReadOnly) { MessageBox.Show(this, ORE.Formats.RouteAccess.Message + "\n\n" + ORE.Formats.RouteAccess.HowTo, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var changed = changes.Count(f => trk.Set(f.Token, Typed(f)));
            if (changed == 0) { DialogResult = DialogResult.Cancel; return; }
            try
            {
                if ((File.GetAttributes(trk.Path) & FileAttributes.ReadOnly) != 0)
                {
                    if (MessageBox.Show(this, Path.GetFileName(trk.Path) + " is read-only.\n\nMake it writable and save?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        return;
                    File.SetAttributes(trk.Path, File.GetAttributes(trk.Path) & ~FileAttributes.ReadOnly);
                }
                var bak = trk.Save(DateTime.Now);
                Result = changed + " route propert" + (changed == 1 ? "y" : "ies") + " saved to " + Path.GetFileName(trk.Path) + " (backup " + Path.GetFileName(bak) + "): " + string.Join(", ", changes.Select(f => f.Label));
                OreLog.Write("Route properties: " + Result);
                DialogResult = DialogResult.OK;
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "The route file could not be saved:\n\n" + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
