// ORE - Other Route Editor
// File: Viewport/ConsistPanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:57 UTC  Created (user, 12-22: consist on track). The Consist pane: list of the content folder's .con
//                         files with a filter, Place (click a track), Place at camera, slide buttons (hold), speed, Flip (only
//                         once placed), switches ahead and behind, Go to, Remove. Nothing is saved.
//   2026-12-23 02:13 UTC  Consists stored with the route (user, 12-23): a list with name, .con and state; Go to, Rename, Hide / Show, Remove
//                         and a note for the selected one. Place adds another consist instead of replacing the one before.
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORE.TrackDb;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class ConsistPanel : UserControl
    {
        readonly ObjectSelection selection;
        readonly string basePath;
        readonly TextBox filter;
        readonly ListBox list;
        readonly Label status, place;
        readonly Button btnPlace, btnCamera, btnFlip, btnBack, btnForward, btnAhead, btnBehind, btnGo, btnRemove, btnRename, btnHide;
        /// <summary>The consists stored with the route.</summary>
        readonly ListView stored;
        readonly TextBox note;
        readonly ConsistStore store = ConsistTool.Store;
        /// <summary>The list follows the store, not the other way round, while this is true.</summary>
        bool filling;
        int noteFor;
        readonly Timer refresh;
        List<string> files = new List<string>();
        bool filled;

        sealed class Entry
        {
            public string Path;
            public override string ToString() => System.IO.Path.GetFileNameWithoutExtension(Path);
        }

        public ConsistPanel(ObjectSelection selection, string basePath)
        {
            this.selection = selection; this.basePath = basePath;
            Dock = DockStyle.Fill;
            Font = new Font("Segoe UI", 9f);
            var tips = new ToolTip();
            Button Make(FlowLayoutPanel row, string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 2, 4, 2) };
                tips.SetToolTip(b, tip);
                if (click != null) b.Click += (s, e) => { click(); EditorLayout.TakeFocusBack(); };
                row.Controls.Add(b);
                return b;
            }
            Button Hold(FlowLayoutPanel row, string text, string tip, int way)
            {
                var b = Make(row, text, tip, null);
                b.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) ConsistTool.Hold = way; };
                b.MouseUp += (s, e) => { ConsistTool.Hold = 0; EditorLayout.TakeFocusBack(); };
                b.MouseCaptureChanged += (s, e) => { if (!b.Capture) ConsistTool.Hold = 0; };
                return b;
            }
            FlowLayoutPanel Row() => new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };

            var filterRow = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(6, 5, 6, 2) };
            filter = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Filter consists" };
            filter.TextChanged += (s, e) => Fill();
            filterRow.Controls.Add(filter);
            list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            list.DoubleClick += (s, e) => Begin(false);
            list.SelectedIndexChanged += (s, e) => ShowState();

            var row1 = Row();
            btnPlace = Make(row1, "Place", "Then click a track in the 3D view: the front of the consist goes there, facing away from the camera (Esc cancels)", () => Begin(false));
            btnCamera = Make(row1, "Place at camera", "On the track under the camera, for tunnels and bridges", () => Begin(true));
            var row2 = Row();
            btnBack = Hold(row2, "\u25C0 Back", "Hold to slide back along the track (key -)", -1);
            btnForward = Hold(row2, "Forward \u25B6", "Hold to slide forward along the track (key =)", 1);
            row2.Controls.Add(UnitBox.Follow(new Label { Text = "m/s", AutoSize = true, Margin = new Padding(3, 7, 3, 0) }));
            var speed = new UnitBox { Speed = true, Minimum = 0.1m, Maximum = 100, DecimalPlaces = 1, Value = (decimal)ConsistTool.Speed, Width = 60, Margin = new Padding(0, 4, 3, 0) };
            speed.ValueChanged += (s, e) => ConsistTool.Speed = (float)speed.Value;
            row2.Controls.Add(speed);
            var row3 = Row();
            btnFlip = Make(row3, "Flip", "Turn the placed consist end for end", () => selection?.ConsistFlip());
            btnBehind = Make(row3, "Switch behind", "Throw the next switch behind the consist", () => selection?.ConsistThrowSwitch(true));
            btnAhead = Make(row3, "Switch ahead", "Throw the next switch ahead of the consist", () => selection?.ConsistThrowSwitch(false));
            var row4 = Row();
            btnGo = Make(row4, "Go to", "Camera to the selected consist", () => selection?.ConsistLookAt());
            btnRename = Make(row4, "Rename", "Change the name in the list (F2, or click the name again)", null);
            btnRename.Click += (s, e) => { if (stored.SelectedItems.Count > 0) { stored.Focus(); stored.SelectedItems[0].BeginEdit(); } };
            btnHide = Make(row4, "Hide", "Hidden consists stay in the list but are not loaded or drawn", () =>
            {
                if (Chosen() is PlacedConsist c) selection?.ConsistHide(c.Id, !c.Hidden);
            });
            btnRemove = Make(row4, "Remove", "Take the consist off the track and out of the list (undo brings it back)", () => selection?.ConsistRemove());
            stored = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, LabelEdit = true };
            stored.Columns.Add("On this route", 150); stored.Columns.Add("Consist", 110); stored.Columns.Add("State", 110);
            stored.SelectedIndexChanged += (s, e) => { if (!filling && stored.SelectedItems.Count > 0) selection?.ConsistSelect((int)stored.SelectedItems[0].Tag); };
            stored.DoubleClick += (s, e) => { selection?.ConsistLookAt(); EditorLayout.TakeFocusBack(); };
            stored.KeyDown += (s, e) => { if (e.KeyCode == Keys.F2 && stored.SelectedItems.Count > 0) stored.SelectedItems[0].BeginEdit(); };
            stored.AfterLabelEdit += (s, e) =>
            {
                // The store decides (it takes out characters the file can't hold); the list shows it at the next refresh.
                if (e.Label != null) selection?.ConsistRename((int)stored.Items[e.Item].Tag, e.Label);
                e.CancelEdit = true;
            };
            var noteRow = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(6, 3, 6, 3) };
            note = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Note for the selected consist" };
            note.Leave += (s, e) => KeepNote();
            note.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; KeepNote(); EditorLayout.TakeFocusBack(); } };
            noteRow.Controls.Add(note);
            var storedArea = new Panel { Dock = DockStyle.Bottom, Height = 260 };
            storedArea.Controls.Add(stored); storedArea.Controls.Add(noteRow);
            place = new Label { Dock = DockStyle.Top, Height = 22, Padding = new Padding(6, 3, 6, 0), AutoEllipsis = true };
            status = new Label { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6, 4, 6, 4), AutoEllipsis = true };

            Controls.Add(list);
            Controls.Add(status);
            Controls.Add(new Splitter { Dock = DockStyle.Bottom, Height = 5 });
            Controls.Add(storedArea);
            storedArea.Controls.Add(row4); storedArea.Controls.Add(row3); storedArea.Controls.Add(row2); storedArea.Controls.Add(place);
            Controls.Add(row1);
            Controls.Add(filterRow);
            refresh = new Timer { Interval = 250 };
            refresh.Tick += (s, e) => ShowState();
            refresh.Start();
            Disposed += (s, e) => { refresh.Stop(); refresh.Dispose(); if (ConsistTool.Store == store) ConsistTool.Reset(); };
            VisibleChanged += (s, e) => { if (Visible && !filled) ReadFolder(); if (!Visible) ConsistTool.Hold = 0; };
            ShowState();
        }

        void ReadFolder()
        {
            filled = true;
            try { files = ConsistOnTrack.Files(basePath); }
            catch (Exception error) { OreLog.Write("Consist list: " + error.Message); }
            if (files.Count == 0) ConsistTool.Say("No .con files in " + Path.Combine(basePath ?? "", "TRAINS", "CONSISTS"));
            Fill();
        }

        void Fill()
        {
            var kept = (list.SelectedItem as Entry)?.Path;
            list.BeginUpdate();
            list.Items.Clear();
            var text = filter.Text.Trim();
            foreach (var f in files.Where(f => text.Length == 0 || Path.GetFileNameWithoutExtension(f).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var at = list.Items.Add(new Entry { Path = f });
                if (f == kept) list.SelectedIndex = at;
            }
            list.EndUpdate();
        }

        void Begin(bool atCamera)
        {
            if (list.SelectedItem is Entry entry) selection?.ConsistBegin(entry.Path, atCamera);
            else ConsistTool.Say("Choose a consist in the list first.");
        }

        PlacedConsist Chosen() => store?.Get(ConsistTool.Selected);

        void KeepNote()
        {
            var c = store?.Get(noteFor);
            if (c != null && note.Text.Trim() != c.Note) selection?.ConsistNote(c.Id, note.Text);
        }

        /// <summary>The list of stored consists, changed only where it differs so that the scroll place and an edit stay.</summary>
        void ShowStored()
        {
            var records = store?.All ?? new List<PlacedConsist>();
            filling = true;
            try
            {
                if (records.Count != stored.Items.Count || records.Where((r, i) => (int)stored.Items[i].Tag != r.Id).Any())
                {
                    stored.BeginUpdate();
                    stored.Items.Clear();
                    foreach (var r in records) stored.Items.Add(new ListViewItem(new[] { r.Name, "", "" }) { Tag = r.Id });
                    stored.EndUpdate();
                }
                for (var i = 0; i < records.Count; i++)
                {
                    var item = stored.Items[i]; var r = records[i];
                    void Text(int column, string text) { if (item.SubItems[column].Text != text) item.SubItems[column].Text = text; }
                    Text(0, r.Name); Text(1, Path.GetFileNameWithoutExtension(r.Consist)); Text(2, ConsistTool.StateOf(r));
                    var selected = r.Id == ConsistTool.Selected;
                    if (item.Selected != selected) item.Selected = selected;
                }
            }
            finally { filling = false; }
            if (note.Focused && noteFor == ConsistTool.Selected) return;
            if (note.Focused) KeepNote();
            noteFor = ConsistTool.Selected;
            var text = Chosen()?.Note ?? "";
            if (note.Text != text) note.Text = text;
        }

        void ShowState()
        {
            if (IsDisposed) return;
            var consist = ConsistTool.Current;
            var placed = consist != null && consist.Placed;
            ShowStored();
            var chosen = Chosen();
            btnPlace.Enabled = btnCamera.Enabled = list.SelectedItem != null && !ConsistTool.Loading;
            btnPlace.Text = ConsistTool.PlaceArmed ? "Click a track..." : "Place";
            btnFlip.Enabled = btnBack.Enabled = btnForward.Enabled = btnAhead.Enabled = btnBehind.Enabled = placed;
            btnGo.Enabled = btnRemove.Enabled = btnRename.Enabled = btnHide.Enabled = note.Enabled = chosen != null;
            btnHide.Text = chosen?.Hidden == true ? "Show" : "Hide";
            place.Text = placed ? string.Format("{0}: {1} cars, {2}{3}", chosen?.Name ?? consist.Name, consist.Train.Cars.Count, Units.Length(consist.LengthM, 0), consist.Flipped ? ", flipped" : "") : chosen != null ? chosen.Name + ": " + ConsistTool.StateOf(chosen) : "No consist selected";
            status.Text = Units.Say(ConsistTool.Status);
        }
    }
}
