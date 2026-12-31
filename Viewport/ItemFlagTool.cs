// ORE - Other Route Editor
// File: Viewport/ItemFlagTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 02:03 UTC  Created (user, 12-23: "trItems should be clickable to delete or obtain properties"). A click on an item flag
//                         selects the item's object when it has one (platform, siding, post, level crossing, hazard), so
//                         Properties, Track items and Delete work as for a click on the object. An item with no object
//                         (crossovers, left-over items) is selected itself: Properties opens the Track item window,
//                         Delete takes it out of the track database (a crossing: both items) as one Undo step.

//   2026-12-31 02:07 UTC  LiveItemFlags.Along: the track between two items in the working copy, for the platform and siding lines.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ORE.TrackDb;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using Ray = Microsoft.Xna.Framework.Ray;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    /// <summary>The flags of ORE's working track database, for drawing and picking.</summary>
    public static class LiveItemFlags
    {
        /// <summary>Null until the working copy is loaded.</summary>
        public static volatile List<ItemFlag> All;
        static int version = int.MinValue;

        /// <summary>The line of the track between two items of one node in the working copy, a point every 10 m; null when they are on two nodes.</summary>
        public static List<TrackPose> Along(int from, int to)
        {
            if (!System.Threading.Monitor.TryEnter(TdbSession.Lock, 20)) return null;
            try
            {
                var model = TdbSession.Tdb;
                var node = model?.AllNodes.FirstOrDefault(n => n.Kind == TdbNodeKind.Vector && n.ItemRefs.Contains(from) && n.ItemRefs.Contains(to));
                if (node == null) return null;
                var path = new NodePath(node, TdbSession.Catalog);
                float a = TdbModel.ItemDistance(ItemFlags.ItemOf(model, from)), b = TdbModel.ItemDistance(ItemFlags.ItemOf(model, to));
                var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(b - a) / 10));
                return Enumerable.Range(0, steps + 1).Select(i => path.At(a + (b - a) * i / steps)).ToList();
            }
            finally { System.Threading.Monitor.Exit(TdbSession.Lock); }
        }

        /// <summary>Takes the flags again when the database changed. Never waits: false while a rebuild holds it.</summary>
        public static bool Update()
        {
            var now = TdbSession.Version;
            if (now == version && All != null || !TdbSession.Ready) return true;
            if (!System.Threading.Monitor.TryEnter(TdbSession.Lock)) return false;
            try
            {
                All = TdbSession.Tdb == null ? null : ItemFlags.Of(TdbSession.Tdb);
                version = now;
                return true;
            }
            finally { System.Threading.Monitor.Exit(TdbSession.Lock); }
        }
    }

    public partial class ObjectSelection
    {
        const float FlagHalfWidthM = 0.8f, FlagLowM = 0.6f, FlagHighM = 3.2f;

        /// <summary>The item clicked at its flag when it has no object of its own, else null.</summary>
        public volatile ItemFlag FlagFocus;
        /// <summary>Distance to the nearest shape PickAll found, so a flag behind a building is not picked.</summary>
        float NearestShapeHit = float.MaxValue;

        /// <summary>The shown item flag under the pointer, or null.</summary>
        ItemFlag FlagUnder(Vector3 near, Vector3 far)
        {
            var flags = LiveItemFlags.All;
            var markers = Viewer.EditorTrackItems;
            if (flags == null || markers == null) return null;
            var camera = Viewer.Camera;
            var direction = Vector3.Normalize(far - near);
            var ray = new Ray(near, direction);
            var nearest = NearestShapeHit;
            ItemFlag best = null;
            foreach (var flag in flags)
            {
                if (Math.Abs(flag.Pose.TileX - camera.TileX) > 1 || Math.Abs(flag.Pose.TileZ - camera.TileZ) > 1) continue;
                var kind = TrackItemMarkers.KindOf(flag.Kind);
                if (kind == 0 || !markers.Shows(kind)) continue;
                var c = new Vector3(flag.Pose.P.X + (flag.Pose.TileX - camera.TileX) * 2048, flag.Pose.P.Y, -(flag.Pose.P.Z + (flag.Pose.TileZ - camera.TileZ) * 2048));
                var hit = ray.Intersects(new XnaBox(c + new Vector3(-FlagHalfWidthM, FlagLowM, -FlagHalfWidthM), c + new Vector3(FlagHalfWidthM, FlagHighM, FlagHalfWidthM)));
                if (hit.HasValue && hit.Value < nearest) { nearest = hit.Value; best = flag; }
            }
            return best;
        }

        /// <summary>The .w object an item belongs to, on the item's tile or one beside it.</summary>
        EditorObject OwnerOf(ItemFlag flag)
        {
            if (flag.IsCrossover) return null;
            return ObjectsAround(flag.Pose.TileX, flag.Pose.TileZ).FirstOrDefault(o => IsItemObject(o) && ItemIdsOf(o).Any(i => i.Db == 0 && flag.Ids.Contains(i.Id)));
        }

        /// <summary>UI thread: delete the clicked item (a crossing: both). Returns a line for the user.</summary>
        public string DeleteFlagFocus()
        {
            var flag = FlagFocus;
            if (flag == null) return null;
            if (!TdbSession.Ready) return "The track database is still loading";
            var step = TdbSession.EditNow("delete track item " + flag.Label, (tdb, rdb) =>
            {
                var n = 0;
                // Only what was clicked: a rebuild may have used the id for something else since.
                foreach (var id in flag.Ids)
                    if (string.Equals(ItemFlags.ItemOf(tdb, id)?.Name, flag.Kind, StringComparison.OrdinalIgnoreCase) && tdb.DeleteItem(id)) n++;
                return n > 0;
            });
            FlagFocus = null;
            lock (Lock) Version++;
            if (step == null) return "Item " + flag.Label + " is not in the track database any more";
            EditHistory.Done(step);
            return "Deleted " + ItemFlags.KindName(flag.Kind).ToLowerInvariant() + " " + flag.Label + ". Undo brings it back; Ctrl+S saves"
                + (flag.IsCrossover ? ". If the tracks really cross, a rebuild there makes it again" : "");
        }
    }
}

