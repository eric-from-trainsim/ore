// ORE - Other Route Editor
// File: Viewport/GapTools.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:10 UTC  Created (MSTS guide gaps): menus and windows for posts at intervals (G4), measuring (G5), import from another
//                         route (G6), Find object (G10), restore from backup (G13), Replace track piece (G14), grade of a run (G15)
//                         and Check route objects (C1 to C5). The work itself is in GapEdits.cs, TrackDb and Formats/Core.
//   2026-12-23 11:16 UTC  File > Clean up backups.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 11:32 UTC  T4 (user): Check route objects lists objects far below the ground (Settings > Route Files > Deep object depth).
//   2026-12-25 22:17 UTC  User: menu items handed out one by one for the regrouped menus.
//   2026-12-27 02:48 UTC  User: Set grade of selected run asks for a starting and an ending elevation; the grade is the third value.
//   2026-12-27 13:41 UTC  User: Set grade takes grades as 1 in X.
//   2026-12-28 17:26 UTC  Reading the whole route (Check route objects, Find object) shows the progress window.
//   2026-12-28 17:45 UTC  Check route objects lists a folder with track profiles under a wrong name (ProfileFolder).
//   2026-12-28 23:29 UTC  User: Track follows terrain; Smooth angle keeps fixed track pieces (ProfileRun).
//   2026-12-29 05:16 UTC  User: Smooth angle and Track follows terrain with several lines and double-track pieces; Set grade: one end for each side.
//   2026-12-30 19:47 UTC  The list of objects sets its number of rows by VirtualRows (same error possible as in the object list).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>A small OK / Cancel dialog: rows of label and control.</summary>
    sealed class GapDialog : Form
    {
        readonly TableLayoutPanel Grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(10, 10) };
        public readonly Button Ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };

        public GapDialog(string title, string ok = "OK")
        {
            Text = "ORE - " + title;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            Ok.Text = ok;
            Controls.Add(Grid);
        }

        public T Row<T>(string label, T control) where T : Control
        {
            Grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4) });
            Grid.Controls.Add(control);
            return control;
        }

        public T Row<T>(Label label, T control) where T : Control
        {
            label.AutoSize = true; label.Anchor = AnchorStyles.Left; label.Margin = new Padding(0, 4, 8, 4);
            Grid.Controls.Add(label);
            Grid.Controls.Add(control);
            return control;
        }

        public T Wide<T>(T control) where T : Control { Grid.Controls.Add(control); Grid.SetColumnSpan(control, 2); return control; }

        public Label Note(string text) => Wide(new Label { Text = text, AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(0, 4, 0, 4) });

        public NumericUpDown Number(string label, decimal value, decimal min, decimal max, int places) =>
            Row(label, new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = places, Value = Math.Max(min, Math.Min(max, value)), Width = 100, Increment = places > 0 ? 0.1m : 1m });

        public ComboBox Choice(string label, IEnumerable<string> texts, int width = 260)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
            box.Items.AddRange(texts.Cast<object>().ToArray());
            if (box.Items.Count > 0) box.SelectedIndex = 0;
            return Row(label, box);
        }

        public DialogResult Ask(IWin32Window owner)
        {
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
            buttons.Controls.Add(Ok); buttons.Controls.Add(cancel);
            Wide(buttons);
            AcceptButton = Ok; CancelButton = cancel;
            return ShowDialog(owner);
        }
    }
}

namespace Orts.Viewer3D.Processes
{
    using Orts.Viewer3D;

    public partial class GameStateOreEditor
    {
        // ------------------------------------------------------------------ menus

        void AddGapFileItems(ToolStripMenuItem file)
        {
            var restore = new ToolStripMenuItem("Restore from &backup...", null, (s, e) => RestoreBackup()) { ToolTipText = "Put back files from the dated .bak copies ORE makes at each save, one by one or the whole route" };
            var import = new ToolStripMenuItem("&Import objects from another route...", null, (s, e) => ImportObjects()) { ToolTipText = "Copy shapes, their textures (all seasons) and library entries from another route into this one" };
            file.DropDownItems.Insert(3, restore);
            file.DropDownItems.Insert(4, new ToolStripMenuItem("&Clean up backups...", null, (s, e) => CleanBackupsByHand()) { ToolTipText = "Delete old .bak files of this route; the newest backup of every file is kept" });
            file.DropDownItems.Insert(5, import);
        }

        ToolStripMenuItem FindObjectItem() => new ToolStripMenuItem("Fi&nd object...", null, (s, e) => ShowFind()) { ToolTipText = "Every object of the route by file name, kind or UiD; go to it or select it" };

        ToolStripMenuItem CheckObjectsItem() => new ToolStripMenuItem("Check route &objects...", null, (s, e) => StartObjectCheck(ShowObjectCheck)) { ToolTipText = "Duplicate objects, objects far below the ground, tiles with more than 1500 objects, missing seasonal and night textures, platforms and sidings across switches or over 2 km, sound regions without a partner" };

        ToolStripMenuItem GradeItem() => new ToolStripMenuItem("Set &grade of selected run...", null, (s, e) => GradeSelectedRun()) { ToolTipText = "One grade over the selected connected track pieces, from a starting to an ending elevation; the track before and after them can be carried along" };

