// ORE - Other Route Editor
// File: Osm/OsmFile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// EXPERIMENTAL-OSM: OpenStreetMap track and forests. All of it is in the Osm folder, Viewport/OsmTool.cs and the lines with this tag.
//
// Change history:
//   2026-12-27 05:03 UTC  Created (user: an overnight experiment). Reads an OpenStreetMap file (.osm, XML) that the user downloaded: railways, roads,
//                         water, woods and buildings, in metres of the route's world (through ImageryOffset, so they lie where the imagery lies).
//                         ORE does not fetch the data itself. The data is (c) OpenStreetMap contributors, ODbL.
//   2026-12-27 15:30 UTC  User: the map data can also be downloaded by ORE (OsmDownload.cs).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using ORE.Geo;
using ORE.Imagery;

namespace ORE.Osm
{
    /// <summary>A place in the route's world: metres east and north, tile 0 0 has its centre at 0 0.</summary>
    public readonly struct MapPoint
    {
        public readonly double E, N;
        public MapPoint(double e, double n) { E = e; N = n; }
        public static MapPoint operator +(MapPoint a, MapPoint b) => new MapPoint(a.E + b.E, a.N + b.N);
        public static MapPoint operator -(MapPoint a, MapPoint b) => new MapPoint(a.E - b.E, a.N - b.N);
        public static MapPoint operator *(MapPoint a, double f) => new MapPoint(a.E * f, a.N * f);
        public double Length => Math.Sqrt(E * E + N * N);
        public double DistanceTo(MapPoint o) => (this - o).Length;
        public int TileX => (int)Math.Floor((E + 1024) / 2048);
        public int TileZ => (int)Math.Floor((N + 1024) / 2048);
    }

    public enum OsmKind { Rail, Road, Water, Wood, Scrub, Building }

    /// <summary>A line on the map: a railway, a road or a stream.</summary>
    public sealed class OsmLine
    {
        public OsmKind Kind;
        public string Name = "";
        public long[] Nodes;
        public MapPoint[] Points;
        /// <summary>Metres, for roads and streams.</summary>
        public double Width;
        public bool Bridge, Tunnel;
    }

    /// <summary>An area on the map: its outlines, islands and clearings among them (inside = inside an odd number of rings).</summary>
    public sealed class OsmArea
    {
        public OsmKind Kind;
        public List<MapPoint[]> Rings = new List<MapPoint[]>();
        public double West = double.MaxValue, South = double.MaxValue, East = double.MinValue, North = double.MinValue;
        /// <summary>What the map says about the trees: true = conifers, false = broadleaved, null = nothing or mixed.</summary>
        public bool? Conifers;
        public void Add(MapPoint[] ring)
        {
            Rings.Add(ring);
            foreach (var p in ring) { West = Math.Min(West, p.E); East = Math.Max(East, p.E); South = Math.Min(South, p.N); North = Math.Max(North, p.N); }
        }
    }

    public sealed class OsmFile
    {
        public readonly List<OsmLine> Lines = new List<OsmLine>();
        public readonly List<OsmArea> Areas = new List<OsmArea>();
        public string Path;

        static readonly HashSet<string> Rails = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "rail", "light_rail", "narrow_gauge", "preserved", "disused" };

        sealed class Way { public long[] Nodes; public Dictionary<string, string> Tags; }

