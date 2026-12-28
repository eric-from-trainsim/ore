// ORE - Other Route Editor
// File: Viewport/OsmTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// EXPERIMENTAL-OSM: OpenStreetMap track and forests. To take the experiment out: the Osm folder, this file and the lines with this tag.
//
// Change history:
//   2026-12-27 05:09 UTC  Created (user: an overnight experiment). Plan view, right-click > OpenStreetMap (experimental):
//                         OsmTool          the open map file (read in the background) and its menu entries
//                         ObjectSelection  Spike path here: the map's line as spikes in the spike path tool, ends on open track; Apply builds it.
//                                          Dynamic switch here: a switch path from the track that is there onto the map's branch.
//                                          Forests on this tile: forest objects over the map's woods, one undo step.
//   2026-12-27 13:41 UTC  User: grades as 1 in X when that is the grade unit.
//   2026-12-27 13:44 UTC  User: Forests for several selected tiles.
//   2026-12-27 14:03 UTC  User: no way seen to use it on a tile. The entries are in the menu before a map file is open (greyed, the tip says why), and one opens openstreetmap.org's export page at the tile.
//   2026-12-27 14:12 UTC  User: map track beside track that is there may only be placed a little off: a line within 25 m of it counts as laid (setting osmTrackBuffer); track is led over to a map line beside it.
//   2026-12-27 15:05 UTC  User: is there no service to pull the map file from? Download map data for the tile or the selected tiles (Osm/OsmDownload.cs), opened at once.
//   2026-12-27 20:19 UTC  User: a click on a map line in the plan view offers to make it a spike path (Offer). On an OpenRailwayMap line without map data it is downloaded first, then the path opens (StartWanted).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Formats;
using ORE.Osm;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace ORE
{
    /// <summary>The OpenStreetMap file of the plan view (window thread).</summary>
    public static class OsmTool
    {
        sealed class Read { public OsmFile File; public OsmTracks Tracks; public string Problem; public int Turn; public string Note; }
        static volatile Read made;
        static int turn;
        public static OsmFile File { get; private set; }
        public static OsmTracks Tracks { get; private set; }
        public static bool Busy { get; private set; }
        static CancellationTokenSource loading;
        /// <summary>A download is running.</summary>
        public static bool Downloading => loading != null;
        public static Action<string, bool> Tell = (text, warning) => { };
        public const string Credit = "Map data \u00a9 OpenStreetMap contributors";

        public static void Reset() { loading?.Cancel(); loading = null; wanted = null; turn++; File = null; Tracks = null; Busy = false; made = null; }

        /// <summary>Read a file in the background; Tick takes it over.</summary>
        public static void Open(string path)
        {
            wanted = null;
            var mine = ++turn; Busy = true;
            Task.Run(() =>
            {
                try { var file = OsmFile.Load(path); made = new Read { File = file, Tracks = new OsmTracks(file), Turn = mine }; }
                catch (Exception error) { OreLog.Write("OpenStreetMap file " + path + ": " + error); made = new Read { Problem = error.Message, Turn = mine }; }
            });
        }

        /// <summary>Download the map data of the tiles in the background and read it; Tick takes it over. A map file that is open stays until then.</summary>
        public static void Download(IList<(int X, int Z)> tiles)
        {
            loading?.Cancel(); wanted = null;
            var mine = ++turn; Busy = true;
            var stop = loading = new CancellationTokenSource();
            var service = ServiceAddresses.Get(ServiceAddresses.OsmData); var folder = Path.Combine(ProgramFolders.UserData, "OpenStreetMap");
            Task.Run(async () =>
            {
                try
                {
                    var (path, fresh) = await OsmDownload.Get(service, tiles, folder, stop.Token).ConfigureAwait(false);
                    var file = OsmFile.Load(path);
                    made = new Read { File = file, Tracks = new OsmTracks(file), Turn = mine, Note = fresh ? "" : " Downloaded " + System.IO.File.GetLastWriteTime(path).ToString("d", CultureInfo.CurrentCulture) + ", kept for a week." };
                }
                catch (OperationCanceledException) { }
                catch (Exception error) { OreLog.Write("OpenStreetMap download: " + error); made = new Read { Problem = error.Message, Turn = mine }; }
            });
            Tell("Downloading map data for " + (tiles.Count == 1 ? "the tile" : tiles.Count + " tiles") + "... When the service is busy, ORE asks again for a few minutes.", false);
        }

        /// <summary>Stop a download; a map file that is open stays.</summary>
        static void StopDownload() { loading?.Cancel(); loading = null; wanted = null; turn++; Busy = false; made = null; Tell("Download of map data stopped.", false); }

        /// <summary>True when a file was taken over.</summary>
        public static bool Tick()
        {
            var ready = made;
            if (ready == null) return false;
            made = null;
            if (ready.Turn != turn) return false;
            Busy = false; var download = loading != null; loading = null;
            if (ready.Problem != null) { wanted = null; Tell((download ? "Map data not downloaded: " : "Map file not read: ") + ready.Problem, true); return true; }
            File = ready.File; Tracks = ready.Tracks;
            Tell(string.Format(CultureInfo.InvariantCulture, "Map file read: {0} railway lines with {1} switches, {2} woods. Its data is under the Open Database License (OpenStreetMap contributors).",
                Tracks.Tracks.Count, Tracks.Switches.Count, File.Areas.Count(a => a.Kind == OsmKind.Wood)) + ready.Note, false);
            return true;
        }

        public static bool On => EditorSettings.Current.GetBool("experimentalOsm", true);
        /// <summary>A map line closer than this beside track that is there is taken for that track (m).</summary>
        public static double TrackBuffer => Math.Max(0, Math.Min(200, EditorSettings.Current.GetFloat("osmTrackBuffer", 25)));
        public static double MaxGrade => Math.Max(0.1, Math.Min(10, EditorSettings.Current.GetFloat("osmMaxGrade", 1.5f))) / 100;

        public static double HeightSmoothing => Math.Max(20, Math.Min(2000, EditorSettings.Current.GetFloat("osmHeightSmoothing", 400f)));

        public static OsmForestOptions ForestOptions => new OsmForestOptions
        {
            TreesPerHectare = Math.Max(1, EditorSettings.Current.GetFloat("osmTreesPerHectare", 120f)),
            MostTrees = (int)Math.Max(100, EditorSettings.Current.GetFloat("osmMaxTrees", 20000f)),
            TrackClear = Math.Max(3, EditorSettings.Current.GetFloat("osmTrackClear", 12f)),
        };

        /// <summary>openstreetmap.org's page for downloading a map file, at the middle of a tile.</summary>
        public static string ExportPage(int tileX, int tileZ)
        {
            var place = ORE.Imagery.ImageryOffset.PlaceOf(tileX, tileZ, 0, 0);
            return ServiceAddresses.Fill(ServiceAddresses.Get(ServiceAddresses.OsmExport), ("{zoom}", "14"), ("{lat}", ServiceAddresses.Number(place.Lat, "0.0000")), ("{lon}", ServiceAddresses.Number(place.Lon, "0.0000")));
        }

        /// <summary>The entries for a place of the plan view. metres = what counts as near the pointer.</summary>
        public static ToolStripMenuItem Menu(ObjectSelection selection, string routePath, MapPoint at, double metres, Action<MapPoint> look, Action redraw, IList<(int X, int Z)> tiles = null)
        {
            var menu = new ToolStripMenuItem("OpenStreetMap (experimental)");
            void Item(string text, Action action, bool on = true, string tip = null)
            {
                var item = new ToolStripMenuItem(text) { Enabled = on, ToolTipText = tip };
                item.Click += (s, e) =>
                {
                    try { action(); }
                    catch (Exception error) { Trace.TraceWarning("ORE OpenStreetMap: {0}", error); Tell("OpenStreetMap: " + error.Message, true); }
                    redraw();
                };
                menu.DropDownItems.Add(item);
            }
            void Say((bool Ok, string Text) result) => Tell(result.Text, !result.Ok);
            var chosen = tiles != null && tiles.Count > 1 ? tiles.ToList() : new List<(int X, int Z)> { (at.TileX, at.TileZ) };
            if (Downloading) Item("Stop downloading map data", StopDownload);
            else Item(chosen.Count > 1 ? "Download map data for these " + chosen.Count + " tiles" : "Download map data for this tile", () => Download(chosen), !Busy && OsmDownload.TilesIn(chosen) <= OsmDownload.MostTiles,
                "Railways, roads, water, woods and buildings from the service in Settings > Services, opened here at once. " + OsmDownload.MostTiles + " tiles at most, counted over the box around the selected ones.");
            Item(Busy && !Downloading ? "Reading the map file..." : "Open map file (.osm)...", () =>
            {
                using (var dialog = new OpenFileDialog { Title = "ORE - open an OpenStreetMap file", Filter = "OpenStreetMap files (*.osm)|*.osm|All files (*.*)|*.*" })
                    if (dialog.ShowDialog() == DialogResult.OK) Open(dialog.FileName);
            }, !Busy, "A file you downloaded, for example with Export on openstreetmap.org.");
            Item("Get a map file: openstreetmap.org at this tile", () => Process.Start(new ProcessStartInfo { FileName = ExportPage(at.TileX, at.TileZ), UseShellExecute = true }), true,
                "Opens the export page in your browser, with the map at this tile. Choose Export there, then open the .osm file here. The site refuses large areas: a few tiles at most.");
            menu.DropDownItems.Add(new ToolStripSeparator());
            // Shown from the start, so it can be seen what a map file is for.
            var none = File == null ? "Download map data or open a map file (.osm) first. " : "";
            var line = Tracks?.At(at, metres);
            Item("Spike path along this map line", () => { Say(selection.StartOsmPath(line.Value.Track, line.Value.Index)); look(line.Value.Track.Line.Points[line.Value.Index]); }, line != null && !RouteAccess.ReadOnly,
                none + "The map's railway line in this tile as spikes, on the ground's heights. Change them as you like, then Apply builds the track.");
            var point = Tracks?.Switches.OrderBy(s => s.At.DistanceTo(at)).FirstOrDefault(s => s.At.DistanceTo(at) < metres * 1.5);
            Item("Dynamic switch here", () => { Say(selection.StartOsmSwitch(point)); look(point.At); }, point != null && !RouteAccess.ReadOnly,
                none + "Where the map has a switch: a switch path from the track that is there onto the branch. Lay the through line first. Apply builds the switch.");
            var several = tiles != null && tiles.Count > 1;
            Item(several ? "Forests on these " + tiles.Count + " tiles" : "Forests on this tile", () => Say(several ? selection.PlaceOsmForests(routePath, tiles) : selection.PlaceOsmForests(routePath, at.TileX, at.TileZ)), File != null && !RouteAccess.ReadOnly && !Busy,
                none + "Forest objects over the map's woods, with random entries of the route's forests.dat, clear of track, roads, water and buildings. One undo step for a tile.");
            menu.DropDownItems.Add(new ToolStripSeparator());
            Item("Close map file", Reset, File != null);
            return menu;
        }

        /// <summary>A place on a line whose map data is on its way: it becomes a spike path once the data is there.</summary>
        static MapPoint? wanted;

        /// <summary>After Tick took map data over: the spike path that was asked for before the data was there.</summary>
        public static void StartWanted(ObjectSelection selection, Action<MapPoint> look)
        {
            if (wanted == null || Tracks == null || Busy) return;
            var at = wanted.Value; wanted = null;
            // OpenRailwayMap's lines are read from pictures and lie a few metres off the data.
            var line = Tracks.At(at, 40);
            if (line == null) { Tell("The map data has no railway in use at the place you clicked.", true); return; }
            StartPath(selection, line.Value.Track, line.Value.Index, look);
        }

        static void StartPath(ObjectSelection selection, OsmTrack track, int index, Action<MapPoint> look)
        {
            var (ok, text) = selection.StartOsmPath(track, index);
            Tell(text, !ok);
            if (ok) look(track.Line.Points[index]);
        }

        /// <summary>
        /// The menu for a click on a map line, null when there is none within metres. onRailwayMap = the click is on a line of OpenRailwayMap.
        /// under = the object at the same place, which the click would have selected, with what selects it.
        /// </summary>
        public static ContextMenuStrip Offer(ObjectSelection selection, MapPoint at, double metres, bool onRailwayMap, Action<MapPoint> look, Action redraw, string under, Action select)
        {
            if (!On || RouteAccess.ReadOnly) return null;
            var line = Tracks?.At(at, metres);
            var point = Tracks?.Switches.OrderBy(s => s.At.DistanceTo(at)).FirstOrDefault(s => s.At.DistanceTo(at) < metres);
            if (line == null && !onRailwayMap) return null;
            var menu = new ContextMenuStrip();
            var editing = SpikeTool.Running;
            void Item(string text, Action action, bool on, string tip)
            {
                var item = new ToolStripMenuItem(text) { Enabled = on, ToolTipText = tip };
                item.Click += (s, e) =>
                {
                    try { action(); }
                    catch (Exception error) { Trace.TraceWarning("ORE OpenStreetMap: {0}", error); Tell("OpenStreetMap: " + error.Message, true); }
                    redraw();
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripMenuItem(editing ? "Apply or cancel the open spike path first" : line != null && line.Value.Track.Name.Length > 0 ? line.Value.Track.Name : "Map line") { Enabled = false });
            if (line != null)
                Item("Make this line a spike path", () => StartPath(selection, line.Value.Track, line.Value.Index, look), !editing,
                    "The line in this tile as spikes, on the ground's heights. Change them as you like, then Apply builds the track.");
            else
                Item(Busy ? "Map data is being read..." : "Make this line a spike path (downloads the tile's map data)", () => { Download(new[] { (at.TileX, at.TileZ) }); wanted = at; }, !editing && !Busy,
                    "The spikes come from OpenStreetMap's data, which is fetched first from the service in Settings > Services. The path opens when it is there.");
            if (point != null)
                Item("Make a dynamic switch here", () => { var (ok, text) = selection.StartOsmSwitch(point); Tell(text, !ok); if (ok) look(point.At); }, !editing,
                    "A switch path from the track that is there onto the map's branch. Lay the through line first.");
            if (under != null) { menu.Items.Add(new ToolStripSeparator()); Item("Select " + under, select, true, null); }
            return menu;
        }

        static readonly Color RailColor = Color.FromArgb(150, 60, 190), WoodColor = Color.FromArgb(70, 60, 140, 60), ScrubColor = Color.FromArgb(50, 130, 150, 60);
        public static IEnumerable<(Color, string)> Legend => File == null ? Enumerable.Empty<(Color, string)>() : new[] { (RailColor, "Map railway, switch"), (Color.FromArgb(150, 185, 145), "Map wood") };

        /// <summary>Woods, railways and switches of the map in the plan view.</summary>
        public static void Draw(Graphics g, Func<double, double, PointF> toScreen, double scale, double west, double south, double east, double north, bool woods)
        {
            if (File == null) return;
            if (woods)
                foreach (var area in File.Areas)
                {
                    if (area.Kind != OsmKind.Wood && area.Kind != OsmKind.Scrub || area.East < west || area.West > east || area.North < south || area.South > north || (area.East - area.West) * scale < 2) continue;
                    using (var path = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Alternate))
                    using (var brush = new SolidBrush(area.Kind == OsmKind.Wood ? WoodColor : ScrubColor))
                    {
                        foreach (var ring in area.Rings) path.AddPolygon(ring.Select(p => toScreen(p.E, p.N)).ToArray());
                        g.FillPath(brush, path);
                    }
                }
            else
                using (var pen = new Pen(RailColor, 2))
                using (var fill = new SolidBrush(Color.White))
                {
                    foreach (var track in Tracks.Tracks)
                    {
                        if (track.Points.Max(p => p.E) < west || track.Points.Min(p => p.E) > east || track.Points.Max(p => p.N) < south || track.Points.Min(p => p.N) > north) continue;
                        g.DrawLines(pen, track.Points.Select(p => toScreen(p.E, p.N)).ToArray());
                    }
                    if (scale < 0.03) return;
                    foreach (var s in Tracks.Switches)
                    {
                        if (s.At.E < west || s.At.E > east || s.At.N < south || s.At.N > north) continue;
                        var p = toScreen(s.At.E, s.At.N); var diamond = new[] { new PointF(p.X, p.Y - 6), new PointF(p.X + 6, p.Y), new PointF(p.X, p.Y + 6), new PointF(p.X - 6, p.Y) };
                        g.FillPolygon(fill, diamond); g.DrawPolygon(pen, diamond);
                    }
                }
        }
    }
}

