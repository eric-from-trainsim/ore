// ORE - Other Route Editor
// File: TrackDb/TrackPieces.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:38 UTC  Created (P1). Track pieces from the .w files (TrackObj and DynamicTrack) and their layout
//                         in TDB terms: one segment per tsection section along each path, path ends numbered in
//                         order (a path's start, then its end; paths that start at the same
//                         point share the start number and make a junction there), and the place and direction of
//                         every segment. Road shapes (tsection RoadShape, DynamicTrack road flag) go to the RDB.
//   2026-12-20 18:25 UTC  ReadRoute leaves out NotInDatabase pieces (spike switch overlay dynamic track, visual only). // EXPERIMENTAL-SPIKESWITCH
//   2026-12-21 04:22 UTC  P4 check: ReadRoute / Read can also collect the .w item objects and their TrItemIds (WorldItemRef, ItemRefOf)
//                         for Check TDB's "item id missing or placeholder" finding.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-28 17:23 UTC  ReadRoute tells how far it is (WorkProgress).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using MstsWorldFile = Orts.Formats.Msts.WorldFile;

namespace ORE.TrackDb
{
    /// <summary>A track or road piece from a .w file.</summary>
    public sealed class TrackPiece
    {
        public PieceKey Key;
        public string WFile;
        public string FileName;
        /// <summary>tsection TrackShape number (SectionIdx in the .w).</summary>
        public uint ShapeIndex;
        public bool IsDynamic;
        public bool IsRoad;
        /// <summary>Position in its tile, MSTS coordinates.</summary>
        public Vector3 Position;
        /// <summary>.w QDirection (A B C D).</summary>
        public Quaternion Rotation = Quaternion.Identity;
        /// <summary>DynamicTrack sections in order (section number and shape).</summary>
        public readonly List<SectionGeom> DynamicSections = new List<SectionGeom>();

        public override string ToString() => (IsDynamic ? "DynamicTrack " : "TrackObj ") + Key + " " + FileName + " shape " + ShapeIndex;
    }

    /// <summary>A .w item object (signal, speed post, platform, siding, level crossing, pickup, hazard, car spawner) and the
    /// TrItemId values it points at (db 0 = TDB, 1 = RDB).</summary>
    public sealed class WorldItemRef
    {
        public PieceKey Key;
        public string WFile;
        public string Kind;
        public string FileName;
        public Vector3 Position;
        public List<(int Db, int Id)> Ids = new List<(int, int)>();
        public override string ToString() => Kind + " " + Key + " (" + WFile + ")";
    }