        /// <summary>Right-click menu: measuring, posts and Replace track piece (put in place by CreateObjectMenu).</summary>
        (ToolStripMenuItem MeasureFrom, ToolStripMenuItem MeasureTo, ToolStripMenuItem MeasureClear, ToolStripMenuItem Posts, ToolStripMenuItem Replace) GapObjectItems()
        {
            var measureFrom = new ToolStripMenuItem("Measure &from here", null, (s, e) => { if (Viewer.EditorSelection.MeasureFrom()) Tell("Measuring: right-click the other place > Measure to here", false); });
            var measureTo = new ToolStripMenuItem("Measure &to here", null, (s, e) => { var text = Viewer.EditorSelection.MeasureTo(); if (text != null) ReportWindow.Show(GameForm, "ORE - measure", text); });
            var measureClear = new ToolStripMenuItem("Clear measuring line", null, (s, e) => Viewer.EditorSelection.MeasureClear());
            var posts = new ToolStripMenuItem("&Posts at intervals...", null, (s, e) => PlacePosts()) { ToolTipText = "Speed or mile posts (the entry chosen in the Objects tab) along the track from here, numbered" };
            var replace = new ToolStripMenuItem("Replace trac&k piece...", null, (s, e) => ReplacePiece()) { ToolTipText = "Another shape with the same track paths in this piece's place; its track database nodes and items stay" };
            ObjectMenu.Opening += (s, e) =>
            {
                var selection = Viewer.EditorSelection;
                if (selection == null) return;
                measureFrom.Enabled = selection.ContextGround != null;
                measureTo.Visible = measureClear.Visible = selection.Measuring;
                measureTo.Enabled = selection.ContextGround != null;
                posts.Visible = TrackItemLibrary.IsPost(TrackItemLibrary.KindOf(PlaceTool.Entry));
                posts.Enabled = selection.ContextGround != null && TdbSession.Ready;
                replace.Visible = selection.Focus?.Source is TrackObj;
            };
            return (measureFrom, measureTo, measureClear, posts, replace);
        }

        // ------------------------------------------------------------------ G4

        void PlacePosts()
        {
            var selection = Viewer.EditorSelection;
            var entry = PlaceTool.Entry;
            if (!TdbReadyFor("Posts at intervals")) return;
            var hit = selection.LineAtClick(false, 30);
            if (hit == null) { Tell("Posts at intervals: no track within 30 m of the pointer", true); return; }
            var metric = Viewer.Simulator.TRK.Tr_RouteFile.MilepostUnitsMetric;
            var mile = TrackItemLibrary.KindOf(entry) == ItemKind.Milepost;
            var unit = metric ? 1000f : 1609.344f;
            RunGuarded(() =>
            {
                using (var form = new GapDialog("posts at intervals", "Place"))
                {
                    form.Note(entry.DisplayName + ", from the clicked place along the track. The number and distance use the route's " + (metric ? "kilometres" : "miles") + ".");
                    var first = form.Number(mile ? "First number" : "Speed", mile ? 1 : metric ? 60 : 40, -100000, 100000, 1);
                    var step = form.Number("Added for each next post", mile ? 1 : 0, -1000, 1000, 1);
                    var apart = form.Number(metric ? "Distance between (km)" : "Distance between (mi)", 1, 0.01m, 100, 2);
                    var way = form.Choice("Direction", new[] { "The way the camera looks", "Towards the camera" });
                    var most = form.Number("Most posts", 50, 1, 400, 0);
                    form.Note("Goes on over switches along the straightest way, to the end of the line at most. One undo step.");
                    if (form.Ask(GameForm) != DialogResult.OK) return;
                    var look = Viewer.EditorCamera.HeadingDegrees * Math.PI / 180;
                    var ahead = Math.Cos(look - hit.Value.Pose.AY) >= 0 == (way.SelectedIndex == 0);
                    var interval = (float)apart.Value * unit;
                    var (count, last) = selection.PlacePosts(entry, hit.Value, ahead, interval, interval * ((int)most.Value - 0.5f), (float)first.Value, (float)step.Value, (int)most.Value);
                    Tell(count == 0 ? "No posts: the track is too short here" : count + " posts, " + first.Value.ToString("0.#", CultureInfo.InvariantCulture) + " to " + last.ToString("0.#", CultureInfo.InvariantCulture), count == 0);
                }
            });
        }

        // ------------------------------------------------------------------ G14

        void ReplacePiece()
        {
            var selection = Viewer.EditorSelection;
            EditorObject obj;
            lock (selection.Lock) obj = selection.Focus;
            var problem = ObjectSelection.CanSwap(obj);
            if (problem != null) { Tell("Replace track piece: " + problem, true); return; }
            var track = (TrackObj)obj.Source;
            var road = TdbSession.PieceOf(obj)?.IsRoad ?? false;
            var library = PlaceTool.Library;
            if (library == null) { Tell("Replace track piece: the library is still loading", true); return; }
            var fits = new List<(LibraryEntry Entry, uint Shape)>();
            foreach (var e in library.Entries.Where(e => e.IsTrackShape && e.Extra.ContainsKey("SectionIdx")))
                if (uint.TryParse(e.Extra["SectionIdx"], out var shape) && shape != track.SectionIdx && PieceSwap.Compare(track.SectionIdx, shape, road, TdbSession.Catalog) == null)
                    fits.Add((e, shape));
            fits = fits.OrderBy(f => f.Entry.Filename, StringComparer.OrdinalIgnoreCase).ToList();
            if (fits.Count == 0) { Tell("No other shape in the library has the same track paths as " + track.FileName, true); return; }
            RunGuarded(() =>
            {
                using (var form = new GapDialog("replace track piece", "Replace"))
                {
                    form.Note(track.FileName + " (UiD " + track.UID + "): " + fits.Count + " shapes with the same track paths. The place, track database nodes and items stay.");
                    var list = form.Wide(new ListBox { Width = 440, Height = 300, IntegralHeight = false });
                    list.Items.AddRange(fits.Select(f => (object)f.Entry.Filename).ToArray());
                    list.SelectedIndex = 0;
                    list.DoubleClick += (s, e) => form.DialogResult = DialogResult.OK;
                    if (form.Ask(GameForm) != DialogResult.OK || list.SelectedIndex < 0) return;
                    var chosen = fits[list.SelectedIndex];
                    var error = selection.SwapPiece(obj, chosen.Shape, chosen.Entry.Filename);
                    Tell(error ?? "Now " + chosen.Entry.Filename + " (Ctrl+S saves)", error != null);
                }
            });
        }

