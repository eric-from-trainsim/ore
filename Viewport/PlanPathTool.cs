// ORE - Other Route Editor
// File: Viewport/PlanPathTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-26 19:08 UTC  Created (user: create train paths in the plan view). The path row of the plan view: create, open, flip the start
//                         direction, reverse point, waiting point, end, undo, save as PATHS\<name>.pat. A click on a switch
//                         marker changes it between main and diverging; the right-click menu has every tool for the
//                         place under the pointer, with passing paths and taking points out. The way itself is worked
//                         out by TrackDb/TrainPath.cs.
//   2026-12-26 20:23 UTC  A path that no longer fits the track is not taken for a changed one when it is only looked at.
//   2026-12-27 04:38 UTC  The right-click menu ends with the entries of the tile under the pointer (IPlanSurface.TileItems).
//   2026-12-29 03:36 UTC  User: every kind of point can be removed. Button Remove point, then click the marks; the start is removed by clicking a new one.
//                         A switch goes back to main, a passing path is taken off. Same entries in the right-click menu.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Orts.Viewer3D;
using ORE.TrackDb;

namespace ORE
{
    /// <summary>What the path tool needs from the plan view it is drawn in.</summary>
    public interface IPlanSurface
    {
        double Scale { get; }
        (double East, double North) ToWorld(Point p);
        PointF ToScreen(double east, double north);
        void Redraw();
        /// <summary>Compass heading of the camera, degrees, or null.</summary>
        float? CameraHeading { get; }
        Control Canvas { get; }
        /// <summary>Right-click menu: the entries of the tile there.</summary>
        void TileItems(ContextMenuStrip menu, Point p);
        /// <summary>Show this part of the map.</summary>
        void ShowArea(double west, double south, double east, double north);
    }

    public sealed class PlanPathTool
    {
        enum Mode { None, Start, Reverse, Wait, End, Remove, NewStart }

        readonly IPlanSurface surface;
        readonly string pathsFolder;
        PathGraph graph;
        TrainPath path;
        string openedFile;
        bool changed;
        Mode mode;
        int lastWait = 60;
        string message = "";
        readonly Stack<(int, float, bool, List<TrainPath.Step>)> undo = new Stack<(int, float, bool, List<TrainPath.Step>)>();

        /// <summary>The path row for the top of the plan view.</summary>
        public Panel Bar { get; }
        readonly Button create, open, flip, reverse, wait, end, remove, back, save, close;
        readonly Label status;

        public TrainPath Path => path;
        /// <summary>A path that is not saved yet.</summary>
        public bool Unsaved => path != null && changed;

