// ORE - Other Route Editor
// File: Viewport/TrackLines.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 19:56 UTC  Created. Draws the track database (.tdb) node lines in yellow and the road database
//                         (.rdb) node lines in blue, "TDB line height" (ORE.ini wireLineHeight, default 6.8 m)
//                         above the track/road. Curves are followed with the same maths as the
//                         Open Rails Traveller; only tiles within the viewing distance are drawn.
//   2026-12-15 20:05 UTC  TDB vertical markers up to the line height: yellow at each section break inside a
//                         node, red at junction nodes, blue at end nodes.
//   2026-12-15 20:52 UTC  Keeps the TDB centre lines per tile (FindTrack) so the camera can find track under it
//                         every frame without scanning the whole track database.
//   2026-12-15 22:16 UTC  LineMaterial usable by other editor overlays (selection boxes), with an option to draw
//                         on top of everything (no depth test).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-17 17:51 UTC  P1: once the editor's own copy of the track and road databases (TdbSession) is loaded
//                         or changes (Z toggle, rebuild, fix, undo), the lines are drawn again from that copy in
//                         the background: pieces waiting to be removed (Z) lose their lines and markers, pieces
//                         waiting to be added get an orange line (ORE.ini tdbPendingColor) at the same height.
//                         Camera track snap still uses the Open Rails copy until File > Reopen.
//   2026-12-17 20:36 UTC  Lines drawn again when a pending piece is moved (WorldEdits.Version), so its orange line follows.
//   2026-12-20 22:51 UTC  A section or pending piece that fails to draw is skipped and logged (OreLog "Track lines:") instead of
//                         blanking every TDB / RDB line until the next database change.
//   2026-12-23 22:56 UTC  Line height and pending color can be changed while the route is open (Settings).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 23:32 UTC  User: some spike paths showed no blue pole at the end. Pieces waiting to be added had a marker at their start only;
//                         their open ends now have the blue pole too, and an end node they join loses it.
//   2026-12-26 00:23 UTC  User: camera snap did not work on newly saved track. FindTrack searched the lines of the track database as it was when
//                         the route was opened, with its old node numbers. The search lines are now made again whenever the database is
//                         read again after a save.
//   2026-12-27 14:01 UTC  User: memory grows while editing. The old line buffers are freed when the lines are built again (GraphicsLeftovers).

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Linq;
using Orts.Formats.Msts;
using ORTS.Common;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    /// <summary>The yellow TDB and blue RDB lines of the editor viewport.</summary>
    public class TrackLines
    {
        static readonly Color TdbColor = Color.Yellow;
        static readonly Color RdbColor = new Color(40, 110, 255);
        static readonly Color SectionMarkerColor = Color.Yellow;
        static readonly Color JunctionMarkerColor = Color.Red;
        static readonly Color EndMarkerColor = new Color(40, 110, 255);

        /// <summary>Largest step along a curve: 2 degrees.</summary>
        const float CurveStepRadians = (float)(2 * Math.PI / 180);

        readonly Viewer Viewer;
        readonly LineMaterial Material;
        volatile float LineHeight;
        volatile bool Redraw;

        /// <summary>Another height or pending color (Settings): draw the lines again.</summary>
        public void SettingsChanged(float lineHeight)
        {
            LineHeight = lineHeight;
            Redraw = true;
        }

        /// <summary>Line primitives by tile (key = TileX, TileZ); vertices are relative to that tile. Swapped whole.</summary>
        volatile Dictionary<(int, int), TileLines> Tiles = new Dictionary<(int, int), TileLines>();
        /// <summary>TdbSession.Version the lines were last drawn for (-1 = Open Rails copy).</summary>
        int BuiltVersion = -1;
        int BuiltWorldVersion = -1;
        volatile bool Rebuilding;
        readonly int TileRange;
        /// <summary>TDB centre-line pieces by tile (x/z within that tile, MSTS coordinates) for FindTrack.</summary>
        volatile Dictionary<(int, int), List<TrackSegment>> Segments = new Dictionary<(int, int), List<TrackSegment>>();
        /// <summary>The Open Rails track nodes Segments was made from (their numbers are in it).</summary>
        TrackNode[] SegmentNodes;

        struct TrackSegment
        {
            public Vector2 A, B;
            public int Node;
        }

        public bool Visible = true;

        public TrackLines(Viewer viewer, float lineHeight)
        {
            Viewer = viewer;
            LineHeight = lineHeight;
            Material = new LineMaterial(viewer);
            TileRange = (int)Math.Ceiling(viewer.Settings.ViewingDistance / 2048f) + 1;

            var builders = new Dictionary<(int, int), List<VertexPositionColor>>();
            var tsection = viewer.Simulator.TSectionDat;
            SegmentNodes = viewer.Simulator.TDB?.TrackDB?.TrackNodes;
            var tdbCount = AddNodes(builders, Segments, tsection, viewer.Simulator.TDB?.TrackDB?.TrackNodes, TdbColor, lineHeight, true);
            var rdbCount = AddNodes(builders, null, tsection, viewer.Simulator.RDB?.RoadTrackDB?.TrackNodes, RdbColor, lineHeight, false);
            var tiles = new Dictionary<(int, int), TileLines>();
            foreach (var pair in builders)
                tiles.Add(pair.Key, new TileLines(pair.Value.ToArray()));
            Tiles = tiles;
            System.Diagnostics.Trace.TraceInformation("ORE track lines: {0} TDB and {1} RDB vector nodes on {2} tiles, {3:F1} m above the track",
                tdbCount, rdbCount, Tiles.Count, lineHeight);
        }

        static int AddNodes(Dictionary<(int, int), List<VertexPositionColor>> builders, Dictionary<(int, int), List<TrackSegment>> segments,
            TrackSectionsFile tsection, TrackNode[] nodes, Color color, float lineHeight, bool markers)
        {
            if (nodes == null || tsection == null)
                return 0;
            var count = 0;
            for (var nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
            {
                var node = nodes[nodeIndex];
                if (node == null)
                    continue;

                // Junction (red) and end (blue) markers at the node's position (TDB only).
                if (markers && node.UiD != null && (node.TrJunctionNode != null || node.TrEndNode))
                    AddMarker(builders, node.UiD.TileX, node.UiD.TileZ, new Vector3(node.UiD.X, node.UiD.Y, node.UiD.Z),
                        node.TrJunctionNode != null ? JunctionMarkerColor : EndMarkerColor, lineHeight);

                var sections = node.TrVectorNode?.TrVectorSections;
                if (sections == null || sections.Length == 0)
                    continue;
                count++;
                for (var i = 0; i < sections.Length; i++)
                {
                    AddSection(builders, segments, nodeIndex, tsection, sections[i], color, lineHeight);
                    // Yellow marker where one section ends and the next begins (node ends have red/blue markers).
                    if (markers && i > 0)
                        AddMarker(builders, sections[i].TileX, sections[i].TileZ, new Vector3(sections[i].X, sections[i].Y, sections[i].Z),
                            SectionMarkerColor, lineHeight);
                }
            }
            return count;
        }

        /// <summary>Vertical line from the track up to the line height.</summary>
        static void AddMarker(Dictionary<(int, int), List<VertexPositionColor>> builders, int tileX, int tileZ, Vector3 position, Color color, float lineHeight)
        {
            var key = (tileX, tileZ);
            if (!builders.TryGetValue(key, out var vertices))
                builders.Add(key, vertices = new List<VertexPositionColor>());
            AddLine(vertices, position, position + new Vector3(0, lineHeight, 0), color);
        }

        /// <summary>One track/road section as line pieces, in the coordinates of the section's own tile.</summary>
        static void AddSection(Dictionary<(int, int), List<VertexPositionColor>> builders, Dictionary<(int, int), List<TrackSegment>> segments, int nodeIndex,
            TrackSectionsFile tsection, TrVectorSection section, Color color, float lineHeight)
        {
            var trackSection = tsection.TrackSections.Get(section.SectionIndex);
            if (trackSection == null)
                return;

            var key = (section.TileX, section.TileZ);
            if (!builders.TryGetValue(key, out var vertices))
                builders.Add(key, vertices = new List<VertexPositionColor>());
            List<TrackSegment> centreLine = null;
            if (segments != null && !segments.TryGetValue(key, out centreLine))
                segments.Add(key, centreLine = new List<TrackSegment>());

            var start = new Vector3(section.X, section.Y, section.Z);
            var orientation = Matrix.CreateFromYawPitchRoll(section.AY, section.AX, section.AZ);
            var up = new Vector3(0, lineHeight, 0);

            if (trackSection.SectionCurve != null)
            {
                // Open Rails Traveller: a right-hand curve (Angle > 0) turns right going forward.
                var sign = Math.Sign(trackSection.SectionCurve.Angle);
                var totalRadians = Math.Abs(MathHelper.ToRadians(trackSection.SectionCurve.Angle));
                var steps = Math.Max(1, (int)Math.Ceiling(totalRadians / CurveStepRadians));
                var startToCentre = Vector3.Right * trackSection.SectionCurve.Radius * sign;
                var previous = start;
                for (var i = 1; i <= steps; i++)
                {
                    var along = totalRadians * i / steps;
                    var displacement = Matrix.Identity;
                    displacement.Translation = -startToCentre;
                    displacement *= Matrix.CreateRotationY(along * sign);
                    displacement.Translation += startToCentre;
                    displacement *= orientation;
                    var point = start + displacement.Translation;
                    AddLine(vertices, previous + up, point + up, color);
                    centreLine?.Add(new TrackSegment { A = new Vector2(previous.X, previous.Z), B = new Vector2(point.X, point.Z), Node = nodeIndex });
                    previous = point;
                }
            }
            else if (trackSection.SectionSize != null)
            {
                var end = start + Vector3.Transform(new Vector3(0, 0, trackSection.SectionSize.Length), orientation);
                AddLine(vertices, start + up, end + up, color);
                centreLine?.Add(new TrackSegment { A = new Vector2(start.X, start.Z), B = new Vector2(end.X, end.Z), Node = nodeIndex });
            }
        }

        /// <summary>Draw the lines again from the editor's database copy when it has changed (updater thread; work in background).</summary>
        void CheckModel()
        {
            // Also when a pending piece may have moved (its orange line follows it).
            var worldVersion = WorldEdits.Version;
            if (Rebuilding || !TdbSession.Ready || (!Redraw && TdbSession.Version == BuiltVersion && (TdbSession.PendingCount == 0 || worldVersion == BuiltWorldVersion)))
                return;
            Rebuilding = true;
            Redraw = false;
            BuiltWorldVersion = worldVersion;
            var version = TdbSession.Version;
            var pendingColor = ORE.EditorSettings.Current.GetColor("tdbPendingColor", System.Drawing.Color.FromArgb(255, 140, 0));
            var orange = new Color(pendingColor.R, pendingColor.G, pendingColor.B);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var builders = new Dictionary<(int, int), List<VertexPositionColor>>();
                    int nodes;
                    failures = 0;
                    lock (TdbSession.Lock)
                    {
                        version = TdbSession.Version;
                        var hidden = TdbSession.PendingExcludeKeys();
                        var catalog = TdbSession.Catalog;
                        List<PieceLayout> layouts;
                        try { layouts = TdbSession.PendingIncludeLayouts(); }
                        catch (Exception error)
                        {
                            layouts = new List<PieceLayout>();
                            ORE.OreLog.Step("Track lines: pending (orange) pieces skipped: " + error.Message);
                        }
                        var gap = TdbSession.Settings.JoinGap;
                        var pendingEnds = TrackSnap.OpenEnds(layouts, gap).Where(e => !e.IsRoad).ToList();
                        var joined = new HashSet<int>();
                        nodes = AddModel(builders, catalog, TdbSession.Tdb, hidden, TdbColor, LineHeight, true, pose =>
                              {
                                  // A saved end node that a new piece joins: neither is open any more. (A piece that is only
                                  // recalculated stands on its own end node.)
                                  var met = false;
                                  for (var i = 0; i < pendingEnds.Count; i++)
                                      if (TrackGeometry.Distance(pendingEnds[i].Outward, pose) <= gap && !TdbSession.InDatabase(pendingEnds[i].Piece)) { joined.Add(i); met = true; }
                                  return met;
                              })
                              + AddModel(builders, catalog, TdbSession.Rdb, hidden, RdbColor, LineHeight, false);
                        foreach (var layout in layouts)
                        {
                            try
                            {
                                foreach (var segment in layout.Segments)
                                    AddPose(builders, segment.Start, segment.Geom, orange, LineHeight);
                                foreach (var segment in layout.Paths.Where(path => path.Count > 0).Select(path => path[0]))
                                    if (!pendingEnds.Any(e => e.Piece.Equals(layout.Piece.Key) && e.End == segment.EndFrom))
                                        AddMarker(builders, segment.Start.TileX, segment.Start.TileZ, segment.Start.P, orange, LineHeight);
                            }
                            catch (Exception error)
                            {
                                if (failures++ < 5)
                                    ORE.OreLog.Step("Track lines: pending piece skipped: " + error.Message);
                            }
                        }
                        // Last, so the blue pole is the one seen where a piece's own orange marker stands.
                        for (var i = 0; i < pendingEnds.Count; i++)
                            if (!joined.Contains(i))
                            {
                                var at = pendingEnds[i].Outward;
                                AddMarker(builders, at.TileX, at.TileZ, at.P, EndMarkerColor, LineHeight);
                            }
                    }
                    var tiles = new Dictionary<(int, int), TileLines>();
                    foreach (var pair in builders)
                        tiles.Add(pair.Key, new TileLines(pair.Value.ToArray()));
                    Tiles = tiles;
                    BuiltVersion = version;
                    System.Diagnostics.Trace.TraceInformation("ORE track lines: drawn again from the editor's track database copy ({0} nodes)", nodes);
                }
                catch (Exception error)
                {
                    BuiltVersion = version;
                    ORE.OreLog.Step("Track lines: could not draw the editor's track database copy: " + error.Message);
                }
                finally
                {
                    Rebuilding = false;
                }
            });
        }

        [ThreadStatic] static int failures;

        static int AddModel(Dictionary<(int, int), List<VertexPositionColor>> builders, TsectionCatalog catalog, TdbModel model,
            HashSet<PieceKey> hidden, Color color, float lineHeight, bool markers, Func<TrackPose, bool> endJoined = null)
        {
            if (model == null || catalog == null)
                return 0;
            var count = 0;
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != TdbNodeKind.Vector)
                {
                    if (markers && !hidden.Contains(node.Piece) && !(node.Kind == TdbNodeKind.End && endJoined?.Invoke(node.Pose) == true))
                        AddMarker(builders, node.Pose.TileX, node.Pose.TileZ, node.Pose.P,
                            node.Kind == TdbNodeKind.Junction ? JunctionMarkerColor : EndMarkerColor, lineHeight);
                    continue;
                }
                count++;
                for (var i = 0; i < node.Sections.Count; i++)
                {
                    var section = node.Sections[i];
                    if (hidden.Contains(section.Piece))
                        continue;
                    try
                    {
                        AddPose(builders, section.Start, catalog.Section(section.SectionIndex), color, lineHeight);
                        if (markers && i > 0)
                            AddMarker(builders, section.Start.TileX, section.Start.TileZ, section.Start.P, SectionMarkerColor, lineHeight);
                    }
                    catch (Exception error)
                    {
                        // One bad section must not blank every line: skip it and say which.
                        if (failures++ < 5)
                            ORE.OreLog.Step("Track lines: section " + section.SectionIndex + " of node " + node.Id + " skipped: " + error.Message);
                    }
                }
            }
            return count;
        }

        /// <summary>One section from its start pose and geometry, in the coordinates of the start's tile.</summary>
        static void AddPose(Dictionary<(int, int), List<VertexPositionColor>> builders, TrackPose start, SectionGeom geom, Color color, float lineHeight)
        {
            if (geom == null)
                return;
            var key = (start.TileX, start.TileZ);
            if (!builders.TryGetValue(key, out var vertices))
                builders.Add(key, vertices = new List<VertexPositionColor>());
            var up = new Vector3(0, lineHeight, 0);
            var steps = geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(Math.Abs(MathHelper.ToRadians(geom.AngleDegrees)) / CurveStepRadians)) : 1;
            var length = geom.Length;
            var previous = start.P;
            for (var i = 1; i <= steps; i++)
            {
                var pose = TrackGeometry.Advance(start, geom, length * i / steps);
                var point = pose.P + new Vector3((pose.TileX - start.TileX) * 2048f, 0, (pose.TileZ - start.TileZ) * 2048f);
                AddLine(vertices, previous + up, point + up, color);
                previous = point;
            }
        }

        /// <summary>MSTS coordinates (Z north) to XNA (Z south), as Camera.XnaLocation.</summary>
        static void AddLine(List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Color color)
        {
            vertices.Add(new VertexPositionColor(new Vector3(a.X, a.Y, -a.Z), color));
            vertices.Add(new VertexPositionColor(new Vector3(b.X, b.Y, -b.Z), color));
        }

        /// <summary>Updater thread: after a save Open Rails has new track nodes, so the lines FindTrack searches are made again from them.</summary>
        void FollowDatabase()
        {
            var nodes = Viewer.Simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null || ReferenceEquals(nodes, SegmentNodes)) return;
            SegmentNodes = nodes;
            var segments = new Dictionary<(int, int), List<TrackSegment>>();
            var count = AddNodes(new Dictionary<(int, int), List<VertexPositionColor>>(), segments, Viewer.Simulator.TSectionDat, nodes, TdbColor, 0, false);
            Segments = segments;
            ORE.OreLog.Step("Camera snap: lines of the saved track database (" + count + " nodes)");
        }

        /// <summary>
        /// The TDB node whose centre line passes closest to a place (horizontally), if within maxDistance metres.
        /// Searches the place's tile and its neighbours only, so it is cheap enough to run every frame.
        /// </summary>
        public bool FindTrack(in WorldLocation place, float maxDistance, out int nodeIndex)
        {
            nodeIndex = -1;
            FollowDatabase();
            var best = maxDistance * maxDistance;
            for (var tileX = place.TileX - 1; tileX <= place.TileX + 1; tileX++)
            {
                for (var tileZ = place.TileZ - 1; tileZ <= place.TileZ + 1; tileZ++)
                {
                    if (!Segments.TryGetValue((tileX, tileZ), out var list))
                        continue;
                    var p = new Vector2(place.Location.X + (place.TileX - tileX) * 2048f, place.Location.Z + (place.TileZ - tileZ) * 2048f);
                    foreach (var segment in list)
                    {
                        var ab = segment.B - segment.A;
                        var lengthSq = ab.LengthSquared();
                        var t = lengthSq > 0 ? MathHelper.Clamp(Vector2.Dot(p - segment.A, ab) / lengthSq, 0, 1) : 0;
                        var d = Vector2.DistanceSquared(p, segment.A + ab * t);
                        if (d <= best)
                        {
                            best = d;
                            nodeIndex = segment.Node;
                        }
                    }
                }
            }
            return nodeIndex >= 0;
        }

        /// <summary>Add the lines of the tiles around the camera to the frame (updater thread).</summary>
        public void PrepareFrame(RenderFrame frame)
        {
            CheckModel();
            if (!Visible)
                return;
            var tiles = Tiles;
            var camera = Viewer.Camera;
            for (var tileX = camera.TileX - TileRange; tileX <= camera.TileX + TileRange; tileX++)
            {
                for (var tileZ = camera.TileZ - TileRange; tileZ <= camera.TileZ + TileRange; tileZ++)
                {
                    if (!tiles.TryGetValue((tileX, tileZ), out var lines))
                        continue;
                    var xnaMatrix = Matrix.CreateTranslation((tileX - camera.TileX) * 2048, 0, -(tileZ - camera.TileZ) * 2048);
                    frame.AddPrimitive(Material, lines, RenderPrimitiveGroup.World, ref xnaMatrix);
                }
            }
        }

        /// <summary>The lines of one tile; the vertex buffer is made on the render thread when first drawn.</summary>
        class TileLines : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            VertexBuffer Buffer;

            public TileLines(VertexPositionColor[] vertices)
            {
                Vertices = vertices;
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length < 2)
                    return;
                if (Buffer == null)
                {
                    Buffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), Vertices.Length, BufferUsage.WriteOnly);
                    Buffer.SetData(Vertices);
                    GraphicsLeftovers.Own(this, Buffer);
                }
                graphicsDevice.SetVertexBuffer(Buffer);
                graphicsDevice.DrawPrimitives(PrimitiveType.LineList, 0, Vertices.Length / 2);
            }
        }

        /// <summary>Unlit coloured lines (colour per vertex).</summary>
        internal class LineMaterial : Material
        {
            readonly BasicEffect Effect;
            readonly bool OnTop;

            public LineMaterial(Viewer viewer, bool onTop = false)
                : base(viewer, onTop ? "ORE overlay lines" : "ORE track lines")
            {
                OnTop = onTop;
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice)
                {
                    VertexColorEnabled = true,
                    LightingEnabled = false,
                    TextureEnabled = false,
                };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.Opaque;
                graphicsDevice.DepthStencilState = OnTop ? DepthStencilState.None : DepthStencilState.Default;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
            }

            public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
            {
                Effect.View = XNAViewMatrix;
                Effect.Projection = XNAProjectionMatrix;
                foreach (var pass in Effect.CurrentTechnique.Passes)
                {
                    foreach (var item in renderItems)
                    {
                        Effect.World = item.XNAMatrix;
                        pass.Apply();
                        item.RenderPrimitive.Draw(graphicsDevice);
                    }
                }
            }

            public override void ResetState(GraphicsDevice graphicsDevice)
            {
                graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
            }
        }
    }
}
