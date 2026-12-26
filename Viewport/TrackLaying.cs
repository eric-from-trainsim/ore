// ORE - Other Route Editor
// File: Viewport/TrackLaying.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 14:02 UTC  Created (P3 track laying). Placing track shapes from the library:
//                           Open ends   every end of the track / road pieces in the loaded tiles that no other end meets
//                                       (TrackSnap.OpenEnds: TDB end nodes, open junction pins and pieces not in the
//                                       database alike), drawn as small posts within openEndMarkerRange of the camera.
//                           Snap        with "Snap to open ends" ticked (on by default; unticked stays off for the
//                                       session) the ghost's attach end jumps onto the nearest open end within
//                                       trackSnapRadius of the pointer and continues it.
//                                       X cycles the attach end (F is kept for terrain).
//                           Grade       "Match angle / grade" takes the joined section's grade; otherwise level, or the
//                                       terrain's grade with "Follow terrain", capped at maxGradeChange from the joined
//                                       section. Typed / matched grades over the cap are drawn red but allowed (user).
//                           Two tiles   a piece may touch at most two tiles (user); the ghost turns red and the click is
//                                       refused otherwise.
//                         A laid piece goes in as a pending TDB / RDB add (orange line, TdbSession.AddPlaced); its far
//                         end is an open end at once, so the next piece chains on by clicking near it.
//   2026-12-18 14:11 UTC  "Dynamic track" / "Dynamic road" entries lay a straight Dyntrack (dynTrackDefaultLength). Joining a
//                         junction end straight onto another junction puts a junctionLinkLength (0.2 m) Dyntrack between them
//                         (user), one undo step. A piece whose other end meets an open end of the same connected network
//                         closes a loop: allowed, with a warning (user: Open Rails can crash on a loop without signals).
//   2026-12-18 14:12 UTC  SnapMovedPiece: a track piece dragged with the mouse (out of the TDB, so movable) snaps on release:
//                         the end nearest an open end within the snap radius joins it (same tile only; same undo step).
//   2026-12-18 14:13 UTC  PlaceDynamic (UI thread: Dyntracks from plans, one undo step) and ReplaceDynamic (F2 Sections: a new
//                         Dyntrack with the typed sections where the old one was, old one deleted, one undo step; a pending add
//                         stays pending). SetGrade (F2 Grade: the piece's pitch set so its track has the typed grade).
//   2026-12-18 14:27 UTC  ReplaceDynamic overload with the created dynamic track (Track profile keeps spike path records).
//   2026-12-18 20:08 UTC  PlaceTool.ApplySectionLimit (Settings maxDynTrackSections, empty = no limit) used by ReplaceDynamic.
//   2026-12-18 22:49 UTC  User: X on one selected, unlocked track piece (Select mode) snaps it onto the nearest open end (trackXSnapSearch,
//                         50 m) and takes that section's angle (and grade with Match grade). The first X joins the piece's nearest
//                         end; each further X turns it so its next end joins the same open end. One undo step each.
//   2026-12-18 22:52 UTC  User: X between two pieces joins both ends. Dynamic track is refitted (DynamicTrackPlan.Bridge) from the open end to
//                         the open end near its other end (within its length or the snap radius), one undo step (ReplaceDynamicAt);
//                         a fixed shape can't bend, so the status says how far its other end is off.
//   2026-12-18 23:38 UTC  User: a moved loose piece didn't snap. FindMoveSnap shared by the live preview (UpdateMoveSnapPreview: lime
//   2026-12-22 03:19 UTC  Placed dynamic track gets the default profile id as ShapeTemplate too (DefaultDynProfileId).
//                         lines where it will land, yellow post on the open end) and SnapMovedPiece, which now says why it
//                         didn't snap (nearest open end distance vs snap radius, other tile, snap off).
//   2026-12-18 23:42 UTC  User: a fixed shape between two open ends (blue poles) must join both: FitBetween turns (heading) and tilts
//                         (grade) it about the joined end until the other end lands (harness: 100 m straight, 0.15 m rise -> 0.1 mm;
//                         1 m sideways -> turned 0.57 deg, 5 mm). Too short / long by more than the join gap = message with the difference.
//   2026-12-18 23:44 UTC  User correction: no sideways turn. FitBetween only tilts (grade) about the joined end; the heading stays the
//                         joined section's. A far end off sideways or by length gets a message with the miss.
//   2026-12-19 00:03 UTC  User: X cycle = nearest end on the nearest open end, then each other end flipped onto it, then both ends joined
//                         (only that press looks for the second open end), then round again (XStep / XFirstEnd).
//   2026-12-19 00:05 UTC  User: Shift+X joins both ends with the end attached now (a switch turned to its 2nd / 3rd pin); plain X only
//                         cycles the ends on the nearest open end.
//   2026-12-19 00:27 UTC  User: X said "no open end within 50 m" for a 100 m piece lying between two poles: the piece itself met (closed)
//                         those ends. OpenEndsWithout(key) works the open ends out without the piece being snapped / moved.
//   2026-12-19 00:49 UTC  User: the green snap line was hard to see: snap previews (placing, dragging) also draw a gauge-wide band like
//                         the spike path ribbon (AddLayoutBand).
//   2026-12-21 23:38 UTC  P6: X / Shift+X are the key map's SnapNextEnd / SnapBothEnds commands.
//   2026-12-23 19:00 UTC  Laying a piece ends Place mode unless Alt+P was used.
//   2026-12-23 22:56 UTC  Settings changed while a route is open: only the changed starting values are taken over.
//   2026-12-24 21:49 UTC  User: X (and a drag snap) on a piece that straddles two tiles was refused when the joined origin fell in the
//                         other tile; the piece now goes to that tile (TileMove.cs) and the next X goes on from there.
//   2026-12-24 22:21 UTC  User: the open leg of a dynamic switch had no end post and spike paths did not stick to it (overlay track left out of OpenEnds).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 23:32 UTC  User: the far end of a dragged piece did not snap. The end that came near other track joins it, before the joint the
//                         piece was dragged from (TrackSnap.BestPair). Open ends near the camera have their cyan posts while a piece is dragged.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Orts.Formats.Msts;
using ORE.Formats;
using ORE.TrackDb;
using ORTS.Common;
using Orts.Simulation;

namespace ORE
{
    /// <summary>How grades are shown and typed (Settings > Track, gradeUnit).</summary>
    public static class GradeUnits
    {
        public static string Unit
        {
            get
            {
                var u = (EditorSettings.Current.GetString("gradeUnit", "permille") ?? "").Trim().ToLowerInvariant();
                return u.StartsWith("deg") ? "degrees" : u.StartsWith("perc") || u == "%" ? "percent" : "permille";
            }
        }

        public static string Label => Unit == "degrees" ? "deg" : Unit == "percent" ? "%" : "‰";

