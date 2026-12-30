// ORE - Other Route Editor
// File: Viewport/FoundHighlight.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// A double-click on a row of Tools > Check TDB (or Check route objects) shows what the row is about in yellow: a band over
// the track pieces, as View > Overlapping track draws it, or a box round another object or round the bare place.
// Change history:
//   2026-12-30 20:50 UTC  Created (user 2026-12-30: highlight the piece in yellow when going to it from the Check TDB list).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE;
using ORE.TrackDb;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>A little over the overlap shading, so the two do not flicker.</summary>
        const float FoundLift = 0.42f;
        /// <summary>A finding without a piece of its own (an item, a pin) shows the track within this distance of its place, metres.</summary>
        const float FoundReach = 3f;
        static readonly Color FoundColor = Color.Yellow;

        volatile TdbFinding FoundFinding;
        (TdbFinding, int, int, int, int)? FoundKey;
        Task<Dictionary<(int, int), VertexPositionColor[]>> FoundTask;
        Dictionary<(int, int), OverlapBand> FoundBands = new Dictionary<(int, int), OverlapBand>();
        List<EditorObject> FoundObjects = new List<EditorObject>();

        /// <summary>Show this finding in yellow until another one is shown; null = none. Any thread.</summary>
        public void ShowFound(TdbFinding finding) => FoundFinding = finding;

        /// <summary>Updater thread. Looked up again when the finding, the objects or the camera's tile change.</summary>
        void PrepareFound(RenderFrame frame)
        {
            var finding = FoundFinding;
            if (finding == null)
            {
                FoundKey = null;
                FoundTask = null;
                FoundBands.Clear();
                FoundObjects.Clear();
                return;
            }
            if (FoundKey != null && FoundKey.Value.Item1 != finding)
            {
                // Another row: nothing of the last one stays, also not what is still being worked out for it.
                FoundKey = null;
                FoundTask = null;
                FoundBands.Clear();
                FoundObjects.Clear();
            }
            if (FoundTask != null && FoundTask.IsCompleted)
            {
                if (FoundTask.IsFaulted) OreLog.Step("Highlight of a finding: " + FoundTask.Exception.GetBaseException().Message);
                else FoundBands = FoundTask.Result.ToDictionary(p => p.Key, p => new OverlapBand(p.Value));
                FoundTask = null;
            }
            var camera = Viewer.Camera;
            var catalog = TdbSession.Catalog;
            if (FoundTask == null && catalog != null)
            {
                var key = (finding, Version, WorldEdits.Version, camera.TileX, camera.TileZ);
                if (FoundKey != key)
                {
                    FoundKey = key;
                    var named = new HashSet<PieceKey>(finding.Pieces.Concat(finding.Objects));
                    var pieces = new List<TrackPiece>();
                    var others = new List<EditorObject>();
                    lock (Lock)
                        foreach (var obj in ObjectsAround(camera.TileX, camera.TileZ))
                        {
                            if (obj.Source == null) continue;
                            var isNamed = named.Contains(new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID));
                            if (!TdbSession.IsTrackPiece(obj.Source))
                            {
                                if (isNamed) others.Add(obj);
                            }
                            else if ((isNamed || named.Count == 0) && TdbSession.PieceOf(obj) is TrackPiece piece) pieces.Add(piece);
                        }
                    FoundObjects = others;
                    FoundTask = Task.Run(() => Bands(PiecesToShow(finding, pieces, catalog), catalog, FoundColor, FoundLift));
                }
            }
            foreach (var pair in FoundBands)
            {
                OverlapMaterialOf ??= new OverlapMaterial(Viewer);
                var place = Matrix.CreateTranslation((pair.Key.Item1 - camera.TileX) * 2048f, 0, -(pair.Key.Item2 - camera.TileZ) * 2048f);
                frame.AddPrimitive(OverlapMaterialOf, pair.Value, RenderPrimitiveGroup.World, ref place);
            }
            var boxed = false;
            foreach (var obj in FoundObjects)
            {
                if (!obj.BoxReady) continue;
                boxed = true;
                var matrix = obj.MatrixRelativeTo(camera.TileX, camera.TileZ);
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(obj.Box, FoundColor)), RenderPrimitiveGroup.World, ref matrix);
            }
            // Nothing there to mark (a piece that is gone from the .w file): a box at the place itself.
            if (!boxed && FoundBands.Count == 0 && FoundTask == null && finding.HasPlace)
            {
                var p = finding.Place;
                var at = Matrix.CreateTranslation((p.TileX - camera.TileX) * 2048f + p.P.X, p.P.Y, -((p.TileZ - camera.TileZ) * 2048f + p.P.Z));
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(new XnaBox(new Vector3(-2, 0, -2), new Vector3(2, 3, 2)), FoundColor)), RenderPrimitiveGroup.World, ref at);
            }
        }

        /// <summary>The pieces to mark. One or two named pieces: these. A whole node (a pin problem names every piece of it), or none
        /// named (an item): the ones at the finding's place, of the database the finding is about.</summary>
        public static List<TrackPiece> PiecesToShow(TdbFinding finding, IList<TrackPiece> pieces, TsectionCatalog catalog)
        {
            if (finding.Pieces.Count > 0 && finding.Pieces.Count <= 2 || finding.Objects.Count > 0 || !finding.HasPlace) return pieces.ToList();
            var near = pieces.Where(p => finding.Database != "TDB" && finding.Database != "RDB" || p.IsRoad == (finding.Database == "RDB"))
                .Select(p => (Piece: p, Distance: DistanceTo(p, finding.Place, catalog))).Where(p => p.Distance <= FoundReach).OrderBy(p => p.Distance).ToList();
            // An item lies on one piece; a node's end lies where pieces meet.
            if (near.Count > 0) return near.Take(finding.Pieces.Count > 0 ? 2 : 1).Select(p => p.Piece).ToList();
            return finding.Pieces.Count > 0 ? pieces.ToList() : new List<TrackPiece>();
        }

        /// <summary>From a place to the nearest point of the piece's track lines, metres (points every metre or less).</summary>
        static float DistanceTo(TrackPiece piece, TrackPose place, TsectionCatalog catalog)
        {
            var best = float.MaxValue;
            var layout = TrackPieces.Layout(piece, catalog);
            if (layout.Problem != null) return best;
            foreach (var segment in layout.Segments)
            {
                if (segment.Geom == null) continue;
                var length = TrackGeometry.Length(segment.Geom);
                // Too far away for any point of it to be near.
                if (TrackGeometry.Distance(segment.Start, place) > length + FoundReach) continue;
                var steps = Math.Max(1, (int)Math.Ceiling(length));
                for (var i = 0; i <= steps; i++)
                    best = Math.Min(best, TrackGeometry.Distance(TrackGeometry.Advance(segment.Start, segment.Geom, length * i / steps), place));
            }
            return best;
        }
    }
}
