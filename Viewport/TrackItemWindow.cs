// ORE - Other Route Editor
// File: Viewport/TrackItemWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:38 UTC  Created (P4). "Track items / signal links" window for the focused item object (right-click menu):
//                         its track database items (id, kind, node, distance) with the editable name / value (platform
//                         station | platform | wait s, siding name, speed post value), Apply (one Undo step).
//                         For a signal: the links schematic of the selected head, walked from its place the way trains
//                         run (SignalWalk), one box per run between junctions, main routes drawn bold, stopping at the next
//                         facing signal or the link search distance (Settings > Items). Clicking a box that leaves a junction
//                         links the head to that junction route (TrSignalDir junction 1 route 0); the linked
//                         box is green. Auto-link head 0 (main route at the first facing junction), Unlink, Primary head only /
//                         All heads (the signal is rebuilt at the same place, one Undo step).
//   2026-12-19 22:26 UTC  User: signal links schematic walked behind the signal. Open Rails reads SignalItem direction 0 as protecting
//                         trains running in the node's direction (Signals.cs: traveller = 1 - Direction; direction 1 measured
//                         from the node end); ORE had it the other way round. Now TdbModel.SignalProtectsForward.
//   2026-12-20 00:50 UTC  User: Head column (head number, sigcfg sub-object matrix and description; primary marked); the Link
//                         column names the node beyond the junction ("J24 route 1 -> node 57"). Primary head only / All
//                         heads turn heads on / off in place (ObjectSelection.SetSignalHeads) instead of rebuilding the
//                         signal. Clicking a head row boxes that sub-object in the 3D view. Schematic drawn bottom to top:
//                         the signal's track at the bottom, the main route straight up from its switch, left-diverging
//                         routes to the left and right-diverging to the right (straightest when no main route; opposite
//                         sides when the turn can't be told), square boxes named by their first track node, square
//                         connectors. Click a box = choose that path (dashed green line in the 3D view from the signal to
//                         where protection ends); double-click or "Link head to path" = link the selected head to it.
//   2026-12-20 09:05 UTC  User (checked against ORTS, which reads only JN_LINK links): a signal lists every
//                         sigcfg.dat sub-object with an On tick (greyed when not optional); only junction heads show a
//                         link. Ticking calls ObjectSelection.SetSignalSubObjects.
//   2026-12-20 13:11 UTC  User: Primary head only / All heads buttons removed (the On ticks do it).

//   2026-12-20 14:17 UTC  User: the 3D view also shows the other heads' linked paths (yellow narrow dashes + End marker).
//   2026-12-20 18:35 UTC  User: schematic packed tightly left to right (row-by-row contours, no blank columns); a side branch
//                         slides in until it would touch a box or connector on a row it shares.
//   2026-12-22 19:58 UTC  Platform value: station | platform | wait (s) | passengers.
//   2026-12-22 20:15 UTC  Tip: the platform value also takes the number of passengers.
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-30 18:11 UTC  A close of this window is told to EditorLayout, so that a second click does not close ORE.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using ORE.TrackDb;
using MstsSignalShape = Orts.Formats.Msts.SignalShape;

namespace ORE
{
    class TrackItemWindow : Form
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly Viewer Viewer;
        readonly Form GameForm;
        readonly Label Header;
        readonly DataGridView Grid;
        readonly SchematicPanel Schematic;
        readonly Label Status;
        readonly Button ApplyButton, LinkButton, AutoLinkButton, UnlinkButton;
        readonly Timer Poll;
        EditorObject ShownObject;
        int ShownTdbVersion = -1;
        bool ShownOnce;
        List<(int Db, int Id)> Ids = new List<(int, int)>();
        /// <summary>Per grid row: the signal sub-object (matrix name) of a head row, or null.</summary>
        readonly List<string> RowMatrix = new List<string>();
        /// <summary>Per grid row of a signal: its sigcfg sub-object index (-1 for other objects).</summary>
        readonly List<int> RowSub = new List<int>();
        /// <summary>The walk for the selected head and the run chosen in the schematic.</summary>
        WalkRun Walked;
        int WalkedHead = -1, WalkedVersion = -1;
        internal WalkRun SelectedRun;