    /// <summary>One section of one path of a piece, in the path's own direction.</summary>
    public sealed class PieceSegment
    {
        public PieceKey Piece;
        public uint ShapeIndex;
        public int Path;
        public int IndexInPath;
        public uint SectionIndex;
        public SectionGeom Geom;
        /// <summary>Path end numbers of the path this segment is on: start, end.</summary>
        public int EndFrom, EndTo;
        public TrackPose Start, End;
        /// <summary>First / last segment of its path.</summary>
        public bool PathFirst, PathLast;
        public float Length => Geom?.Length ?? 0;
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0} path {1}.{2} sect {3} ({4}->{5})", Piece, Path, IndexInPath, SectionIndex, EndFrom, EndTo);
    }

    /// <summary>A junction point of a piece: two or more paths start there.</summary>
    public sealed class PieceJunction
    {
        public PieceKey Piece;
        public uint ShapeIndex;
        public int End;
        /// <summary>Place of the switch points; heading as the paths leave (the TDB node faces the other way).</summary>
        public TrackPose Pose;
        /// <summary>Paths that start here, in tsection order (these become the junction's out pins).</summary>
        public readonly List<int> Paths = new List<int>();
    }

    public sealed class PieceLayout
    {
        public TrackPiece Piece;
        public readonly List<List<PieceSegment>> Paths = new List<List<PieceSegment>>();
        public readonly List<PieceJunction> Junctions = new List<PieceJunction>();
        public string Problem;
        public IEnumerable<PieceSegment> Segments => Paths.SelectMany(p => p);
    }

    public static class TrackPieces
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const uint NoSection = 1000000;

        /// <summary>Test hook: Open Rails finds the tile in a .w path by looking for "\WORLD\W" (Windows paths).</summary>
        public static Func<string, string> OrtsWorldPath = p => p;

        /// <summary>Tile numbers from a .w file name (w-012345+012345.w).</summary>
        public static bool TileOf(string fileName, out int tileX, out int tileZ)
        {
            tileX = tileZ = 0;
            var name = Path.GetFileName(fileName);
            return name.Length >= 15
                && int.TryParse(name.Substring(1, 7), NumberStyles.AllowLeadingSign, Inv, out tileX)
                && int.TryParse(name.Substring(8, 7), NumberStyles.AllowLeadingSign, Inv, out tileZ);
        }

        public static string WorldFileName(int tileX, int tileZ) =>
            string.Format(Inv, "w{0}{1:000000}{2}{3:000000}.w", tileX < 0 ? "-" : "+", Math.Abs(tileX), tileZ < 0 ? "-" : "+", Math.Abs(tileZ));

        /// <summary>Track and road pieces of one .w file.</summary>
        public static List<TrackPiece> Read(string path, TsectionCatalog catalog, List<WorldItemRef> itemRefs = null)
        {
            var list = new List<TrackPiece>();
            if (!TileOf(path, out var tileX, out var tileZ)) return list;
            var world = new MstsWorldFile(OrtsWorldPath(path));
            var name = Path.GetFileName(path);
            foreach (var obj in world.Tr_Worldfile)
            {
                var piece = FromWorldObject(obj, tileX, tileZ, name, catalog);
                if (piece != null) list.Add(piece);
                else if (itemRefs != null)
                {
                    var r = ItemRefOf(obj, tileX, tileZ, name);
                    if (r != null) itemRefs.Add(r);
                }
            }
            return list;
        }

        /// <summary>The track / road database items a .w item object points at (TrItemId db id), null for objects with none
        /// (sound regions live in the .ws files and are not read here).</summary>
        public static WorldItemRef ItemRefOf(WorldObject obj, int tileX, int tileZ, string wFile)
        {
            var ids = new List<(int Db, int Id)>();
            string kind;
            switch (obj)
            {
                case SignalObj s:
                    kind = "Signal";
                    if (s.SignalUnits?.Units != null) ids.AddRange(s.SignalUnits.Units.Select(u => (0, (int)u.TrItem)));
                    break;
                case SpeedPostObj p: kind = "Speed post"; ids.AddRange(p.trItemIDList.Select(t => (t.db, t.dbID))); break;
                case PlatformObj t: kind = "Platform"; ids.AddRange(t.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case SidingObj t: kind = "Siding"; ids.AddRange(t.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case LevelCrossingObj l: kind = "Level crossing"; ids.AddRange(l.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case PickupObj k: kind = "Pickup"; ids.AddRange(k.TrItemIDList.Select(x => (x.db, x.dbID))); break;
                case HazardObj h: kind = "Hazard"; ids.Add((0, h.itemId)); break;
                case CarSpawnerObj c: kind = "Car spawner"; ids.AddRange(c.trItemIDList.Select(x => (x.db, x.dbID))); break;
                default: return null;
            }
            return new WorldItemRef
            {
                Key = new PieceKey(tileX, tileZ, (int)obj.UID), WFile = wFile, Kind = kind, FileName = obj.FileName,
                Position = Position(obj), Ids = ids,
            };
        }

        /// <summary>A track or road piece from a .w object (TrackObj or DynamicTrack), null for anything else.</summary>
        public static TrackPiece FromWorldObject(WorldObject obj, int tileX, int tileZ, string wFile, TsectionCatalog catalog)
        {
            if (obj is TrackObj track)
            {
                var piece = new TrackPiece
                {
                    Key = new PieceKey(tileX, tileZ, (int)track.UID),
                    WFile = wFile,
                    FileName = track.FileName,
                    ShapeIndex = track.SectionIdx,
                    Position = Position(track),
                    Rotation = Rotation(track),
                };
                piece.IsRoad = catalog.IsRoadShape(piece.ShapeIndex);
                return piece;
            }
            if (obj is DyntrackObj dyn)
            {
                var piece = new TrackPiece
                {
                    Key = new PieceKey(tileX, tileZ, (int)dyn.UID),
                    WFile = wFile,
                    FileName = dyn.FileName,
                    ShapeIndex = dyn.SectionIdx,
                    IsDynamic = true,
                    IsRoad = dyn.IsRoad,
                    Position = Position(dyn),
                    Rotation = Rotation(dyn),
                };
                if (dyn.trackSections != null)
                {
                    foreach (var s in dyn.trackSections)
                    {
                        if (s.UiD >= NoSection) continue;
                        var geom = new SectionGeom { Index = s.UiD };
                        if (s.isCurved != 0)
                        {
                            geom.Radius = s.param2;
                            geom.AngleDegrees = MathHelper.ToDegrees(s.param1);
                        }
                        else
                            geom.StraightLength = s.param1;
                        catalog.AddDynamicSection(geom);
                        piece.DynamicSections.Add(catalog.Section(s.UiD) ?? geom);
                    }
                }
                return piece;
            }
            return null;
        }

        static Vector3 Position(WorldObject obj) =>
            obj.Position == null ? Vector3.Zero : new Vector3(obj.Position.X, obj.Position.Y, obj.Position.Z);

        static Quaternion Rotation(WorldObject obj)
        {
            if (obj.QDirection != null)
                return new Quaternion(obj.QDirection.A, obj.QDirection.B, obj.QDirection.C, obj.QDirection.D);
            if (obj.Matrix3x3 != null)
            {
                // Same XNA matrix Open Rails builds (Scenery.WorldPositionFromMSTSLocation), back to an MSTS quaternion.
                var m = obj.Matrix3x3;
                var x = Matrix.Identity;
                x.M11 = m.AX; x.M12 = m.AY; x.M13 = -m.AZ;
                x.M21 = m.BX; x.M22 = m.BY; x.M23 = -m.BZ;
                x.M31 = -m.CX; x.M32 = -m.CY; x.M33 = m.CZ;
                var q = Quaternion.CreateFromRotationMatrix(x);
                return new Quaternion(q.X, q.Y, -q.Z, q.W);
            }
            return Quaternion.Identity;
        }

        /// <summary>Pieces that are not track database pieces (spike switch overlay dynamic track), or null.</summary>
        public static Func<PieceKey, bool> NotInDatabase; // EXPERIMENTAL-SPIKESWITCH

        /// <summary>Every track and road piece of a route (background thread).</summary>
        public static List<TrackPiece> ReadRoute(string routePath, TsectionCatalog catalog, List<string> problems, Action<string> progress = null,
            List<WorldItemRef> itemRefs = null)
        {
            var list = new List<TrackPiece>();
            var folder = Path.Combine(routePath, "WORLD");
            if (!Directory.Exists(folder))
            {
                problems?.Add("No WORLD folder in the route.");
                return list;
            }
            var files = Directory.GetFiles(folder, "w*.w");
            WorkProgress.Step("Reading the world files", 0, 1, files.Length);
            for (var i = 0; i < files.Length; i++)
            {
                WorkProgress.At(i);
                if (i % 100 == 0) progress?.Invoke(string.Format(Inv, "Reading .w files {0} of {1}...", i, files.Length));
                try
                {
                    var skip = NotInDatabase; // EXPERIMENTAL-SPIKESWITCH
                    list.AddRange(Read(files[i], catalog, itemRefs).Where(p => skip == null || !skip(p.Key)));
                }
                catch (Exception error)
                {
                    problems?.Add(Path.GetFileName(files[i]) + ": " + error.Message);
                }
            }
            return list;
        }

        /// <summary>The piece's paths and junctions in TDB terms.</summary>
        public static PieceLayout Layout(TrackPiece piece, TsectionCatalog catalog)
        {
            var layout = new PieceLayout { Piece = piece };
            // Paths: start offset, angle and sections.
            var paths = new List<(Vector3 Offset, float Angle, List<SectionGeom> Sections)>();
            if (piece.IsDynamic)
            {
                if (piece.DynamicSections.Count == 0)
                {
                    layout.Problem = "dynamic track with no sections";
                    return layout;
                }
                paths.Add((Vector3.Zero, 0, piece.DynamicSections.ToList()));
            }
            else
            {
                var shape = catalog.Shape(piece.ShapeIndex);
                if (shape?.SectionIdxs == null || shape.SectionIdxs.Length == 0)
                {
                    layout.Problem = "track shape " + piece.ShapeIndex + " not in tsection.dat";
                    return layout;
                }
                foreach (var path in shape.SectionIdxs)
                {
                    if (path == null) continue;
                    var sections = new List<SectionGeom>();
                    foreach (var idx in path.TrackSections ?? new uint[0])
                    {
                        var g = catalog.Section(idx);
                        if (g == null)
                        {
                            layout.Problem = "section " + idx + " of track shape " + piece.ShapeIndex + " not in tsection.dat";
                            return layout;
                        }
                        sections.Add(g);
                    }
                    paths.Add((new Vector3((float)path.X, (float)path.Y, (float)path.Z), (float)path.A, sections));
                }
            }

            // End numbers: a start shared with an earlier path reuses its number (junction).
            var startNumbers = new Dictionary<long, int>();
            var junctions = new Dictionary<int, PieceJunction>();
            var next = 0;
            for (var p = 0; p < paths.Count; p++)
            {
                var (offset, angle, sections) = paths[p];
                var key = (long)Math.Round(offset.X * 100) * 100000000L + (long)Math.Round(offset.Y * 100) * 10000L + (long)Math.Round(offset.Z * 100);
                int from;
                var shared = startNumbers.TryGetValue(key, out from);
                if (!shared)
                {
                    from = next++;
                    startNumbers[key] = from;
                }
                var to = next++;
                var pose = TrackGeometry.PathStart(piece.Key.TileX, piece.Key.TileZ, piece.Position, piece.Rotation, offset, angle);
                if (shared)
                {
                    if (!junctions.TryGetValue(from, out var j))
                    {
                        j = new PieceJunction { Piece = piece.Key, ShapeIndex = piece.ShapeIndex, End = from, Pose = layout.Paths.First(x => x.Count > 0 && x[0].EndFrom == from)[0].Start };
                        j.Paths.Add(layout.Paths.FindIndex(x => x.Count > 0 && x[0].EndFrom == from));
                        junctions.Add(from, j);
                        layout.Junctions.Add(j);
                    }
                    j.Paths.Add(p);
                }
                var list = new List<PieceSegment>();
                for (var s = 0; s < sections.Count; s++)
                {
                    var end = TrackGeometry.Advance(pose, sections[s]);
                    list.Add(new PieceSegment
                    {
                        Piece = piece.Key, ShapeIndex = piece.ShapeIndex, Path = p, IndexInPath = s,
                        SectionIndex = sections[s].Index, Geom = sections[s],
                        EndFrom = from, EndTo = to, Start = pose, End = end,
                        PathFirst = s == 0, PathLast = s == sections.Count - 1,
                    });
                    pose = end;
                }
                layout.Paths.Add(list);
            }
            return layout;
        }
    }
}
