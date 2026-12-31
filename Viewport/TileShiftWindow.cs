// ORE - Other Route Editor
// File: Viewport/TileShiftWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:14 UTC  Created (user: lift and shift a tile, the offsets stay for the next one): the window behind Tools > Lift and
//                         shift tile. The tile follows the camera; east / west, north / south and vertical are kept in
//                         ORE-route.ini; the list shows the tiles moved so far.
//   2026-12-26 23:09 UTC  User: Finish shifting...; the tile line tells how many objects came from another tile.
//   2026-12-27 21:01 UTC  User: Find shifted tiles, from the .w files and their backups, for a list that was lost.
//   2026-12-31 02:07 UTC  User: joints are repaired right after Move tile, in the same Undo step (tick, on by default).
//   2026-12-31 02:14 UTC  User: the tiles selected in the plan view are moved together (Pick).
//   2026-12-31 02:33 UTC  User: Move train paths too (tick; on when tiles come from the plan view), and Bring paths along for tiles moved before.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ORE.TrackDb;
using Orts.Viewer3D;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace ORE
{
    public sealed class TileShiftWindow : Form
    {
        readonly ObjectSelection Selection;
        readonly string RoutePath;
        readonly Func<(int X, int Z)> TileHere;
        readonly Action<List<TdbRebuildResult>> ShowResults;
        readonly NumericUpDown TileX, TileZ;
        readonly CheckBox Follow, AutoRepair, WithPaths;
        readonly UnitBox East, North, Up;
        readonly ListView Moved;
        readonly Label Content, Status;
        readonly Timer Watch = new Timer { Interval = 400 };
        (int X, int Z)? Counted;
        /// <summary>The tiles from the plan view, or null = the one tile of the window.</summary>
        HashSet<(int X, int Z)> Picked;
        readonly Control TileRow, PickedRow;
        readonly Label PickedText;
        readonly Button MoveButton;
        /// <summary>More tiles than this are not counted before the move: every .w file has to be read for it.</summary>
        const int CountUpTo = 40;
        /// <summary>From here on the move asks first.</summary>
        const int ManyTiles = 100;

        public TileShiftWindow(ObjectSelection selection, string routePath, Func<(int, int)> tileHere, Action<List<TdbRebuildResult>> showResults)
        {
            Selection = selection; RoutePath = routePath; TileHere = tileHere; ShowResults = showResults;
            TileShiftStore.Open(routePath);
            Text = "ORE - lift and shift tile";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(520, 500);
            MinimumSize = new Size(440, 420);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            var tips = new ToolTip();

            FlowLayoutPanel Row(params Control[] controls)
            {
                var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
                foreach (var c in controls) { c.Margin = new Padding(0, c is Label ? 7 : 3, 6, 3); row.Controls.Add(c); }
                return row;
            }
            Label Text_(string text) => new Label { Text = text, AutoSize = true };
            Label Caption(string text) => UnitBox.Follow(new Label { Text = text, AutoSize = false, Width = 210, TextAlign = ContentAlignment.MiddleLeft });
            Button Button_(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                return b;
            }
            UnitBox Metres(float value, decimal limit)
            {
                var box = new UnitBox { Minimum = -limit, Maximum = limit, DecimalPlaces = 2, Increment = 0.5m, Width = 90 };
                box.Value = Math.Max(-limit, Math.Min(limit, (decimal)value));
                return box;
            }

            TileX = new NumericUpDown { Minimum = -20000, Maximum = 20000, Width = 80 };
            TileZ = new NumericUpDown { Minimum = -20000, Maximum = 20000, Width = 80 };
            Follow = new CheckBox { Text = "Follow the camera", AutoSize = true, Checked = true };
            tips.SetToolTip(Follow, "The tile the camera is over. Untick to type a tile");
            Follow.CheckedChanged += (s, e) => Look();
            TileX.ValueChanged += (s, e) => Count();
            TileZ.ValueChanged += (s, e) => Count();
            AutoRepair = new CheckBox { Text = "Repair joints after each move", AutoSize = true, Checked = EditorSettings.Current.GetBool("tileShiftRepair", true) };
            tips.SetToolTip(AutoRepair, "The moved tile's track gets open ends at tiles that lie apart now, and is linked where it meets the next tile again. Part of the move's Undo step");
            AutoRepair.CheckedChanged += (s, e) =>
            {
                if (EditorSettings.Current.TrySetText("tileShiftRepair", AutoRepair.Checked ? "true" : "false", out _)) EditorSettings.Current.Save("tileShiftRepair");
            };
            WithPaths = new CheckBox { Text = "Move train paths too", AutoSize = true };
            tips.SetToolTip(WithPaths, "The points of the train paths (.pat) go with the track they lie on, also on tiles that were moved before without them. On when the tiles come from the plan view");
            var offset = TileShiftStore.Offset;
            East = Metres(offset.X, 500); North = Metres(offset.Z, 500); Up = Metres(offset.Y, 200);

            Content = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(8, 3, 8, 0) };
            Moved = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
            Moved.Columns.Add("Tile", 120); Moved.Columns.Add("East / west", 110); Moved.Columns.Add("North / south", 110); Moved.Columns.Add("Vertical", 100);
            Status = new Label { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(8, 5, 8, 4) };

            Controls.Add(Moved);
            Controls.Add(Status);
            // Top rows: the last added docks first.
            var days = new NumericUpDown { Minimum = 1, Maximum = 60, Value = 2, Width = 50 };
            tips.SetToolTip(days, "Only .w files saved in this many days are looked at");
            Controls.Add(Row(Text_("Tiles moved so far:"), Button_("Find shifted tiles", "For tiles that are missing below: compares the .w files with their backups and lists the tiles whose objects all moved by the same distance", () => Find((int)days.Value)), Text_("saved in the last"), days, Text_("days")));
            Controls.Add(Row(AutoRepair, WithPaths, Button_("Bring paths along", "For the tiles in the list below that were moved without their train paths: their points go to the track again. No object is moved", BringPaths)));
            MoveButton = Button_("Move tile", "Move every object, track piece, road and sound of the tile, and its track database nodes and items (one Undo step)", MoveTiles);
            Controls.Add(Row(MoveButton,
                Button_("Repair joints between tiles...", "After the last tile: where a moved tile meets one that was not moved, give both tracks an open end; link open ends that meet", Repair),
                Button_("Finish shifting...", "After the last tile and its save: take the marks off the objects that went to another tile, and empty the list below", Finish)));
            Controls.Add(Row(Caption("Vertical, up + / down - (m)"), Up));
            Controls.Add(Row(Caption("North + / south - (m)"), North));
            Controls.Add(Row(Caption("East + / west - (m)"), East));
            Controls.Add(Content);
            PickedText = Text_("");
            PickedText.Font = new Font(Font, FontStyle.Bold);
            PickedRow = Row(PickedText, Button_("One tile instead", "Back to the tile under the camera. The selection in the plan view stays", () => Pick(null)));
            PickedRow.Visible = false;
            Controls.Add(PickedRow);
            Controls.Add(TileRow = Row(Text_("Tile:"), TileX, TileZ, Follow));

            Watch.Tick += (s, e) => Look();
            TileShiftStore.Changed += FillList;
            Units.Changed += FillList;
            FormClosed += (s, e) =>
            {
                Watch.Dispose();
                TileShiftStore.Changed -= FillList;
                Units.Changed -= FillList;
                Keep();
            };
            Status.Text = "Terrain, activities and the route's start position stay where they are.";
            FillList();
            Look();
            Watch.Start();
        }

        /// <summary>These tiles are moved together; null = one tile again.</summary>
        public void Pick(IEnumerable<(int X, int Z)> tiles)
        {
            Picked = tiles == null ? null : new HashSet<(int X, int Z)>(tiles);
            if (Picked?.Count == 0) Picked = null;
            PickedText.Text = Picked == null ? "" : Picked.Count == 1 ? "Tile " + Picked.First().X + " " + Picked.First().Z + " from the plan view" : Picked.Count + " tiles selected in the plan view";
            TileRow.Visible = Picked == null;
            PickedRow.Visible = Picked != null;
            MoveButton.Text = Picked?.Count > 1 ? "Move " + Picked.Count + " tiles" : "Move tile";
            WithPaths.Checked = Picked?.Count > 1;
            Counted = null;
            Look();
        }

        void BringPaths()
        {
            if (Formats.RouteAccess.ReadOnly) { Status.Text = "The route is read-only."; return; }
            if (!TdbSession.Ready || TdbSession.Working) { Status.Text = "The track database is busy or not loaded yet."; return; }
            TileShiftReport report = null;
            Cursor = Cursors.WaitCursor;
            try { Guarded(() => report = Selection.BringPaths()); }
            finally { Cursor = Cursors.Default; }
            if (report == null) return;
            Status.Text = (report.Paths == 0 ? "No train path was left behind by the tiles in the list." : report.PathPoints + " points of " + report.Paths + " train paths moved to the track again. Ctrl+S saves, Undo takes it back.")
                + (report.Notes.Count > 0 ? " " + string.Join(" ", report.Notes) : "");
        }

        Vector3 Offset => new Vector3((float)East.Value, (float)Up.Value, (float)North.Value);

        void Keep()
        {
            try { TileShiftStore.KeepOffset(Offset); }
            catch (Exception error) { Status.Text = "The offsets could not be kept in ORE-route.ini: " + error.Message; }
        }

        /// <summary>The tile goes with the camera while the tick is on.</summary>
        void Look()
        {
            TileX.Enabled = TileZ.Enabled = !Follow.Checked;
            if (Follow.Checked)
            {
                var (x, z) = TileHere();
                if (TileX.Value != x) TileX.Value = x;
                if (TileZ.Value != z) TileZ.Value = z;
            }
            if (Counted == null) Count();
        }

        void Count()
        {
            var tile = ((int)TileX.Value, (int)TileZ.Value);
            Counted = tile;
            var moved = Picked?.Count(TileShiftStore.Tiles.ContainsKey) ?? 0;
            var already = moved > 0 ? "; " + (moved == Picked.Count ? "already moved" : moved + " of the tiles already moved") : "";
            if (Picked?.Count > CountUpTo) { Content.Text = "The objects are counted when they are moved" + already; return; }
            var c = Selection.CountTiles(Picked ?? new HashSet<(int X, int Z)> { tile });
            Content.Text = c.Objects + c.Sounds == 0 ? (Picked?.Count > 1 ? "No objects in these tiles" : "No objects in this tile")
                : c.Objects + " objects, " + c.Track + " of them track and " + c.Roads + " road; " + c.Sounds + " sounds"
                + (Picked != null ? already : TileShiftStore.Tiles.ContainsKey(tile) ? "; already moved" : "")
                + (c.Staying > 0 ? "; " + c.Staying + " from another tile stay" : "") + (c.Along > 0 ? "; " + c.Along + " of them in the next tile's file" : "");
        }

        static string Way(float metres, string plus, string minus) => Math.Abs(metres) < 0.0005f ? "0" : Units.Length(Math.Abs(metres), 2) + " " + (metres > 0 ? plus : minus);

        static string Say(Vector3 by) => string.Join(", ", new[] { Way(by.X, "east", "west"), Way(by.Z, "north", "south"), Way(by.Y, "up", "down") }.Where(t => t != "0"));

        void FillList()
        {
            if (IsDisposed) return;
            Moved.BeginUpdate();
            Moved.Items.Clear();
            foreach (var t in TileShiftStore.Tiles.OrderBy(t => t.Key))
                Moved.Items.Add(new ListViewItem(new[] { t.Key.X + " " + t.Key.Z, Way(t.Value.X, "east", "west"), Way(t.Value.Z, "north", "south"), Way(t.Value.Y, "up", "down") }));
            Moved.EndUpdate();
            Counted = null;
        }

        static void Guarded(Action work)
        {
            var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            if (state != null) state.RunGuarded(work); else work();
        }

        /// <summary>Asks about tiles that were moved before; null = cancelled.</summary>
        HashSet<(int X, int Z)> ToMove(Vector3 by)
        {
            var tiles = new HashSet<(int X, int Z)>(Picked ?? new HashSet<(int X, int Z)> { ((int)TileX.Value, (int)TileZ.Value) });
            var before = tiles.Where(TileShiftStore.Tiles.ContainsKey).ToList();
            if (before.Count > 0 && before.Count == tiles.Count)
            {
                var text = tiles.Count == 1 ? "Tile " + before[0].X + " " + before[0].Z + " was already moved: " + Say(TileShiftStore.Tiles[before[0]]) + ". Move it again?"
                    : "All " + tiles.Count + " tiles were already moved. Move them again?";
                return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes ? tiles : null;
            }
            if (before.Count > 0)
            {
                var ways = before.Select(t => Say(TileShiftStore.Tiles[t])).Distinct().ToList();
                var answer = MessageBox.Show(this, before.Count + " of the " + tiles.Count + " tiles were already moved" + (ways.Count == 1 ? " (" + ways[0] + ")" : "") + ".\r\n\r\nYes: leave them where they are and move only the other "
                    + (tiles.Count - before.Count) + ".\r\nNo: move all " + tiles.Count + ", these once more.", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return null;
                if (answer == DialogResult.Yes) tiles.ExceptWith(before);
            }
            if (tiles.Count >= ManyTiles && MessageBox.Show(this, "Move " + tiles.Count + " tiles " + Say(by) + "? This can take minutes, and ORE does not answer until it is done. Every changed .w file is written at the next save.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return null;
            return tiles;
        }

        void MoveTiles()
        {
            var by = Offset;
            var tiles = ToMove(by);
            if (tiles == null) return;
            Keep();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (tiles.Count > 1) { Status.Text = "Moving " + tiles.Count + " tiles..."; Status.Refresh(); }
            Cursor = Cursors.WaitCursor;
            TileShiftReport report = null;
            List<TdbRebuildResult> repaired = null;
            try
            {
                Guarded(() =>
                {
                    report = Selection.ShiftTiles(tiles, by, WithPaths.Checked);
                    if (AutoRepair.Checked && report.Problem == null) repaired = Selection.RepairAfterShift(report.Tiles);
                });
            }
            finally { Cursor = Cursors.Default; }
            if (report == null) return;
            OreLog.Step("Tile shift: " + tiles.Count + " tile(s) took " + clock.ElapsedMilliseconds + " ms");
            if (report.Problem != null) { Status.Text = "Not moved: " + report.Problem; return; }
            var one = tiles.First();
            var empty = tiles.Count - report.Tiles.Count;
            var text = (tiles.Count == 1 ? "Tile " + one.X + " " + one.Z : report.Tiles.Count + " tiles") + " moved " + Say(by) + (empty > 0 ? " (" + empty + " without objects left out)" : "") + ": " + report.Objects + " objects, " + report.Sounds + " sounds, "
                + report.Sections + " track sections, " + report.Nodes + " junctions and ends, " + report.Items + " track items.";
            if (report.Waiting.Count > 0)
                text += " Track to tile " + string.Join(", ", report.Waiting.OrderBy(w => w.Key).Take(6).Select(w => w.Key.X + " " + w.Key.Z + " (" + w.Value + ")")) + (report.Waiting.Count > 6 ? " and " + (report.Waiting.Count - 6) + " more" : "") + (repaired != null ? " has open ends until that tile is moved too." : " has a gap until that tile is moved too.");
            if (repaired != null)
            {
                var problems = repaired.Sum(r => r.Rows.Count(p => p.IsProblem));
                text += " Joints repaired" + (problems > 0 ? "; " + problems + " remark(s), see the log" : "") + ".";
            }
            if (report.Paths > 0) text += " " + report.PathPoints + " points of " + report.Paths + " train paths went along" + (report.PathOffTrack > 0 ? " (" + report.PathOffTrack + " of them lie on no track)" : "") + ".";
            if (report.Notes.Count > 0) text += " " + string.Join(" ", report.Notes);
            Status.Text = text;
        }

        /// <summary>Tiles that were shifted and saved but are missing in the list.</summary>
        void Find(int days)
        {
            if (Formats.RouteAccess.ReadOnly) { Status.Text = "The route is read-only."; return; }
            TileShiftScan.Result found;
            Cursor = Cursors.WaitCursor;
            Status.Text = "Comparing the .w files with their backups..."; Status.Refresh();
            try { found = TileShiftScan.Find(RoutePath, DateTime.Now.AddDays(-days), OnlineFiles.IsOnlineOnly); }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException) { Status.Text = "The backups could not be read: " + error.Message; return; }
            finally { Cursor = Cursors.Default; }
            var left = found.Skipped > 0 ? " " + found.Skipped + " files could not be compared (only online, or not readable)." : "";
            var missing = found.Tiles.Where(t => !TileShiftStore.Tiles.ContainsKey(t.Key)).OrderBy(t => t.Key).ToList();
            if (missing.Count == 0)
            {
                Status.Text = found.Files + " .w files compared, " + found.Tiles.Count + " of them shifted. None is missing in the list." + left;
                return;
            }
            var some = string.Join("\r\n", missing.Take(12).Select(t => t.Key.X + " " + t.Key.Z + ": " + Say(t.Value))) + (missing.Count > 12 ? "\r\nand " + (missing.Count - 12) + " more" : "");
            if (MessageBox.Show(this, found.Files + " .w files compared, " + found.Tiles.Count + " of them shifted. " + missing.Count + " missing in the list:\r\n\r\n" + some
                + "\r\n\r\nAdd them? No object is moved. Tiles you have finished with Finish shifting come back too.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Status.Text = "Nothing was added." + left; return; }
            var tiles = TileShiftStore.Tiles.ToDictionary(t => t.Key, t => t.Value);
            foreach (var t in missing) tiles[t.Key] = t.Value;
            TileShiftStore.Replace(tiles);
            try
            {
                TileShiftStore.Save(WorldEdits.Snapshot().Keys);
                Status.Text = missing.Count + " tiles added to the list." + left;
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException) { Status.Text = missing.Count + " tiles added, but ORE-route.ini could not be written (" + error.Message + "). Ctrl+S tries again." + left; }
        }

        void Finish()
        {
            if (Formats.RouteAccess.ReadOnly) { Status.Text = "The route is read-only."; return; }
            if (TileShiftStore.Dirty) { Status.Text = "Save first (Ctrl+S): objects past a border then go to the tile they stand in."; return; }
            if (!TdbSession.Ready || TdbSession.Working) { Status.Text = "The track database is busy or not loaded yet."; return; }
            var (apart, meeting) = Selection.CountBorderJoints();
            var open = apart + meeting == 0 ? "" : "\r\n\r\n" + (apart + meeting) + " joint(s) between tiles still need Repair joints between tiles. That can't tell them any more after this, so do it first (No).";
            if (MessageBox.Show(this, "All tiles are moved? After this, ORE no longer knows which objects came from which tile. Moving a tile again would take everything in its .w file along." + open,
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, open.Length > 0 ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1) != DialogResult.Yes) return;
            int count = 0, skipped = 0;
            Cursor = Cursors.WaitCursor;
            try { Guarded(() => count = Selection.FinishShifting(out skipped)); }
            finally { Cursor = Cursors.Default; }
            Status.Text = (count == 0 ? "Finished: no object had a mark." : "Finished: marks taken off " + count + " object(s). Ctrl+S saves, Undo takes it back.")
                + (skipped > 0 ? " " + skipped + " .w files are only online and were not looked at." : "");
        }

        void Repair()
        {
            if (!TdbSession.Ready) { Status.Text = "The track database is not loaded yet."; return; }
            if (Formats.RouteAccess.ReadOnly) { Status.Text = "The route is read-only."; return; }
            var (apart, meeting) = Selection.CountBorderJoints();
            if (apart + meeting == 0) { Status.Text = "Every joint between tiles is closed. Nothing to repair."; return; }
            if (MessageBox.Show(this, apart + " joint(s) between tiles lie apart and would get open ends. " + meeting + " pair(s) of open ends meet and would be linked.\r\n\r\nMove all the tiles first: gaps to a tile you still want to move close by themselves.\r\n\r\nRepair now?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            List<TdbRebuildResult> results = null;
            Guarded(() => results = Selection.RepairBorderJoints());
            if (results == null) { Status.Text = "Nothing was repaired: the pieces are not in the .w files (see Check TDB)."; return; }
            var left = Selection.CountBorderJoints();
            Status.Text = (apart + meeting - left.Apart - left.Meeting) + " of " + (apart + meeting) + " joints repaired. Undo takes it back; Ctrl+S saves.";
            ShowResults?.Invoke(results);
        }
    }
}