        /// <summary>Rise per metre -> the chosen unit.</summary>
        public static float FromRise(float rise)
        {
            switch (Unit)
            {
                case "degrees": return MathHelper.ToDegrees((float)Math.Atan(rise));
                case "percent": return rise * 100f;
                default: return rise * 1000f;
            }
        }

        /// <summary>The chosen unit -> rise per metre.</summary>
        public static float ToRise(float value)
        {
            switch (Unit)
            {
                case "degrees": return (float)Math.Tan(MathHelper.ToRadians(value));
                case "percent": return value / 100f;
                default: return value / 1000f;
            }
        }

        public static float RiseOfAx(float ax) => TrackGrade.RiseOfAx(ax);
        public static float AxOfRise(float rise) => TrackGrade.AxOfRise(rise);
    }

    public static partial class PlaceTool
    {
        /// <summary>Snap new track to open ends (user: on by default for track; unticked stays off for this session).</summary>
        public static volatile bool TrackSnapOn = true;
        /// <summary>Which end of the new piece attaches (X cycles).</summary>
        public static volatile int TrackEnd;
        public static volatile bool MatchGrade = true;
        public static volatile bool FollowTerrain;
        /// <summary>What the track tool is doing now (shown in the panel).</summary>
        public static volatile string TrackStatus = "";

        public static float TrackSnapRadius => Math.Max(0.1f, EditorSettings.Current.GetFloat("trackSnapRadius", 4f));
        public static float OpenEndMarkerRange => Math.Max(10f, EditorSettings.Current.GetFloat("openEndMarkerRange", 500f));
        /// <summary>Largest grade change from the joined section, as rise per metre (setting in the grade unit).</summary>
        public static float MaxGradeChangeRise => Math.Abs(GradeUnits.ToRise(EditorSettings.Current.GetFloat("maxGradeChange", 10f)));

        /// <summary>Settings > Track maxDynTrackSections into DynamicTrackBlocks.MaxSections (empty = no limit, 0).
        /// Returns the limit (0 = none).</summary>
        public static int ApplySectionLimit()
        {
            var text = (EditorSettings.Current.GetString("maxDynTrackSections", "5") ?? "").Trim();
            int limit;
            if (text.Length == 0) limit = 0;
            else if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out limit) || limit < 1) limit = ORE.TrackDb.DynamicTrackBlocks.SectionsPerObject;
            ORE.TrackDb.DynamicTrackBlocks.MaxSections = limit;
            return limit;
        }

        public static void LoadTrackDefaults(ICollection<string> changed = null)
        {
            ApplySectionLimit();
            var s = EditorSettings.Current;
            bool Use(string key) => changed == null || changed.Contains(key);
            if (Use("trackSnapMatchGrade")) MatchGrade = s.GetBool("trackSnapMatchGrade", true);
            if (Use("followTerrain")) FollowTerrain = s.GetBool("followTerrain", false);
        }
    }
}

namespace Orts.Viewer3D
{
    using ORE;

    public partial class ObjectSelection
    {
        // Open-end index (updater thread).
        List<PieceEnd> OpenEndList = new List<PieceEnd>();
        List<PieceLayout> OpenLayouts = new List<PieceLayout>();
        readonly Dictionary<PieceKey, List<PieceEnd>> OpenWithoutCache = new Dictionary<PieceKey, List<PieceEnd>>();

        /// <summary>The open ends as if this piece were not there (user: a loose piece lying between two ends closes them, so
        /// X / move snapping found "no open end"). Used for the piece being snapped or moved.</summary>
        List<PieceEnd> OpenEndsWithout(PieceKey key)
        {
            OpenEnds();
            lock (OpenWithoutCache)
            {
                if (OpenWithoutCache.TryGetValue(key, out var cached)) return cached;
                var list = TrackSnap.OpenEnds(OpenLayouts.Where(l => l?.Piece == null || !l.Piece.Key.Equals(key)), TdbSession.Settings.JoinGap);
                if (OpenWithoutCache.Count > 8) OpenWithoutCache.Clear();
                OpenWithoutCache[key] = list;
                return list;
            }
        }
        Dictionary<PieceKey, int> NetworkGroups = new Dictionary<PieceKey, int>();
        (int Version, int TdbVersion, int TileX, int TileZ) OpenEndsKey = (-1, -1, 0, 0);
        DateTime OpenEndsAt;

        // Track ghost (updater thread writes under Lock, PrepareFrame reads).
        readonly List<VertexPositionColor> TrackGhostLines = new List<VertexPositionColor>();
        readonly List<VertexPositionColor> TrackGhostBand = new List<VertexPositionColor>();
        bool TrackGhostValid;

        static readonly Color OpenEndColor = Color.Cyan;
        static readonly Color TargetEndColor = Color.Yellow;
        static readonly Color AttachEndColor = Color.Magenta;
        static readonly Color TrackGhostColor = Color.LimeGreen;
        static readonly Color TrackOverLimitColor = Color.OrangeRed;
        static readonly Color TrackRefusedColor = Color.Red;

        /// <summary>The open ends of the pieces in the loaded tiles (cached; rebuilt when objects or the databases change).</summary>
        List<PieceEnd> OpenEnds()
        {
            var catalog = TdbSession.Catalog;
            if (catalog == null) return OpenEndList;
            var camera = Viewer.Camera;
            var key = (Version, TdbSession.Version, camera.TileX, camera.TileZ);
            // Moving a piece changes its position without a version change, so look again now and then.
            if (key == OpenEndsKey && (DateTime.UtcNow - OpenEndsAt).TotalSeconds < 2) return OpenEndList;
            OpenEndsKey = key;
            OpenEndsAt = DateTime.UtcNow;
            List<EditorObject> pieces;
            lock (Lock)
                pieces = ObjectsAround(camera.TileX, camera.TileZ).Where(o => !o.Deleted && TdbSession.IsTrackPiece(o.Source)).ToList();
            var layouts = new List<PieceLayout>();
            foreach (var obj in pieces)
            {
                try
                {
                    var piece = TdbSession.PieceOf(obj);
                    // Overlay track lies on other track (the rails of a dynamic switch): its ends are not joints. Counted, they met the
                    // switch's own open leg, which then had no post and took no snap (user).
                    if (piece != null && !TdbSession.KeptOut(piece.Key)) layouts.Add(TrackPieces.Layout(piece, catalog)); // EXPERIMENTAL-SPIKESWITCH
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE track: {0}: {1}", obj.Source.UID, error.Message);
                }
            }
            var gap = TdbSession.Settings.JoinGap;
            OpenLayouts = layouts;
            lock (OpenWithoutCache) OpenWithoutCache.Clear();
            OpenEndList = TrackSnap.OpenEnds(layouts, gap);
            NetworkGroups = TrackSnap.Components(layouts, gap);
            return OpenEndList;
        }