namespace ORE
{
    using Orts.Viewer3D;

    /// <summary>Properties of a track item that has no object.</summary>
    public sealed class ItemFlagWindow : Form
    {
        readonly ObjectSelection Selection;
        readonly Action Delete;
        readonly ListView Rows;
        readonly Button DeleteButton;
        readonly Timer Watch = new Timer { Interval = 300 };
        ItemFlag shown;
        int shownVersion = -1;

        public ItemFlagWindow(ObjectSelection selection, Action delete)
        {
            Selection = selection; Delete = delete;
            Text = "ORE - track item";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(420, 280);
            MinimumSize = new Size(320, 200);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            Rows = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None };
            Rows.Columns.Add("", 190); Rows.Columns.Add("", 210);
            Rows.Resize += (s, e) => Rows.Columns[1].Width = Math.Max(100, Rows.ClientSize.Width - Rows.Columns[0].Width);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = "Close", AutoSize = true };
            close.Click += (s, e) => Close();
            DeleteButton = new Button { Text = "Delete item", AutoSize = true };
            DeleteButton.Click += (s, e) => { Delete(); Fill(); };
            bottom.Controls.Add(close); bottom.Controls.Add(DeleteButton);
            Controls.Add(Rows); Controls.Add(bottom);
            // The window follows the flag clicked, and undo.
            Watch.Tick += (s, e) => { if (Selection.FlagFocus != shown || TdbSession.Version != shownVersion) Fill(); };
            Watch.Start();
            FormClosed += (s, e) => Watch.Dispose();
            Fill();
        }

        void Fill()
        {
            var flag = Selection.FlagFocus;
            var rows = new List<(string Name, string Value)>();
            if (flag != null)
            {
                if (!System.Threading.Monitor.TryEnter(TdbSession.Lock)) return;
                try { if (TdbSession.Tdb != null) rows = ItemFlags.Details(TdbSession.Tdb, flag); }
                finally { System.Threading.Monitor.Exit(TdbSession.Lock); }
            }
            shown = flag; shownVersion = TdbSession.Version;
            Text = flag == null ? "ORE - track item" : "ORE - " + ItemFlags.KindName(flag.Kind).ToLowerInvariant() + " " + flag.Label;
            if (flag == null) rows.Add(("No item selected", "Click an item flag in the 3D view"));
            Rows.BeginUpdate();
            Rows.Items.Clear();
            foreach (var row in rows) Rows.Items.Add(new ListViewItem(new[] { row.Name, row.Value }));
            Rows.EndUpdate();
            DeleteButton.Enabled = flag != null;
            DeleteButton.Text = flag != null && flag.Ids.Count > 1 ? "Delete both items" : "Delete item";
        }
    }
}