        public PlanPathTool(IPlanSurface surface, string routePath)
        {
            this.surface = surface;
            pathsFolder = System.IO.Path.Combine(routePath, "PATHS");
            PathEdits.Clear();
            var tips = new ToolTip();
            Bar = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            Button Add(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, Margin = new Padding(2) };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => Try(click);
                row.Controls.Add(b);
                return b;
            }
            create = Add("Create path", "New train path (.pat): then click the track where the train starts", () => { if (Leave()) { Drop(); mode = Mode.Start; Say("Click the track where the train starts."); } });
            open = Add("Open path...", "Show a path of this route and change it", Open);
            flip = Add("Flip start direction", "The train starts the other way", () => Change(() => Gone(path.Flip())));
            reverse = Add("Reverse point", "Then click the path where the train turns back", () => Choose(Mode.Reverse, "Click the path where the train turns back."));
            wait = Add("Waiting point...", "Then click the path where an AI train waits, uncouples cars or blows its horn", () => { if (AskWait(ref lastWait)) Choose(Mode.Wait, "Click the path for the waiting point (" + TrainPath.WaitText(lastWait) + ")."); });
            end = Add("End path", "Then click the path where it ends", () => Choose(Mode.End, "Click the path where it ends."));
            remove = Add("Remove point", "Then click the marks to take out: reverse point, waiting point, end, passing path, switch setting or the start. Click the button again when done",
                () => { if (mode == Mode.Remove) { mode = Mode.None; Say(""); } else Choose(Mode.Remove, RemoveText); });
            back = Add("Undo", "Take back the last change of the path", Undo);
            save = Add("Save path...", "Write the path to the route's PATHS folder, with its names", () => Save());
            close = Add("Close path", "Take the path off the map", () => { if (Leave()) { Drop(); Say(""); } });
            status = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 32, Padding = new Padding(3, 1, 3, 0), Font = new Font("Segoe UI", 8f) };
            Bar.Controls.Add(status);
            Bar.Controls.Add(row);
            Refresh();
        }

        void Try(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                OreLog.Write("Path: " + error);
                Say("That did not work: " + error.Message);
            }
            Refresh();
        }

        void Say(string text) { message = text; Refresh(); surface.Redraw(); }

        void Refresh()
        {
            foreach (var b in new[] { flip, reverse, wait, end, remove, save, close }) b.Visible = path != null;
            back.Visible = path != null; back.Enabled = undo.Count > 0;
            remove.Text = mode == Mode.Remove ? "Stop removing" : "Remove point";
            var text = "";
            if (path != null)
            {
                var inv = CultureInfo.InvariantCulture;
                int Count(TrainPath.PointKind kind) => path.Points.Count(p => p.Kind == kind);
                text = string.Format(inv, "{0}: {1:0.0} km, {2} switches, {3} reverse, {4} waiting, {5} passing. {6}", string.IsNullOrEmpty(path.Id) ? "New path" : path.Id, path.Length / 1000,
                    Count(TrainPath.PointKind.Switch), Count(TrainPath.PointKind.Reverse), Count(TrainPath.PointKind.Wait), path.Steps.Count(s => s.Passing != null), path.HasEnd ? changed ? "Not saved." : "" : "No end yet.");
            }
            status.Text = text + (text != "" && message != "" ? Environment.NewLine : "") + message;
            status.Visible = status.Text != "";
        }

        void Drop() { path = null; openedFile = null; changed = false; mode = Mode.None; undo.Clear(); shape = null; surface.Redraw(); }

        const string RemoveText = "Click a mark to remove it. Stop removing ends this.";

        void Choose(Mode wanted, string text) { mode = wanted; Say(text); }

        void Change(Action action)
        {
            var before = path.Snapshot();
            action();
            undo.Push(before);
            changed = true; shape = null; mode = Mode.None;
            Refresh();
            surface.Redraw();
        }

        void Undo()
        {
            if (path == null || undo.Count == 0) return;
            path.Restore(undo.Pop());
            changed = true; shape = null; mode = Mode.None;
            Say("");
        }

        void Gone(List<string> gone) =>
            message = gone.Count == 0 ? "" : "The path no longer passes " + string.Join(", ", gone.GroupBy(g => g).Select(g => g.Count() > 1 ? g.Key + " (" + g.Count() + "x)" : g.Key)) + ": taken out. Undo puts it back.";

        // ------------------------------------------------------------------ track changes

        /// <summary>A newer copy of the track database: the path is found again on it by its places.</summary>
        public void SetGraph(PathGraph newer)
        {
            if (newer == null || ReferenceEquals(newer, graph)) return;
            graph = newer;
            if (path == null) return;
            try
            {
                var moved = path.MoveTo(graph);
                if (moved.Problem == null) message = "";
                else { message = "The track under the path was changed: " + moved.Problem + ". The path is kept up to there; look it over before saving."; changed = true; }
                path = moved;
                undo.Clear();
            }
            catch (Exception error) { message = "The track under the path was changed: " + error.Message + ". The path still shows the old track."; }
            shape = null;
            Refresh();
        }

        // ------------------------------------------------------------------ mouse

        double Reach => Math.Max(2.5, 12 / surface.Scale);

        /// <summary>Stretches of the path under a point, nearest first; of passes over the same track the last one first.</summary>
        List<(int Point, float Offset, double Off)> Under(double east, double north)
        {
            var found = new List<(int, float, double)>();
            var near = new Dictionary<int, (float Offset, double Off)>();
            for (var i = 0; i < path.Points.Count - 1; i++)
            {
                var (vector, from, to) = path.Stretch(i);
                if (!near.TryGetValue(vector, out var at)) near[vector] = at = path.Graph.Nearest(path.Graph[vector], east, north, Reach);
                if (at.Off > Reach || at.Offset < Math.Min(from, to) - Reach || at.Offset > Math.Max(from, to) + Reach) continue;
                var on = Math.Max(Math.Min(from, to), Math.Min(Math.Max(from, to), at.Offset));
                found.Add((i, on, at.Off + Math.Abs(on - at.Offset)));
            }
            return found.OrderBy(f => Math.Round(f.Item3, 1)).ThenByDescending(f => f.Item1).ToList();
        }

        /// <summary>Points of the path drawn within a few pixels, the last pass first.</summary>
        List<int> PointsAt(Point p) => Enumerable.Range(0, path.Points.Count).Where(i => { var s = At(i); return Math.Abs(s.X - p.X) <= 9 && Math.Abs(s.Y - p.Y) <= 9; }).Reverse().ToList();

        PointF At(int i)
        {
            var p = path.Points[i];
            var pose = p.Kind == TrainPath.PointKind.Switch ? path.Graph[p.Node].Pose : path.Graph.At(p.Vector, p.Offset);
            return surface.ToScreen(pose.TileX * 2048.0 + pose.P.X, pose.TileZ * 2048.0 + pose.P.Z);
        }

        /// <summary>Left click. True = it was for the path.</summary>
        public bool Click(Point p)
        {
            if (mode == Mode.Start) { Try(() => StartAt(p)); return true; }
            if (path == null) return false;
            var used = true;
            Try(() =>
            {
                var (east, north) = surface.ToWorld(p);
                if (mode == Mode.Remove) { RemoveAt(p); return; }
                if (mode == Mode.NewStart) { StartHere(p); return; }
                if (mode != Mode.None)
                {
                    var under = Under(east, north);
                    if (under.Count == 0) { Say("That place is not on the path. Set the switches first so the path runs there."); return; }
                    Put(under[0].Point, under[0].Offset, mode == Mode.Reverse ? TrainPath.StepKind.Reverse : mode == Mode.Wait ? TrainPath.StepKind.Wait : TrainPath.StepKind.End);
                    return;
                }
                var switches = PointsAt(p).Where(i => path.Points[i].Kind == TrainPath.PointKind.Switch && path.Points[i].Facing).ToList();
                if (switches.Count == 0) { used = false; return; }
                Throw(switches[0]);
            });
            return used;
        }

        /// <summary>The point drawn there is taken out; Remove point stays on for the next one.</summary>
        void RemoveAt(Point p)
        {
            // Nearest mark first, of several passes the last one; the start only when nothing else is there.
            var marks = PointsAt(p).Where(i => path.Removable(i) != null).OrderBy(i => path.Points[i].Kind == TrainPath.PointKind.Start).ThenBy(i => { var s = At(i); return Math.Round(Math.Sqrt(Math.Pow(s.X - p.X, 2) + Math.Pow(s.Y - p.Y, 2))); }).ToList();
            if (marks.Count == 0) { Say(PointsAt(p).Count > 0 ? "Nothing is set at that switch, the path takes its main leg." : "No mark there. " + RemoveText); return; }
            TakeOut(marks[0]);
            if (mode == Mode.None) mode = Mode.Remove;
        }

        void TakeOut(int i)
        {
            if (path.Points[i].Kind == TrainPath.PointKind.Start) { Choose(Mode.NewStart, "A path needs a start: click where the train starts instead. The old start stays until then."); return; }
            var what = path.Removable(i);
            Change(() => { Gone(path.TakeOut(i)); message = "Removed " + what + ". " + message; });
        }

        /// <summary>The path starts at another place: on the path, or on any track that leads to it.</summary>
        void StartHere(Point p, int pass = -1)
        {
            var (east, north) = surface.ToWorld(p);
            var under = Under(east, north).Where(u => pass < 0 || u.Point == pass).ToList();
            var vector = 0; var offset = 0f; var i = -1; var ahead = path.StartForward;
            if (under.Count > 0)
            {
                // Of several passes the first, so the most of the path stays.
                var best = under.Where(u => u.Off <= under[0].Off + 0.2).OrderBy(u => u.Point).First();
                i = best.Point; vector = path.Stretch(i).Vector; offset = best.Offset;
            }
            else
            {
                var at = path.Graph.Locate(east, north, Reach);
                if (at == null) { Say("No track there. Click on a track."); return; }
                vector = at.Value.Vector; offset = at.Value.Offset;
            }
            offset = path.Graph.ClearOf(vector, offset);
            if (path.Graph.Clearance(vector, offset) < TrainPath.LeastClearance) { Say("Too close to a switch or a crossing. Click a little further along the track."); return; }
            var before = path.Snapshot();
            var gone = path.MoveStart(i, vector, offset, ahead);
            if (path.Points.Count > 1 && path.Points[1].Kind != TrainPath.PointKind.Switch && path.Points[1].Distance < 1) { path.Restore(before); Say("Too close to the next point. Click a little further back."); return; }
            undo.Push(before);
            changed = true; shape = null; mode = Mode.None;
            Gone(gone);
            message = "The path starts here now. " + message;
            Refresh();
            surface.Redraw();
        }

        void StartAt(Point p)
        {
            if (graph == null) { Say("The track database is still loading; try again in a moment."); return; }
            var (east, north) = surface.ToWorld(p);
            var at = graph.Locate(east, north, Reach);
            if (at == null) { Say("No track there. Click on a track."); return; }
            var offset = graph.ClearOf(at.Value.Vector, at.Value.Offset);
            if (graph.Clearance(at.Value.Vector, offset) < TrainPath.LeastClearance) { Say("Too close to a switch or a crossing. Click a little further along the track."); return; }
            var made = new TrainPath(graph) { StartVector = at.Value.Vector, StartOffset = offset };
            if (surface.CameraHeading is float heading)
            {
                var ahead = TrackGeometry.Forward(graph.At(made.StartVector, offset));
                made.StartForward = ahead.X * Math.Sin(heading * Math.PI / 180) + ahead.Z * Math.Cos(heading * Math.PI / 180) >= 0;
            }
            made.Walk();
            Drop();
            path = made; changed = true;
            Say("The path follows the main legs. Click a switch marker to change it; End path sets where it ends.");
        }

        void Throw(int i) => Change(() =>
        {
            var point = path.Points[i];
            Gone(path.SetLeg(i, (point.Leg + 1) % Math.Max(1, point.Legs)));
        });

        void Put(int point, float offset, TrainPath.StepKind kind)
        {
            var before = path.Snapshot();
            if (!path.Place(point, offset, kind, lastWait, out var gone)) { path.Restore(before); Say("Too close to a switch, a crossing or the start: Open Rails could not tell the track. Click a little further along."); return; }
            undo.Push(before);
            changed = true; shape = null; mode = Mode.None;
            Gone(gone);
            Refresh();
            surface.Redraw();
        }

        /// <summary>Right click without a drag: the menu for that place, path first, then its tile.</summary>
        public void Menu(Point p)
        {
            var menu = new ContextMenuStrip();
            void Item(string text, Action action, bool on = true) { var item = new ToolStripMenuItem(text) { Enabled = on }; item.Click += (s, e) => Try(action); menu.Items.Add(item); }
            var (east, north) = surface.ToWorld(p);
            if (path == null)
            {
                if (graph?.Locate(east, north, Reach) != null) Item("Start a train path here", () => StartAt(p));
            }
            else
            {
                foreach (var i in PointsAt(p).Take(8))
                {
                    var point = path.Points[i]; var index = i;
                    var pass = point.Kind != TrainPath.PointKind.Switch ? "" : PassText(path.Points.Select((q, k) => (q, k)).Where(x => x.q.Kind == TrainPath.PointKind.Switch && x.q.Facing && x.q.Node == point.Node).Select(x => x.k).ToList(), i);
                    if (point.Kind == TrainPath.PointKind.Switch && point.Facing)
                    {
                        for (var leg = 0; leg < point.Legs; leg++)
                        {
                            var to = leg;
                            if (leg != point.Leg) Item("Switch to " + (leg == point.MainLeg ? "main" : "diverging") + pass, () => Change(() => Gone(path.SetLeg(index, to))));
                        }
                        if (point.Step?.Passing != null) Item("Remove passing path" + pass, () => TakeOut(index));
                        else Item("Add passing path over the other track" + pass, () =>
                        {
                            var before = path.Snapshot();
                            var why = path.AddPassing(index);
                            if (why != null) { path.Restore(before); Say(why); return; }
                            undo.Push(before); changed = true; shape = null;
                            Say("Passing path added: AI trains can meet here.");
                        });
                    }
                    else if (point.Kind == TrainPath.PointKind.Wait) { Item("Change waiting point (" + TrainPath.WaitText(point.Step.Wait) + ")...", () => { var value = point.Step.Wait; if (AskWait(ref value)) Change(() => point.Step.Wait = value); }); Item("Remove waiting point", () => TakeOut(index)); }
                    else if (point.Kind == TrainPath.PointKind.Reverse) Item("Remove reverse point", () => TakeOut(index));
                    else if (point.Kind == TrainPath.PointKind.End) Item("Remove the end", () => TakeOut(index));
                    else if (point.Kind == TrainPath.PointKind.Start) { Item("Flip start direction", () => Change(() => Gone(path.Flip()))); Item("Remove the start (then click the new one)", () => TakeOut(index)); }
                }
                var under = Under(east, north);
                under = under.Where(u => u.Off <= under[0].Off + 0.2).Take(4).ToList();
                if (under.Count > 0 && menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
                foreach (var u in under)
                {
                    var pass = PassText(under.Select(x => x.Point).OrderBy(x => x).ToList(), u.Point);
                    Item("Reverse point here" + pass, () => Put(u.Point, u.Offset, TrainPath.StepKind.Reverse));
                    Item("Waiting point here" + pass + "...", () => { if (AskWait(ref lastWait)) Put(u.Point, u.Offset, TrainPath.StepKind.Wait); });
                    Item("Start path here instead" + pass, () => StartHere(p, u.Point));
                    Item("End path here" + pass, () => Put(u.Point, u.Offset, TrainPath.StepKind.End));
                }
            }
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            surface.TileItems(menu, p);
            menu.Closed += (s, e) => surface.Canvas.BeginInvoke((Action)menu.Dispose);
            menu.Show(surface.Canvas, p);
        }

        static string PassText(List<int> passes, int which) => passes.Count < 2 ? "" : " (pass " + (passes.IndexOf(which) + 1) + " of " + passes.Count + ")";

        // ------------------------------------------------------------------ dialogs

        bool AskWait(ref int value)
        {
            var (kind, a, b) = TrainPath.ReadWait(value);
            using (var form = new GapDialog("Waiting point"))
            {
                var texts = new[] { "Wait for some time", "Wait until a time of day", "Uncouple, keep the front cars", "Uncouple, keep the rear cars", "Blow the horn (no stop)", "Horn for a level crossing (no stop)", "Join the train ahead", "Ask to pass a signal at red" };
                var box = form.Choice("The train will", texts, 280);
                box.SelectedIndex = (int)kind;
                var first = form.Number("Seconds", a, 0, 29999, 0);
                var second = form.Number("Minute", b, 0, 99, 0);
                var grid = (TableLayoutPanel)first.Parent;
                Label LabelOf(Control c) => (Label)grid.Controls[grid.Controls.IndexOf(c) - 1];
                void Fit()
                {
                    var k = (PathWait)box.SelectedIndex;
                    var cars = k == PathWait.KeepFront || k == PathWait.KeepRear;
                    LabelOf(first).Text = k == PathWait.UntilTime ? "Hour" : cars ? "Cars kept, locomotives too" : "Seconds";
                    LabelOf(second).Text = cars ? "Then wait, seconds" : "Minute";
                    first.Maximum = k == PathWait.UntilTime ? 23 : cars ? 99 : k == PathWait.Horn ? 10 : 29999;
                    second.Maximum = cars ? 99 : 59;
                    first.Minimum = k == PathWait.UntilTime ? 0 : 1;
                    first.Enabled = k <= PathWait.Horn;
                    second.Enabled = k == PathWait.UntilTime || cars;
                }
                box.SelectedIndexChanged += (s, e) => Fit();
                Fit();
                form.Note("Only AI trains in activities do this. For a player train it matters only with a signal on the same track; timetables ignore it.");
                if (form.Ask(surface.Canvas.FindForm()) != DialogResult.OK) return false;
                value = TrainPath.WaitNumber((PathWait)box.SelectedIndex, (int)first.Value, (int)second.Value);
                return true;
            }
        }

        void Open()
        {
            if (graph == null) { Say("The track database is still loading; try again in a moment."); return; }
            if (!Leave()) return;
            string file;
            using (var dialog = new OpenFileDialog { Title = "ORE - open a train path", Filter = "Train paths (*.pat)|*.pat", InitialDirectory = Directory.Exists(pathsFolder) ? pathsFolder : System.IO.Path.GetDirectoryName(pathsFolder) })
            {
                if (dialog.ShowDialog(surface.Canvas.FindForm()) != DialogResult.OK) return;
                file = dialog.FileName;
            }
            Load(file);
        }

        public void Load(string file)
        {
            TrainPath read;
            if (PathEdits.Has(file)) { Say("Save first (Ctrl+S): this path was moved with its tiles, and the file does not have that yet."); return; }
            try { read = TrainPath.FromFile(file, graph); }
            catch (Exception error) { Say(System.IO.Path.GetFileName(file) + " can't be shown: " + error.Message + "."); return; }
            Drop();
            path = read; openedFile = file;
            changed = false;
            Say(read.Problem == null ? "" : "This path does not fit the track any more: " + read.Problem + ". Shown up to there, then along the main legs.");
            var places = Enumerable.Range(0, path.Points.Count).Select(i => { var p = path.Points[i]; return p.Kind == TrainPath.PointKind.Switch ? path.Graph[p.Node].Pose : path.Graph.At(p.Vector, p.Offset); }).ToList();
            surface.ShowArea(places.Min(p => p.TileX * 2048.0 + p.P.X), places.Min(p => p.TileZ * 2048.0 + p.P.Z), places.Max(p => p.TileX * 2048.0 + p.P.X), places.Max(p => p.TileZ * 2048.0 + p.P.Z));
        }

        /// <summary>Asks about a path that is not saved. False = stay.</summary>
        public bool Leave()
        {
            if (!Unsaved) return true;
            var answer = MessageBox.Show(surface.Canvas.FindForm(), "The train path" + (string.IsNullOrEmpty(path.Id) ? "" : " " + path.Id) + " is not saved. Save it first?", "ORE", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return answer == DialogResult.No || answer == DialogResult.Yes && Save();
        }

        /// <summary>Names from the platforms and sidings at both ends, where the path has none yet.</summary>
        void Suggest()
        {
            var last = path.Points[path.Points.Count - 1];
            if (string.IsNullOrWhiteSpace(path.From)) path.From = path.Graph.NameAt(path.StartVector, path.StartOffset) ?? "";
            if (string.IsNullOrWhiteSpace(path.To)) path.To = path.Graph.NameAt(last.Vector, last.Offset) ?? "";
            if (string.IsNullOrWhiteSpace(path.Name) && path.From != "" && path.To != "") path.Name = path.From + " - " + path.To;
        }

        bool Save()
        {
            if (path == null) return false;
            if (!path.HasEnd) { Say("The path has no end yet: use End path and click where it ends."); return false; }
            Formats.RouteAccess.Demand(System.IO.Path.Combine(pathsFolder, "x.pat"));
            Suggest();
            using (var form = new GapDialog("Save train path", "Save"))
            {
                var name = form.Row("Name in the list", new TextBox { Width = 300, Text = path.Name });
                var from = form.Row("Starting at", new TextBox { Width = 300, Text = path.From });
                var to = form.Row("Heading to", new TextBox { Width = 300, Text = path.To });
                var id = form.Row("File name (path ID)", new TextBox { Width = 300, Text = path.Id });
                var player = form.Row("For the player", new CheckBox { Text = "Open Rails' menu offers it for the player", AutoSize = true, Checked = !path.NotForPlayer });
                form.Note("Saved as PATHS\\<file name>.pat. Services and activities find the path by its file name.");
                if (path.Id == "") name.TextChanged += (s, e) => { if (!id.Modified) id.Text = TrainPath.FileName(name.Text); };
                if (id.Text == "") id.Text = TrainPath.FileName(path.Name);
                void Fit() => form.Ok.Enabled = name.Text.Trim() != "" && from.Text.Trim() != "" && to.Text.Trim() != "" && TrainPath.FileName(id.Text) != "";
                foreach (var box in new[] { name, from, to, id }) box.TextChanged += (s, e) => Fit();
                Fit();
                if (form.Ask(surface.Canvas.FindForm()) != DialogResult.OK) return false;
                var file = System.IO.Path.Combine(pathsFolder, TrainPath.FileName(id.Text) + ".pat");
                if (File.Exists(file) && !string.Equals(file, openedFile, StringComparison.OrdinalIgnoreCase)
                    && MessageBox.Show(surface.Canvas.FindForm(), System.IO.Path.GetFileName(file) + " is already there. Replace it? A backup is kept.", "ORE", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return false;
                path.Name = name.Text.Trim(); path.From = from.Text.Trim(); path.To = to.Text.Trim(); path.NotForPlayer = !player.Checked;
                return Write(file);
            }
        }

        /// <summary>Writes the .pat (the old one is backed up first).</summary>
        public bool Write(string file)
        {
            try
            {
                path.Id = System.IO.Path.GetFileNameWithoutExtension(file);
                Directory.CreateDirectory(pathsFolder);
                if (File.Exists(file)) Formats.BackupStore.Copy(file, file + "." + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".bak");
                Formats.RouteTrkFile.SafeWrite(file, path.ToBytes());
                PathEdits.Forget(file);
            }
            catch (Exception error)
            {
                OreLog.Write("Path not saved: " + error);
                Say("The path was not saved: " + error.Message);
                return false;
            }
            openedFile = file; changed = false;
            OreLog.Write("Path saved: " + file + ", " + path.Points.Count + " points");
            Say("Saved: " + System.IO.Path.GetFileName(file) + (TdbSession.UnsavedCount > 0 ? ". The track has unsaved changes: save the route too (Ctrl+S), or Open Rails may not find the path's track." : "."));
            return true;
        }

        // ------------------------------------------------------------------ drawing

        sealed class Run { public (double E, double N)[] Points; public bool Passing, Open; }
        List<Run> shape;

        void MakeShape()
        {
            shape = new List<Run>();
            Run Make(int vector, float from, float to)
            {
                var list = new List<(double, double)>();
                void Add(float at) { var p = path.Graph.At(vector, at); list.Add((p.TileX * 2048.0 + p.P.X, p.TileZ * 2048.0 + p.P.Z)); }
                float low = Math.Min(from, to), high = Math.Max(from, to);
                Add(low);
                foreach (var piece in path.Graph[vector].Pieces)
                {
                    var steps = piece.Geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(Math.Abs(piece.Geom.AngleDegrees) / 3)) : 1;
                    for (var i = 0; i < steps; i++) { var at = piece.From + piece.Geom.Length * i / steps; if (at > low + 0.01f && at < high - 0.01f) Add(at); }
                }
                Add(high);
                if (from > to) list.Reverse();
                return new Run { Points = list.ToArray() };
            }
            var last = path.Points.FindLastIndex(p => p.Step != null);
            for (var i = 0; i < path.Points.Count - 1; i++)
            {
                var (vector, from, to) = path.Stretch(i);
                var run = Make(vector, from, to);
                run.Open = !path.HasEnd && i >= Math.Max(0, last);
                shape.Add(run);
                if (path.Points[i].Step?.Passing == null) continue;
                foreach (var (v, forward) in path.Points[i].Step.Passing)
                {
                    var side = Make(v, forward ? 0 : path.Graph[v].Length, forward ? path.Graph[v].Length : 0);
                    side.Passing = true;
                    shape.Add(side);
                }
            }
        }

        public void Draw(Graphics g, double west, double south, double east, double north)
        {
            if (path == null) return;
            if (shape == null) MakeShape();
            var width = (float)Math.Max(3, Math.Min(7, 2.5 * surface.Scale));
            using (var main = new Pen(Color.FromArgb(200, 200, 0, 150), width))
            using (var open = new Pen(Color.FromArgb(130, 200, 0, 150), width) { DashPattern = new[] { 3f, 1.5f } })
            using (var passing = new Pen(Color.FromArgb(200, 0, 140, 140), width) { DashPattern = new[] { 2f, 1f } })
            using (var arrow = new SolidBrush(Color.FromArgb(110, 0, 90)))
            {
                var arrows = new List<PointF[]>();
                var travelled = 40.0;   // pixels since the last arrow
                foreach (var run in shape)
                {
                    if (run.Points.All(p => p.E < west) || run.Points.All(p => p.E > east) || run.Points.All(p => p.N < south) || run.Points.All(p => p.N > north)) continue;
                    var pen = run.Passing ? passing : run.Open ? open : main;
                    // GDI+ gives up on far-away points: a line is cut to the window and drawn in the parts that show, without the
                    // steps that are too small to see (a dash pattern would start again at each).
                    var part = new List<PointF>();
                    void Flush() { if (part.Count > 1) g.DrawLines(pen, part.ToArray()); part.Clear(); }
                    var from = surface.ToScreen(run.Points[0].E, run.Points[0].N);
                    for (var i = 1; i < run.Points.Length; i++)
                    {
                        var to = surface.ToScreen(run.Points[i].E, run.Points[i].N);
                        var length = Math.Sqrt((to.X - (double)from.X) * (to.X - from.X) + (to.Y - (double)from.Y) * (to.Y - from.Y));
                        if (length < 2 && i < run.Points.Length - 1) continue;
                        if (!Cut(from, to, surface.Canvas.Width, surface.Canvas.Height, out var a, out var b)) { Flush(); from = to; continue; }
                        if (part.Count == 0 || a != from) { Flush(); part.Add(a); }
                        part.Add(b);
                        if (b != to) Flush();
                        from = to;
                        if (run.Passing) continue;
                        var seen = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                        travelled += seen;
                        if (travelled < 90 || seen < 1) continue;
                        travelled = 0;
                        var ux = (float)((b.X - a.X) / seen); var uy = (float)((b.Y - a.Y) / seen);
                        var m = new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                        arrows.Add(new[] { new PointF(m.X + ux * 7, m.Y + uy * 7), new PointF(m.X - ux * 5 - uy * 5, m.Y - uy * 5 + ux * 5), new PointF(m.X - ux * 5 + uy * 5, m.Y - uy * 5 - ux * 5) });
                    }
                    Flush();
                }
                foreach (var a in arrows) g.FillPolygon(arrow, a);
            }
            using (var font = new Font("Segoe UI", 8f, FontStyle.Bold))
            using (var white = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
            using (var edge = new Pen(Color.Black))
            {
                void Mark(PointF at, Color colour, bool square, float r, string text)
                {
                    using (var fill = new SolidBrush(colour))
                        if (square) { g.FillRectangle(fill, at.X - r, at.Y - r, 2 * r, 2 * r); g.DrawRectangle(edge, at.X - r, at.Y - r, 2 * r, 2 * r); }
                        else { g.FillEllipse(fill, at.X - r, at.Y - r, 2 * r, 2 * r); g.DrawEllipse(edge, at.X - r, at.Y - r, 2 * r, 2 * r); }
                    if (text == null) return;
                    var size = g.MeasureString(text, font);
                    g.FillRectangle(white, at.X + r + 2, at.Y - size.Height / 2, size.Width, size.Height);
                    g.DrawString(text, font, Brushes.Black, at.X + r + 2, at.Y - size.Height / 2);
                }
                bool Seen(PointF at) => at.X > -50 && at.Y > -50 && at.X < surface.Canvas.Width + 50 && at.Y < surface.Canvas.Height + 50;
                for (var i = 0; i < path.Points.Count; i++)
                {
                    var p = path.Points[i];
                    if (p.Kind == TrainPath.PointKind.Switch && !p.Facing) continue;
                    var at = At(i);
                    if (!Seen(at)) continue;
                    switch (p.Kind)
                    {
                        case TrainPath.PointKind.Switch: Mark(at, p.Leg == p.MainLeg ? Color.FromArgb(60, 190, 60) : Color.FromArgb(255, 150, 0), false, surface.Scale < 0.03 ? 3 : 6, null); break;
                        case TrainPath.PointKind.Start: Mark(at, Color.FromArgb(0, 130, 40), true, 6, "Start"); break;
                        case TrainPath.PointKind.End: Mark(at, Color.FromArgb(210, 0, 0), true, 6, "End"); break;
                        case TrainPath.PointKind.Reverse: Mark(at, Color.FromArgb(130, 60, 220), true, 6, "Reverse"); break;
                        case TrainPath.PointKind.Wait: Mark(at, Color.FromArgb(60, 130, 255), true, 6, TrainPath.WaitText(p.Step.Wait)); break;
                    }
                }
            }
        }

        /// <summary>The part of a line in the window (with a margin); false = none.</summary>
        static bool Cut(PointF from, PointF to, int width, int height, out PointF a, out PointF b)
        {
            a = from; b = to;
            double t0 = 0, t1 = 1, dx = to.X - (double)from.X, dy = to.Y - (double)from.Y;
            bool Edge(double p, double q)
            {
                if (p == 0) return q >= 0;
                var r = q / p;
                if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }
            if (!Edge(-dx, from.X + 20) || !Edge(dx, width + 20 - from.X) || !Edge(-dy, from.Y + 20) || !Edge(dy, height + 20 - from.Y)) return false;
            if (t0 > 0) a = new PointF((float)(from.X + t0 * dx), (float)(from.Y + t0 * dy));
            if (t1 < 1) b = new PointF((float)(from.X + t1 * dx), (float)(from.Y + t1 * dy));
            return true;
        }
    }
}