namespace Orts.Viewer3D
{
    using ORE;

    public partial class ObjectSelection
    {
        static MapPoint OnMap(in TrackPose p) => new MapPoint(p.TileX * 2048.0 + p.P.X, p.TileZ * 2048.0 + p.P.Z);

        static double? OsmGround(MapPoint p) => TerrainSession.Store?.Elevation(p.E, p.N);

        /// <summary>The centre lines of all track (or road) around a tile, as it is now, saved or not: a place every few metres.</summary>
        List<List<TrackPose>> OsmLinesAround(int tileX, int tileZ, bool road, out List<PieceEnd> ends)
        {
            var catalog = TdbSession.Catalog; var layouts = new List<PieceLayout>(); var lines = new List<List<TrackPose>>();
            ends = new List<PieceEnd>();
            if (catalog == null) return lines;
            List<EditorObject> pieces;
            lock (Lock) pieces = ObjectsAround(tileX, tileZ).Where(o => TdbSession.IsTrackPiece(o.Source)).ToList();
            foreach (var obj in pieces)
            {
                var piece = TdbSession.PieceOf(obj);
                if (piece == null || piece.IsRoad != road || TdbSession.KeptOut(piece.Key)) continue;
                var layout = TrackPieces.Layout(piece, catalog);
                if (layout.Problem != null) continue;
                layouts.Add(layout);
                foreach (var path in layout.Paths)
                {
                    var line = new List<TrackPose>();
                    foreach (var part in path)
                    {
                        var steps = Math.Max(1, (int)Math.Ceiling(part.Length / 4));
                        for (var i = line.Count == 0 ? 0 : 1; i <= steps; i++) line.Add(TrackGeometry.Advance(part.Start, part.Geom, part.Length * i / steps));
                    }
                    if (line.Count > 1) lines.Add(line);
                }
            }
            ends = TrackSnap.OpenEnds(layouts, TdbSession.Settings.JoinGap);
            return lines;
        }