        // ------------------------------------------------------------------ G15

        void GradeSelectedRun()
        {
            const string Title = "Grade of the run";
            if (!TdbReadyFor(Title)) return;
            var selection = Viewer.EditorSelection;
            var run = selection.SelectedPieces();
            if (run.Count == 0) { Tell(Title + ": select the connected track pieces first", true); return; }
            if (run.Any(p => p.IsRoad) && run.Any(p => !p.IsRoad)) { Tell(Title + ": select only track or only road", true); return; }
            if (run.Any(p => TdbSession.KeptOut(p.Key))) { Tell(Title + ": some pieces are taken out of the track database (Z); put them back first", true); return; }
            var ends = GradeRun.SidesOf(run, TdbSession.Catalog);
            if (ends.Count == 0) { Tell(Title + ": the selected pieces form a loop, no end can stay", true); return; }
            RunGuarded(() =>
            {
                using (var form = new GapDialog("set grade of " + run.Count + " track piece" + (run.Count == 1 ? "" : "s"), "Apply"))
                {
                    string Compass(float heading) => new[] { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" }[(int)Math.Round(((heading * 180 / Math.PI + 360) % 360) / 45) % 8];
                    var from = form.Choice("Start at", ends.Select(e => "the " + Compass(e.Outward.AY) + " end (UiD " + e.Piece.UiD + ")"));
                    UnitBox Height(string label) => form.Row(UnitBox.Follow(new Label { Text = label }), new UnitBox { Minimum = -100000, Maximum = 100000, DecimalPlaces = 3, Increment = 0.1m, Width = 100 });
                    var startHeight = Height("Starting elevation (m)");
                    var endHeight = Height("Ending elevation (m)");
                    var grade = form.Row(new Label { Text = "Grade from the start (" + GradeUnits.Label + (GradeUnits.IsOneIn ? ", - is down, 0 = level)" : ", + is up)") }, new GradeBox());
                    var carry = form.Wide(new CheckBox { Text = "Move the connected track before and after the run along (same amount up or down)", AutoSize = true, Checked = true });
                    var result = form.Note("");
                    result.MinimumSize = new Size(440, 75);
                    form.Note("Type the elevations, or the starting elevation and the grade; the third value follows. The elevation is that of the track, as in Properties. Moves the track, its database lines, and the signals, posts, platforms and other items on it. Roads, scenery and terrain stay: use Cut and fill afterwards.");
                    GradeRun plan = null;
                    var filling = false;
                    var byGrade = false;      // the grade was typed last: the ending elevation follows
                    var rise = 0f;
                    float Now() => ends[from.SelectedIndex].Outward.P.Y;
                    void Put(NumericUpDown box, float value) => box.Value = Math.Max(box.Minimum, Math.Min(box.Maximum, Math.Round((decimal)value, 3)));
                    // The values as the track lies now: both elevations, and the even grade between them.
                    void Fill()
                    {
                        filling = true;
                        var first = ends[from.SelectedIndex];
                        var now = selection.PlanGradeRun(run, first, 0, false);
                        Put(startHeight, first.Outward.P.Y);
                        Put(endHeight, now.Problem == null ? now.FarHeightBefore : first.Outward.P.Y);
                        byGrade = false;
                        filling = false;
                        Preview();
                    }
                    void Preview()
                    {
                        filling = true;
                        // Read first: a typed number that has not left its box yet counts too.
                        var start = (float)startHeight.Value;
                        var lift = Math.Abs(start - Now()) < 0.002f ? 0 : start - Now();
                        string problem = null;
                        if (byGrade) rise = grade.Rise;
                        else
                        {
                            var found = selection.RiseTo(run, ends[from.SelectedIndex], lift, (float)endHeight.Value, out problem);
                            if (found.HasValue) { rise = found.Value; grade.Rise = rise; }
                        }
                        plan = selection.PlanGradeRun(run, ends[from.SelectedIndex], rise, carry.Checked, lift);
                        plan.Problem = problem ?? plan.Problem;
                        if (byGrade && plan.Far.Piece.UiD != 0) Put(endHeight, plan.FarHeight);
                        filling = false;
                        form.Ok.Enabled = plan.Problem == null;
                        result.Text = Units.Say(plan.Problem) ?? Units.Say(string.Format(CultureInfo.InvariantCulture, "{0} pieces over {1:0.0} m; the start moves {2:+0.00;-0.00;0.00} m, the far end {3:+0.00;-0.00;0.00} m. {4} connected pieces go along.{5}", plan.RunCount, plan.RunLength, lift, plan.FarHeight - plan.FarHeightBefore, plan.CarriedCount,
                            plan.OpenJoints > 0 ? "\r\n" + plan.OpenJoints + " joint(s) with other track will no longer meet." : ""));
                        result.ForeColor = plan.Problem != null || plan.OpenJoints > 0 ? Color.Firebrick : SystemColors.ControlText;
                    }
                    void Typed(bool isGrade) { if (filling) return; byGrade = isGrade; Preview(); }
                    from.SelectedIndexChanged += (s, e) => Fill();
                    startHeight.ValueChanged += (s, e) => Typed(byGrade);
                    endHeight.ValueChanged += (s, e) => Typed(false);
                    grade.ValueChanged += (s, e) => Typed(true);
                    carry.CheckedChanged += (s, e) => Typed(byGrade);
                    Fill();
                    if (form.Ask(GameForm) != DialogResult.OK) return;
                    // A typed number that has not left its box yet: reading the values takes it in.
                    _ = startHeight.Value + endHeight.Value + grade.Value;
                    if (plan.Problem != null) { Tell(Title + ": " + plan.Problem, true); return; }
                    if (TdbSession.Working) { Tell(Title + ": the track database is busy; try again", true); return; }
                    var error = selection.ApplyGradeRun(plan);
                    Tell(error ?? string.Format(CultureInfo.InvariantCulture, "Grade set over {0} pieces, {1} carried along", plan.RunCount, plan.CarriedCount), error != null);
                }
            });
        }

        /// <summary>The selected pieces for a new height profile, or null after telling why not.</summary>
        List<TrackPiece> ProfilePieces(string title)
        {
            if (!TdbReadyFor(title)) return null;
            var run = Viewer.EditorSelection.SelectedPieces();
            var problem = SpikeTool.Running ? "a spike path is being edited: Stop or Cancel it first"
                : run.Count == 0 ? "select the connected track pieces first"
                : run.Any(p => p.IsRoad) && run.Any(p => !p.IsRoad) ? "select only track or only road"
                : run.Any(p => TdbSession.KeptOut(p.Key)) ? "some pieces are taken out of the track database (Z); put them back first" : null;
            if (problem == null) return run;
            Tell(title + ": " + problem, true);
            return null;
        }

        /// <summary>User: when the grade has to be steeper than the limit, ask first.</summary>
        bool ConfirmOver(string title, bool gradeOver, float grade, bool changeOver, float change, float gradeLimit, float changeLimit)
        {
            var text = "The ends of this run can't be met within the limit.";
            if (gradeOver) text += "\r\n\r\nSteepest grade needed: " + GradeUnits.Say(grade, "0.##") + " (" + GradeUnits.OneInText(grade) + "). Limit: " + GradeUnits.Say(gradeLimit, "0.##") + " (" + GradeUnits.OneInText(gradeLimit) + ").";
            if (changeOver) text += "\r\n\r\nChange of grade over the run needed: " + GradeUnits.Say(change, "0.##") + ". Limit: " + GradeUnits.Say(changeLimit, "0.##") + ".";
            text += "\r\n\r\nA longer run would be gentler. Do it anyway?";
            return AskModal(() => MessageBox.Show(GameForm, text, "ORE - " + title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)) == DialogResult.Yes;
        }

        /// <summary>", in 2 lines" and pieces that were left out, for the messages.</summary>
        static string LinesText(ProfileRun made) => (made.Lines > 1 ? " in " + made.Lines + " lines" : "") + (made.Alone > 0 ? " (" + made.Alone + " not joined to the others left as " + (made.Alone == 1 ? "it is)" : "they are)") : "");

        /// <summary>Smooth angle on a run with fixed pieces: the pieces stay, each gets a new grade. At once, one undo step.</summary>
        void SmoothAngleOfPieces()
        {
            const string Title = "Smooth angle";
            var run = ProfilePieces(Title);
            if (run == null) return;
            var selection = Viewer.EditorSelection;
            var limit = PlaceTool.MaxGradeChangeRise;
            RunGuarded(() =>
            {
                var made = selection.PlanProfile(run, new ProfileRun.Options { KeepEnds = true, MaxChange = limit > 0 ? limit : 1, MaxGrade = PlaceTool.RulingGradeRise });
                if (DebugLog.On) DebugLog.Write("track", "Smooth angle: " + run.Count + " pieces, " + (made.Problem ?? "change " + made.ChangeBefore + " to " + made.Change));
                if (made.Problem != null) { Tell(Title + ": " + made.Problem, true); return; }
                if (made.Up < 0.002f && made.Down < 0.002f) { Tell(Title + ": the grades are as even as they can be between these ends", false); return; }
                if (made.GradeOver && !ConfirmOver(Title, true, made.Steepest, false, 0, PlaceTool.RulingGradeRise, 0)) return;
                if (TdbSession.Working) { Tell(Title + ": the track database is busy; try again", true); return; }
                var error = selection.ApplyGradeRun(made.Plan);
                Tell(error ?? Units.Say(string.Format(CultureInfo.InvariantCulture, "Smooth angle: {0} pieces kept{5}, largest change of grade {1}, was {2}; up to {3:0.00} m up, {4:0.00} m down", made.Count, GradeUnits.Say(made.Change), GradeUnits.Say(made.ChangeBefore), made.Up, made.Down, LinesText(made)))
                    + (made.Change > limit + 1e-4f ? ". More than Max grade change: select a longer run" : ""), error != null || made.Change > limit + 1e-4f);
            });
        }

        ToolStripMenuItem FollowTerrainItem() => new ToolStripMenuItem("Track follows t&errain...", null, (s, e) => TrackFollowsTerrain()) { ToolTipText = "The selected connected pieces rise and dip with the ground, within a largest change of grade over the whole run, spread over the joints. The pieces stay the pieces they are" };

        void TrackFollowsTerrain()
        {
            const string Title = "Track follows terrain";
            var run = ProfilePieces(Title);
            if (run == null) return;
            var selection = Viewer.EditorSelection;
            RunGuarded(() =>
            {
                using (var form = new GapDialog("track follows terrain", "Apply"))
                {
                    var settings = EditorSettings.Current;
                    var change = form.Row(new Label { Text = "Largest change of grade over the run (" + GradeUnits.Label + ")" }, new GradeBox());
                    var steepest = form.Row(new Label { Text = "Steepest grade (" + GradeUnits.Label + ")" }, new GradeBox());
                    change.Rise = settings.GetFloat("trackTerrainMaxChange", 1.5f) / 100;
                    steepest.Rise = PlaceTool.RulingGradeRise;
                    var above = form.Row(UnitBox.Follow(new Label { Text = "Track above the ground (m)" }), new UnitBox { Minimum = -100, Maximum = 100, DecimalPlaces = 2, Increment = 0.1m, Width = 100, Value = (decimal)Math.Round(TerrainSession.CutFill.Ballast, 2) });
                    var keep = form.Wide(new CheckBox { Text = "An end that is not joined to other track stays at its height too", AutoSize = true });
                    var result = form.Note("");
                    result.MinimumSize = new Size(440, 95);
                    form.Note("The change of grade is counted from the steepest climb to the steepest fall, over a crest or through a valley, and spread over the joints. An end joined to other track always stays, and its grade counts too. Moves the track, its database lines, and the signals, posts, platforms and other items on it. Roads, scenery and terrain stay: use Cut and fill to track afterwards.");
                    ProfileRun made = null;
                    void Preview()
                    {
                        float most = Math.Abs(change.Rise), steep = Math.Abs(steepest.Rise);
                        made = most < 1e-5f || steep < 1e-5f ? new ProfileRun { Problem = "type a change of grade and a steepest grade above zero" }
                            : selection.PlanProfile(run, new ProfileRun.Options { Ground = selection.GroundOrNaN, Above = (float)above.Value, MaxWhole = most, MaxGrade = steep, KeepEnds = keep.Checked });
                        form.Ok.Enabled = made.Problem == null;
                        result.ForeColor = made.Problem != null || made.GradeOver || made.ChangeOver ? Color.Firebrick : SystemColors.ControlText;
                        result.Text = Units.Say(made.Problem) ?? Units.Say(string.Format(CultureInfo.InvariantCulture, "{0} pieces{11}, {1:0} m of track; {2}.\r\nChange of grade over the whole run {3}, at one joint {9} at most. Steepest grade {4}.{10}\r\nThe track moves up to {5:0.0} m up and {6:0.0} m down.\r\nLeft for cut and fill: up to {7:0.0} m of bank and {8:0.0} m of cutting.", made.Count, made.Length,
                            made.FixedEnds == 2 ? "both ends stay" : made.FixedEnds == 1 ? "one end stays, the other follows the ground" : "both ends follow the ground", GradeUnits.Say(made.Whole, "0.##"), GradeUnits.Say(made.Steepest, "0.##"), made.Up, made.Down, made.Over, made.Under, GradeUnits.Say(made.Change, "0.##"), made.GradeOver || made.ChangeOver ? " Over the limit: the ends can't be met within it." : "", LinesText(made)));
                    }
                    change.ValueChanged += (s, e) => Preview();
                    steepest.ValueChanged += (s, e) => Preview();
                    above.ValueChanged += (s, e) => Preview();
                    keep.CheckedChanged += (s, e) => Preview();
                    Preview();
                    if (form.Ask(GameForm) != DialogResult.OK) return;
                    // A typed number that has not left its box yet: reading the values takes it in.
                    _ = change.Value + steepest.Value + above.Value;
                    if (DebugLog.On) DebugLog.Write("track", "Track follows terrain: " + run.Count + " pieces, " + (made.Problem ?? "change " + made.Whole + ", steepest " + made.Steepest));
                    if (made.Problem != null) { Tell(Title + ": " + made.Problem, true); return; }
                    if ((made.GradeOver || made.ChangeOver) && !ConfirmOver(Title, made.GradeOver, made.Steepest, made.ChangeOver, made.Whole, Math.Abs(steepest.Rise), Math.Abs(change.Rise))) return;
                    if (TdbSession.Working) { Tell(Title + ": the track database is busy; try again", true); return; }
                    var error = selection.ApplyGradeRun(made.Plan);
                    Tell(error ?? made.Count + " pieces" + LinesText(made) + " follow the terrain, change of grade over the run " + GradeUnits.Say(made.Whole, "0.##") + ". Cut and fill to track shapes the ground to them", error != null);
                }
            });
        }

        // ------------------------------------------------------------------ G13

        void RestoreBackup()
        {
            if (ReadOnlyStop()) return;
            if (BackupCleanupRunning != 0) { Tell("ORE is moving or checking the backups now; try again shortly", true); return; }
            if (UnsavedCount > 0) { Tell("Save or undo the unsaved changes before restoring a backup", true); return; }
            var restored = false;
            RunGuarded(() =>
            {
                var all = RouteBackups.List(Start.RoutePath);
                if (all.Count == 0) { MessageBox.Show(GameForm, "This route has no .bak files from ORE.", "ORE", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                using (var form = new GapDialog("restore from backup", "Restore ticked"))
                {
                    form.Note("Each save keeps the files it replaces. A backup holds the file as it was just before the save at that time. The files replaced now are kept as new backups, and the route reopens.");
                    var saves = all.GroupBy(b => b.Stamp).OrderByDescending(g => g.Key).ToList();
                    var back = form.Choice("Whole route back to before", new[] { "(choose a save)" }.Concat(saves.Select(g => g.First().Time.ToString("yyyy-MM-dd HH:mm") + "  (" + g.Count() + " file" + (g.Count() == 1 ? "" : "s") + ")")));
                    var list = form.Wide(new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true, Width = 640, Height = 340 });
                    list.Columns.Add("File", 330); list.Columns.Add("Before the save at", 140); list.Columns.Add("Size", 90, HorizontalAlignment.Right);
                    list.Items.AddRange(all.Select(b => new ListViewItem(new[] { Path.GetRelativePath(Start.RoutePath, b.OriginalPath), b.Time.ToString("yyyy-MM-dd HH:mm"), (b.Size / 1024.0).ToString("#,0.0") + " KB" }) { Tag = b }).ToArray());
                    back.SelectedIndexChanged += (s, e) =>
                    {
                        var chosen = back.SelectedIndex > 0 ? new HashSet<RouteBackups.Entry>(RouteBackups.RouteBefore(all, saves[back.SelectedIndex - 1].First().Time)) : new HashSet<RouteBackups.Entry>();
                        foreach (ListViewItem item in list.Items) item.Checked = chosen.Contains((RouteBackups.Entry)item.Tag);
                    };
                    form.Note("Files made new by a save have no backup and stay. Restore .w, .tdb and .rdb files of one save together, or the track database will not match the world files.");
                    if (form.Ask(GameForm) != DialogResult.OK) return;
                    var ticked = list.CheckedItems.Cast<ListViewItem>().Select(i => (RouteBackups.Entry)i.Tag).ToList();
                    if (ticked.Count == 0) return;
                    var twice = ticked.GroupBy(b => b.OriginalPath, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
                    if (twice != null) { MessageBox.Show(GameForm, "Tick one backup of " + Path.GetFileName(twice.Key) + ", not " + twice.Count() + ".", "ORE", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    if (MessageBox.Show(GameForm, "Put back " + ticked.Count + " file(s) and reopen the route?", "ORE", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    var problems = new List<string>();
                    foreach (var b in ticked)
                        try { RouteBackups.Restore(b, DateTime.Now); restored = true; OreLog.Step("Restore: " + b.BackupPath); }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { problems.Add(Path.GetFileName(b.OriginalPath) + ": " + error.Message); }
                    if (problems.Count > 0) MessageBox.Show(GameForm, "Not restored:\r\n\r\n" + string.Join("\r\n", problems), "ORE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            });
            if (restored) RequestExit(ViewportExit.Reopen);
        }

        // ------------------------------------------------------------------ G6

        void ImportObjects()
        {
            if (ReadOnlyStop()) return;
            string from = null;
            AskModal(() =>
            {
                using (var dialog = new FolderBrowserDialog { Description = "Folder of the route to copy objects from", SelectedPath = Path.GetDirectoryName(Path.GetFullPath(Start.RoutePath)), UseDescriptionForTitle = true, ShowNewFolderButton = false })
                {
                    var answer = dialog.ShowDialog(GameForm);
                    if (answer == DialogResult.OK) from = dialog.SelectedPath;
                    return answer;
                }
            });
            if (from == null) return;
            if (string.Equals(Path.GetFullPath(from).TrimEnd('\\', '/'), Path.GetFullPath(Start.RoutePath).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) { Tell("That is this route", true); return; }
            if (!Directory.Exists(Path.Combine(from, "SHAPES"))) { Tell("No SHAPES folder in " + from, true); return; }
            RunGuarded(() =>
            {
                var library = RouteStores.References.Load(from);
                var entries = library.Entries.Where(ObjectImport.CanImport).OrderBy(e => e.Class, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                if (entries.Count == 0) { MessageBox.Show(GameForm, "No objects to import in " + from, "ORE"); return; }
                using (var form = new GapDialog("import from " + Path.GetFileName(from.TrimEnd('\\', '/')), "Import"))
                {
                    var filter = form.Row("Search", new TextBox { Width = 300 });
                    var list = form.Wide(new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true, Width = 640, Height = 300 });
                    list.Columns.Add("Object", 260); list.Columns.Add("Group", 170); list.Columns.Add("Kind", 80); list.Columns.Add("File", 120);
                    var ticked = new HashSet<LibraryEntry>();
                    var filling = false;
                    var result = form.Note("Tick the objects to copy.");
                    result.MinimumSize = new Size(440, 60);
                    var replace = form.Wide(new CheckBox { Text = "Replace files of this route that differ (each keeps a .bak)", AutoSize = true });
                    ObjectImport.Plan plan = null;
                    form.Ok.Enabled = false;
                    void Fill()
                    {
                        filling = true;
                        list.BeginUpdate();
                        list.Items.Clear();
                        var words = filter.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        list.Items.AddRange(entries.Where(e => words.All(w => (e.DisplayName + " " + e.Class + " " + e.Filename).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).Take(3000)
                            .Select(e => new ListViewItem(new[] { e.DisplayName, e.Class, e.Kind, e.Filename }) { Tag = e, Checked = ticked.Contains(e) }).ToArray());
                        list.EndUpdate();
                        filling = false;
                    }
                    void Preview()
                    {
                        plan = ticked.Count > 0 ? ObjectImport.Prepare(from, Start.RoutePath, ticked) : null;
                        form.Ok.Enabled = plan != null && plan.Entries.Count > 0;
                        result.Text = plan == null ? "Tick the objects to copy." : string.Format("{0} object(s): {1} new files, {2} already here, {3} here but different.{4}{5}", plan.Entries.Count,
                            plan.Count(ObjectImport.FileState.New), plan.Count(ObjectImport.FileState.Same), plan.Count(ObjectImport.FileState.Differs),
                            plan.Missing.Count > 0 ? "\r\nNot found in that route: " + string.Join(", ", plan.Missing.Take(5)) + (plan.Missing.Count > 5 ? "..." : "") : "",
                            plan.Skipped.Count > 0 ? "\r\nLeft out: " + string.Join(", ", plan.Skipped.Take(5)) + (plan.Skipped.Count > 5 ? "..." : "") : "");
                    }
                    // Many ticks at once (space on a long selection) plan once, after the last.
                    var later = new Timer { Interval = 250 };
                    later.Tick += (s, e) => { later.Stop(); Preview(); };
                    form.FormClosed += (s, e) => later.Dispose();
                    filter.TextChanged += (s, e) => Fill();
                    list.ItemChecked += (s, e) =>
                    {
                        if (filling || !(e.Item.Tag is LibraryEntry entry)) return;
                        if (e.Item.Checked) ticked.Add(entry); else ticked.Remove(entry);
                        form.Ok.Enabled = false;
                        later.Stop(); later.Start();
                    };
                    Fill();
                    form.Note("Signals, speed posts and track are not listed: they need their own configuration files. Copied files are written now and Undo does not take them back.");
                    if (form.Ask(GameForm) != DialogResult.OK || ticked.Count == 0) return;
                    if (later.Enabled || plan == null) { later.Stop(); Preview(); }
                    // The route's own .ref as it is on disk, without the shapes and items ORE lists besides.
                    var own = RouteStores.References.Load(Start.RoutePath);
                    var (copied, kept, added, problems) = ObjectImport.Run(plan, Start.RoutePath, own, RouteStores.References, replace.Checked);
                    OreLog.Step(string.Format("Import from {0}: {1} files copied, {2} kept, {3} entries", from, copied, kept, added));
                    var routePath = Start.RoutePath;
                    var shapes = TrackShapeInfos();
                    Task.Run(() => PlaceTool.LoadRoute(routePath, shapes));
                    var text = string.Format("{0} file(s) copied, {1} library entries added.{2}", copied, added, kept > 0 ? " " + kept + " different file(s) of this route kept." : "");
                    if (problems.Count > 0) ReportWindow.Show(GameForm, "ORE - import", text + "\r\n\r\n" + string.Join("\r\n", problems), MessageBoxIcon.Warning);
                    else Tell(text, false);
                }
            });
        }

        // ------------------------------------------------------------------ background reading of the whole route

        bool ScanRunning;

        /// <summary>Runs work in the background and done on the 3D window's thread. False when a scan is already running.</summary>
        bool Scan<T>(string what, Func<T> work, Action<T> done) where T : class
        {
            if (ScanRunning) { Tell(what + ": the route is already being read", true); return false; }
            ScanRunning = true;
            Tell(what + ": reading the route...", false);
            var bar = TdbProgressWindow.Begin(GameForm, "ORE - " + char.ToLowerInvariant(what[0]) + what.Substring(1));
            Task.Run(() =>
            {
                T result = null;
                try { using (bar.Progress.Follow()) result = work(); }
                catch (Exception error) { OreLog.Step(what + " failed: " + error); }
                ScanRunning = false;
                bar.End();
                try
                {
                    GameForm.BeginInvoke((Action)(() =>
                    {
                        if (result == null) Tell(what + " failed; see the log", true);
                        else RunGuarded(() => done(result));
                    }));
                }
                catch (InvalidOperationException) { }
            });
            return true;
        }

        // ------------------------------------------------------------------ C1 to C5

        void ShowObjectCheck(List<TdbFinding> findings)
        {
            new TdbCheckWindow(Viewer, findings, StartObjectCheck, "check route objects").Show(GameForm);
        }

        bool StartObjectCheck(Action<List<TdbFinding>> done)
        {
            if (!TdbReadyFor("Check route objects")) return false;
            var routePath = Start.RoutePath;
            var basePath = Viewer.Simulator.BasePath;
            return Scan("Check route objects", () =>
            {
                var problems = new List<string>();
                void Progress(string text) => OreLog.Step("Check route objects: " + text);
                var objects = RouteScan.Read(routePath, problems, Progress);
                WorkProgress.Step("Checking the objects", 1, 1);
                var findings = ProfileFolder.Check(routePath);
                findings.AddRange(RouteScan.Crowded(objects));
                findings.AddRange(RouteScan.Doubles(objects));
                var terrain = ORE.TerrainSession.Store ?? new ORE.Terrain.MstsTerrainStore(routePath);
                findings.AddRange(RouteScan.Deep(objects, terrain.Elevation, EditorSettings.Current.GetFloat("deepObjectDepth", 100)));
                var regions = new List<TrackGraph.Region>();
                var world = Path.Combine(routePath, "WORLD");
                if (Directory.Exists(world))
                    foreach (var file in Directory.GetFiles(world, "w*.ws"))
                    {
                        if (!TrackPieces.TileOf(Path.GetFileName(file), out var x, out var z)) continue;
                        foreach (var o in WorldSoundEdits.ReadObjects(x, z, out var problem))
                            if (o.Object is SoundRegionObj region)
                                regions.Add(new TrackGraph.Region { Name = region.FileName, Type = region.TrackType, Key = new PieceKey(x, z, (int)region.WsUid), Items = region.Items.Where(i => i.Item1 == 0).Select(i => i.Item2).ToList() });
                    }
                lock (TdbSession.Lock)
                {
                    findings.AddRange(TrackGraph.SoundRegions(TdbSession.Tdb, TdbSession.Catalog, regions));
                    findings.AddRange(TrackGraph.PlatformsAndSidings(TdbSession.Tdb, TdbSession.Catalog));
                }
                findings.AddRange(RouteScan.MissingVersions(objects, routePath, basePath, problems, Progress));
                findings.AddRange(problems.Select(p => new TdbFinding { Database = "files", Group = "not read", Text = p }));
                foreach (var f in findings) OreLog.Step("Check route objects: " + f);
                return findings;
            }, done);
        }

        // ------------------------------------------------------------------ G10

        FindWindow Finder;

        void ShowFind()
        {
            if (Finder != null && !Finder.IsDisposed) { Finder.Activate(); return; }
            var routePath = Start.RoutePath;
            bool Read(Action<List<ScannedObject>> done) => Scan("Find object", () => RouteScan.Read(routePath, new List<string>()), done);
            Read(objects =>
            {
                if (Finder != null && !Finder.IsDisposed) return;
                Finder = new FindWindow(Viewer, objects, Read, work => RunGuarded(work));
                Finder.Show(GameForm);
            });
        }
    }
}

namespace Orts.Viewer3D
{
    /// <summary>Tools > Find object: the route's objects by text and kind.</summary>
    sealed class FindWindow : Form
    {
        const int MostRows = 5000, MostSelected = 2000;
        readonly Viewer Viewer;
        readonly TextBox Words = new TextBox { Width = 220 };
        readonly ComboBox Kinds = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        readonly ListView List = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HideSelection = false, VirtualMode = true };
        readonly Label Status = new Label { AutoSize = true, Padding = new Padding(4) };
        List<ScannedObject> Objects, Shown = new List<ScannedObject>();

        public FindWindow(Viewer viewer, List<ScannedObject> objects, Func<Action<List<ScannedObject>>, bool> read, Action<Action> guarded)
        {
            Viewer = viewer;
            Text = "ORE - find object";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            KeyPreview = true;
            Size = new Size(640, 460);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            List.Columns.Add("File", 260); List.Columns.Add("Kind", 110); List.Columns.Add("UiD", 60); List.Columns.Add("Tile", 110);
            List.RetrieveVirtualItem += (s, e) =>
            {
                var o = Shown[e.ItemIndex];
                e.Item = new ListViewItem(new[] { o.FileName, KindText(o), o.Key.UiD.ToString(), o.Key.TileX + " " + o.Key.TileZ });
            };
            List.DoubleClick += (s, e) => GoTo();
            Button Make(string text, Action work) { var b = new Button { Text = text, AutoSize = true }; b.Click += (s, e) => work(); return b; }
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
            top.Controls.Add(new Label { Text = "File name or UiD", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            top.Controls.Add(Words); top.Controls.Add(Kinds);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
            bottom.Controls.Add(Make("Go to", GoTo));
            bottom.Controls.Add(Make("Select", () => guarded(() => Select(Chosen()))));
            bottom.Controls.Add(Make("Select all listed", () => guarded(() => Select(Shown))));
            bottom.Controls.Add(Make("Read again", () => read(found => { if (!IsDisposed) Load(found); })));
            bottom.Controls.Add(Status);
            Controls.Add(List); Controls.Add(top); Controls.Add(bottom);
            Words.TextChanged += (s, e) => Fill();
            Kinds.SelectedIndexChanged += (s, e) => Fill();
            Load(objects);
        }

        static string KindText(ScannedObject o) => o.Kind.EndsWith("Obj", StringComparison.OrdinalIgnoreCase) ? o.Kind.Substring(0, o.Kind.Length - 3) : o.Kind;

        new void Load(List<ScannedObject> objects)
        {
            Objects = objects;
            var kind = Kinds.SelectedItem as string;
            Kinds.Items.Clear();
            Kinds.Items.Add("(every kind)");
            Kinds.Items.AddRange(objects.Select(KindText).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k).Cast<object>().ToArray());
            Kinds.SelectedIndex = Math.Max(0, kind == null ? 0 : Kinds.Items.IndexOf(kind));
            Fill();
        }

        void Fill()
        {
            var all = Filter(Objects, Words.Text, Kinds.SelectedIndex > 0 ? (string)Kinds.SelectedItem : null).ToList();
            List.SelectedIndices.Clear();
            Shown = all.Take(MostRows).ToList();
            VirtualRows.Show(List, Shown.Count);
            Status.Text = all.Count + " of " + Objects.Count + " objects" + (all.Count > MostRows ? " (first " + MostRows + " listed)" : "");
        }

        /// <summary>Every word in the file name, or a number that is the UiD.</summary>
        internal static IEnumerable<ScannedObject> Filter(IEnumerable<ScannedObject> objects, string text, string kind)
        {
            var words = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return objects.Where(o => (kind == null || KindText(o).Equals(kind, StringComparison.OrdinalIgnoreCase))
                && words.All(w => o.FileName.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || o.Key.UiD.ToString() == w));
        }

        List<ScannedObject> Chosen() => List.SelectedIndices.Cast<int>().Select(i => Shown[i]).ToList();

        void GoTo()
        {
            var o = Chosen().FirstOrDefault();
            if (o != null) Viewer.EditorCamera?.LookAt(new WorldLocation(o.Key.TileX, o.Key.TileZ, o.Position.X, o.Position.Y, o.Position.Z));
        }

        void Select(List<ScannedObject> objects)
        {
            if (objects.Count == 0) { Status.Text = "Choose a row first"; return; }
            var n = Viewer.EditorSelection?.SelectByKeys(objects.Take(MostSelected).Select(o => o.Key).ToList()) ?? 0;
            Status.Text = n + " selected" + (objects.Count > MostSelected ? " (at most " + MostSelected + " at once)" : n < objects.Count ? "; the rest changed since the route was read: Read again" : "");
        }
    }
}
