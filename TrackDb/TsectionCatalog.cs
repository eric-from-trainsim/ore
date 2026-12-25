// ORE - Other Route Editor
// File: TrackDb/TsectionCatalog.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:36 UTC  Created (P1). What the TDB engine needs from tsection.dat: section shapes, track shape
//                         paths (start offset, angle, sections), whether a shape is a road shape, the mirror of a
//                         curved section (used when a section is run backwards: the section numbered one higher), and
//                         crossover points (XOverPts), which Open Rails does not read, so ORE reads them itself
//                         from the same tsection.dat files Open Rails uses.

//   2026-12-18 14:15 UTC  Section(): a number not found is no longer remembered as missing, so a dynamic section added later
//                         (AddDynamicSection, new Dyntrack sections in P3) is found.
//   2026-12-20 18:25 UTC  Crossover points also read from files a tsection.dat includes (route OpenRails\TSECTION.DAT with include).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;

namespace ORE.TrackDb
{
    public sealed class TsectionCatalog
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly TrackSectionsFile Tsection;
        readonly Dictionary<uint, SectionGeom> Geoms = new Dictionary<uint, SectionGeom>();
        readonly Dictionary<uint, List<Vector3>> CrossoverPoints = new Dictionary<uint, List<Vector3>>();
        /// <summary>Extra sections made for dynamic track whose sections are missing from tsection.dat.</summary>
        readonly Dictionary<uint, SectionGeom> Extra = new Dictionary<uint, SectionGeom>();

        public TsectionCatalog(TrackSectionsFile tsection, IEnumerable<string> tsectionFiles = null)
        {
            Tsection = tsection;
            if (tsectionFiles != null)
                foreach (var file in tsectionFiles)
                    ReadCrossovers(file);
        }

        /// <summary>The tsection.dat files Open Rails reads for a route (same order as the Simulator).</summary>
        public static List<string> FilesFor(string routePath, string basePath)
        {
            var list = new List<string>();
            var orFile = Path.Combine(routePath, "OpenRails", "TSECTION.DAT");
            var routeGlobal = Path.Combine(routePath, "GLOBAL", "TSECTION.DAT");
            var global = Path.Combine(basePath ?? "", "GLOBAL", "TSECTION.DAT");
            if (File.Exists(orFile)) list.Add(orFile);
            else if (File.Exists(routeGlobal)) list.Add(routeGlobal);
            else if (File.Exists(global)) list.Add(global);
            var route = Path.Combine(routePath, "TSECTION.DAT");
            if (File.Exists(route)) list.Add(route);
            return list;
        }

        void ReadCrossovers(string file, int depth = 0)
        {
            try
            {
                var doc = StfDocument.FromBytes(File.ReadAllBytes(file));
                // A route OpenRails\TSECTION.DAT may include the global tsection.dat (as Open Rails' reader allows).
                foreach (var include in doc.Blocks.Where(b => b.Name.Equals("include", StringComparison.OrdinalIgnoreCase)))
                {
                    var name = include.Values.FirstOrDefault()?.Raw?.Trim('"');
                    if (string.IsNullOrEmpty(name) || depth > 3) continue;
                    var included = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), name.Replace('/', Path.DirectorySeparatorChar)));
                    if (File.Exists(included)) ReadCrossovers(included, depth + 1);
                }
                foreach (var shapes in doc.Blocks.Where(b => b.Name.Equals("TrackShapes", StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (var shape in shapes.BlocksNamed("TrackShape"))
                    {
                        var x = shape.Block("XOverPts");
                        if (x == null) continue;
                        var idValue = shape.Values.FirstOrDefault();
                        if (idValue == null || !uint.TryParse(idValue.Raw, NumberStyles.Integer, Inv, out var id)) continue;
                        var list = new List<Vector3>();
                        foreach (var p in x.BlocksNamed("XOverPt"))
                        {
                            var v = p.Values.Select(y => float.Parse(y.Raw, NumberStyles.Float, Inv)).ToArray();
                            if (v.Length >= 3) list.Add(new Vector3(v[0], v[1], v[2]));
                        }
                        CrossoverPoints[id] = list;
                    }
                }
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("ORE: could not read crossover points from {0}: {1}", file, error.Message);
            }
        }

        public SectionGeom Section(uint index)
        {
            if (Geoms.TryGetValue(index, out var g)) return g;
            if (Extra.TryGetValue(index, out g)) return g;
            TrackSection section = null;
            if (Tsection?.TrackSections != null && Tsection.TrackSections.TryGetValue(index, out var s)) section = s;
            g = SectionGeom.From(section);
            if (g != null) Geoms[index] = g;
            return g;
        }

        /// <summary>Use a section shape from a .w DynamicTrack when tsection.dat has no section of that number.</summary>
        public void AddDynamicSection(SectionGeom geom)
        {
            if (geom == null || Section(geom.Index) != null) return;
            Extra[geom.Index] = geom;
        }

        public TrackShape Shape(uint index) =>
            Tsection?.TrackShapes != null && Tsection.TrackShapes.TryGetValue(index, out var shape) ? shape : null;

        public bool IsRoadShape(uint index) => Shape(index)?.RoadShape ?? false;

        public List<Vector3> Crossovers(uint shapeIndex) =>
            CrossoverPoints.TryGetValue(shapeIndex, out var list) ? list : null;

        /// <summary>The section to write when a section is run backwards: curves use their mirror (same radius,
        /// opposite angle, next or previous number); straights stay the same.</summary>
        public uint Reversed(uint index)
        {
            var g = Section(index);
            if (g == null || !g.IsCurve) return index;
            foreach (var candidate in new[] { index + 1, index - 1 })
            {
                var m = Section(candidate);
                if (m != null && m.IsCurve && Math.Abs(m.Radius - g.Radius) < 0.01f && Math.Abs(m.AngleDegrees + g.AngleDegrees) < 0.001f)
                    return candidate;
            }
            return index;
        }
    }
}