        /// <summary>How far away track is still looked for that a map line meets (m).</summary>
        static double OsmEndReach => Math.Max(8, OsmTool.TrackBuffer);

        OsmBuffer OsmThere(MapPoint at, out List<PieceEnd> ends) => new OsmBuffer(OsmLinesAround(at.TileX, at.TileZ, false, out ends).SelectMany(l => l).Select(p => (OnMap(p), (double)p.AY)), OsmTool.TrackBuffer);

        /// <summary>The open end nearest to where a free part stops, facing into it. way = direction from the end into the part.</summary>
        static PieceEnd? OsmEndAt(List<PieceEnd> ends, MapPoint p, double way)
        {
            PieceEnd? best = null; var off = OsmEndReach;
            foreach (var end in ends) { var d = OnMap(end.Outward).DistanceTo(p); if (d < off && Math.Cos(end.Outward.AY - way) > 0.94) { off = d; best = end; } }
            return best;
        }

        /// <summary>The part of a map line in the tile of one of its points that has no track yet, and the open ends it meets; null when there is track.</summary>
        (int From, int To, PieceEnd? Start, PieceEnd? End)? OsmFreePart(OsmTrack track, int index)
        {
            var line = track.Line;
            var free = OsmThere(line.Points[index], out var ends).Free(track, index, 4000);
            if (free == null) return null;
            var (a, b) = free.Value;
            return (a, b, OsmEndAt(ends, line.Points[a], line.Heading(a)), OsmEndAt(ends, line.Points[b], line.Heading(b) + Math.PI));
        }