        static float DynTrackLength => Math.Max(0.1f, EditorSettings.Current.GetFloat("dynTrackDefaultLength", 50f));
        static float JunctionLinkLength => Math.Max(0.01f, EditorSettings.Current.GetFloat("junctionLinkLength", 0.2f));

        static List<DynSection> DynSectionsOf(LibraryEntry entry) => new List<DynSection> { DynSection.Straight(DynTrackLength) };

        static TrackPiece ProtoOf(LibraryEntry entry) => entry.IsDynamic
            ? DynamicTrackBlocks.Piece(DynSectionsOf(entry), null, 0, entry.IsRoadShape)
            : new TrackPiece
            {
                FileName = entry.Filename,
                ShapeIndex = entry.TrackShapeIndex,
                IsRoad = entry.IsRoadShape,
            };

        /// <summary>Updater thread, Place mode with a track shape chosen. True when the left button was used.</summary>
        bool HandleTrackPlace(LibraryEntry entry, PlacePose start, bool clicked)
        {
            var catalog = TdbSession.Catalog;
            if (catalog == null || !entry.IsDynamic && catalog.Shape(entry.TrackShapeIndex) == null)
            {
                lock (Lock) { GhostValid = false; TrackGhostValid = false; }
                PlaceTool.TrackStatus = catalog == null ? "Track database still loading..." : "Shape " + entry.TrackShapeIndex + " is not in tsection.dat";
                if (clicked) Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + PlaceTool.TrackStatus);
                return clicked;
            }
            if (ORE.EditorKeys.Pressed("SnapNextEnd"))
            {
                PlaceTool.TrackEnd++;
                PlaceTool.NotifyChanged();
            }
            var proto = ProtoOf(entry);
            var result = ComputeTrackPose(proto, start, catalog);
            var color = result.Refused != null ? TrackRefusedColor : result.OverLimit ? TrackOverLimitColor : TrackGhostColor;
            lock (Lock)
            {
                GhostPose = result.Pose;
                GhostValid = !entry.IsDynamic;   // a shape's box; dynamic track shows its lines only
                GhostBad = result.Refused != null;
                GhostTrail.Clear();
                TrackGhostLines.Clear();
                TrackGhostBand.Clear();
                AddLayoutLines(TrackGhostLines, result.Layout, color);
                AddLayoutBand(TrackGhostBand, result.Layout, color);
                if (result.Link != null) AddLayoutLines(TrackGhostLines, result.Link.Layout, Color.White);
                AddEndMarkers(result);
                TrackGhostValid = true;
            }
            PlaceTool.TrackStatus = result.Status;
            if (!clicked) return false;
            if (result.Refused != null)
            {
                Trace.TraceInformation("ORE track: not placed: {0}", result.Refused);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + result.Refused);
                return true;
            }
            Trace.TraceInformation("ORE track: {0} ({1}, shape {2}) at tile {3} {4} x {5:F3} y {6:F3} z {7:F3} hdg {8:F3} pitch {9:F4}{10}",
                entry.DisplayName, entry.Filename, entry.TrackShapeIndex, result.Pose.TileX, result.Pose.TileZ, result.Pose.P.X, result.Pose.P.Y, result.Pose.P.Z,
                result.Pose.Hpr.X, result.Pose.Hpr.Y, result.Target.HasValue ? " joined to " + result.Target.Value + " (error " + result.ErrorM.ToString("0.0000") + " m)" : "");
            if (result.Loop)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "This piece closes a loop: Open Rails can crash on a loop without signals");
            var request = new PlaceRequest { Entry = entry, Poses = new List<PlacePose>(), Label = "lay " + entry.DisplayName, Click = true, Track = true, DynSections = new List<List<DynSection>>(), DynRoad = entry.IsRoadShape };
            if (result.Link != null)
            {
                request.Poses.Add(new PlacePose { TileX = result.Link.TileX, TileZ = result.Link.TileZ, P = result.Link.Position, Hpr = result.Link.Hpr });
                request.DynSections.Add(result.Link.Sections.ToList());
                request.Label += " (with a " + JunctionLinkLength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " m link between the junctions)";
            }
            request.Poses.Add(result.Pose);
            request.DynSections.Add(entry.IsDynamic ? DynSectionsOf(entry) : null);
            lock (Lock)
                PendingPlacements.Add(request);
            return true;
        }

        sealed class TrackPoseResult
        {
            public PlacePose Pose;
            public PieceLayout Layout;
            public PieceEnd? Target;
            public int AttachEnd, EndCount;
            public float ErrorM;
            public bool OverLimit;
            /// <summary>The 0.2 m Dyntrack put between two junctions, or null.</summary>
            public DynObjectPlan Link;
            /// <summary>The piece's other end meets an open end of the network it joins: it closes a loop.</summary>
            public bool Loop;
            public string Refused;
            public string Status = "";
        }

        /// <summary>Where the new piece goes: on the nearest open end (snap) or free on the ground.</summary>
        TrackPoseResult ComputeTrackPose(TrackPiece proto, PlacePose start, TsectionCatalog catalog)
        {
            var r = new TrackPoseResult();
            r.EndCount = Math.Max(1, TrackSnap.EndCount(proto, catalog));
            r.AttachEnd = ((PlaceTool.TrackEnd % r.EndCount) + r.EndCount) % r.EndCount;
            var pointer = new TrackPose(start.TileX, start.TileZ, start.P, 0, 0, 0);
            PieceEnd? target = null;
            if (PlaceTool.TrackSnapOn)
                target = TrackSnap.Nearest(OpenEnds(), pointer, PlaceTool.TrackSnapRadius, proto.IsRoad);
            var maxChange = PlaceTool.MaxGradeChangeRise;
            // Junction onto junction (user): a short Dyntrack goes between them and the piece joins its far end.
            var joinAt = target?.Outward ?? default;
            if (target.HasValue && target.Value.AtJunction && AttachIsJunction(proto, catalog, r.AttachEnd))
            {
                var linkRise = PlaceTool.MatchGrade ? GradeUnits.RiseOfAx(target.Value.Outward.AX) : 0f;
                r.Link = DynamicTrackPlan.Place(target.Value.Outward, new[] { DynSection.Straight(JunctionLinkLength) }, linkRise, catalog, proto.IsRoad);
                if (r.Link != null) joinAt = r.Link.End;
            }
            if (target.HasValue && TrackSnap.Solve(proto, catalog, r.AttachEnd, joinAt, PlaceTool.MatchGrade, out var snap))
            {
                var targetRise = GradeUnits.RiseOfAx(joinAt.AX);
                var rise = PlaceTool.MatchGrade ? targetRise : 0f;
                if (PlaceTool.FollowTerrain)
                {
                    var terrainRise = TerrainRise(proto, catalog, snap, r.AttachEnd, joinAt);
                    if (terrainRise.HasValue)
                    {
                        rise = MathHelper.Clamp(terrainRise.Value, targetRise - maxChange, targetRise + maxChange);
                        TrackSnap.Solve(proto, catalog, r.AttachEnd, joinAt, true, out snap, GradeUnits.AxOfRise(rise));
                    }
                }
                r.OverLimit = Math.Abs(rise - targetRise) > maxChange + 1e-5f;
                r.Target = target;
                r.ErrorM = snap.ErrorM;
                r.Pose = new PlacePose { TileX = snap.TileX, TileZ = snap.TileZ, P = snap.Position, Hpr = snap.Hpr };
                r.Status = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Joined to an open {0} end; attach end {1} of {2} (X = next); grade {3:0.#} {4}{5}",
                    proto.IsRoad ? "road" : "track", r.AttachEnd + 1, r.EndCount, GradeUnits.FromRise(rise), GradeUnits.Label,
                    r.OverLimit ? " - over the grade change limit (allowed, drawn red)" : "");
            }
            else
            {
                var pose = start;
                pose.Hpr = new Vector3(PlaceTool.HeadingDeg, 0, 0);
                pose = pose.Normalized();
                pose.P.Y = GroundAt(pose);
                r.Pose = pose;
                r.Status = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Free (no open {0} end within {1:0.#} m{2}); NumPad 7/1 turn; attach end {3} of {4} (X = next)",
                    proto.IsRoad ? "road" : "track", PlaceTool.TrackSnapRadius, PlaceTool.TrackSnapOn ? "" : ", snap off", r.AttachEnd + 1, r.EndCount);
            }
            r.Layout = LayoutAt(proto, catalog, r.Pose);
            if (r.Target.HasValue && r.Layout.Problem == null)
            {
                // A loop: another end of the new piece lands on an open end of the network it joins.
                var gap = TdbSession.Settings.JoinGap;
                var ends = TrackSnap.Ends(r.Layout);
                NetworkGroups.TryGetValue(r.Target.Value.Piece, out var group);
                for (var i = 0; i < ends.Count && !r.Loop; i++)
                {
                    if (i == r.AttachEnd) continue;
                    foreach (var open in OpenEndList)
                        if (open.IsRoad == proto.IsRoad && !open.Piece.Equals(r.Target.Value.Piece) && TrackGeometry.Distance(open.Outward, ends[i].Outward) <= gap
                            && NetworkGroups.TryGetValue(open.Piece, out var other) && other == group)
                        {
                            r.Loop = true;
                            break;
                        }
                }
                if (r.Loop) r.Status += " - closes a loop (allowed; Open Rails can crash on a loop without signals)";
                if (r.Link != null) r.Status += " - with a junction link";
            }
            if (r.Layout.Problem != null)
                r.Refused = "the shape's layout can't be worked out (" + r.Layout.Problem + ")";
            else if (TrackSnap.TilesTouched(r.Layout).Count > 2)
                r.Refused = "a track piece may touch at most two tiles (move it off the tile corner)";
            if (r.Refused != null) r.Status = "Refused: " + r.Refused;
            return r;
        }

        /// <summary>Where a single moved track piece would snap with its origin at position (in its tile): the solved pose, the
        /// piece end used and the open end joined. False when nothing is in reach; nearest = horizontal distance from the
        /// piece's ends to the nearest open end of its kind (float.MaxValue when there is none), why = reason.</summary>
        bool FindMoveSnap(EditorObject obj, Vector3 position, out SnapPose snap, out int pieceEnd, out PieceEnd target, out float nearest, out string why)
        {
            snap = default;
            pieceEnd = -1;
            target = default;
            nearest = float.MaxValue;
            why = null;
            var catalog = TdbSession.Catalog;
            if (!PlaceTool.TrackSnapOn) { why = "snap is off"; return false; }
            if (catalog == null) { why = "track database still loading"; return false; }
            if (!TdbSession.IsTrackPiece(obj.Source)) return false;
            var piece = TdbSession.PieceOf(obj);
            if (piece == null) return false;
            piece.Position = position;
            var layout = TrackPieces.Layout(piece, catalog);
            if (layout.Problem != null) { why = layout.Problem; return false; }
            var ends = TrackSnap.Ends(layout);
            var radius = PlaceTool.TrackSnapRadius;
            // Where the ends were before the drag (the object itself keeps its old place until the move is done).
            var before = TrackSnap.Ends(TrackPieces.Layout(TdbSession.PieceOf(obj), catalog));
            if (!TrackSnap.BestPair(ends, before, OpenEndsWithout(piece.Key).Where(e => !e.Piece.Equals(piece.Key)), radius, piece.IsRoad, out pieceEnd, out target, out nearest)) { why = "no open " + (piece.IsRoad ? "road" : "track") + " end in the loaded tiles"; return false; }
            if (nearest > radius)
            {
                why = string.Format(System.Globalization.CultureInfo.InvariantCulture, "the nearest open {0} end is {1:0.0} m from the piece's ends (snap radius {2:0.#} m)",
                    piece.IsRoad ? "road" : "track", nearest, radius);
                return false;
            }
            var proto = new TrackPiece { FileName = piece.FileName, ShapeIndex = piece.ShapeIndex, IsDynamic = piece.IsDynamic, IsRoad = piece.IsRoad };
            proto.DynamicSections.AddRange(piece.DynamicSections);
            if (!TrackSnap.Solve(proto, catalog, pieceEnd, target.Outward, PlaceTool.MatchGrade, out snap)) { why = "end " + (pieceEnd + 1) + " can't join that open end"; return false; }
            if ((snap.TileX != obj.TileX || snap.TileZ != obj.TileZ) && StaysInTile(obj) is string stays) { why = "the joined position is in another tile, and " + stays; return false; }
            return true;
        }

        /// <summary>Updater thread, during a drag of one track piece: the pose it would snap to (lime lines, yellow post), under Lock.</summary>
        readonly List<VertexPositionColor> MoveSnapLines = new List<VertexPositionColor>();
        readonly List<VertexPositionColor> MoveSnapBand = new List<VertexPositionColor>();

        void UpdateMoveSnapPreview(EditorObject obj, Vector3 position)
        {
            var lines = new List<VertexPositionColor>();
            var band = new List<VertexPositionColor>();
            try
            {
                var snaps = FindMoveSnap(obj, position, out var snap, out var end, out var target, out _, out _);
                if (PlaceTool.TrackSnapOn && TdbSession.PieceOf(obj) is TrackPiece dragged)
                {
                    var camera = Viewer.Camera;
                    var cameraPose = new TrackPose(camera.TileX, camera.TileZ, new Vector3(camera.Location.X, camera.Location.Y, camera.Location.Z), 0, 0, 0);
                    foreach (var e in OpenEndsWithout(dragged.Key))
                        if (e.IsRoad == dragged.IsRoad && !(snaps && e.Piece.Equals(target.Piece) && e.End == target.End) && TrackGeometry.Distance(e.Outward, cameraPose) <= PlaceTool.OpenEndMarkerRange)
                            AddPost(lines, e.Outward, 3f, OpenEndColor);
                }
                if (snaps)
                {
                    var piece = TdbSession.PieceOf(obj);
                    var proto = new TrackPiece { FileName = piece.FileName, ShapeIndex = piece.ShapeIndex, IsDynamic = piece.IsDynamic, IsRoad = piece.IsRoad };
                    proto.DynamicSections.AddRange(piece.DynamicSections);
                    var snappedLayout = LayoutAt(proto, TdbSession.Catalog, new PlacePose { TileX = snap.TileX, TileZ = snap.TileZ, P = snap.Position, Hpr = snap.Hpr });
                    AddLayoutLines(lines, snappedLayout, TrackGhostColor);
                    AddLayoutBand(band, snappedLayout, TrackGhostColor);
                    AddPost(lines, target.Outward, 5f, TargetEndColor);
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE track: snap preview: {0}", error.Message);
            }
            lock (Lock)
            {
                MoveSnapLines.Clear();
                MoveSnapLines.AddRange(lines);
                MoveSnapBand.Clear();
                MoveSnapBand.AddRange(band);
            }
        }

        /// <summary>UI thread, inside the move: a single dragged track piece snaps the end nearest an open end onto it.
        /// position = its new place (in its tile); on success position and rotation are changed. Under Lock.</summary>
        bool SnapMovedPiece(EditorObject obj, ref Vector3 position)
        {
            if (!TdbSession.IsTrackPiece(obj.Source)) return false;
            if (!FindMoveSnap(obj, position, out var snap, out var end, out var target, out var nearest, out var why))
            {
                // Say why when an open end was nearly in reach (user: "snap is on but it doesn't snap").
                if (why != null && (nearest <= PlaceTool.TrackSnapRadius * 4 || nearest == float.MaxValue || !PlaceTool.TrackSnapOn))
                {
                    Trace.TraceInformation("ORE track: moved piece not snapped: {0}", why);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not snapped: " + why);
                }
                return false;
            }
            position = InTileOf(obj, snap.TileX, snap.TileZ, snap.Position);
            obj.Source.Matrix3x3 = null;
            obj.Source.QDirection = QDirectionOf(snap.Hpr);
            Trace.TraceInformation("ORE track: moved piece {0} snapped end {1} onto {2} (error {3:0.0000} m)", obj.Source.UID, end + 1, target, snap.ErrorM);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Snapped onto an open track end");
            return true;
        }

        /// <summary>A place in some tile in the coordinates of the object's own tile (past +-1024 when it is in another).</summary>
        static Vector3 InTileOf(EditorObject obj, int tileX, int tileZ, Vector3 p) => new Vector3(p.X + (tileX - obj.TileX) * 2048f, p.Y, p.Z + (tileZ - obj.TileZ) * 2048f);

        // X on a selected piece: the open end it was snapped onto and the end used, so the next X turns it on the same joint.
        EditorObject XObject;
        PieceEnd XTarget;
        int XEnd;
        /// <summary>User cycle: step 0 = nearest end on the nearest open end, 1 .. ends-1 = the other ends (flipped) on it, then
        /// round again; Shift+X joins both ends with the current end. XFirstEnd = the end used at step 0.</summary>
        int XStep, XFirstEnd;
        int XTileX, XTileZ;
        Vector3 XPosition;

        static float XSnapSearch => Math.Max(0.5f, EditorSettings.Current.GetFloat("trackXSnapSearch", 50f));

        /// <summary>Updater thread, Select mode: X snaps the one selected unlocked track piece onto the nearest open end,
        /// adopting its angle (first press); the next presses flip it so each other end joins that open end in turn, then the
        /// cycle repeats. Shift+X joins both ends with the current end (dynamic track refitted, fixed shapes tilted).</summary>
        void HandleSelectedTrackX()
        {
            // User: Shift+X joins both ends with the end that is attached now (e.g. a switch flipped to its second pin).
            var both = ORE.EditorKeys.Pressed("SnapBothEnds");
            if (!both && !ORE.EditorKeys.Pressed("SnapNextEnd")) return;
            EditorObject obj;
            lock (Lock)
            {
                var chosen = Selected.Where(o => !o.Deleted).ToList();
                if (chosen.Count != 1 || !TdbSession.IsTrackPiece(chosen[0].Source))
                {
                    if (chosen.Any(o => TdbSession.IsTrackPiece(o.Source)))
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "X snaps one track piece at a time: select just one");
                    return;
                }
                obj = chosen[0];
            }
            if (obj.IsTrackLocked)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not snapped: the piece is in the TDB, so locked (Z takes it out)");
                return;
            }
            var catalog = TdbSession.Catalog;
            var piece = catalog == null ? null : TdbSession.PieceOf(obj);
            if (piece == null) return;
            var layout = TrackPieces.Layout(piece, catalog);
            if (layout.Problem != null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not snapped: the shape's layout can't be worked out (" + layout.Problem + ")");
                return;
            }
            var ends = TrackSnap.Ends(layout);
            if (ends.Count == 0) return;
            var p = obj.Source.Position;
            var again = ReferenceEquals(XObject, obj) && XTileX == obj.TileX && XTileZ == obj.TileZ
                && Math.Abs(XPosition.X - p.X) < 0.01f && Math.Abs(XPosition.Y - p.Y) < 0.01f && Math.Abs(XPosition.Z - p.Z) < 0.01f;
            if (again && !both)
            {
                XStep = (XStep + 1) % ends.Count;
                XEnd = (XFirstEnd + XStep) % ends.Count;
            }
            else if (again)
            {
                // Shift+X: same end, both ends joined.
            }
            else
            {
                PieceEnd? best = null;
                var bestEnd = -1;
                var bestD = XSnapSearch;
                foreach (var open in OpenEndsWithout(piece.Key))
                {
                    if (open.IsRoad != piece.IsRoad || open.Piece.Equals(piece.Key)) continue;
                    for (var k = 0; k < ends.Count; k++)
                    {
                        var d = TrackGeometry.Delta(ends[k].Outward, open.Outward);
                        var h = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
                        if (h < bestD) { bestD = h; best = open; bestEnd = k; }
                    }
                }
                if (best == null)
                {
                    XObject = null;
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Not snapped: no open {0} end within {1:0.#} m", piece.IsRoad ? "road" : "track", XSnapSearch));
                    return;
                }
                XTarget = best.Value;
                XEnd = bestEnd;
                XFirstEnd = bestEnd;
                XStep = 0;
            }
            var bothStep = both;
            var proto = new TrackPiece { FileName = piece.FileName, ShapeIndex = piece.ShapeIndex, IsDynamic = piece.IsDynamic, IsRoad = piece.IsRoad };
            proto.DynamicSections.AddRange(piece.DynamicSections);
            if (!TrackSnap.Solve(proto, catalog, XEnd, XTarget.Outward, PlaceTool.MatchGrade, out var snap))
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not snapped: end " + (XEnd + 1) + " can't join that open end");
                return;
            }
            if ((snap.TileX != obj.TileX || snap.TileZ != obj.TileZ) && StaysInTile(obj) is string stays)
            {
                XObject = null;
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not snapped: the joined position is in another tile, and " + stays);
                return;
            }
            // In the coordinates of the tile it is in now: turned about the joint its origin can land past the border (user), then
            // CrossTileBorders takes it to that tile.
            Vector3 Rounded(SnapPose s)
            {
                var at = InTileOf(obj, s.TileX, s.TileZ, s.Position);
                return new Vector3((float)Math.Round(at.X, 3), (float)Math.Round(at.Y, 3), (float)Math.Round(at.Z, 3));
            }
            var position = Rounded(snap);
            var hpr = snap.Hpr;
            // Between two pieces (user): the piece's other end near another open end joins that one too, seamlessly.
            var snappedLayout = LayoutAt(proto, catalog, new PlacePose { TileX = snap.TileX, TileZ = snap.TileZ, P = snap.Position, Hpr = snap.Hpr });
            var snappedEnds = snappedLayout.Problem == null ? TrackSnap.Ends(snappedLayout) : new List<PieceEnd>();
            var reach = piece.IsDynamic ? Math.Max(PlaceTool.TrackSnapRadius, piece.DynamicSections.Sum(d => d.Length)) : PlaceTool.TrackSnapRadius;
            PieceEnd? second = null;
            var farEnd = -1;
            var secondD = reach;
            foreach (var open in OpenEndsWithout(piece.Key))
            {
                if (open.IsRoad != piece.IsRoad || open.Piece.Equals(piece.Key) || open.Piece.Equals(XTarget.Piece) && open.End == XTarget.End) continue;
                for (var k = 0; k < snappedEnds.Count; k++)
                {
                    if (k == XEnd) continue;
                    var d = TrackGeometry.Delta(snappedEnds[k].Outward, open.Outward);
                    var h = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
                    if (h < secondD) { secondD = h; second = open; farEnd = k; }
                }
            }
            if (!bothStep) second = null;   // user: only Shift+X joins both ends
            if (bothStep && !second.HasValue)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Shift+X: no second open end near the piece's other end, so only one end is joined");
            if (second.HasValue && piece.IsDynamic && obj.Source is DyntrackObj)
            {
                var bridge = BridgePlan(XTarget.Outward, second.Value.Outward, catalog, piece.IsRoad, out var why);
                if (bridge == null)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Joined one end only: the dynamic track can't reach the other open end smoothly (" + why + ")");
                }
                else
                {
                    var bridgePose = new PlacePose { TileX = bridge.TileX, TileZ = bridge.TileZ, P = bridge.Position, Hpr = bridge.Hpr };
                    var sections = bridge.Sections.ToList();
                    var first = XTarget;
                    var other = second.Value;
                    lock (Lock)
                        PendingUiActions.Add(() =>
                        {
                            var problem = ReplaceDynamicAt(obj, bridgePose, sections, null, "join dynamic track at both ends", out _);
                            if (problem != null)
                                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not joined: " + problem);
                        });
                    XObject = null;
                    Trace.TraceInformation("ORE track: X fitted dynamic track {0} between {1} and {2}: {3}", piece.Key, first, other, string.Join(", ", sections));
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Joined at both ends: dynamic track refitted to {0:0.##} m ({1} sections, grade {2:0.#} {3})", bridge.Length, sections.Count, GradeUnits.FromRise(bridge.Rise), GradeUnits.Label));
                    return;
                }
            }
            string secondNote = null;
            if (second.HasValue)
            {
                var a = snappedEnds[farEnd].Outward;
                var b = second.Value.Outward;
                var gap = TrackGeometry.Distance(a, b);
                var turn = Math.Abs(MathHelper.ToDegrees(TrackGeometry.HeadingDifference(a.AY + MathHelper.Pi, b.AY)));
                if (gap <= 0.001f && turn <= 0.01f)
                    secondNote = "; the other end meets an open end too";
                else if (FitBetween(proto, catalog, XEnd, farEnd, XTarget.Outward, second.Value.Outward, out var fitted, out var fitGap, out var turnDeg, out var gradeRise))
                {
                    // User: between two pieces a fixed shape is turned / tilted about the joined end so its other end lands too.
                    position = Rounded(fitted);
                    hpr = fitted.Hpr;
                    secondNote = string.Format(System.Globalization.CultureInfo.InvariantCulture, "; both ends joined (grade {0:0.##} {1}, other end off by {2:0.###} m)",
                        GradeUnits.FromRise(gradeRise), GradeUnits.Label, fitGap);
                }
                else
                    secondNote = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "; the other end misses the next open end by {0:0.###} m (only the grade adapts: no sideways turn, no stretch; use dynamic track there)",
                        Math.Abs(fitGap));
            }
            XObject = obj;
            XTileX = obj.TileX;
            XTileZ = obj.TileZ;
            XPosition = position;
            PlacePose? Change(EditorObject o, PlacePose pose)
            {
                pose.P = position;
                pose.Hpr = hpr;
                return pose;
            }
            lock (Lock)
                PendingTransforms.Add((new List<EditorObject> { obj }, Change, "snap track piece", false));
            Trace.TraceInformation("ORE track: X snapped piece {0} end {1} of {2} onto {3} (error {4:0.0000} m)", piece.Key, XEnd + 1, ends.Count, XTarget, snap.ErrorM);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format("Snapped end {0} of {1} onto an open {2} end{3} (X = {4}){5}", XEnd + 1, ends.Count, piece.IsRoad ? "road" : "track", bothStep ? ", both ends" : "",
                ends.Count > 1 ? "next end, Shift+X = both ends" : "again", secondNote ?? ""));
        }

        /// <summary>A fixed shape joined by end attach to open end a, tilted (grade only; user: no sideways turn) about that joint so
        /// its end far lands on open end b. True when it lands within the join gap; gap = how far off the far end stays (for false:
        /// signed, + = the shape is too short), turnDeg = heading change, rise = the grade used.</summary>
        static bool FitBetween(TrackPiece proto, TsectionCatalog catalog, int attach, int far, TrackPose a, TrackPose b, out SnapPose result, out float gap, out float turnDeg, out float rise)
        {
            result = default;
            gap = float.MaxValue;
            turnDeg = 0;
            rise = GradeUnits.RiseOfAx(a.AX);
            const float yaw = 0f;
            float Elevation(Vector3 d) => (float)Math.Atan2(d.Y, Math.Sqrt(d.X * d.X + d.Z * d.Z));
            var toB = TrackGeometry.Delta(a, b);
            for (var iteration = 0; iteration < 10; iteration++)
            {
                var target = a;
                target.AY = a.AY + yaw;
                if (!TrackSnap.Solve(proto, catalog, attach, target, true, out var s, GradeUnits.AxOfRise(rise))) return false;
                var layout = LayoutAt(proto, catalog, new PlacePose { TileX = s.TileX, TileZ = s.TileZ, P = s.Position, Hpr = s.Hpr });
                if (layout.Problem != null) return false;
                var ends = TrackSnap.Ends(layout);
                if (far >= ends.Count) return false;
                var toF = TrackGeometry.Delta(a, ends[far].Outward);
                result = s;
                gap = TrackGeometry.Distance(ends[far].Outward, b);
                var dpitch = Elevation(toB) - Elevation(toF);
                // User: no sideways turn; the heading stays the joined section's, only the grade (tilt) adapts.
                if (Math.Abs(dpitch) < 1e-6f) break;
                rise = MathHelper.Clamp(rise + (float)(Math.Sin(Elevation(toB)) - Math.Sin(Elevation(toF))), -0.5f, 0.5f);
            }
            turnDeg = Math.Abs(MathHelper.ToDegrees(yaw));
            if (gap <= TdbSession.Settings.JoinGap) return true;
            return false;
        }

        /// <summary>Work the updater thread hands to the UI thread (run by ApplyPendingPlacement). Under Lock.</summary>
        readonly List<Action> PendingUiActions = new List<Action>();

        /// <summary>DynamicTrackPlan.Bridge within the section limit (Settings > Track).</summary>
        static DynObjectPlan BridgePlan(TrackPose a, TrackPose b, TsectionCatalog catalog, bool road, out string why)
        {
            var plan = DynamicTrackPlan.Bridge(a, b, catalog, road, out why);
            if (plan == null) return null;
            PlaceTool.ApplySectionLimit();
            if (DynamicTrackBlocks.TooMany(plan.Sections.Count)) { why = "too many sections"; return null; }
            return plan;
        }

        /// <summary>UI thread: place Dyntracks (pose + sections each) as one undo step; laid pieces go in as pending adds when pendingAdd.</summary>
        public List<EditorObject> PlaceDynamic(IList<(PlacePose Pose, List<DynSection> Sections)> items, bool road, string profile, string label, bool pendingAdd)
        {
            var request = new PlaceRequest
            {
                Poses = items.Select(i => i.Pose).ToList(),
                DynSections = items.Select(i => i.Sections).ToList(),
                DynRoad = road,
                DynProfile = string.IsNullOrEmpty(profile) ? DefaultDynProfileId(road) : profile,
                Label = label,
                Track = pendingAdd,
            };
            var (placed, problems) = PlaceNow(request);
            foreach (var problem in problems.Distinct().Take(5))
                Trace.TraceWarning("ORE track: {0}", problem);
            return placed;
        }

        /// <summary>F2 Sections: replace a dynamic track (not locked) by one with these sections, same place.</summary>
        public string ReplaceDynamic(EditorObject old, List<DynSection> sections, string profile = null) => ReplaceDynamic(old, sections, profile, out _);

        /// <summary>As above; created = the new dynamic track.</summary>
        public string ReplaceDynamic(EditorObject old, List<DynSection> sections, string profile, out EditorObject created)
        {
            created = null;
            if (!(old?.Source is DyntrackObj dyn) || old.Deleted) return "not a dynamic track";
            if (old.IsTrackLocked) return "in the TDB, so locked (Z takes it out)";
            PlaceTool.ApplySectionLimit();
            if (sections.Count == 0 || DynamicTrackBlocks.TooMany(sections.Count)) return "a dynamic track has " + DynamicTrackBlocks.LimitText + " sections (Settings > Track)";
            var pose = new PlacePose { TileX = old.TileX, TileZ = old.TileZ, P = new Vector3(dyn.Position.X, dyn.Position.Y, dyn.Position.Z), Hpr = HeadingPitchRoll(old) };
            return ReplaceDynamicAt(old, pose, sections, profile, "change dynamic track sections", out created);
        }

        /// <summary>UI thread: replace a dynamic track (not locked) by one with these sections at pose, one undo step.</summary>
        public string ReplaceDynamicAt(EditorObject old, PlacePose pose, List<DynSection> sections, string profile, string label, out EditorObject created)
        {
            created = null;
            if (!(old?.Source is DyntrackObj dyn) || old.Deleted) return "not a dynamic track";
            if (old.IsTrackLocked) return "in the TDB, so locked (Z takes it out)";
            PlaceTool.ApplySectionLimit();
            if (sections.Count == 0 || DynamicTrackBlocks.TooMany(sections.Count)) return "a dynamic track has " + DynamicTrackBlocks.LimitText + " sections (Settings > Track)";
            var pending = TdbSession.IsPendingAdd(old);
            var before = EditHistory.Count;
            var placed = PlaceDynamic(new[] { (pose, sections) }, dyn.IsRoad, profile ?? dyn.ShapeTemplate, label, pending || !TdbSession.IsLocked(old));
            if (placed.Count == 0) return "the new dynamic track could not be made (see F10)";
            created = placed[0];
            SetDeleted(new List<EditorObject> { old }, true);
            EditHistory.Done(new DeleteAction(this, new List<EditorObject> { old }));
            EditHistory.CombineLast(EditHistory.Count - before, label);
            return null;
        }

        /// <summary>Rise per metre of a track piece's first section (null when unknown).</summary>
        public static float? GradeOf(EditorObject obj)
        {
            var catalog = TdbSession.Catalog;
            var piece = TdbSession.PieceOf(obj);
            if (catalog == null || piece == null) return null;
            var layout = TrackPieces.Layout(piece, catalog);
            if (layout.Problem != null || layout.Paths.Count == 0 || layout.Paths[0].Count == 0) return null;
            return GradeUnits.RiseOfAx(layout.Paths[0][0].Start.AX);
        }

        /// <summary>The pitch (degrees) that gives a track piece this rise per metre, keeping heading and roll.</summary>
        public static float? PitchForGrade(EditorObject obj, float rise)
        {
            var catalog = TdbSession.Catalog;
            var piece = TdbSession.PieceOf(obj);
            if (catalog == null || piece == null) return null;
            var hpr = HeadingPitchRoll(obj);
            float RiseAt(float pitch)
            {
                piece.Rotation = TrackSnap.MstsRotation(new Vector3(hpr.X, pitch, hpr.Z));
                var l = TrackPieces.Layout(piece, catalog);
                return l.Problem != null || l.Paths.Count == 0 || l.Paths[0].Count == 0 ? float.NaN : GradeUnits.RiseOfAx(l.Paths[0][0].Start.AX);
            }
            var p = hpr.Y;
            for (var i = 0; i < 6; i++)
            {
                var r0 = RiseAt(p);
                var r1 = RiseAt(p + 0.01f);
                if (float.IsNaN(r0) || float.IsNaN(r1) || Math.Abs(r1 - r0) < 1e-9f) return null;
                var step = (rise - r0) / ((r1 - r0) / 0.01f);
                p += step;
                if (Math.Abs(step) < 1e-5f) break;
            }
            return p;
        }

        static bool AttachIsJunction(TrackPiece proto, TsectionCatalog catalog, int attachEnd)
        {
            var ends = TrackSnap.Ends(LayoutAt(proto, catalog, new PlacePose()));
            return ends.Count > 0 && ends[attachEnd % ends.Count].AtJunction;
        }

        static PieceLayout LayoutAt(TrackPiece proto, TsectionCatalog catalog, PlacePose pose)
        {
            var piece = new TrackPiece
            {
                Key = new PieceKey(pose.TileX, pose.TileZ, -1),
                FileName = proto.FileName,
                ShapeIndex = proto.ShapeIndex,
                IsDynamic = proto.IsDynamic,
                IsRoad = proto.IsRoad,
                Position = pose.P,
                Rotation = TrackSnap.MstsRotation(pose.Hpr),
            };
            piece.DynamicSections.AddRange(proto.DynamicSections);
            return TrackPieces.Layout(piece, catalog);
        }

        /// <summary>Rise per metre from the joined end to the ground under the far end of the piece (null when unknown).</summary>
        float? TerrainRise(TrackPiece proto, TsectionCatalog catalog, SnapPose snap, int attachEnd, TrackPose target)
        {
            var layout = LayoutAt(proto, catalog, new PlacePose { TileX = snap.TileX, TileZ = snap.TileZ, P = snap.Position, Hpr = snap.Hpr });
            if (layout.Problem != null) return null;
            var ends = TrackSnap.Ends(layout);
            if (ends.Count < 2) return null;
            // The end farthest from the joined end.
            var far = ends.OrderByDescending(e => TrackGeometry.Distance(e.Outward, target)).First().Outward;
            var d = TrackGeometry.Delta(target, far);
            var horizontal = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
            if (horizontal < 0.5f) return null;
            var ground = GroundAtWorld(far.TileX, far.TileZ, far.P.X, far.P.Z);
            if (float.IsNaN(ground)) return null;
            return (ground - target.P.Y) / horizontal;
        }

        Vector3 CameraRelative(in TrackPose p)
        {
            var camera = Viewer.Camera;
            return new Vector3((p.TileX - camera.TileX) * 2048f + p.P.X, p.P.Y, -((p.TileZ - camera.TileZ) * 2048f + p.P.Z));
        }

        /// <summary>Centre lines of a layout, a little above the rails, every 2 m along curves.</summary>
        void AddLayoutLines(List<VertexPositionColor> lines, PieceLayout layout, Color color)
        {
            if (layout == null || layout.Problem != null) return;
            var lift = new Vector3(0, 0.3f, 0);
            foreach (var s in layout.Segments)
            {
                var length = s.Length;
                var steps = s.Geom != null && s.Geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(length / 2f)) : 1;
                var previous = CameraRelative(s.Start) + lift;
                for (var i = 1; i <= steps; i++)
                {
                    var p = i == steps ? s.End : TrackGeometry.Advance(s.Start, s.Geom, length * i / steps);
                    var next = CameraRelative(p) + lift;
                    lines.Add(new VertexPositionColor(previous, color));
                    lines.Add(new VertexPositionColor(next, color));
                    previous = next;
                }
            }
        }

        /// <summary>User: snap previews as easy to see as the spike path ribbon: a band as wide as the gauge, 0.3 to 0.4 m above
        /// the track line, along every path of the layout.</summary>
        void AddLayoutBand(List<VertexPositionColor> band, PieceLayout layout, Color color)
        {
            if (layout == null || layout.Problem != null) return;
            var gauge = SpikeGauge();
            foreach (var s in layout.Segments)
            {
                var length = s.Length;
                var steps = s.Geom != null && s.Geom.IsCurve ? Math.Max(2, (int)Math.Ceiling(length)) : 1;
                var line = new List<TrackPose> { s.Start };
                for (var i = 1; i <= steps; i++)
                    line.Add(i == steps ? s.End : TrackGeometry.Advance(s.Start, s.Geom, length * i / steps));
                AddBand(band, line, gauge, color);
            }
        }

        void AddPost(List<VertexPositionColor> lines, in TrackPose at, float height, Color color, float tick = 0.6f)
        {
            var p = CameraRelative(at);
            lines.Add(new VertexPositionColor(p, color));
            lines.Add(new VertexPositionColor(p + new Vector3(0, height, 0), color));
            // A short tick along the end's outward direction, so the way new track leaves is visible.
            var forward = CameraRelative(TrackGeometry.Advance(at, UnitStraight, 1)) - p;
            var top = p + new Vector3(0, height, 0);
            lines.Add(new VertexPositionColor(top, color));
            lines.Add(new VertexPositionColor(top + forward * tick * 3, color));
        }

        /// <summary>Open-end posts near the camera, the snap target (yellow) and the ghost's attach end (magenta). Under Lock.</summary>
        void AddEndMarkers(TrackPoseResult result)
        {
            var camera = Viewer.Camera;
            var range = PlaceTool.OpenEndMarkerRange;
            var cameraPose = new TrackPose(camera.TileX, camera.TileZ, new Vector3(camera.Location.X, camera.Location.Y, camera.Location.Z), 0, 0, 0);
            var road = ProtoRoad;
            foreach (var e in OpenEndList)
            {
                if (e.IsRoad != road) continue;
                if (TrackGeometry.Distance(e.Outward, cameraPose) > range) continue;
                var isTarget = result.Target.HasValue && result.Target.Value.Piece == e.Piece && result.Target.Value.End == e.End;
                AddPost(TrackGhostLines, e.Outward, isTarget ? 5f : 3f, isTarget ? TargetEndColor : OpenEndColor);
            }
            if (result.Layout != null && result.Layout.Problem == null)
            {
                var ends = TrackSnap.Ends(result.Layout);
                if (ends.Count > 0)
                    AddPost(TrackGhostLines, ends[result.AttachEnd % ends.Count].Outward, 2f, AttachEndColor, 0.3f);
            }
        }

        static readonly SectionGeom UnitStraight = new SectionGeom { StraightLength = 1 };

        bool ProtoRoad => PlaceTool.Entry?.IsRoadShape ?? false;

        /// <summary>Under Lock (PrepareFrame): the track ghost's lines and the open-end posts.</summary>
        void PrepareTrackGhost(RenderFrame frame)
        {
            if (!TrackGhostValid || TrackGhostLines.Count < 2) return;
            var identity = Matrix.Identity;
            if (TrackGhostBand.Count >= 3)
                frame.AddPrimitive(BoxMaterial, new TrianglePrimitive(TrackGhostBand.ToArray()), RenderPrimitiveGroup.World, ref identity);
            frame.AddPrimitive(BoxMaterial, new LinePrimitive(TrackGhostLines.ToArray()), RenderPrimitiveGroup.World, ref identity);
        }
    }
}