        public TrackItemWindow(Viewer viewer, Form gameForm)
        {
            Viewer = viewer;
            GameForm = gameForm;
            Text = "Track items / signal links";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(820, 640);
            MinimumSize = new Size(520, 400);

            Header = new Label { Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0) };
            Grid = new DataGridView
            {
                Dock = DockStyle.Top,
                Height = 160,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            Grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "On", HeaderText = "On", Width = 34, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            Grid.Columns.Add("Head", "Sub-object (sigcfg.dat)");
            Grid.Columns.Add("Id", "Item id");
            Grid.Columns.Add("Kind", "Item");
            Grid.Columns.Add("Node", "Node");
            Grid.Columns.Add("Along", "Distance (m)");
            Grid.Columns.Add("Value", "Name / value");
            Grid.Columns.Add("Link", "Signal link");
            foreach (DataGridViewColumn c in Grid.Columns) c.ReadOnly = c.Name != "Value" && c.Name != "On";
            Grid.CellContentClick += (s, e) => { if (e.RowIndex >= 0 && Grid.Columns[e.ColumnIndex].Name == "On") ToggleSubObject(e.RowIndex); };
            Grid.Columns["Head"].FillWeight = 190;
            Grid.Columns["Value"].FillWeight = 150;
            Grid.Columns["Link"].FillWeight = 170;
            Grid.SelectionChanged += (s, e) => HeadChanged();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(2) };
            ApplyButton = new Button { Text = "Apply", AutoSize = true };
            LinkButton = new Button { Text = "Link head to path", AutoSize = true };
            AutoLinkButton = new Button { Text = "Auto-link head 0", AutoSize = true };
            UnlinkButton = new Button { Text = "Unlink head", AutoSize = true };
            var close = new Button { Text = "Close", AutoSize = true };
            buttons.Controls.AddRange(new Control[] { ApplyButton, LinkButton, AutoLinkButton, UnlinkButton, close });
            var tips = new ToolTip();
            tips.SetToolTip(ApplyButton, "Write the typed names / values to the track database (one Undo step; saved with Ctrl+S). Platform: station | platform | wait seconds | passengers");
            tips.SetToolTip(LinkButton, "Link the selected head to the path chosen in the schematic (or double-click a box)");
            tips.SetToolTip(AutoLinkButton, "Link head 0 to the main route at the first facing junction ahead");
            tips.SetToolTip(UnlinkButton, "Remove the selected head's junction link");
            ApplyButton.Click += (s, e) => ApplyValues();
            LinkButton.Click += (s, e) => LinkSelectedRun();
            AutoLinkButton.Click += (s, e) => AutoLink();
            UnlinkButton.Click += (s, e) => SetLink(null, 0);
            close.Click += (s, e) => Hide();