        /// <summary>Read a file. Problems (not a map file, too big) come as exceptions with a text for the user.</summary>
        public static OsmFile Load(string path)
        {
            if (path.EndsWith(".pbf", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("a .pbf file can't be read, only .osm (XML)");
            var file = new OsmFile { Path = path };
            var nodes = new Dictionary<long, LatLon>();
            var ways = new Dictionary<long, Way>();
            var relations = new List<(List<long> Ways, Dictionary<string, string> Tags)>();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreWhitespace = true };
            using (var reader = XmlReader.Create(path, settings))
            {
                if (reader.MoveToContent() != XmlNodeType.Element || !reader.Name.Equals("osm", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("this is not an OpenStreetMap file (.osm)");
                long Id(string name) => long.Parse(reader.GetAttribute(name) ?? "0", CultureInfo.InvariantCulture);
                double Degrees(string name) => double.Parse(reader.GetAttribute(name) ?? "0", CultureInfo.InvariantCulture);
                List<long> refs = null; Dictionary<string, string> tags = null; long id = 0;
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.Element)
                        switch (reader.Name)
                        {
                            case "node":
                                if (reader.GetAttribute("lat") != null) nodes[Id("id")] = new LatLon(Degrees("lat"), Degrees("lon"));
                                break;
                            case "way":
                            case "relation":
                                id = Id("id"); refs = new List<long>(); tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                break;
                            case "nd": refs?.Add(Id("ref")); break;
                            case "member": if (reader.GetAttribute("type") == "way") refs?.Add(Id("ref")); break;
                            case "tag": if (tags != null) tags[reader.GetAttribute("k") ?? ""] = reader.GetAttribute("v") ?? ""; break;
                        }
                    else if (reader.NodeType == XmlNodeType.EndElement && refs != null)
                    {
                        if (reader.Name == "way") ways[id] = new Way { Nodes = refs.ToArray(), Tags = tags };
                        else if (reader.Name == "relation" && tags.TryGetValue("type", out var type) && type.Equals("multipolygon", StringComparison.OrdinalIgnoreCase)) relations.Add((refs, tags));
                        else continue;
                        refs = null; tags = null;
                    }
                }
            }
            MapPoint? Place(long node)
            {
                if (!nodes.TryGetValue(node, out var at)) return null;
                MstsGeo.LatLonToWorld(at, out var e, out var n);
                return new MapPoint(e + ImageryOffset.EastM, n + ImageryOffset.NorthM);
            }
            // Members may be missing at the edge of a downloaded area.
            (long[] Nodes, MapPoint[] Points) Placed(IEnumerable<long> refs)
            {
                var ids = new List<long>(); var points = new List<MapPoint>();
                foreach (var r in refs) if ((ids.Count == 0 || ids[ids.Count - 1] != r) && Place(r) is MapPoint p) { ids.Add(r); points.Add(p); }
                return (ids.ToArray(), points.ToArray());
            }
            foreach (var way in ways.Values)
            {
                if (way.Tags.Count == 0) continue;
                var closed = way.Nodes.Length > 3 && way.Nodes[0] == way.Nodes[way.Nodes.Length - 1];
                if (closed && AreaKind(way.Tags) is OsmKind kind)
                {
                    var area = new OsmArea { Kind = kind, Conifers = Leaves(way.Tags) };
                    area.Add(Placed(way.Nodes).Points);
                    if (area.Rings[0].Length > 2) file.Areas.Add(area);
                }
                else if (LineKind(way.Tags, out var width) is OsmKind line)
                {
                    var (ids, points) = Placed(way.Nodes);
                    if (points.Length < 2) continue;
                    file.Lines.Add(new OsmLine { Kind = line, Nodes = ids, Points = points, Width = width, Name = Value(way.Tags, "name"), Bridge = On(way.Tags, "bridge"), Tunnel = On(way.Tags, "tunnel") });
                }
            }
            foreach (var (members, tags) in relations)
            {
                if (!(AreaKind(tags) is OsmKind kind)) continue;
                var area = new OsmArea { Kind = kind, Conifers = Leaves(tags) };
                foreach (var ring in Rings(members.Where(ways.ContainsKey).Select(m => ways[m].Nodes))) { var points = Placed(ring).Points; if (points.Length > 2) area.Add(points); }
                if (area.Rings.Count > 0) file.Areas.Add(area);
            }
            if (file.Lines.Count + file.Areas.Count == 0) throw new InvalidDataException("no railways, roads, water, woods or buildings in this file");
            return file;
        }

        /// <summary>The ways of a multipolygon put together to closed rings; a ring with a missing way is left out.</summary>
        static IEnumerable<List<long>> Rings(IEnumerable<long[]> parts)
        {
            var open = parts.Where(p => p.Length > 1).Select(p => p.ToList()).ToList();
            while (open.Count > 0)
            {
                var ring = open[0]; open.RemoveAt(0);
                while (ring[0] != ring[ring.Count - 1])
                {
                    var end = ring[ring.Count - 1];
                    var next = open.FindIndex(p => p[0] == end || p[p.Count - 1] == end);
                    if (next < 0) break;
                    var part = open[next]; open.RemoveAt(next);
                    if (part[0] != end) part.Reverse();
                    ring.AddRange(part.Skip(1));
                }
                if (ring.Count > 3 && ring[0] == ring[ring.Count - 1]) yield return ring;
            }
        }

        static string Value(Dictionary<string, string> tags, string key) => tags.TryGetValue(key, out var v) ? v : "";
        static bool On(Dictionary<string, string> tags, string key) => tags.TryGetValue(key, out var v) && !v.Equals("no", StringComparison.OrdinalIgnoreCase);

        static OsmKind? AreaKind(Dictionary<string, string> tags)
        {
            string Low(string key) => Value(tags, key).ToLowerInvariant();
            if (Low("natural") == "wood" || Low("landuse") == "forest") return OsmKind.Wood;
            if (Low("natural") == "scrub") return OsmKind.Scrub;
            if (Low("natural") == "water" || Low("landuse") == "reservoir" || Low("landuse") == "basin" || Low("waterway") == "riverbank") return OsmKind.Water;
            if (On(tags, "building")) return OsmKind.Building;
            return null;
        }

        static OsmKind? LineKind(Dictionary<string, string> tags, out double width)
        {
            width = 0;
            if (Rails.Contains(Value(tags, "railway"))) return OsmKind.Rail;
            var typed = double.TryParse(Value(tags, "width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w > 0 && w < 500 ? w : 0;
            switch (Value(tags, "highway").ToLowerInvariant())
            {
                case "": break;
                case "motorway": case "trunk": case "primary": width = typed > 0 ? typed : 11; return OsmKind.Road;
                case "secondary": case "tertiary": width = typed > 0 ? typed : 8; return OsmKind.Road;
                case "track": case "path": case "footway": case "cycleway": case "bridleway": case "steps": width = typed > 0 ? typed : 3; return OsmKind.Road;
                case "proposed": case "construction": case "razed": case "abandoned": return null;
                default: width = typed > 0 ? typed : 6; return OsmKind.Road;
            }
            switch (Value(tags, "waterway").ToLowerInvariant())
            {
                case "river": width = typed > 0 ? typed : 15; return OsmKind.Water;
                case "canal": width = typed > 0 ? typed : 10; return OsmKind.Water;
                case "stream": case "ditch": case "drain": width = typed > 0 ? typed : 2; return OsmKind.Water;
            }
            return null;
        }

        static bool? Leaves(Dictionary<string, string> tags)
        {
            var type = Value(tags, "leaf_type").ToLowerInvariant();
            if (type.Length == 0) type = Value(tags, "wood").ToLowerInvariant();
            return type == "needleleaved" || type == "coniferous" ? true : type == "broadleaved" || type == "deciduous" ? false : (bool?)null;
        }
    }
}
