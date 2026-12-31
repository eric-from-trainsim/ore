// ORE - Other Route Editor
// File: Viewport/TerrainPaintAlong.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:48 UTC  Created (user, 12-22: paint along a selected object of any type or along a TDB or RDB vector, with
//                         the material brush's size, intensity and type). The lines painted along:
//                           track, road, dynamic track   every path's centre line
//                           platforms, sidings, car spawners and other objects with two items on one vector
//                                                        the track or road between the two items
//                           sound regions, sound sources, signals and other single places
//                                                        a spot at the object
//                           anything else (buildings, walls, forests, transfers)
//                                                        the middle of the object's box, along its longer side
//                         Track lock is not used: it protects heights, and the paint is wanted under the track.
//   2026-12-22 18:37 UTC  User: right-click Paint menu. The nearest vector is offered at any distance (was 50 m).
//   2026-12-29 03:36 UTC  Paint along takes paint off while the eraser is on.
//   2026-12-31 14:31 UTC  User: the texture can match the heading of the vector or the orientation of the shape, with a rotation and a size. The
//                         turned copies (MaterialTurn.cs) are made in the background, then the pass is painted.
//   2026-12-31 15:04 UTC  User: some of several objects were erased or skipped. The plan now counts the materials that are on the ground already (TurnPlan.Fit),
//                         and a message tells when a patch has more of them than Open Rails draws.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE;
using ORE.Terrain;
using ORE.TrackDb;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>The TDB (road = false) or RDB vector nearest the right-clicked ground point, however far: node number, distance, length and its line.</summary>
        public PaintVector PaintVectorNear(bool road)
        {
            var ground = ContextGround;
            if (ground == null) return null;
            var x = ground.Value.TileX * 2048.0 + ground.Value.Location.X;
            var z = ground.Value.TileZ * 2048.0 + ground.Value.Location.Z;
            lock (TdbSession.Lock)
            {
                var catalog = TdbSession.Catalog;
                var hit = PaintLines.Nearest(road ? TdbSession.Rdb : TdbSession.Tdb, catalog, x, z, double.MaxValue);
                if (hit == null) return null;
                var line = PaintLines.OfNode(hit.Value.Node, catalog, PaintStep);
                return new PaintVector { Node = hit.Value.Node.Id, Distance = hit.Value.Distance, Length = PaintLines.Length(line), Line = line };
            }
        }

        /// <summary>A track or road vector offered on the right-click Paint menu.</summary>
        public sealed class PaintVector
        {
            public int Node;
            public double Distance;
            public double Length;
            public List<TrackCorridor.Point> Line;
        }

        /// <summary>What a paint pass uses now, for the Paint menu: material, brush size and type.</summary>
        public static string PaintBrushText()
        {
            var uid = TerrainSession.PaintUid;
            var material = uid == 0 ? "removes paint (imagery)" : TerrainSession.Materials?.Find(uid)?.Name ?? "material " + uid;
            var turn = uid == 0 || !TurnsTexture ? "" : (TerrainSession.PaintMatch ? ", matches heading" : "") + (TerrainSession.PaintTurn != 0 ? ", turned " + TerrainSession.PaintTurn + " degrees" : "")
                + (TerrainSession.PaintSize != 100 ? ", size " + TerrainSession.PaintSize + " %" : "");
            return string.Format("{0}, {1:0.#} m each side, {2}{3}", material, TerrainSession.Brush.Radius, TerrainSession.PaintBrush.ToString().ToLowerInvariant(), turn);
        }

        static bool TurnsTexture => TerrainSession.PaintMatch || TerrainSession.PaintTurn != 0 || TerrainSession.PaintSize != 100;
        bool TurningPaint;   // copies are being made (UI thread)

        static float PaintStep => Math.Max(2f, Math.Min(20f, TerrainSession.Brush.Radius / 3));

        /// <summary>Selected objects that can be painted along (all of them, unless deleted).</summary>
        public List<EditorObject> PaintableSelection()
        {
            lock (Lock) return Selected.Where(o => !o.Deleted && o.Source != null).ToList();
        }

        /// <summary>One pass of the material brush along every selected object. One undo step.</summary>
        public void PaintAlongSelected()
        {
            var objects = PaintableSelection();
            if (objects.Count == 0) { TerrainMessage("Paint along: select an object first", true); return; }
            var lines = new List<IList<TrackCorridor.Point>>();
            var headings = new List<double?>();
            foreach (var obj in objects)
            {
                var its = PaintLinesOf(obj, out var own);
                lines.AddRange(its);
                headings.AddRange(its.Select(_ => own));
            }
            PaintAlong(lines, objects.Count == 1 ? objects[0].Kind + " " + objects[0].Source.UID : objects.Count + " objects", headings);
        }

        /// <summary>One pass of the material brush along lines. One undo step. headings: of shapes that are not a vector (null = the line's own).
        /// With a turned or resized texture its copies are made first, in the background.</summary>
        public void PaintAlong(List<IList<TrackCorridor.Point>> lines, string what, List<double?> headings = null)
        {
            var uid = TerrainSession.PaintUid;
            if (uid == 0 || !TurnsTexture || lines.Count == 0) { PaintPass(lines, what, uid, null, null, TerrainSession.Brush.Radius, TerrainSession.PaintBrush, TerrainSession.Brush.Intensity); return; }
            if (TurningPaint) { TerrainMessage("Paint along: the last pass is still being prepared"); return; }
            if (ORE.Formats.RouteAccess.ReadOnly) { TerrainMessage(ORE.Formats.RouteAccess.Message, true); return; }
            ORE.Terrain.TerrainMaterial material;
            lock (TerrainSession.Lock) material = MaterialTurn.Original(TerrainSession.Materials, TerrainSession.Materials.Find(uid));
            if (material == null) { TerrainMessage("Paint along: choose a material first", true); return; }
            int size = Math.Max(MaterialTurn.MinSize, Math.Min(MaterialTurn.MaxSize, TerrainSession.PaintSize));
            var b = TerrainSession.Brush;
            var (radius, type, intensity) = (b.Radius, TerrainSession.PaintBrush, b.Intensity);
            var store = TerrainSession.Store;
            if (store == null) return;
            TurnPlan plan;
            lock (TerrainSession.Lock)
            {
                var own = new Dictionary<uint, int?>();
                int? TurnOf(uint of)
                {
                    if (!own.TryGetValue(of, out var turn)) own[of] = turn = MaterialTurn.TurnOf(TerrainSession.Materials, TerrainSession.Materials.Find(of), material, size);
                    return turn;
                }
                plan = TurnPlan.Fit(store, lines, headings, TerrainSession.PaintMatch, TerrainSession.PaintTurn, radius, type, TurnOf);
            }
            // North up at 100 % is the material itself.
            var turns = plan.All.Where(t => t != 0 || size != 100).ToList();
            var route = TerrainSession.RoutePath;
            var ace = string.Equals(EditorSettings.Current.GetString("imageryFormat", "dds"), "ace", StringComparison.OrdinalIgnoreCase);
            TurningPaint = true;
            TerrainMessage("Paint along " + what + ": preparing " + (turns.Count == 1 ? "the turned texture..." : turns.Count + " turned textures..."));
            System.Threading.Tasks.Task.Run(() =>
            {
                Dictionary<int, string> made = null;
                string problem = null;
                try { made = new TerrainPaintMerge(route) { Ace = ace }.MakeTurned(material.Texture, turns, size); }
                catch (Exception e) { problem = e.Message; System.Diagnostics.Trace.TraceWarning("ORE paint along: {0}", e); }
                lock (Lock) PendingUiActions.Add(() =>
                {
                    TurningPaint = false;
                    if (problem != null) { TerrainMessage("Paint along: the texture could not be turned: " + problem, true); return; }
                    var uidOf = new Dictionary<int, uint> { [0] = material.Uid };
                    lock (TerrainSession.Lock)
                    {
                        var any = false;
                        foreach (var pair in made)
                        {
                            var copy = TerrainSession.Materials.Turned(material, pair.Value, out var added);
                            uidOf[pair.Key] = copy.Uid;
                            any |= added;
                        }
                        if (any) { TerrainSession.MaterialsChanged(); TerrainSession.Edits++; }
                    }
                    PaintPass(lines, what, material.Uid, plan, uidOf, radius, type, intensity);
                });
            });
        }

        void PaintPass(List<IList<TrackCorridor.Point>> lines, string what, uint uid, TurnPlan plan, Dictionary<int, uint> uidOf, float radius, PaintBrushType type, double intensity)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            if (lines.Count == 0) { TerrainMessage("Paint along: no line found for " + what, true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            PaintResult result;
            lock (TerrainSession.Lock)
                result = TerrainPaintPath.Along(store, undo, lines, radius, uid, TerrainSession.PmapSide, type, intensity, null, plan, uidOf);
            if (result.Problems.Count > 0) TerrainMessage(result.Problems[0], true);
            if (result.Texels == 0)
            {
                lock (TerrainSession.Lock) undo.Restore();
                if (result.Problems.Count == 0)
                    TerrainMessage("Paint along " + what + ": nothing to change" + (TerrainSession.Eraser ? " (the eraser is on and there is no paint)" : uid == 0 ? " (choose a material in the Terrain tab; imagery only removes paint)" : ", it already has this material"), true);
                return;
            }
            TerrainSession.Done(undo, "material painting along " + what, true);
            var material = uid == 0 ? "imagery" : TerrainSession.Materials.Find(uid)?.Name ?? "material " + uid;
            TerrainMessage(string.Format("Painted {0} along {1}: {2:0} m, {3:0.#} m each side, {4} on {5} tile(s). Ctrl+Z undoes it, Ctrl+S saves.",
                material, what, lines.Sum(PaintLines.Length), radius, type.ToString().ToLowerInvariant(), result.Tiles.Count));
            if (plan != null && plan.Crowded > 0)
                TerrainMessage(string.Format("Painted along {0}, but {1} patch(es) of 128 m have more than the 5 materials Open Rails draws: the least used one there shows the imagery. Ctrl+Z undoes it.", what, plan.Crowded), true);
        }

        /// <summary>The ground lines an object is painted along. heading = the way the shape itself points, null when the lines are vectors.</summary>
        List<IList<TrackCorridor.Point>> PaintLinesOf(EditorObject obj, out double? heading)
        {
            heading = null;
            var lines = new List<IList<TrackCorridor.Point>>();
            if (TdbSession.IsTrackPiece(obj.Source))
            {
                var piece = TdbSession.PieceOf(obj);
                var layout = piece == null ? null : TrackPieces.Layout(piece, TdbSession.Catalog);
                if (layout != null && layout.Problem == null)
                    foreach (var path in layout.Segments.Where(s => s.Geom != null).GroupBy(s => s.Path))
                        lines.Add(path.OrderBy(s => s.IndexInPath).SelectMany(s => PaintLines.OfSection(s.Start, s.Geom, PaintStep)).ToList());
                if (lines.Count > 0) return lines;
            }
            else if (IsItemObject(obj))
            {
                var between = LineBetweenItems(obj);
                if (between != null) { lines.Add(between); return lines; }
            }
            EnsureBox(obj);
            var m = obj.XnaMatrix;
            TrackCorridor.Point World(Vector3 local)
            {
                var p = Vector3.Transform(local, m);
                return new TrackCorridor.Point(obj.TileX * 2048.0 + p.X, obj.TileZ * 2048.0 - p.Z, p.Y);
            }
            heading = TurnPlan.Heading(World(Vector3.Zero), World(Vector3.Forward));
            if (!obj.BoxReady || obj.IsSound) { lines.Add(new[] { World(Vector3.Zero) }); return lines; }
            Vector3 min = obj.Box.Min, max = obj.Box.Max, c = (min + max) / 2;
            lines.Add(max.X - min.X > max.Z - min.Z
                ? new[] { World(new Vector3(min.X, min.Y, c.Z)), World(new Vector3(max.X, min.Y, c.Z)) }
                : new[] { World(new Vector3(c.X, min.Y, min.Z)), World(new Vector3(c.X, min.Y, max.Z)) });
            return lines;
        }

        /// <summary>The track or road between the first two items of an object when both are on one vector, else null.</summary>
        static List<TrackCorridor.Point> LineBetweenItems(EditorObject obj)
        {
            lock (TdbSession.Lock)
                foreach (var group in ItemIdsOf(obj).GroupBy(i => i.Db))
                {
                    var model = ModelOf(group.Key);
                    if (model == null) continue;
                    var places = new List<(TdbNode Node, float At)>();
                    foreach (var (_, id) in group)
                    {
                        var node = TdbItems.NodeOf(model, id);
                        var item = model.Items.FirstOrDefault(i => TdbModel.ItemId(i) == id);
                        if (node != null && item != null) places.Add((node, TdbModel.ItemDistance(item)));
                    }
                    if (places.Count < 2 || places[0].Node != places[1].Node || Math.Abs(places[0].At - places[1].At) < 0.5f) continue;
                    var path = new NodePath(places[0].Node, TdbSession.Catalog);
                    float from = Math.Min(places[0].At, places[1].At), to = Math.Max(places[0].At, places[1].At);
                    var steps = Math.Max(1, (int)Math.Ceiling((to - from) / Math.Min(5f, PaintStep)));
                    return Enumerable.Range(0, steps + 1).Select(i => path.At(from + (to - from) * i / steps))
                        .Select(p => new TrackCorridor.Point(p.TileX * 2048.0 + p.P.X, p.TileZ * 2048.0 + p.P.Z, p.P.Y)).ToList();
                }
            return null;
        }
    }
}