            Status = new Label { Dock = DockStyle.Bottom, Height = 22, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0) };
            Schematic = new SchematicPanel(this) { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };

            Controls.Add(Schematic);
            Controls.Add(buttons);
            Controls.Add(Grid);
            Controls.Add(Header);
            Controls.Add(Status);

            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); EditorLayout.WindowClosed(); }
            };
            VisibleChanged += (s, e) => { if (!Visible) ClearHighlights(); };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Hide(); } };
            Poll = new Timer { Interval = 600 };
            Poll.Tick += (s, e) => { if (Visible) RefreshIfChanged(); };
            Poll.Start();
        }

        public void ShowNear()
        {
            if (!ShownOnce)
            {
                var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
                Location = new Point(Math.Max(area.Left, area.Right - Width - 12), area.Top + 60);
                ShownOnce = true;
            }
            if (!Visible) Show(GameForm);
            Activate();
            ShownObject = null;
            RefreshIfChanged();
        }

        static void ClearHighlights()
        {
            ObjectSelection.SetHighlightPath(null);
            ObjectSelection.SetHighlightSubObject(null, null);
        }

        EditorObject FocusedObject()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null) return null;
            lock (selection.Lock) return selection.Focus;
        }

        void RefreshIfChanged()
        {
            var focus = FocusedObject();
            if (Grid.IsCurrentCellInEditMode) return;
            if (ReferenceEquals(focus, ShownObject) && ShownTdbVersion == TdbSession.Version) return;
            ShownObject = focus;
            ShownTdbVersion = TdbSession.Version;
            Fill();
        }

        StfBlock ItemAt(int db, int id)
        {
            var model = ObjectSelection.ModelOf(db);
            return model != null && id >= 0 && id < model.Items.Count ? model.Items[id] : null;
        }

        static bool IsSignalItem(StfBlock item) => item != null && item.Name.Equals("SignalItem", StringComparison.OrdinalIgnoreCase);

        void Fill()
        {
            var keep = Grid.CurrentRow?.Index ?? 0;
            Grid.Rows.Clear();
            RowMatrix.Clear();
            RowSub.Clear();
            Walked = null;
            WalkedHead = -1;
            Ids = ShownObject != null && ObjectSelection.IsItemObject(ShownObject) ? ObjectSelection.ItemIdsOf(ShownObject) : new List<(int, int)>();
            var signal = ShownObject?.Source as SignalObj;
            LinkButton.Enabled = AutoLinkButton.Enabled = UnlinkButton.Enabled = signal != null;
            if (ShownObject == null || Ids.Count == 0)
            {
                Header.Text = ShownObject == null ? "Select a track item object (signal, speed post, platform, siding, car spawner...)" : ShownObject.Kind + " has no track items";
                ApplyButton.Enabled = false;
                ClearHighlights();
                Schematic.Invalidate();
                return;
            }
            Header.Text = ShownObject.Kind + "  " + (ShownObject.Source.FileName ?? "") + "  (UiD " + ShownObject.Source.UID + ")";
            ApplyButton.Enabled = TdbSession.Ready;
            // Signal heads: the units in .w order, named from sigcfg.dat.
            MstsSignalShape shape = signal != null ? TrackItemLibrary.ShapeFor(signal.FileName) : null;
            Grid.Columns["On"].Visible = signal != null && shape != null;
            Grid.Columns["Value"].Visible = signal == null;
            if (signal != null && shape != null)
            {
                FillSignal(signal, shape, keep);
                return;
            }
            var units = signal != null ? SignalUnitsHelper.Read(signal) : new (int Sub, uint Item)[0];
            var firstJunctionSub = -1;
            if (shape != null)
                foreach (var u in units.OrderBy(u => u.Sub))
                    if (u.Sub < shape.SignalSubObjs.Count && shape.SignalSubObjs[u.Sub].JunctionLink) { firstJunctionSub = u.Sub; break; }
            var headNumber = 0;
            for (var r = 0; r < Ids.Count; r++)
            {
                var (db, id) = Ids[r];
                var item = ItemAt(db, id);
                var model = ObjectSelection.ModelOf(db);
                var node = model != null && item != null ? TdbItems.NodeOf(model, id) : null;
                string headText = "", matrix = null;
                if (signal != null && r < units.Length)
                {
                    var sub = units[r].Sub;
                    var so = shape != null && sub < shape.SignalSubObjs.Count ? shape.SignalSubObjs[sub] : null;
                    matrix = so?.MatrixName;
                    headText = "Head " + headNumber + ": " + (so == null ? "sub-object " + sub : so.MatrixName + (string.IsNullOrEmpty(so.Description) ? "" : " (" + so.Description + ")"))
                        + (sub == firstJunctionSub ? "  [primary]" : "") + (so != null && so.BackFacing ? "  [back]" : "");
                    headNumber++;
                }
                var link = IsSignalItem(item) ? TdbItems.SignalLink(item) : null;
                string linkText;
                if (!IsSignalItem(item)) linkText = "";
                else if (!TdbItems.IsJunctionLink(item)) linkText = "(not a junction head)";
                else if (link == null) linkText = "NOT LINKED";
                else
                {
                    var j = model?.Node(link.Value.Junction);
                    var beyond = j != null && j.Pins.Count > 1 + link.Value.Route ? j.Pins[1 + link.Value.Route].Link : -1;
                    linkText = "J" + link.Value.Junction + " route " + link.Value.Route + (beyond >= 0 ? " -> node " + beyond : " -> (no such route)");
                }
                var row = Grid.Rows.Add(
                    false,
                    headText,
                    (db == 1 ? "rdb " : "") + id,
                    item == null ? "(missing)" : item.Name + (IsSignalItem(item) ? " " + TdbItems.SignalType(item) : ""),
                    node == null ? "(none)" : node.Id.ToString(Inv),
                    item == null ? "" : TdbModel.ItemDistance(item).ToString("0.00", Inv),
                    ValueText(item),
                    linkText);
                RowMatrix.Add(matrix);
                RowSub.Add(-1);
                Grid.Rows[row].Cells["Value"].ReadOnly = item == null || !Editable(item);
                if (linkText == "NOT LINKED" || linkText.EndsWith("(no such route)")) Grid.Rows[row].Cells["Link"].Style.ForeColor = Color.Red;
            }
            if (Grid.Rows.Count > 0)
            {
                var r = Math.Min(Math.Max(0, keep), Grid.Rows.Count - 1);
                Grid.CurrentCell = Grid.Rows[r].Cells[0];
            }
            Status.Text = signal != null ? "Click a box to see that path in the 3D view (dashed green); double-click or \"Link head to path\" links the selected head to it" : "";
            HeadChanged();
        }

        /// <summary>A signal: one row per sigcfg.dat sub-object. "On" = SignalSubObj bit (greyed when
        /// the sub-object is not optional); heads show their item, node, distance and, for junction heads, the link.</summary>
        void FillSignal(SignalObj signal, MstsSignalShape shape, int keep)
        {
            var units = SignalUnitsHelper.Read(signal);
            var subs = shape.SignalSubObjs;
            var firstJunctionSub = units.Where(u => u.Sub < subs.Count && subs[u.Sub].JunctionLink).Select(u => u.Sub).DefaultIfEmpty(-1).Min();
            var tdb = TdbSession.Tdb;
            Ids = new List<(int, int)>();
            var headNumber = 0;
            for (var i = 0; i < subs.Count && i < 32; i++)
            {
                var so = subs[i];
                var on = (signal.SignalSubObj >> i & 1) == 1;
                var unit = units.FirstOrDefault(u => u.Sub == i);
                var hasItem = so.SignalSubType == 1 && units.Any(u => u.Sub == i);
                var id = hasItem ? (int)unit.Item : -1;
                var item = hasItem ? ItemAt(0, id) : null;
                var node = item != null && tdb != null ? TdbItems.NodeOf(tdb, id) : null;
                var type = so.SignalSubType >= 0 && so.SignalSubType < MstsSignalShape.SignalSubObj.SignalSubTypes.Count ? MstsSignalShape.SignalSubObj.SignalSubTypes[so.SignalSubType] : "?";
                var text = i + ": " + so.MatrixName + (string.IsNullOrEmpty(so.Description) ? "" : " (" + so.Description + ")") + "  " + type
                    + (so.SignalSubType == 1 && hasItem ? "  head " + headNumber++ : "")
                    + (i == firstJunctionSub ? "  [primary]" : "") + (so.BackFacing ? "  [back]" : "") + (so.Optional ? "" : "  [fixed]");
                string linkText = "";
                if (so.SignalSubType == 1 && so.JunctionLink)
                {
                    var link = item != null ? TdbItems.SignalLink(item) : null;
                    if (item == null) linkText = on ? "(no item)" : "";
                    else if (link == null) linkText = "NOT LINKED";
                    else
                    {
                        var j = tdb?.Node(link.Value.Junction);
                        var beyond = j != null && j.Pins.Count > 1 + link.Value.Route ? j.Pins[1 + link.Value.Route].Link : -1;
                        linkText = "J" + link.Value.Junction + " route " + link.Value.Route + (beyond >= 0 ? " -> node " + beyond : " -> (no such route)");
                    }
                }
                var row = Grid.Rows.Add(on, text, id >= 0 ? id.ToString(Inv) : "", item == null ? "" : item.Name + " " + TdbItems.SignalType(item),
                    node == null ? "" : node.Id.ToString(Inv), item == null ? "" : TdbModel.ItemDistance(item).ToString("0.00", Inv), "", linkText);
                Grid.Rows[row].Cells["On"].ReadOnly = !so.Optional;
                if (!so.Optional) Grid.Rows[row].Cells["On"].Style.ForeColor = Color.Gray;
                if (!on) Grid.Rows[row].DefaultCellStyle.ForeColor = Color.Gray;
                if (linkText == "NOT LINKED" || linkText.EndsWith("(no such route)")) Grid.Rows[row].Cells["Link"].Style.ForeColor = Color.Red;
                Ids.Add((0, id));
                RowMatrix.Add(so.MatrixName);
                RowSub.Add(i);
            }
            if (Grid.Rows.Count > 0)
            {
                // Start on the primary head.
                var r = keep > 0 ? Math.Min(keep, Grid.Rows.Count - 1) : Math.Max(0, RowSub.IndexOf(firstJunctionSub));
                Grid.CurrentCell = Grid.Rows[r].Cells["Head"];
            }
            Status.Text = "Tick On to turn a sub-object on or off (greyed = not optional in sigcfg.dat). Only junction heads (JN_LINK) are linked: click a box, then double-click or \"Link head to path\"";
            HeadChanged();
        }

        void ToggleSubObject(int row)
        {
            if (!(ShownObject?.Source is SignalObj signal) || row < 0 || row >= RowSub.Count || RowSub[row] < 0) return;
            Grid.EndEdit();
            var sub = RowSub[row];
            if (Grid.Rows[row].Cells["On"].ReadOnly) { Status.Text = "This sub-object is not optional in sigcfg.dat"; return; }
            var target = signal.SignalSubObj ^ (1u << sub);
            var problem = Viewer.EditorSelection?.SetSignalSubObjects(ShownObject, target, ((target >> sub & 1) == 1 ? "signal: turn on " : "signal: turn off ") + RowMatrix[row]) ?? "no selection";
            Status.Text = problem == null ? "Changed (Undo brings it back; Ctrl+S saves; new heads light up after Ctrl+S)" : "Not changed: " + problem;
            ShownObject = null;
            BeginInvoke(new Action(RefreshIfChanged));
        }

        /// <summary>The selected head changed (or the database did): new walk, default path = the head's link.</summary>
        void HeadChanged()
        {
            var r = Grid.CurrentRow?.Index ?? -1;
            ObjectSelection.SetHighlightSubObject(r >= 0 && r < RowMatrix.Count && RowMatrix[r] != null ? ShownObject : null, r >= 0 && r < RowMatrix.Count ? RowMatrix[r] : null);
            var head = SelectedHead();
            if (head == null)
            {
                Walked = null;
                SelectedRun = null;
                ObjectSelection.SetHighlightPath(null);
                Schematic.Invalidate();
                return;
            }
            if (Walked == null || WalkedHead != head.Value.Id || WalkedVersion != TdbSession.Version)
            {
                Walked = Walk(head.Value.Id, out var link);
                WalkedHead = head.Value.Id;
                WalkedVersion = TdbSession.Version;
                SelectedRun = Walked == null || link == null ? null
                    : SignalWalk.All(Walked).FirstOrDefault(w => w.Parent != null && w.FromJunction == link.Value.Junction && w.Route == link.Value.Route);
                ShowSelectedPath();
            }
            Schematic.Invalidate();
        }

        static bool Editable(StfBlock item)
        {
            switch (item.Name.ToLowerInvariant())
            {
                case "platformitem": case "sidingitem": case "speedpostitem": return true;
                default: return false;
            }
        }

        static string ValueText(StfBlock item)
        {
            if (item == null) return "";
            switch (item.Name.ToLowerInvariant())
            {
                case "platformitem":
                    return TdbItems.Text(item, "Station") + " | " + TdbItems.Text(item, "PlatformName") + " | " + TdbItems.Text(item, "PlatformMinWaitingTime") + " | " + TdbItems.Text(item, "PlatformNumPassengersWaiting");
                case "sidingitem":
                    return TdbItems.Text(item, "SidingName");
                case "speedpostitem":
                    var v = TdbItems.PostValue(item);
                    return float.IsNaN(v) ? "" : v.ToString("0.##", Inv);
                default:
                    return "";
            }
        }

        void Done(IEditAction action, string message)
        {
            if (action != null) EditHistory.Done(action);
            Status.Text = action != null ? message : "No change";
            ShownObject = null;
            RefreshIfChanged();
        }

        void ApplyValues()
        {
            Grid.EndEdit();
            var rows = new List<(int Db, int Id, string Value)>();
            for (var i = 0; i < Grid.Rows.Count && i < Ids.Count; i++)
                rows.Add((Ids[i].Db, Ids[i].Id, Convert.ToString(Grid.Rows[i].Cells["Value"].Value) ?? ""));
            string problem = null;
            var u = TdbSession.EditNow("edit track items", (tdb, rdb) =>
            {
                var changed = false;
                foreach (var (db, id, value) in rows)
                {
                    var model = db == 1 ? rdb : tdb;
                    var item = model != null && id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                    if (item == null || !Editable(item) || value == ValueText(item)) continue;
                    switch (item.Name.ToLowerInvariant())
                    {
                        case "platformitem":
                        {
                            var parts = value.Split('|').Select(p => p.Trim()).ToList();
                            TdbItems.SetText(item, "Station", parts.Count > 0 ? parts[0] : "", true);
                            if (parts.Count > 1) TdbItems.SetText(item, "PlatformName", parts[1], true);
                            if (parts.Count > 2)
                            {
                                if (int.TryParse(parts[2], NumberStyles.Integer, Inv, out var wait) && wait >= 0) TdbItems.SetText(item, "PlatformMinWaitingTime", wait.ToString(Inv), false);
                                else problem = "wait time must be whole seconds";
                            }
                            if (parts.Count > 3)
                            {
                                if (int.TryParse(parts[3], NumberStyles.Integer, Inv, out var people) && people >= 0) TdbItems.SetText(item, "PlatformNumPassengersWaiting", people.ToString(Inv), false);
                                else problem = "passengers must be a whole number";
                            }
                            break;
                        }
                        case "sidingitem":
                            TdbItems.SetText(item, "SidingName", value.Trim(), true);
                            break;
                        case "speedpostitem":
                            if (float.TryParse(value.Trim(), NumberStyles.Float, Inv, out var f)) TdbItems.SetPostValue(item, f);
                            else { problem = "speed post value must be a number"; continue; }
                            break;
                    }
                    model.Dirty = true;
                    changed = true;
                }
                return changed;
            });
            Done(u, problem ?? "Track items changed (Ctrl+S saves)");
            if (problem != null) Status.Text = problem;
        }

        (int Db, int Id)? SelectedHead()
        {
            var r = Grid.CurrentRow?.Index ?? -1;
            if (r < 0 || r >= Ids.Count) r = 0;
            if (r >= Ids.Count || Ids[r].Id < 0) return null;
            var item = ItemAt(Ids[r].Db, Ids[r].Id);
            if (!IsSignalItem(item)) return null;
            return Ids[r];
        }

        internal void SetLink(int? junction, int route)
        {
            var head = SelectedHead();
            if (head == null) { Status.Text = "Select a signal head row first"; return; }
            var u = TdbSession.EditNow(junction == null ? "unlink signal head" : "link signal head", (tdb, rdb) =>
            {
                var item = tdb != null && head.Value.Id < tdb.Items.Count ? tdb.Items[head.Value.Id] : null;
                if (item == null) return false;
                var before = TdbItems.SignalLink(item);
                if (before.HasValue == junction.HasValue && (!junction.HasValue || before.Value.Junction == junction.Value && before.Value.Route == route)) return false;
                TdbItems.SetSignalLink(item, junction, route);
                tdb.Dirty = true;
                return true;
            });
            Done(u, junction == null ? "Head unlinked" : "Head linked to junction " + junction + " route " + route);
        }

        internal void LinkSelectedRun()
        {
            var run = SelectedRun;
            if (run == null || run.Parent == null) { Status.Text = "Click a box that leaves a junction first"; return; }
            SetLink(run.FromJunction, run.Route);
        }

        void AutoLink()
        {
            var obj = ShownObject;
            if (!(obj?.Source is SignalObj)) return;
            var u = TdbSession.EditNow("auto-link signal head 0", (tdb, rdb) =>
            {
                var before = string.Join(";", ObjectSelection.ItemIdsOf(obj).Select(i => tdb.Items.ElementAtOrDefault(i.Id)).Select(i => TdbItems.SignalLink(i)?.ToString() ?? "-"));
                ObjectSelection.RelinkHead0(tdb, obj);
                var after = string.Join(";", ObjectSelection.ItemIdsOf(obj).Select(i => tdb.Items.ElementAtOrDefault(i.Id)).Select(i => TdbItems.SignalLink(i)?.ToString() ?? "-"));
                if (before == after) return false;
                tdb.Dirty = true;
                return true;
            });
            Done(u, "Head 0 linked to the main route at the first facing junction");
        }

        // ------------------------------------------------------------------ walk and path

        WalkRun Walk(int headId, out (int Junction, int Route)? link)
        {
            link = null;
            var catalog = TdbSession.Catalog;
            var tdb = TdbSession.Tdb;
            if (catalog == null || tdb == null || headId < 0 || headId >= tdb.Items.Count) return null;
            var item = tdb.Items[headId];
            var node = TdbItems.NodeOf(tdb, headId);
            if (node == null) return null;
            link = TdbItems.SignalLink(item);
            var ignore = Ids.Where(i => i.Db == 0 && i.Id >= 0).Select(i => i.Id).ToList();
            try
            {
                return SignalWalk.Walk(tdb, catalog, node.Id, TdbModel.ItemDistance(item), TdbModel.SignalProtectsForward(item), ItemSettings.SignalLinkSearch, ignore);
            }
            catch (Exception error)
            {
                Status.Text = "Schematic failed: " + error.Message;
                return null;
            }
        }

        internal WalkRun CurrentWalk() => Walked;

        internal void SelectRun(WalkRun run)
        {
            SelectedRun = run;
            ShowSelectedPath();
            Schematic.Invalidate();
            if (run != null)
                Status.Text = run.Parent == null
                    ? string.Format(Inv, "Signal's own track: {0} to {1}", ORE.Units.Length(run.Length, 0), EndText(run))
                    : string.Format(Inv, "Path J{0} route {1}: protection ends {2} from the signal at {3}", run.FromJunction, run.Route, ORE.Units.Length(run.StartDistance + run.Length, 0), EndText(run));
        }

        internal static string EndText(WalkRun run) =>
            run.StopReason == "signal" ? "signal item " + run.StopSignalItem
            : run.StopReason == "junction" || run.Children.Count > 0 ? "junction " + run.ToJunction
            : run.StopReason == "limit" ? "search limit" : run.StopReason;

        /// <summary>The dashed 3D line: from the signal along every run down to the chosen one, to where it ends.</summary>
        void ShowSelectedPath()
        {
            var run = SelectedRun;
            var tdb = TdbSession.Tdb;
            var catalog = TdbSession.Catalog;
            var head = SelectedHead();
            if (run == null || tdb == null || catalog == null || head == null) { ObjectSelection.SetHighlightPath(null); return; }
            var startAlong = TdbModel.ItemDistance(tdb.Items[head.Value.Id]);
            var points = PathPoints(run, startAlong, tdb, catalog);
            // The other heads of this signal: their linked paths in yellow (user).
            var others = new List<List<TrackPose>>();
            foreach (var (db, id) in Ids)
            {
                if (db != 0 || id == head.Value.Id || id < 0 || id >= tdb.Items.Count || tdb.Items[id] == null) continue;
                var link = TdbItems.SignalLink(tdb.Items[id]);
                if (link == null || Walked == null) continue;
                var linked = FindRun(Walked, link.Value.Junction, link.Value.Route);
                if (linked == null || linked == run) continue;
                var other = PathPoints(linked, startAlong, tdb, catalog);
                if (other.Count > 1) others.Add(other);
            }
            ObjectSelection.SetHighlightPath(points.Count > 1 ? points : null, others);
        }

        static WalkRun FindRun(WalkRun run, int junction, int route)
        {
            if (run.Parent != null && run.FromJunction == junction && run.Route == route) return run;
            foreach (var child in run.Children)
            {
                var found = FindRun(child, junction, route);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Points from the signal along every run down to run, to where it ends.</summary>
        static List<TrackPose> PathPoints(WalkRun run, float startAlong, TdbModel tdb, TsectionCatalog catalog)
        {
            var chain = new List<WalkRun>();
            for (var r = run; r != null; r = r.Parent) chain.Insert(0, r);
            var points = new List<TrackPose>();
            foreach (var r in chain)
            {
                var left = r.Length;
                var firstNode = true;
                foreach (var (nodeId, forward) in r.Nodes)
                {
                    var node = tdb.Node(nodeId);
                    if (node == null || left <= 0) break;
                    var path = new NodePath(node, catalog);
                    var from = 0f;
                    if (r.Parent == null && firstNode)
                    {
                        var a = Math.Max(0, Math.Min(startAlong, path.Length));
                        from = forward ? a : path.Length - a;
                    }
                    var to = Math.Min(path.Length, from + left);
                    for (var d = from; d < to; d += 4f) points.Add(path.AtTravelled(d, forward));
                    points.Add(path.AtTravelled(to, forward));
                    left -= to - from;
                    firstNode = false;
                }
            }
            return points;
        }

        // ------------------------------------------------------------------ schematic (bottom to top)

        sealed class SchematicPanel : Panel
        {
            readonly TrackItemWindow Owner;
            readonly List<(Rectangle Box, WalkRun Run)> Boxes = new List<(Rectangle, WalkRun)>();
            const int W = 112, H = 84, GapX = 12, GapY = 28;   // user: compact (was gaps 22 / 40)

            public SchematicPanel(TrackItemWindow owner)
            {
                Owner = owner;
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            /// <summary>Children of a run split into the main one (straight up), left ones and right ones.</summary>
            static (WalkRun Main, List<WalkRun> Left, List<WalkRun> Right) Split(WalkRun run)
            {
                var children = run.Children;
                if (children.Count == 0) return (null, new List<WalkRun>(), new List<WalkRun>());
                var main = children.FirstOrDefault(c => c.IsMain) ?? children.OrderBy(c => Math.Abs(c.Turn)).First();
                var left = new List<WalkRun>();
                var right = new List<WalkRun>();
                var unknown = new List<WalkRun>();
                foreach (var c in children.Where(c => c != main))
                {
                    if (c.Turn < -0.01f) left.Add(c);
                    else if (c.Turn > 0.01f) right.Add(c);
                    else unknown.Add(c);
                }
                foreach (var c in unknown) (left.Count <= right.Count ? left : right).Add(c);
                // Nearest to the main route first.
                left = left.OrderBy(c => Math.Abs(c.Turn)).ToList();
                right = right.OrderBy(c => Math.Abs(c.Turn)).ToList();
                return (main, left, right);
            }

            // User: pack the tree tightly left to right. Each subtree keeps a row-by-row contour (box rows 2*depth, the
            // connector gap above a node's row 2*depth+1); a side branch slides toward the main route until it would touch
            // something on a row it shares, with no blank column kept.
            readonly Dictionary<WalkRun, int> Offset = new Dictionary<WalkRun, int>();
            readonly Dictionary<WalkRun, int> Column = new Dictionary<WalkRun, int>();

            static void Merge(Dictionary<int, (int Min, int Max)> into, Dictionary<int, (int Min, int Max)> part, int offset)
            {
                foreach (var row in part)
                    Add(into, row.Key, row.Value.Min + offset, row.Value.Max + offset);
            }

            static void Add(Dictionary<int, (int Min, int Max)> into, int row, int min, int max)
            {
                into[row] = into.TryGetValue(row, out var known) ? (Math.Min(known.Min, min), Math.Max(known.Max, max)) : (min, max);
            }

            Dictionary<int, (int Min, int Max)> Layout(WalkRun run)
            {
                var (main, left, right) = Split(run);
                var contour = new Dictionary<int, (int Min, int Max)>();
                Add(contour, 2 * run.Depth, 0, 0);
                if (main == null) return contour;
                var lo = 0;
                var hi = 0;
                Offset[main] = 0;
                Merge(contour, Layout(main), 0);
                foreach (var c in left)
                {
                    var k = Layout(c);
                    var o = -1;
                    foreach (var row in k)
                        if (contour.TryGetValue(row.Key, out var have)) o = Math.Min(o, have.Min - 1 - row.Value.Max);
                    Offset[c] = o;
                    Merge(contour, k, o);
                    lo = Math.Min(lo, o);
                }
                foreach (var c in right)
                {
                    var k = Layout(c);
                    var o = 1;
                    foreach (var row in k)
                        if (contour.TryGetValue(row.Key, out var have)) o = Math.Max(o, have.Max + 1 - row.Value.Min);
                    Offset[c] = o;
                    Merge(contour, k, o);
                    hi = Math.Max(hi, o);
                }
                Add(contour, 2 * run.Depth + 1, lo, hi);
                return contour;
            }

            void Place(WalkRun run, int column)
            {
                Column[run] = column;
                foreach (var c in run.Children)
                    if (Offset.TryGetValue(c, out var o)) Place(c, column + o);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Boxes.Clear();
                Offset.Clear();
                Column.Clear();
                var g = e.Graphics;
                g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
                var root = Owner.CurrentWalk();
                if (root == null)
                {
                    g.DrawString("Select a signal head row (it must be on a track node).", Font, Brushes.Gray, 8, 8);
                    return;
                }
                var tdb = TdbSession.Tdb;
                var headRow = Owner.SelectedHead();
                var link = headRow != null && tdb != null && headRow.Value.Id < tdb.Items.Count ? TdbItems.SignalLink(tdb.Items[headRow.Value.Id]) : null;
                Layout(root);
                Place(root, 0);
                var all = SignalWalk.All(root).ToList();
                var maxDepth = all.Max(r => r.Depth);
                var originX = 10 - Column.Values.DefaultIfEmpty(0).Min() * (W + GapX);
                Rectangle RectOf(WalkRun r) => new Rectangle(originX + Column[r] * (W + GapX), 10 + (maxDepth - r.Depth) * (H + GapY), W, H);
                var selected = Owner.SelectedRun;
                var onSelected = new HashSet<WalkRun>();
                for (var r = selected; r != null; r = r.Parent) onSelected.Add(r);
                using (var normal = new Pen(Color.DimGray, 1f))
                using (var main = new Pen(Color.Black, 2.5f))
                using (var chosen = new Pen(Color.FromArgb(0, 150, 40), 3f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                using (var bold = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold))
                using (var small = new Font(Font.FontFamily, Font.Size - 0.5f))
                {
                    // Connectors first: parent top centre up, across, up into the child's bottom centre.
                    foreach (var r in all.Where(r => r.Parent != null))
                    {
                        var p = RectOf(r.Parent);
                        var c = RectOf(r);
                        var pen = onSelected.Contains(r) ? chosen : r.IsMain ? main : normal;
                        var x0 = p.Left + W / 2; var y0 = p.Top;
                        var x1 = c.Left + W / 2; var y1 = c.Bottom;
                        var ym = y0 - GapY / 2;
                        g.DrawLines(pen, new[] { new Point(x0, y0), new Point(x0, ym), new Point(x1, ym), new Point(x1, y1) });
                    }
                    foreach (var r in all)
                    {
                        var rect = RectOf(r);
                        Boxes.Add((rect, r));
                        var linked = r.Parent != null && link.HasValue && link.Value.Junction == r.FromJunction && link.Value.Route == r.Route;
                        var fillColor = linked ? Color.FromArgb(170, 235, 170) : r.Parent == null ? Color.FromArgb(225, 225, 250) : Color.FromArgb(248, 248, 248);
                        using (var fill = new SolidBrush(fillColor))
                            g.FillRectangle(fill, rect);
                        g.DrawRectangle(onSelected.Contains(r) ? chosen : r.IsMain ? main : normal, rect);
                        var firstNode = r.Nodes.Count > 0 ? r.Nodes[0].Node : -1;
                        var title = (r.Parent == null ? "Signal " : "") + "Node " + firstNode;
                        var turn = r.Parent == null ? "" : r.Turn > 0.01f ? " R" : r.Turn < -0.01f ? " L" : "";
                        var line2 = r.Parent == null ? "start" : "J" + r.FromJunction + " route " + r.Route + turn + (r.IsMain ? " main" : "");
                        var line3 = ORE.Units.Length(r.Length, 0) + " to";
                        var line4 = EndText(r);
                        g.DrawString(title, bold, Brushes.Black, new RectangleF(rect.Left + 3, rect.Top + 3, W - 6, 20));
                        g.DrawString(line2, Font, Brushes.Black, rect.Left + 3, rect.Top + 25);
                        g.DrawString(line3, small, Brushes.DimGray, rect.Left + 3, rect.Top + 44);
                        g.DrawString(line4, small, Brushes.DimGray, new RectangleF(rect.Left + 3, rect.Top + 60, W - 6, 20));
                    }
                    var rootRect = RectOf(root);
                    g.DrawString("trains run upwards", small, Brushes.Gray, rootRect.Left, rootRect.Bottom + 4);
                }
                var maxX = Boxes.Max(b => b.Box.Right);
                var maxY = Boxes.Max(b => b.Box.Bottom) + 24;
                AutoScrollMinSize = new Size(maxX + 16, maxY + 16);
            }

            WalkRun RunAt(Point client)
            {
                var p = new Point(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y);
                foreach (var (box, run) in Boxes)
                    if (box.Contains(p)) return run;
                return null;
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                var run = RunAt(e.Location);
                if (run != null) Owner.SelectRun(run);
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                base.OnMouseDoubleClick(e);
                var run = RunAt(e.Location);
                if (run == null) return;
                Owner.SelectRun(run);
                if (run.Parent == null) { Owner.Status.Text = "The first box is the signal's own track: double-click a box that leaves a junction"; return; }
                Owner.LinkSelectedRun();
            }
        }
    }
}