        static MapPoint? OsmOff(PieceEnd? end, MapPoint p) => end == null ? (MapPoint?)null : OnMap(end.Value.Outward) - p;

        static string OsmBeside => OsmTool.TrackBuffer < 3 ? "" : " (within " + Units.Length(OsmTool.TrackBuffer, 0) + ", see Settings > Track)";

        static Spike OsmSpikeAt(OsmSpike s, bool keep = true) =>
            new Spike { TileX = s.At.TileX, TileZ = s.At.TileZ, P = new Vector3((float)(s.At.E - s.At.TileX * 2048.0), (float)s.Height, (float)(s.At.N - s.At.TileZ * 2048.0)), Heading = keep ? (float)s.Heading : (float?)null };
        static Spike OsmSpikeAt(in TrackPose p) => new Spike { TileX = p.TileX, TileZ = p.TileZ, P = p.P };

        static string OsmNote(OsmSpikePath path) => string.Format(CultureInfo.InvariantCulture, "{0:0} m, {1} spikes, steepest {2}, smallest radius {3}{4}{5}", path.Length, path.Spikes.Count, GradeUnits.IsOneIn ? GradeUnits.OneInText((float)path.SteepestGrade) : (path.SteepestGrade * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %",
            path.SmallestRadius > 9999 ? "over 10 km" : path.SmallestRadius.ToString("0", CultureInfo.InvariantCulture) + " m",
            path.Fill > 1 || path.Cut > 1 ? string.Format(CultureInfo.InvariantCulture, ", up to {0:0.0} m over and {1:0.0} m under the ground", path.Fill, path.Cut) : "", path.NoGround ? "; no terrain on part of it, check the heights" : "");

        /// <summary>UI thread: open the spike path tool on the map's line. Nothing is built until Apply.</summary>
        public (bool Ok, string Text) StartOsmPath(OsmTrack track, int index)
        {
            if (TdbSession.Catalog == null) return (false, "The track database is still loading.");
            if (SpikeTool.Running) return (false, "A spike path is being edited: Apply or Cancel it first.");
            var free = OsmFreePart(track, index);
            if (free == null || free.Value.To - free.Value.From < 4) return (false, "There is track on or beside this map line here already" + OsmBeside + ".");
            var (from, to, start, end) = free.Value;
            // A switch the line ends in is made with Dynamic switch here: the line stops short of it, so that there is room for it.
            var gap = SwitchLength + 25.0;
            var skipStart = from == 0 && track.From != null && start == null ? gap : 0; var skipEnd = to == track.Line.Points.Length - 1 && track.To != null && end == null ? gap : 0;
            if ((to - from) * track.Line.Step - skipStart - skipEnd < 20) return (false, "This line is too short between its switches: use Dynamic switch here.");
            OsmTracks.HeightSmoothM = OsmTool.HeightSmoothing;
            var path = OsmTracks.Spikes(track, from, to, OsmGround, OsmTool.MaxGrade, start?.Outward.P.Y, end?.Outward.P.Y, skipStart, skipEnd);
            OsmBuffer.LeadOver(path.Spikes, OsmOff(start, track.Line.Points[from]), OsmOff(end, track.Line.Points[to]), skipStart);
            var spikes = OsmJoined(path.Spikes, start, end);
            var problem = SplinePath.Problem(spikes, 1e6f);
            if (problem != null) return (false, "Not from the map: " + problem + ".");
            BeginSpikeEdit(spikes, start?.Outward, end.HasValue ? TrackGeometry.Reverse(end.Value.Outward) : (TrackPose?)null, null, null, SpikeKind.Track, SpikeMode.Path, OsmParts(spikes));
            var switches = track.Switches.Count(s => { var k = track.Line.Nearest(s.At).Index; return k >= from && k <= to; });
            return (true, "Map line " + (track.Name.Length > 0 ? track.Name + ": " : "as spikes: ") + OsmNote(path) + ". Apply builds it" + (switches > 0 ? "; then right-click its " + (switches == 1 ? "switch" : switches + " switches") + "." : "."));
        }

        static int OsmParts(List<Spike> spikes) => Math.Max(1, (int)Math.Ceiling(SplinePath.Length(spikes) * 1.02 / Math.Max(10f, EditorSettings.Current.GetFloat("splineMaxLength", 2000f))));

        /// <summary>The spikes with the open ends as first and last; a spike right beside an end goes, the line needs room to come over to it.</summary>
        static List<Spike> OsmJoined(List<OsmSpike> from, PieceEnd? start, PieceEnd? end)
        {
            const double Room = 40;
            var list = from.ToList();
            if (start.HasValue) { var p = OnMap(start.Value.Outward); while (list.Count > 1 && list[0].At.DistanceTo(p) < Room) list.RemoveAt(0); }
            if (end.HasValue) { var p = OnMap(end.Value.Outward); while (list.Count > (start.HasValue ? 0 : 1) && list[list.Count - 1].At.DistanceTo(p) < Room) list.RemoveAt(list.Count - 1); }
            var spikes = list.Select(s => OsmSpikeAt(s)).ToList();
            if (start.HasValue) spikes.Insert(0, OsmSpikeAt(start.Value.Outward));
            if (end.HasValue) spikes.Add(OsmSpikeAt(end.Value.Outward));
            return spikes;
        }

        /// <summary>UI thread: a dynamic switch where the map has one, from the track that is there onto the map's branch.</summary>
        public (bool Ok, string Text) StartOsmSwitch(OsmSwitch map)
        {
            if (TdbSession.Catalog == null || TdbSession.SwitchShapes == null || TdbSession.SwitchOverlays == null || TdbSession.DynamicSections == null) return (false, "The track database is still loading.");
            if (SpikeTool.Running) return (false, "A spike path is being edited: Apply or Cancel it first.");
            // The point on the through line's track nearest to the map's switch.
            TrackPose? at = null; var off = OsmEndReach;
            foreach (var line in OsmLinesAround(map.At.TileX, map.At.TileZ, false, out _))
                for (var i = 0; i + 1 < line.Count; i++)
                {
                    var d = OsmTracks.Off(map.At, OnMap(line[i]), OnMap(line[i + 1]), out var along);
                    if (d >= off || Math.Abs(Math.Cos(line[i].AY - map.Heading)) < 0.7) continue;
                    off = d; at = along < 0.5 ? line[i] : line[i + 1];
                }
            if (at == null) return (false, "There is no track at this switch yet: make the spike path of the through line first.");
            var branch = map.Branch; var forward = branch.From == map; var points = branch.Line.Points.Length;
            var there = OsmThere(branch.Line.Points[forward ? Math.Min(points - 1, (int)Math.Ceiling((SwitchLength + 25) / branch.Line.Step)) : Math.Max(0, points - 1 - (int)Math.Ceiling((SwitchLength + 25) / branch.Line.Step))], out var ends);
            var part = there.Branch(map, SwitchLength + 25, 4000);
            if (part.Problem != null) return (false, part.Problem + ", so it may be the same track placed a little off" + OsmBeside + ".");
            var far = OsmEndAt(ends, branch.Line.Points[part.Stop], branch.Line.Heading(part.Stop) + (forward ? Math.PI : 0));
            if (part.MeetsTrack && far == null && Math.Abs(part.Stop - (forward ? 0 : points - 1)) * branch.Line.Step < SwitchLength + 35) return (false, "There is track on or beside this branch already" + OsmBeside + ".");
            var other = part.ToSwitch && far == null;
            var from = forward ? 0 : part.Stop; var to = forward ? part.Stop : points - 1;
            var skip = SwitchLength + 25.0; var skipFar = other ? skip : 0;
            // Between two switches close together the branch stops halfway, the other switch comes to it.
            var length = (to - from) * branch.Line.Step; if (length - skip - skipFar < 10) { skip = Math.Min(skip, length * 0.45); if (other) skipFar = Math.Min(skipFar, length * 0.45); }
            OsmTracks.HeightSmoothM = OsmTool.HeightSmoothing;
            var path = OsmTracks.Spikes(branch, from, to, OsmGround, OsmTool.MaxGrade, forward ? at.Value.P.Y : far?.Outward.P.Y, forward ? far?.Outward.P.Y : at.Value.P.Y, forward ? skip : skipFar, forward ? skipFar : skip);
            var list = path.Spikes.ToList(); if (!forward) { list.Reverse(); for (var i = 0; i < list.Count; i++) { var s = list[i]; s.Heading += Math.PI; list[i] = s; } }
            OsmBuffer.LeadOver(list, OnMap(at.Value) - map.At, OsmOff(far, branch.Line.Points[part.Stop]), skip);
            var spikes = OsmJoined(list, null, far);
            if (spikes.Count == 0) return (false, "The branch is too short for a switch.");
            var message = StartSwitchPath(at.Value);
            if (!SpikeTool.Running) return (false, message);
            lock (Lock)
            {
                OrientSwitchStart(spikes[0]);
                Spikes.AddRange(spikes);
                SplinePath.KeepHeadings(Spikes);
                if (far.HasValue) SpikeEnd = TrackGeometry.Reverse(far.Value.Outward);
                SpikeTool.Joined = OsmParts(Spikes);
                SpikeVersion++;
            }
            SpikeTool.NotifyChanged();
            return (true, string.Format(CultureInfo.InvariantCulture, "Dynamic switch {0:0.0} m from the map's, onto its branch: {1}. Apply builds it.", off, OsmNote(path)));
        }

        /// <summary>UI thread: the same for several tiles, one undo step each.</summary>
        public (bool Ok, string Text) PlaceOsmForests(string routePath, IList<(int X, int Z)> tiles)
        {
            var done = 0;
            var why = "";
            foreach (var (x, z) in tiles)
            {
                var result = PlaceOsmForests(routePath, x, z);
                if (result.Ok) done++; else why = result.Text;
            }
            return done == 0 ? (false, tiles.Count + " tiles, no forests. The last one: " + why)
                : (true, "Forests on " + done + " of " + tiles.Count + " tiles, one undo step each." + (done < tiles.Count ? " The others have no wood on the map, or no room." : ""));
        }

        /// <summary>UI thread: forest objects over the map's woods in a tile, one undo step.</summary>
        public (bool Ok, string Text) PlaceOsmForests(string routePath, int tileX, int tileZ)
        {
            var types = ForestTypes.Read(routePath);
            if (types.Count == 0) return (false, "The route has no forests.dat with forest entries.");
            if (TdbSession.Catalog == null) return (false, "The track database is still loading.");
            var options = OsmTool.ForestOptions;
            var blocks = new List<(IList<MapPoint>, double, bool)>();
            foreach (var line in OsmLinesAround(tileX, tileZ, false, out _)) blocks.Add((line.Select(p => OnMap(p)).ToList(), options.TrackClear, true));
            foreach (var line in OsmLinesAround(tileX, tileZ, true, out _)) blocks.Add((line.Select(p => OnMap(p)).ToList(), 4 + options.OtherClear, false));
            var there = new List<MapPoint[]>();
            List<EditorObject> objects;
            lock (Lock) objects = ObjectsAround(tileX, tileZ).ToList();
            foreach (var obj in objects)
            {
                if (!(obj.Source is ForestObj forest) || forest.forestArea == null) continue;
                var m = obj.XnaMatrix; var x = Math.Abs(forest.forestArea.X) / 2; var z = Math.Abs(forest.forestArea.Z) / 2;
                there.Add(new[] { new Vector3(-x, 0, -z), new Vector3(x, 0, -z), new Vector3(x, 0, z), new Vector3(-x, 0, z) }
                    .Select(p => { var w = Vector3.Transform(p, m); return new MapPoint(obj.TileX * 2048.0 + w.X, obj.TileZ * 2048.0 - w.Z); }).ToArray());
            }
            var plan = OsmForests.Plan(OsmTool.File, tileX, tileZ, types, options, blocks, there);
            if (plan.Count == 0) return (false, "No room for forests on tile " + tileX + " " + tileZ + ": the map has no wood here, or forests are there already.");
            var request = new PlaceRequest { Poses = new List<PlacePose>(), Templates = new List<string>() };
            foreach (var f in plan)
            {
                var entry = new LibraryEntry { Kind = "Forest" };
                string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
                entry.Extra["ScaleRange"] = N(f.Type.ScaleMin) + " " + N(f.Type.ScaleMax); entry.Extra["Area"] = N(f.SizeX) + " " + N(f.SizeZ);
                entry.Extra["Population"] = f.Trees.ToString(CultureInfo.InvariantCulture); entry.Extra["TreeSize"] = N(f.Type.Width) + " " + N(f.Type.Height);
                request.Templates.Add(WorldBlocks.NewObjectBlock(entry, f.Type.Texture, 1, tileX, tileZ));
                var ground = OsmGround(new MapPoint(tileX * 2048.0 + f.X, tileZ * 2048.0 + f.Z)) ?? 0;
                request.Poses.Add(new PlacePose { TileX = tileX, TileZ = tileZ, P = new Vector3((float)f.X, (float)ground, (float)f.Z) });
            }
            var trees = plan.Sum(f => f.Trees);
            request.Label = string.Format(CultureInfo.InvariantCulture, "{0} forest objects with {1} trees on tile {2} {3}", plan.Count, trees, tileX, tileZ);
            lock (Lock) PendingPlacements.Add(request);
            return (true, request.Label + " from the map, one undo step.");
        }
    }
}
