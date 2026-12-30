// ORE - Other Route Editor
// File: TrackDb/DynamicTrack.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 14:04 UTC  Created (P3 track laying). Dynamic track (.w Dyntrack) building blocks:
//                           DynSection          one section: straight (length) or curve (angle in radians, signed; radius),
//                                               as the .w TrackSection and the route tsection.dat hold them
//                           TrackGrade          MSTS pitch (AX) <-> rise per metre, sign measured on the layout code
//                           DynamicTrackBlocks  the .w block: UiD, TrackSections (always exactly 5 TrackSection blocks:
//                                               Open Rails reads 5; unused ones have section 4294967295),
//                                               SectionIdx (the route TrackPath), Elevation, [ShapeTemplate = track profile],
//                                               CollideFlags 39, StaticFlags (00100000 track, 00100100 road: bit 0x100 is
//                                               Open Rails' road flag), Position, QDirection
//                           RouteTsection       <route>\TSECTION.DAT (dynamic sections): read losslessly, new TrackSection /
//                                               TrackPath entries numbered above everything Open Rails loaded, identical
//                                               sections and paths reused, curves made as a mirrored pair
//                                               (-angle, +angle on consecutive numbers) so a section run
//                                               backwards finds its mirror, entries never removed; UTF-16 with BOM, .bak.
//                           DynamicTrackPlan    a run of sections (with a grade per section) split into Dyntrack objects of
//                                               at most 5 sections, one grade each, touching at most 2 tiles (user), each
//                                               placed exactly where the previous one ends.
//                         Open Rails' RouteTrackSection: "SectionCurve ( n ) id a b": b == 0 -> straight of length a,
//                         else curve of radius b and angle a radians (turned into degrees on reading).
//   2026-12-18 20:08 UTC  User: DynamicTrackBlocks.MaxSections (Settings maxDynTrackSections, default 5, 0 = no limit, scoping the
//                         removal of Open Rails' 5-section cap): Block pads to 5 blocks and writes more when a Dyntrack has more;
//                         Split takes up to the limit (binary search past 5).
//   2026-12-18 22:52 UTC  User: DynamicTrackPlan.Bridge / FitBiarc: a dynamic track meeting two open ends seamlessly (equal-tangent biarc,
//                         one grade, re-aimed until it lands within 2 mm; refused when the other end is behind or faces away).
//   2026-12-18 23:28 UTC  BiarcSections split out of FitBiarc (also used by SplinePath.ThroughSpikes).
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-24 21:21 UTC  RouteTsection.AddMissing: sections and paths of dynamic track that no tsection.dat has are written with their own
//                         numbers (Open Rails could not follow such track nodes; a crossing on one stopped the route from loading).
//                         Reserve: new numbers go above numbers in use that the file does not have.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 02:59 UTC  Split: breaks. A spike path starts a new dynamic track at each spike: with the same grade on both sides one piece took both gaps and,
//                         tilted as a whole, came out up to some centimetres beside the height of the next spike.
//   2026-12-27 02:50 UTC  Split cuts a long section that touches three tiles instead of refusing the path (Straighten track, spike paths).
//   2026-12-30 04:48 UTC  User: sections and paths that neither the databases nor the .w files use can be taken out of the route's tsection.dat:
//                         RemoveUnused, PutBack (undo) and RestoreUsed (before a save, when undo has brought back track that needs them).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>One dynamic track section: straight (A = length) or curve (A = angle in radians, signed; R = radius).</summary>
    public struct DynSection
    {
        public bool Curve;
        public float A;
        public float R;

        public static DynSection Straight(float length) => new DynSection { A = length };
        public static DynSection Arc(float angleRadians, float radius) => new DynSection { Curve = true, A = angleRadians, R = radius };

        public float Length => Curve ? Math.Abs(A) * R : A;

        public SectionGeom Geom(uint id) => Curve
            ? new SectionGeom { Index = id, Radius = R, AngleDegrees = MathHelper.ToDegrees(A) }
            : new SectionGeom { Index = id, StraightLength = A };

        public static DynSection From(SectionGeom g) => g.IsCurve ? Arc(MathHelper.ToRadians(g.AngleDegrees), g.Radius) : Straight(g.StraightLength);

        /// <summary>Same section within the rounding the files keep (.w text has 6 digits).</summary>
        public bool SameAs(DynSection o) => Curve == o.Curve && Math.Abs(A - o.A) < (Curve ? 2e-6f : 2e-4f) && Math.Abs(R - o.R) < 2e-3f;

        /// <summary>Same track for the eye (1 cm and 0.03 degrees), whatever the rounding.</summary>
        public bool Near(DynSection o) => Curve == o.Curve && (Curve ? Math.Abs(A - o.A) < 5e-4f && Math.Abs(R - o.R) < Math.Max(0.05f, R * 1e-3f) : Math.Abs(A - o.A) < 0.01f);

        public override string ToString() => Curve
            ? string.Format(CultureInfo.InvariantCulture, "curve {0:0.###} deg R {1:0.##}", MathHelper.ToDegrees(A), R)
            : string.Format(CultureInfo.InvariantCulture, "straight {0:0.###} m", A);
    }

    /// <summary>MSTS pitch (AX, radians) of a track pose and rise per metre along it.</summary>
    public static class TrackGrade
    {
        static float sign;
        static float Sign
        {
            get
            {
                if (sign == 0)
                {
                    var p = TrackGeometry.Advance(new TrackPose(0, 0, Vector3.Zero, 0.01f, 0, 0), new SectionGeom { StraightLength = 1 }, 1);
                    sign = p.P.Y >= 0 ? 1 : -1;
                }
                return sign;
            }
        }
        public static float RiseOfAx(float ax) => Sign * (float)Math.Sin(ax);
        public static float AxOfRise(float rise) => Sign * (float)Math.Asin(MathHelper.Clamp(rise, -0.99f, 0.99f));
    }

    public static class DynamicTrackBlocks
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const uint NoSection = 4294967295;
        /// <summary>Sections every Dyntrack block is padded to (Open Rails reads exactly this many today).</summary>
        public const int SectionsPerObject = 5;
        /// <summary>Most sections one Dyntrack may hold (Settings > Track maxDynTrackSections); 0 = no limit (user: for an
        /// Open Rails without the 5-section cap).</summary>
        public static volatile int MaxSections = SectionsPerObject;
        public static bool TooMany(int count) => MaxSections > 0 && count > MaxSections;
        public static string LimitText => MaxSections > 0 ? "1 to " + MaxSections : "at least 1";

        static string N(float v) => v.ToString("0.######", Inv);

        /// <summary>The .w block of a Dyntrack (position and rotation are placeholders: the world writer fills them).</summary>
        public static string Block(uint uid, IList<DynSection> sections, IList<uint> sectionIds, uint pathId, bool road, string profile = null)
        {
            if (sections.Count == 0 || TooMany(sections.Count)) throw new ArgumentException("a Dyntrack holds " + LimitText + " sections");
            var sb = new StringBuilder();
            sb.Append("Dyntrack (\r\n");
            sb.Append("\t\tUiD ( ").Append(uid.ToString(Inv)).Append(" )\r\n");
            sb.Append("\t\tTrackSections (\r\n");
            // Unused blocks pad to 5 (what Open Rails reads); with no limit a longer Dyntrack writes all its sections.
            for (var i = 0; i < Math.Max(SectionsPerObject, sections.Count); i++)
            {
                sb.Append("\t\t\tTrackSection (\r\n\t\t\t\tSectionCurve ( ");
                if (i < sections.Count)
                {
                    var s = sections[i];
                    sb.Append(s.Curve ? "1" : "0").Append(" ) ").Append(sectionIds[i].ToString(Inv)).Append(' ').Append(N(s.A)).Append(' ').Append(s.Curve ? N(s.R) : "0");
                }
                else
                    sb.Append(i % 2).Append(" ) ").Append(NoSection.ToString(Inv)).Append(" 0 0");
                sb.Append("\r\n\t\t\t)\r\n");
            }
            sb.Append("\t\t)\r\n");
            sb.Append("\t\tSectionIdx ( ").Append(pathId.ToString(Inv)).Append(" )\r\n");
            sb.Append("\t\tElevation ( 0 )\r\n");
            if (!string.IsNullOrWhiteSpace(profile) && !profile.Equals("DEFAULT", StringComparison.OrdinalIgnoreCase))
                sb.Append("\t\tShapeTemplate ( ").Append(profile.IndexOf(' ') >= 0 ? "\"" + profile + "\"" : profile).Append(" )\r\n");
            sb.Append("\t\tCollideFlags ( 39 )\r\n");
            sb.Append("\t\tStaticFlags ( ").Append(road ? "00100100" : "00100000").Append(" )\r\n");
            sb.Append("\t\tPosition ( 0 0 0 )\r\n");
            sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
            sb.Append("\t)");
            return sb.ToString();
        }

        /// <summary>A track piece for layout work (key, shape and sections; position / rotation set by the caller).</summary>
        public static TrackPiece Piece(IList<DynSection> sections, IList<uint> sectionIds, uint pathId, bool road)
        {
            var piece = new TrackPiece { FileName = "", ShapeIndex = pathId, IsDynamic = true, IsRoad = road };
            for (var i = 0; i < sections.Count; i++)
                piece.DynamicSections.Add(sections[i].Geom(sectionIds != null && i < sectionIds.Count ? sectionIds[i] : 0));
            return piece;
        }
    }

    /// <summary>&lt;route&gt;\TSECTION.DAT: the route's dynamic track sections and paths.</summary>
    public sealed class RouteTsection
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const string Header = "SIMISA@@@@@@@@@@JINX0T0t______";

        internal sealed class Section { public uint Id; public DynSection Value; public string Raw; }
        internal sealed class PathEntry { public uint Id; public List<uint> Sections; public string Raw; }

        readonly List<Section> Sections = new List<Section>();
        readonly Dictionary<uint, Section> SectionById = new Dictionary<uint, Section>();
        readonly List<PathEntry> Paths = new List<PathEntry>();
        public string FilePath { get; private set; }
        public uint NextSection { get; private set; }
        public uint NextPath { get; private set; }
        public bool Dirty { get; private set; }
        public int AddedSections { get; private set; }
        public int AddedPaths { get; private set; }
        public readonly List<string> Problems = new List<string>();

        /// <summary>Read the route's file (or start an empty one). New numbers go above maxSection / maxShape (the highest
        /// section and track shape / path numbers Open Rails loaded from all tsection.dat files).</summary>
        public static RouteTsection Load(string routePath, uint maxSection, uint maxShape)
        {
            var r = new RouteTsection { FilePath = Path.Combine(routePath, "TSECTION.DAT") };
            var existing = Directory.Exists(routePath)
                ? Directory.GetFiles(routePath).FirstOrDefault(f => Path.GetFileName(f).Equals("TSECTION.DAT", StringComparison.OrdinalIgnoreCase))
                : null;
            if (existing != null)
            {
                r.FilePath = existing;
                try
                {
                    var doc = StfDocument.FromBytes(File.ReadAllBytes(existing));
                    foreach (var block in doc.Blocks)
                    {
                        if (block.Name.Equals("TrackSections", StringComparison.OrdinalIgnoreCase))
                            foreach (var t in block.BlocksNamed("TrackSection"))
                            {
                                var v = t.Values.Select(x => x.Raw).ToList();
                                if (v.Count < 3 || !uint.TryParse(v[0], NumberStyles.Integer, Inv, out var id)) { r.Problems.Add("unreadable TrackSection skipped"); continue; }
                                var a = float.Parse(v[1], NumberStyles.Float, Inv);
                                var b = float.Parse(v[2], NumberStyles.Float, Inv);
                                var s = new Section { Id = id, Value = b == 0 ? DynSection.Straight(a) : DynSection.Arc(a, b), Raw = string.Join(" ", v) };
                                r.Sections.Add(s);
                                r.SectionById[id] = s;
                            }
                        else if (block.Name.Equals("SectionIdx", StringComparison.OrdinalIgnoreCase))
                            foreach (var p in block.BlocksNamed("TrackPath"))
                            {
                                var v = p.Values.Select(x => x.Raw).ToList();
                                if (v.Count < 2 || !uint.TryParse(v[0], NumberStyles.Integer, Inv, out var id) || !int.TryParse(v[1], NumberStyles.Integer, Inv, out var n) || v.Count < 2 + n)
                                { r.Problems.Add("unreadable TrackPath skipped"); continue; }
                                r.Paths.Add(new PathEntry { Id = id, Sections = v.Skip(2).Take(n).Select(x => uint.Parse(x, Inv)).ToList(), Raw = string.Join(" ", v) });
                            }
                    }
                }
                catch (Exception error)
                {
                    r.Problems.Add("could not read " + existing + ": " + error.Message);
                }
            }
            var topSection = Math.Max(maxSection, r.Sections.Select(s => s.Id).DefaultIfEmpty(0u).Max());
            var topPath = Math.Max(maxShape, r.Paths.Select(p => p.Id).DefaultIfEmpty(0u).Max());
            r.NextSection = topSection + 1;
            r.NextPath = topPath + 1;
            return r;
        }

        public int SectionCount => Sections.Count;
        public int PathCount => Paths.Count;

        /// <summary>The section numbers and path number for a Dyntrack with these sections: an identical path is reused,
        /// else identical sections are reused, else new ones are made.</summary>
        public (uint PathId, uint[] SectionIds) Use(IList<DynSection> sections)
        {
            var ids = sections.Select(UseSection).ToArray();
            var path = Paths.FirstOrDefault(p => p.Sections.SequenceEqual(ids));
            if (path != null) return (path.Id, ids);
            path = new PathEntry { Id = NextPath++, Sections = ids.ToList() };
            path.Raw = path.Id.ToString(Inv) + " " + ids.Length.ToString(Inv) + " " + string.Join(" ", ids.Select(i => i.ToString(Inv)));
            Paths.Add(path);
            AddedPaths++;
            Dirty = true;
            return (path.Id, ids);
        }

        uint UseSection(DynSection value)
        {
            var known = Sections.FirstOrDefault(s => s.Value.SameAs(value));
            if (known != null) return known.Id;
            if (!value.Curve)
                return Add(value).Id;
            // Curves as a mirrored pair on consecutive numbers (-|angle| then +|angle|).
            var left = Add(DynSection.Arc(-Math.Abs(value.A), value.R));
            var right = Add(DynSection.Arc(Math.Abs(value.A), value.R));
            return value.A < 0 ? left.Id : right.Id;
        }

        /// <summary>A section with its own number, for track that already uses that number (AddMissing).</summary>
        void AddAs(uint id, DynSection value)
        {
            var next = NextSection;
            NextSection = id;
            Add(value);
            NextSection = Math.Max(next, id + 1);
        }

        /// <summary>New numbers go above these too: numbers the route's track uses although no tsection.dat has them. Else a new
        /// section would sooner or later get the number of another piece's section.</summary>
        public void Reserve(IEnumerable<uint> sectionsInUse, IEnumerable<uint> pathsInUse)
        {
            foreach (var id in sectionsInUse) if (id < DynamicTrackBlocks.NoSection && id >= NextSection) NextSection = id + 1;
            foreach (var id in pathsInUse) if (id < DynamicTrackBlocks.NoSection && id >= NextPath) NextPath = id + 1;
        }

        /// <summary>Dynamic track whose sections no tsection.dat has (a .w file holds a copy of its sections, but Open Rails reads
        /// the track database with tsection.dat only: it skips them, and a track item on such a node stops the route from loading).
        /// They are added with the numbers the track uses, curves with their mirror on the next or previous free number, and the
        /// piece's path. isKnown = a section number of any tsection.dat. Returns the sections added.</summary>
        public int AddMissing(IEnumerable<TrackPiece> pieces, Func<uint, bool> isKnown, List<string> problems = null)
        {
            var before = AddedSections;
            var dynamic = pieces.Where(p => p != null && p.IsDynamic && p.DynamicSections.Count > 0).ToList();
            var inUse = new HashSet<uint>(dynamic.SelectMany(p => p.DynamicSections).Select(g => g.Index));
            bool Known(uint id) => SectionById.ContainsKey(id) || isKnown != null && isKnown(id);
            foreach (var piece in dynamic)
            {
                foreach (var g in piece.DynamicSections.Where(g => g.Index >= FirstDynamicNumber && g.Index < DynamicTrackBlocks.NoSection))
                {
                    var value = DynSection.From(g);
                    if (!Known(g.Index)) AddAs(g.Index, value);
                    else if (SectionById.TryGetValue(g.Index, out var there) && !there.Value.Near(value))
                        problems?.Add(piece + " uses section " + g.Index + " as " + value + ", but the route's tsection.dat has it as " + there.Value);
                    if (!value.Curve || !SectionById.ContainsKey(g.Index)) continue;
                    // The mirror: a section run backwards is stored with it.
                    var mirror = DynSection.Arc(-SectionById[g.Index].Value.A, SectionById[g.Index].Value.R);
                    var beside = value.A < 0 ? new[] { g.Index + 1, g.Index - 1 } : new[] { g.Index - 1, g.Index + 1 };
                    if (beside.Any(id => SectionById.TryGetValue(id, out var m) && m.Value.SameAs(mirror))) continue;
                    var free = beside.FirstOrDefault(id => id >= FirstDynamicNumber && !Known(id) && !inUse.Contains(id));
                    if (free != 0) AddAs(free, mirror);
                }
                if (piece.ShapeIndex < FirstDynamicNumber || piece.ShapeIndex >= DynamicTrackBlocks.NoSection || Paths.Any(p => p.Id == piece.ShapeIndex)) continue;
                var ids = piece.DynamicSections.Select(g => g.Index).ToList();
                Paths.Add(new PathEntry { Id = piece.ShapeIndex, Sections = ids, Raw = piece.ShapeIndex.ToString(Inv) + " " + ids.Count.ToString(Inv) + " " + string.Join(" ", ids.Select(i => i.ToString(Inv))) });
                NextPath = Math.Max(NextPath, piece.ShapeIndex + 1);
                AddedPaths++;
                Dirty = true;
            }
            if (AddedSections == before) return 0;
            Sections.Sort((a, b) => a.Id.CompareTo(b.Id));
            Paths.Sort((a, b) => a.Id.CompareTo(b.Id));
            return AddedSections - before;
        }

        // ---------------------------------------------------------------- clean-up

        /// <summary>What a clean-up took out, for undo.</summary>
        public sealed class Removal
        {
            internal readonly List<Section> Sections = new List<Section>();
            internal readonly List<PathEntry> Paths = new List<PathEntry>();
            public int SectionCount => Sections.Count;
            public int PathCount => Paths.Count;
        }

        readonly Removal Out = new Removal();

        bool IsMirror(Section a, Section b) => a.Value.Curve && b.Value.Curve && (a.Id == b.Id + 1 || b.Id == a.Id + 1) && b.Value.SameAs(DynSection.Arc(-a.Value.A, a.Value.R));

        /// <summary>The entries nothing uses. A path in use keeps all its sections, a curve keeps its mirror (track that runs backwards uses it).
        /// Numbers of the global tsection.dat's range are left alone.</summary>
        public Removal FindUnused(ISet<uint> sectionsInUse, ISet<uint> pathsInUse)
        {
            var unused = new Removal();
            unused.Paths.AddRange(Paths.Where(p => p.Id >= FirstDynamicNumber && !pathsInUse.Contains(p.Id)));
            var gone = new HashSet<PathEntry>(unused.Paths);
            var keep = new HashSet<uint>(sectionsInUse);
            foreach (var p in Paths) if (!gone.Contains(p)) keep.UnionWith(p.Sections);
            bool MirrorOfUsed(Section s) => new[] { s.Id - 1, s.Id + 1 }.Any(id => keep.Contains(id) && SectionById.TryGetValue(id, out var other) && IsMirror(other, s));
            unused.Sections.AddRange(Sections.Where(s => s.Id >= FirstDynamicNumber && !keep.Contains(s.Id) && !MirrorOfUsed(s)));
            return unused;
        }

        /// <summary>Takes them out. New sections and paths still get numbers above them until the route is opened again.</summary>
        public void Remove(Removal unused)
        {
            var sections = new HashSet<Section>(unused.Sections); var paths = new HashSet<PathEntry>(unused.Paths);
            Out.Sections.AddRange(Sections.Where(sections.Contains)); Out.Paths.AddRange(Paths.Where(paths.Contains));
            Sections.RemoveAll(sections.Contains); Paths.RemoveAll(paths.Contains);
            foreach (var s in sections) if (SectionById.TryGetValue(s.Id, out var there) && there == s) SectionById.Remove(s.Id);
            Dirty = true;
        }

        /// <summary>Undo of Remove.</summary>
        public void PutBack(Removal unused)
        {
            var sections = new HashSet<Section>(unused.Sections); var paths = new HashSet<PathEntry>(unused.Paths);
            Bring(Out.Sections.Where(sections.Contains).ToList(), Out.Paths.Where(paths.Contains).ToList());
        }

        void Bring(List<Section> sections, List<PathEntry> paths)
        {
            if (sections.Count == 0 && paths.Count == 0) return;
            foreach (var s in sections) { Out.Sections.Remove(s); if (!SectionById.ContainsKey(s.Id)) { Sections.Add(s); SectionById[s.Id] = s; } }
            foreach (var p in paths) { Out.Paths.Remove(p); if (!Paths.Any(x => x.Id == p.Id)) Paths.Add(p); }
            var a = Sections.OrderBy(s => s.Id).ToList(); Sections.Clear(); Sections.AddRange(a);
            var b = Paths.OrderBy(p => p.Id).ToList(); Paths.Clear(); Paths.AddRange(b);
            Dirty = true;
        }

        public bool AnyOut => Out.Sections.Count > 0 || Out.Paths.Count > 0;

        /// <summary>Entries that were taken out and are used again (undo of older edits) come back. Returns how many.</summary>
        public int RestoreUsed(ISet<uint> sectionsInUse, ISet<uint> pathsInUse)
        {
            var paths = Out.Paths.Where(p => pathsInUse.Contains(p.Id)).ToList();
            var keep = new HashSet<uint>(sectionsInUse);
            foreach (var p in paths) keep.UnionWith(p.Sections);
            var sections = Out.Sections.Where(s => keep.Contains(s.Id)).ToList();
            sections.AddRange(Out.Sections.Where(s => !keep.Contains(s.Id) && sections.Any(u => IsMirror(u, s))).ToList());
            Bring(sections, paths);
            return sections.Count + paths.Count;
        }

        /// <summary>Dynamic track numbers start here; lower ones are the global tsection.dat's own.</summary>
        const uint FirstDynamicNumber = 40000;

        Section Add(DynSection value)
        {
            var s = new Section { Id = NextSection++, Value = value };
            s.Raw = s.Id.ToString(Inv) + " " + value.A.ToString("0.######", Inv) + " " + (value.Curve ? value.R.ToString("0.######", Inv) : "0");
            Sections.Add(s);
            SectionById[s.Id] = s;
            AddedSections++;
            Dirty = true;
            return s;
        }

        /// <summary>Section shapes for the TDB engine (TsectionCatalog.AddDynamicSection) of every section in the file.</summary>
        public IEnumerable<SectionGeom> Geoms => Sections.Select(s => s.Value.Geom(s.Id));

        public string Text()
        {
            var sb = new StringBuilder();
            sb.Append(Header).Append("\r\n\r\n");
            sb.Append("TrackSections ( ").Append(Sections.Count.ToString(Inv)).Append("\r\n");
            foreach (var s in Sections)
            {
                var parts = s.Raw.Split(' ');
                var type = s.Value.Curve ? "1" : "0";
                sb.Append("\tTrackSection (\r\n\t\tSectionCurve ( ").Append(type).Append(" ) ").Append(string.Join(" ", parts)).Append("\r\n\t)\r\n");
            }
            sb.Append(")\r\n");
            sb.Append("SectionIdx ( ").Append(Paths.Count.ToString(Inv)).Append("\r\n");
            foreach (var p in Paths)
                sb.Append("\tTrackPath ( ").Append(p.Raw).Append(" )\r\n");
            sb.Append(")\r\n");
            return sb.ToString();
        }

        /// <summary>Write the file (UTF-16 with BOM), backing up the old one as &lt;file&gt;.YYYYMMDD-HHMM.bak first.</summary>
        public bool Save(out string backup, out string error)
        {
            backup = null;
            error = null;
            if (!Dirty) return true;
            try
            {
                ORE.Formats.RouteAccess.Demand(FilePath);
                if (File.Exists(FilePath))
                {
                    backup = ORE.Formats.BackupStore.Copy(FilePath, FilePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak").Backup;
                }
                File.WriteAllText(FilePath, Text(), new UnicodeEncoding(false, true));
                Dirty = false;
                AddedSections = AddedPaths = 0;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }

    /// <summary>One Dyntrack of a plan: its sections, grade and exact place.</summary>
    public sealed class DynObjectPlan
    {
        public readonly List<DynSection> Sections = new List<DynSection>();
        public float Rise;
        public int TileX, TileZ;
        public Vector3 Position;
        /// <summary>Heading / pitch / roll in degrees, as the editor places objects (TrackSnap.MstsRotation).</summary>
        public Vector3 Hpr;
        public PieceLayout Layout;
        public TrackPose End;
        public float Length => Sections.Sum(s => s.Length);
    }

    public static class DynamicTrackPlan
    {
        /// <summary>Split a run (sections with a rise per metre each) starting at start (facing along the run) into Dyntrack
        /// objects: at most 5 sections each, one grade each (a change of grade starts a new object), at most 2 tiles each.
        /// Each object starts exactly where the previous one ends. Null with a reason when a single section can't be placed.
        /// breaks: sections that always start a new object.</summary>
        public static List<DynObjectPlan> Split(TrackPose start, IList<(DynSection Section, float Rise)> run, TsectionCatalog catalog, bool road, out string problem, ICollection<int> breaks = null)
        {
            problem = null;
            run = run.ToList(); // sections may be cut below
            var starts = Enumerable.Range(0, run.Count).Select(k => breaks != null && breaks.Contains(k)).ToList();
            var result = new List<DynObjectPlan>();
            var at = start;
            var i = 0;
            while (i < run.Count)
            {
                // Same grade sections from i on, up to the section limit (none = all of them).
                var limit = 1;
                var max = DynamicTrackBlocks.MaxSections > 0 ? DynamicTrackBlocks.MaxSections : int.MaxValue;
                while (limit < max && i + limit < run.Count && !starts[i + limit] && Math.Abs(run[i + limit].Rise - run[i].Rise) <= 1e-6f) limit++;
                DynObjectPlan Try(int n)
                {
                    var plan = Place(at, run.Skip(i).Take(n).Select(r => r.Section).ToList(), run[i].Rise, catalog, road);
                    return plan != null && TrackSnap.TilesTouched(plan.Layout).Count <= 2 ? plan : null;
                }
                // The most sections that still fit (2 tiles): straight up to 5, then a binary search for longer limits.
                DynObjectPlan best = null;
                var count = 0;
                var linear = Math.Min(limit, 5);
                for (var n = 1; n <= linear; n++)
                {
                    var plan = Try(n);
                    if (plan == null) break;
                    best = plan;
                    count = n;
                }
                if (count == linear && limit > linear)
                {
                    int low = count, high = limit;
                    while (low < high)
                    {
                        var mid = (low + high + 1) / 2;
                        var plan = Try(mid);
                        if (plan != null) { best = plan; count = mid; low = mid; }
                        else high = mid - 1;
                    }
                    if (count != low) { best = Try(low); count = low; }
                }
                // A long section over the corner of a tile touches three: cut in half until each part keeps to two.
                if (best == null && run[i].Section.Length > 10)
                {
                    var (whole, rise) = run[i];
                    var half = whole.Curve ? DynSection.Arc(whole.A / 2, whole.R) : DynSection.Straight(whole.A / 2);
                    run[i] = (half, rise);
                    run.Insert(i, (half, rise));
                    starts.Insert(i + 1, false);
                    continue;
                }
                if (best == null)
                {
                    problem = "section " + (i + 1) + " (" + run[i].Section + ") could not be placed";
                    return null;
                }
                result.Add(best);
                at = best.End;
                i += count;
            }
            return result;
        }

        /// <summary>One Dyntrack starting at start (its heading; pitch from rise).</summary>
        public static DynObjectPlan Place(TrackPose start, IList<DynSection> sections, float rise, TsectionCatalog catalog, bool road)
        {
            var proto = DynamicTrackBlocks.Piece(sections, null, 0, road);
            var target = new TrackPose(start.TileX, start.TileZ, start.P, TrackGrade.AxOfRise(rise), start.AY, 0);
            // End 0 is the start of a dynamic track; Solve continues target with it.
            if (!TrackSnap.Solve(proto, catalog, 0, target, true, out var snap)) return null;
            proto.Key = new PieceKey(snap.TileX, snap.TileZ, -1);
            proto.Position = snap.Position;
            proto.Rotation = TrackSnap.MstsRotation(snap.Hpr);
            var layout = TrackPieces.Layout(proto, catalog);
            if (layout.Problem != null || layout.Paths.Count == 0 || layout.Paths[0].Count == 0) return null;
            var plan = new DynObjectPlan { Rise = rise, TileX = snap.TileX, TileZ = snap.TileZ, Position = snap.Position, Hpr = snap.Hpr, Layout = layout };
            plan.Sections.AddRange(sections);
            var last = layout.Paths[0][layout.Paths[0].Count - 1];
            plan.End = last.End;
            return plan;
        }

        /// <summary>A dynamic track from open end a to open end b that meets both seamlessly: an equal-tangent biarc (two arcs, or
        /// straights where an arc would be straight) on one grade. Null with a reason when it can't be done.</summary>
        public static DynObjectPlan Bridge(TrackPose a, TrackPose b, TsectionCatalog catalog, bool road, out string why)
        {
            why = null;
            var arrive = TrackGeometry.Reverse(b);
            var aim = b;
            DynObjectPlan best = null;
            for (var iteration = 0; iteration < 6; iteration++)
            {
                var d3 = TrackGeometry.Delta(a, aim);
                var plan = FitBiarc(a, new Vector2(d3.X, d3.Z), arrive.AY, d3.Y, catalog, road, out why);
                if (plan == null) return null;
                best = plan;
                var miss = TrackGeometry.Delta(plan.End, b);
                if (miss.Length() < 0.002f) break;
                // Pitch bends the plan a little: aim off by the miss and fit again.
                aim.P += miss;
            }
            var error = TrackGeometry.Distance(best.End, b);
            var turn = Math.Abs(MathHelper.ToDegrees(TrackGeometry.HeadingDifference(best.End.AY, arrive.AY)));
            if (error > 0.05f || turn > 0.5f)
            {
                why = string.Format(System.Globalization.CultureInfo.InvariantCulture, "fit misses by {0:0.###} m / {1:0.##} deg", error, turn);
                return null;
            }
            if (TrackSnap.TilesTouched(best.Layout).Count > 2) { why = "it would touch more than two tiles"; return null; }
            return best;
        }

        /// <summary>Horizontal sections of an equal-tangent biarc leaving heading startAY, reaching the point v (metres, X east,
        /// Y = MSTS Z north) on heading arriveAY: two arcs (an arc that would be straight is a straight; two straights are
        /// one). Tangent at both ends, so track through it is seamless. Null with a reason when no biarc fits.</summary>
        public static List<DynSection> BiarcSections(float startAY, Vector2 v, float arriveAY, out string why)
        {
            why = null;
            var t0 = new Vector2((float)Math.Sin(startAY), (float)Math.Cos(startAY));
            var t1 = new Vector2((float)Math.Sin(arriveAY), (float)Math.Cos(arriveAY));
            if (v.Length() < 0.05f) { why = "the two open ends are on top of each other"; return null; }
            if (Vector2.Dot(v, t0) <= 0 || Vector2.Dot(v, t1) <= 0) { why = "the other open end is behind or faces the wrong way"; return null; }
            // Equal-tangent biarc: Q0 = P0 + d t0, Q1 = P1 - d t1, |Q1 - Q0| = 2d.
            var t = t0 + t1;
            double qa = Vector2.Dot(t, t) - 4, qb = -2 * Vector2.Dot(v, t), qc = Vector2.Dot(v, v);
            double dist;
            if (Math.Abs(qa) < 1e-9) dist = qc / (-qb);
            else
            {
                var disc = qb * qb - 4 * qa * qc;
                if (disc < 0) { why = "no smooth curve fits"; return null; }
                var r1 = (-qb + Math.Sqrt(disc)) / (2 * qa);
                var r2 = (-qb - Math.Sqrt(disc)) / (2 * qa);
                dist = r1 > 0 && (r2 <= 0 || r1 < r2) ? r1 : r2;
            }
            if (!(dist > 0) || double.IsInfinity(dist)) { why = "no smooth curve fits"; return null; }
            var d = (float)dist;
            var q0 = t0 * d;
            var q1 = v - t1 * d;
            var join = (q0 + q1) / 2;
            var sections = new List<DynSection>();
            float Heading(Vector2 u) => (float)Math.Atan2(u.X, u.Y);
            bool AddArc(Vector2 from, float heading, Vector2 to)
            {
                var chord = to - from;
                var c = chord.Length();
                if (c < 0.001f) return true;
                var delta = MathHelper.WrapAngle(Heading(chord) - heading);
                if (Math.Abs(delta) > MathHelper.PiOver2 - 0.01f) return false;
                if (Math.Abs(delta) < 1e-5f) sections.Add(DynSection.Straight(c));
                else sections.Add(DynSection.Arc(2 * delta, c / (2 * (float)Math.Abs(Math.Sin(delta)))));
                return true;
            }
            var midHeading = Heading(q1 - q0);
            if (!AddArc(Vector2.Zero, startAY, join) || !AddArc(join, midHeading, v)) { why = "the curve would turn more than 180 degrees"; return null; }
            if (sections.Count == 0) { why = "the two open ends are on top of each other"; return null; }
            if (sections.Count == 2 && !sections[0].Curve && !sections[1].Curve)
                sections = new List<DynSection> { DynSection.Straight(sections[0].A + sections[1].A) };
            return sections;
        }

        /// <summary>Biarc from a (its heading) to the point a + v (horizontal, metres) arriving on heading arriveAY, rising dy.</summary>
        public static DynObjectPlan FitBiarc(TrackPose a, Vector2 v, float arriveAY, float dy, TsectionCatalog catalog, bool road, out string why)
        {
            var sections = BiarcSections(a.AY, v, arriveAY, out why);
            if (sections == null) return null;
            // One grade over the whole piece; lengths grow so the plan (horizontal) still reaches the end.
            var horizontal = sections.Sum(x => x.Length);
            var pitch = (float)Math.Atan2(dy, horizontal);
            var scale = 1 / (float)Math.Cos(pitch);
            var scaled = sections.Select(x => x.Curve ? DynSection.Arc(x.A, x.R * scale) : DynSection.Straight(x.A * scale)).ToList();
            var start = a;
            var plan = DynamicTrackPlan.Place(start, scaled, (float)Math.Sin(pitch), catalog, road);
            if (plan == null) why = "the dynamic track could not be laid out";
            return plan;
        }
    }
}
