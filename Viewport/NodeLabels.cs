// ORE - Other Route Editor
// File: Viewport/NodeLabels.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 01:08 UTC  Created (user: find a track section that cannot be selected). View menu options:
//                           "Node labels: UiD"    = "UiD: <n>" on the blue pole of each TDB / RDB end node (the UiD of
//                                                   the track piece in its .w, from the node's UiD block, WorldId);
//                           "Node labels: TrNode" = "TrNode: <n>" on the red (junction) and blue (end) poles.
//                         Both on = the labels stack (Open Rails' label placement moves an overlapping label up).
//                         RDB nodes get their red / blue poles drawn here while a label option is on (the road lines
//                         have no poles otherwise). Uses the editor's track database copy once loaded, so the numbers
//                         follow Rebuild TDB; Open Rails' copy until then. Nodes within 2 tiles of the camera.
//   2026-12-19 06:01 UTC  Labels rebuild after the saved track database is reloaded (TrackDbReload.Version).
//   2026-12-23 04:06 UTC  The 3D window no longer waits for a rebuild or check to end before it draws the labels.
//   2026-12-23 22:56 UTC  The pole height follows Settings while the route is open.

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Viewer3D.Popups;
using ORTS.Common;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    /// <summary>UiD and TrNode labels on the TDB / RDB node poles (View menu).</summary>
    public class NodeLabels
    {
        public static volatile bool ShowUid;
        public static volatile bool ShowTrNode;

        static readonly Color JunctionColor = Color.Red;
        static readonly Color EndColor = new Color(40, 110, 255);
        const int TileRange = 2;

        readonly Viewer Viewer;
        readonly TrackLines.LineMaterial Material;
        volatile float PoleHeight;
        volatile bool Redraw;

        /// <summary>Another TDB line height (Settings): build the poles again.</summary>
        public void SettingsChanged(float poleHeight)
        {
            PoleHeight = poleHeight;
            Redraw = true;
        }

        int BuiltTileX = int.MinValue, BuiltTileZ = int.MinValue, BuiltFlags = -1, BuiltVersion = int.MinValue, BuiltReload = int.MinValue;
        bool BuiltFromModel;
        List<(int TileX, int TileZ, Vector3 P, Color Color)> Poles = new List<(int, int, Vector3, Color)>();
        List<LabelPrimitive> Labels = new List<LabelPrimitive>();

        public NodeLabels(Viewer viewer, float poleHeight)
        {
            Viewer = viewer;
            PoleHeight = poleHeight;
            Material = new TrackLines.LineMaterial(viewer);
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            var flags = (ShowUid ? 1 : 0) | (ShowTrNode ? 2 : 0);
            if (flags == 0)
                return;
            var camera = Viewer.Camera;
            var fromModel = TdbSession.Ready;
            var version = TdbSession.Version;
            if (Redraw || camera.TileX != BuiltTileX || camera.TileZ != BuiltTileZ || flags != BuiltFlags || fromModel != BuiltFromModel || (fromModel && version != BuiltVersion) || TrackDbReload.Version != BuiltReload)
            {
                Redraw = false;
                BuiltReload = TrackDbReload.Version;
                BuiltTileX = camera.TileX;
                BuiltTileZ = camera.TileZ;
                BuiltFlags = flags;
                BuiltFromModel = fromModel;
                BuiltVersion = version;
                try
                {
                    // Not while a rebuild or a check holds the database: keep the old labels and try again next frame.
                    if (!Build(camera.TileX, camera.TileZ, fromModel))
                        BuiltFlags = -1;
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("ORE node labels: {0}", error.Message);
                    Poles = new List<(int, int, Vector3, Color)>();
                    Labels = new List<LabelPrimitive>();
                }
            }

            var identity = Matrix.Identity;
            if (Poles.Count > 0)
            {
                var vertices = new VertexPositionColor[Poles.Count * 2];
                for (var i = 0; i < Poles.Count; i++)
                {
                    var (tileX, tileZ, p, color) = Poles[i];
                    var x = p.X + (tileX - camera.TileX) * 2048f;
                    var z = -(p.Z + (tileZ - camera.TileZ) * 2048f);
                    vertices[i * 2] = new VertexPositionColor(new Vector3(x, p.Y, z), color);
                    vertices[i * 2 + 1] = new VertexPositionColor(new Vector3(x, p.Y + PoleHeight, z), color);
                }
                frame.AddPrimitive(Material, new SignalPaths.Lines(vertices), RenderPrimitiveGroup.World, ref identity);
            }
            var labelMaterial = Viewer.WindowManager?.Label3DMaterial;
            if (labelMaterial != null)
                foreach (var label in Labels)
                    frame.AddPrimitive(labelMaterial, label, RenderPrimitiveGroup.Labels, ref identity);
        }

        /// <summary>False = the track database is in use now.</summary>
        bool Build(int cameraTileX, int cameraTileZ, bool fromModel)
        {
            var poles = new List<(int, int, Vector3, Color)>();
            var labels = new List<LabelPrimitive>();
            var material = Viewer.WindowManager?.Label3DMaterial;
            bool Near(int tileX, int tileZ) => Math.Abs(tileX - cameraTileX) <= TileRange && Math.Abs(tileZ - cameraTileZ) <= TileRange;

            void Add(bool road, bool junction, int index, int uid, int tileX, int tileZ, Vector3 p)
            {
                if (!Near(tileX, tileZ))
                    return;
                var color = junction ? JunctionColor : EndColor;
                // Road poles are drawn here; track poles are already drawn by TrackLines.
                if (road)
                    poles.Add((tileX, tileZ, p, color));
                if (material == null)
                    return;
                // Added in this order, Open Rails' label placement puts the UiD above the TrNode when both are shown.
                if (ShowTrNode)
                    labels.Add(Label(material, tileX, tileZ, p, "TrNode: " + index.ToString(CultureInfo.InvariantCulture) + (road ? " (road)" : ""), color));
                if (ShowUid && !junction)
                    labels.Add(Label(material, tileX, tileZ, p, "UiD: " + uid.ToString(CultureInfo.InvariantCulture), color));
            }

            if (fromModel)
            {
                if (!System.Threading.Monitor.TryEnter(TdbSession.Lock))
                    return false;
                try
                {
                    foreach (var (model, road) in new[] { (TdbSession.Tdb, false), (TdbSession.Rdb, true) })
                    {
                        if (model == null)
                            continue;
                        foreach (var node in model.AllNodes)
                            if (node.Kind == TdbNodeKind.Junction || node.Kind == TdbNodeKind.End)
                                Add(road, node.Kind == TdbNodeKind.Junction, node.Id, node.Piece.UiD, node.Pose.TileX, node.Pose.TileZ, node.Pose.P);
                    }
                }
                finally
                {
                    System.Threading.Monitor.Exit(TdbSession.Lock);
                }
            }
            else
            {
                foreach (var (nodes, road) in new[] { (Viewer.Simulator.TDB?.TrackDB?.TrackNodes, false), (Viewer.Simulator.RDB?.RoadTrackDB?.TrackNodes, true) })
                {
                    if (nodes == null)
                        continue;
                    for (var n = 0; n < nodes.Length; n++)
                    {
                        var node = nodes[n];
                        if (node?.UiD == null || (node.TrJunctionNode == null && !node.TrEndNode))
                            continue;
                        var u = node.UiD;
                        Add(road, node.TrJunctionNode != null, n, u.WorldId, u.TileX, u.TileZ, new Vector3(u.X, u.Y, u.Z));
                    }
                }
            }
            Poles = poles;
            Labels = labels;
            return true;
        }

        LabelPrimitive Label(Label3DMaterial material, int tileX, int tileZ, Vector3 p, string text, Color color)
        {
            var position = new WorldPosition { TileX = tileX, TileZ = tileZ };
            position.Location = p;
            return new LabelPrimitive(material, color, Color.Black, PoleHeight) { Position = position, Text = text };
        }
    }
}
