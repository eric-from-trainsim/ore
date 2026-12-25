// ORE - Other Route Editor
// File: KeysPage.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:40 UTC  Created (P6 user key map): the Settings > Keys tab. Preset, "Use Open Rails
//                         camera keys" tick, search box, one row per command (group, command, key, mode, description,
//                         MSRE name). Change (press the new key; Shift / Ctrl / Alt held are part of it; "Any modifiers"
//                         and "Add as an extra key" ticks), Unbind, Reset, Reset all, Export / Import a keys file, Import
//                         an MSTS editor.iom. Clashes show red with the other command named, and Save is refused while
//                         any clash remains. Bold = differs from the preset.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: third key preset renamed Classic.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using XKeys = Microsoft.Xna.Framework.Input.Keys;

namespace ORE
{
    public sealed class KeysPage : TabPage
    {
        string preset;
        bool ortsCamera;
        readonly Dictionary<string, string> user;
        readonly ComboBox presetBox;
        readonly CheckBox ortsBox;
        readonly TextBox search;
        readonly ListView list;
        readonly Label status;
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 15000 };

        public KeysPage() : base("Keys")
        {
            Padding = new Padding(6);
            EditorKeys.EnsureLoaded();
            preset = EditorKeys.Preset;
            ortsCamera = EditorKeys.UseOrtsCameraKeys;
            user = new Dictionary<string, string>(EditorKeys.UserBindings, StringComparer.OrdinalIgnoreCase);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            top.Controls.Add(new Label { Text = "Preset:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            presetBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
            presetBox.Items.AddRange(EditorKeys.Presets);
            presetBox.SelectedItem = preset;
            presetBox.SelectedIndexChanged += (s, e) =>
            {
                var chosen = (string)presetBox.SelectedItem;
                if (chosen == preset) return;
                if (user.Count > 0 && MessageBox.Show(this, "Keep your " + user.Count + " changed key(s) on top of the " + chosen + " preset?\n\nNo = use the preset's keys only.",
                        "Keys", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
                    user.Clear();
                preset = chosen;
                Fill();
            };
            tips.SetToolTip(presetBox, "ORE = ORE's own keys. MSRE = MSTS Route Editor keys where ORE has the same command. Classic = ORE's keys, and the number row (8 2 4 6 9 3 7) also moves and turns objects.\nORE keys that clash with a preset key are left unbound and listed below.");
            top.Controls.Add(presetBox);
            ortsBox = new CheckBox { Text = "Use Open Rails camera keys", AutoSize = true, Checked = ortsCamera, Margin = new Padding(16, 6, 3, 3) };
            tips.SetToolTip(ortsBox, "Camera forward / back / left / right / up / down / fast / slow from Open Rails' key settings\n(Camera Zoom In / Out, Pan Left / Right / Up / Down, Move Fast / Slow) instead of ORE's own keys.");
            ortsBox.CheckedChanged += (s, e) => { ortsCamera = ortsBox.Checked; Fill(); };
            top.Controls.Add(ortsBox);
            top.Controls.Add(new Label { Text = "Search:", AutoSize = true, Margin = new Padding(16, 7, 3, 3) });
            search = new TextBox { Width = 200 };
            search.TextChanged += (s, e) => Fill();
            top.Controls.Add(search);
            root.Controls.Add(top, 0, 0);

            list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true };
            list.Columns.Add("Group", 110);
            list.Columns.Add("Command", 190);
            list.Columns.Add("Key", 170);
            list.Columns.Add("Mode", 70);
            list.Columns.Add("What it does", 330);
            list.Columns.Add("MSRE name", 170);
            list.DoubleClick += (s, e) => ChangeSelected();
            root.Controls.Add(list, 0, 1);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            Button B(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                buttons.Controls.Add(b);
                return b;
            }
            B("Change...", "Press the new key for the selected command", ChangeSelected);
            B("Unbind", "The selected command gets no key", () => SetSelected(""));
            B("Reset", "The selected command back to the preset's key", () => { var c = Selected(); if (c != null) { user.Remove(c.Name); Fill(); } });
            B("Reset all", "Every command back to the preset's keys", () => { user.Clear(); Fill(); });
            B("Export...", "Save the whole key map to a text file (to share it or move it to another PC)", Export);
            B("Import...", "Load a key map exported from ORE", Import);
            B("Import MSTS editor.iom...", "Take the keys of an MSTS Route Editor key file (Global\\editor.iom) for the commands ORE shares with MSRE", ImportIom);
            root.Controls.Add(buttons, 0, 2);

            status = new Label { AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new Size(900, 0), Margin = new Padding(3, 6, 3, 3) };
            root.Controls.Add(status, 0, 3);
            Controls.Add(root);
            Fill();
        }

        EditorCommand Selected() => list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as EditorCommand : null;

        Dictionary<string, List<KeyChord>> Effective(List<string> notes) => EditorKeys.Compose(preset, user, notes);

        void Fill()
        {
            var keep = Selected()?.Name;
            var notes = new List<string>();
            var eff = Effective(notes);
            var clashes = EditorKeys.Conflicts(eff);
            var presetBase = EditorKeys.PresetBindings(preset);
            var filter = search.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var c in EditorKeys.All)
            {
                if (filter.Length > 0 && !(c.Name + " " + c.Group + " " + c.Description + " " + c.MsreName + " " + KeyNames.Format(eff[c.Name]))
                        .ToLowerInvariant().Contains(filter.ToLowerInvariant()))
                    continue;
                var camera = ortsCamera && c.Group == "Camera" && c.Name != "CameraVertical" && c.Name != "CameraSnapToggle" && c.Name != "CameraLockHeight" && c.Name != "EditorCameraCollisionToggle";
                var keyText = camera ? "(Open Rails key settings)" : eff[c.Name].Count == 0 ? "(none)" : KeyNames.Format(eff[c.Name]);
                var item = new ListViewItem(new[] { c.Group, c.Name, keyText, c.Mode, c.Description, c.MsreName }) { Tag = c, UseItemStyleForSubItems = false };
                var clash = clashes.Where(p => p.A == c.Name || p.B == c.Name).Select(p => p.A == c.Name ? p.B : p.A).ToList();
                if (clash.Count > 0)
                {
                    item.SubItems[2].ForeColor = Color.Red;
                    item.ToolTipText = "Same key as " + string.Join(", ", clash);
                }
                if (!eff[c.Name].SequenceEqual(presetBase[c.Name]))
                    item.SubItems[2].Font = new Font(list.Font, FontStyle.Bold);
                list.Items.Add(item);
                if (c.Name == keep) item.Selected = true;
            }
            list.EndUpdate();
            var text = user.Count + " command(s) differ from the " + preset + " preset (bold). Stored in " + OreSettings.FilePath + " [Keys].";
            if (clashes.Count > 0) text += "\nClashes (red, must be fixed before Save): " + string.Join("; ", clashes.Select(p => p.A + " / " + p.B));
            var unbound = notes.Where(n => n.Contains("left unbound")).ToList();
            if (unbound.Count > 0) text += "\nUnbound by the preset: " + string.Join("; ", unbound);
            status.Text = text;
            status.ForeColor = clashes.Count > 0 ? Color.Firebrick : SystemColors.ControlText;
        }

        void SetSelected(string binding)
        {
            var c = Selected();
            if (c == null) return;
            user[c.Name] = binding;
            var basis = EditorKeys.PresetBindings(preset)[c.Name];
            KeyNames.TryParseBinding(binding, out var chords, out _);
            if (chords.SequenceEqual(basis)) user.Remove(c.Name);
            Fill();
        }

        void ChangeSelected()
        {
            var c = Selected();
            if (c == null) return;
            using (var dialog = new KeyCaptureForm(c, Effective(null)[c.Name]))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var eff = Effective(null);
                var chords = dialog.Extra ? eff[c.Name].Concat(new[] { dialog.Chord }).Distinct().ToList() : new List<KeyChord> { dialog.Chord };
                var clash = EditorKeys.FirstConflict(c, new[] { dialog.Chord }, eff);
                if (clash != null && MessageBox.Show(this, KeyNames.Format(dialog.Chord) + " is already used by " + clash + " in the same mode.\n\nUse it anyway? (Then change " + clash + " before saving.)",
                        "Keys", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
                SetSelected(KeyNames.Format(chords));
            }
        }

        void Export()
        {
            using (var dialog = new SaveFileDialog { Filter = "ORE key map (*.orekeys.txt)|*.orekeys.txt|Text files (*.txt)|*.txt", FileName = "ORE-keys.orekeys.txt" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var notes = new List<string>();
                var eff = Effective(notes);
                var lines = new List<string> { "; ORE key map, exported " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), "Preset = " + preset, "UseOrtsCameraKeys = " + (ortsCamera ? "true" : "false") };
                foreach (var c in EditorKeys.All)
                    lines.Add(c.Name + " = " + KeyNames.Format(eff[c.Name]) + (user.ContainsKey(c.Name) ? "" : "    ; preset"));
                File.WriteAllLines(dialog.FileName, lines);
                status.Text = "Exported to " + dialog.FileName;
            }
        }

        void Import()
        {
            using (var dialog = new OpenFileDialog { Filter = "ORE key map (*.orekeys.txt;*.txt)|*.orekeys.txt;*.txt|All files (*.*)|*.*" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var parsed = EditorKeys.ParseExport(File.ReadAllText(dialog.FileName));
                preset = parsed.Preset; ortsCamera = parsed.Orts;
                user.Clear();
                foreach (var p in parsed.User) user[p.Key] = p.Value;
                presetBox.SelectedItem = preset; ortsBox.Checked = ortsCamera;
                Fill();
                if (parsed.Notes.Count > 0) MessageBox.Show(this, string.Join("\n", parsed.Notes), "Keys import", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        void ImportIom()
        {
            using (var dialog = new OpenFileDialog { Filter = "MSTS key file (editor.iom)|*.iom|All files (*.*)|*.*", FileName = "editor.iom" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var (fromIom, notes) = EditorKeys.FromIom(File.ReadAllBytes(dialog.FileName));
                    foreach (var p in fromIom) user[p.Key] = p.Value;
                    Fill();
                    MessageBox.Show(this, string.Join("\n", notes), "MSTS editor.iom", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, "The key file could not be read:\n\n" + error.Message, "MSTS editor.iom", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        /// <summary>Called by Save: refuses (returns the reason) while clashes remain, else writes ORE.ini [Keys] and applies the key map.</summary>
        public string Commit()
        {
            var clashes = EditorKeys.Conflicts(Effective(null));
            if (clashes.Count > 0)
                return "Keys: these commands share a key in the same mode: " + string.Join("; ", clashes.Select(p => p.A + " / " + p.B));
            try
            {
                EditorKeys.Apply(preset, user, ortsCamera, true);
                return null;
            }
            catch (Exception error)
            {
                return "Keys could not be saved to " + OreSettings.FilePath + ": " + error.Message;
            }
        }

        /// <summary>Asks for one key press; modifiers held with it are part of the chord.</summary>
        sealed class KeyCaptureForm : Form
        {
            public KeyChord Chord;
            public bool Extra => extraBox.Checked;
            readonly CheckBox anyBox, extraBox;
            readonly Label shown;

            public KeyCaptureForm(EditorCommand command, IList<KeyChord> current)
            {
                Text = "Key for " + command.Name;
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = MaximizeBox = false;
                ShowInTaskbar = false;
                KeyPreview = true;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                Padding = new Padding(12);
                var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(420, 0), Text = command.Description + "\n\nNow: " + (current.Count == 0 ? "(none)" : KeyNames.Format(current)) +
                    "\n\nPress the new key now. Hold Ctrl, Shift or Alt with it to make them part of the key.\nAny key is accepted, Esc and Enter included; use the buttons to close." });
                shown = new Label { AutoSize = true, Font = new Font(Font.FontFamily, 12, FontStyle.Bold), Text = "(waiting for a key)", Margin = new Padding(3, 10, 3, 10) };
                panel.Controls.Add(shown);
                anyBox = new CheckBox { AutoSize = true, Text = "Any modifiers (the command reads Ctrl / Shift itself)", Checked = command.DefaultKeys.StartsWith("Any+", StringComparison.OrdinalIgnoreCase) };
                extraBox = new CheckBox { AutoSize = true, Text = "Add as an extra key (keep the current ones)" };
                panel.Controls.Add(anyBox);
                panel.Controls.Add(extraBox);
                var row = new FlowLayoutPanel { AutoSize = true };
                var ok = new Button { Text = "OK", AutoSize = true, Enabled = false, TabStop = false };
                ok.Click += (s, e) => { if (anyBox.Checked) { Chord.Any = true; Chord.Mods = KeyMods.None; } DialogResult = DialogResult.OK; };
                var cancel = new Button { Text = "Cancel", AutoSize = true, TabStop = false };
                cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
                row.Controls.Add(ok); row.Controls.Add(cancel);
                panel.Controls.Add(row);
                Controls.Add(panel);
                KeyDown += (s, e) =>
                {
                    e.Handled = true; e.SuppressKeyPress = true;
                    var code = e.KeyCode;
                    if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu) return;   // wait for the real key
                    var mods = KeyMods.None;
                    if (e.Control) mods |= KeyMods.Ctrl;
                    if (e.Shift) mods |= KeyMods.Shift;
                    if (e.Alt) mods |= KeyMods.Alt;
                    Chord = new KeyChord((XKeys)(int)code, mods);
                    shown.Text = KeyNames.Format(Chord);
                    ok.Enabled = true;
                };
            }

            protected override bool ProcessDialogKey(Keys keyData) => false;   // Enter / Esc / arrows / Tab reach KeyDown
        }
    }
}
