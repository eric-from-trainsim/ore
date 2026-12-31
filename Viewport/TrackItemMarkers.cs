// ORE - Other Route Editor
// File: Viewport/TrackItemMarkers.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 05:10 UTC  Created. Platform, siding and speed post / mile post markers,
//                         with these colours and labels:
//                           Platform: green line (0,255,0) along the track between its two items, 1 m above the
//                           rails; emerald markers (77,204,128) at both ends; label "Station:Platform" in emerald
//                           (80,200,120).
//                           Siding: orange line and markers (255,178,0); label = siding name in yellow (255,200,0).
//                           Speed post: grey markers (178,178,178); label = speed limit in green (69,242,72), or the
//                           mile post number in cornflower blue (99,149,238). No label when there is neither.
//                         Items within 3 km of the camera tile; rebuilt when the camera changes tile. Labels use
//                         Open Rails' 3D label (LabelPrimitive, as its station/siding names overlay). View menu toggle.
//   2026-12-16 05:19 UTC  Each kind can be shown or hidden on its own (Show flags, View menu). More kinds:
//                           Level crossing (TDB LevelCrItem): orange markers (230,128,0), no label.
//                           Hazard (HazzardItem): magenta marker (204,51,204), label = item id in (200,55,200).
//                           Crossover (CrossoverItem): black marker, label "TR:id" in white.
//   2026-12-16 05:34 UTC  Sound sources: a yellow post (5 m) at each sound source in the route's world sound files
//                         (WORLD\w-*.ws), labelled with its .sms file name. View menu tick.
//   2026-12-16 05:41 UTC  Sound source post 15 m tall (user).
//   2026-12-16 21:24 UTC  Car spawners (user): a purple (102,0,255) line along the road between the spawner's two
//                         road database (.rdb) items, 1 m above the road, with a marker at each item; a purple anchor
//                         box (3 m wide, 3 m tall, the same as its pick box) at the spawner's .w position with a thin
//                         line down to its first item; label = car list name, or "Car spawner <UiD>". Click the anchor
//                         to select the spawner and edit it (F2). Spawners within the 3x3 tiles round the camera;
//                         rebuilt when an edit moves one. View menu tick.
//   2026-12-16 22:40 UTC  The end markers can be clicked to select the spawner (ObjectSelection). A selected spawner
//                         is drawn in the selected colour (230,128,255) and the clicked end gets a bigger marker.
//   2026-12-16 23:30 UTC  Sound sources in the 3x3 tiles round the camera are drawn from the editor's objects, so
//                         unsaved moves, additions and deletions show at once (farther tiles still from the .ws files).
//                         Sound regions (View > Sound regions): light blue box at the region's marker, a marker at each
//                         of its track items and a line from the box to each item, label = ttype.dat track type;
//                         selected region in white, clicked item bigger. Rebuilt when sound edits change.
//   2026-12-19 06:01 UTC  Markers rebuild after the saved track database is reloaded (TrackDbReload.Version).

//   2026-12-20 14:18 UTC  Sound region item markers stand where the items are in ORE's track database (MarkerPositions), so a
//                         moved item shows before Ctrl+S; rebuilt when that database changes.
//   2026-12-22 20:08 UTC  Places from the route's .mkr / .kml files as named flags (G22; View > Route markers).
//   2026-12-22 21:33 UTC  Location flags start as last chosen (showLocationFlags).
//   2026-12-23 02:03 UTC  User (12-23): item flags follow ORE's working track database (deleted ones go at once, before a save); a crossing is
//                         one flag "TR:a/b"; a clicked item is yellow.
//   2026-12-23 11:59 UTC  RereadRouteFlags.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 19:07 UTC  Sound sources, sound regions and car spawners hidden with Hide object have no markers.
//   2026-12-31 02:06 UTC  User: track items did not move with their tile. Names and platform / siding lines are drawn from ORE's working track database
//                         too, not from the last saved one, so they go along with their markers before a save.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Viewer3D.Popups;
using ORTS.Common;
using Vector3d = Orts.Viewer3D.SignalPaths.Vector3d;

namespace Orts.Viewer3D
{
    public class TrackItemMarkers
    {
        const double RangeM = 3000;
        const float LineHeightM = 1.0f;
        const float MarkerBottomM = 1.0f;
        const float MarkerTopM = 2.2f;
        const float MarkerHalfWidthM = 0.4f;
        const float LabelOffsetM = 2.5f;

        static readonly Color PlatformLine = new Color(0, 255, 0);
        static readonly Color PlatformMarker = new Color(77, 204, 128);
        static readonly Color PlatformText = new Color(80, 200, 120);
        static readonly Color SidingLine = new Color(255, 178, 0);
        static readonly Color SidingText = new Color(255, 200, 0);
        static readonly Color SpeedPostMarker = new Color(178, 178, 178);
        static readonly Color SpeedText = new Color(69, 242, 72);
        static readonly Color MilePostText = new Color(99, 149, 238);

        /// <summary>Kinds of track item that can be shown.</summary>
        [Flags]
        public enum Kind { Platforms = 1, Sidings = 2, SpeedPosts = 4, LevelCrossings = 8, Crossovers = 16, Hazards = 32, SoundSources = 64, CarSpawners = 128, SoundRegions = 256, Markers = 512, All = 1023 }
        /// <summary>The kinds shown (View menu).</summary>
        public volatile int Show = (int)(ORE.EditorSettings.Current.GetBool("showLocationFlags", true) ? Kind.All : Kind.All & ~Kind.Markers);
        /// <summary>The View menu kind of a .tdb item block, 0 when its flag is not drawn here.</summary>
        public static Kind KindOf(string blockName)
        {
            switch ((blockName ?? "").ToLowerInvariant())
            {
                case "platformitem": return Kind.Platforms;
                case "sidingitem": return Kind.Sidings;
                case "speedpostitem": return Kind.SpeedPosts;
                case "levelcritem": return Kind.LevelCrossings;
                case "crossoveritem": return Kind.Crossovers;
                case "hazzarditem": return Kind.Hazards;
                default: return 0;
            }
        }

        public bool Shows(Kind kind) => (Show & (int)kind) != 0;
        public void SetShown(Kind kind, bool on)
        {
            if (on)
                Show |= (int)kind;
            else
                Show &= ~(int)kind;
        }

        static readonly Color LevelCrossingMarker = new Color(230, 128, 0);
        static readonly Color HazardMarker = new Color(204, 51, 204);
        static readonly Color HazardText = new Color(200, 55, 200);
        static readonly Color SelectedMarker = new Color(255, 255, 0);
        static readonly Color CrossoverMarker = new Color(0, 0, 0);
        static readonly Color CrossoverText = new Color(255, 255, 255);
        static readonly Color SoundPost = new Color(255, 255, 0);
        const float SoundPostHeightM = 15f;
        const float SoundPostHalfWidthM = 0.12f;
        static readonly Color CarSpawnerColor = new Color(102, 0, 255);
        static readonly Color CarSpawnerText = new Color(200, 160, 255);
        static readonly Color CarSpawnerSelected = new Color(230, 128, 255);
        static readonly Color SoundRegionColor = new Color(64, 170, 255);
        static readonly Color SoundRegionSelected = new Color(255, 255, 255);
        const float AnchorHalfWidthM = 1.5f;
        const float AnchorHeightM = 3f;

        readonly Viewer Viewer;
        readonly TrackLines.LineMaterial Material;
        Dictionary<uint, int> NodeOfItem;
        Dictionary<int, int> RoadNodeOfItem;
        int BuiltTdb = -1, BuiltTileX = int.MinValue, BuiltTileZ = int.MinValue, BuiltShow = -1, BuiltEdits = -1, BuiltSelection = -1, BuiltSounds = -1, BuiltReload = int.MinValue;
        bool SpawnersPending;
        List<ORE.TrackDb.ItemFlag> BuiltFlags;
        ORE.TrackDb.ItemFlag BuiltFocus;
        List<(Vector3d A, Vector3d B, Color Color)> BuiltLines = new List<(Vector3d, Vector3d, Color)>();
        List<(Vector3d A, Vector3d B, Vector3d C, Color Color)> BuiltTriangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();
        List<LabelPrimitive> BuiltLabels = new List<LabelPrimitive>();

        public TrackItemMarkers(Viewer viewer)
        {
            Viewer = viewer;
            Material = new TrackLines.LineMaterial(viewer);
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            var show = Show;
            if (show == 0 || Viewer.Simulator.TDB?.TrackDB?.TrItemTable == null)
                return;
            var camera = Viewer.Camera;
            var edits = WorldEdits.Version;
            var selectionVersion = Viewer.EditorSelection?.Version ?? -1;
            var sounds = WorldSoundEdits.Version;
            var objectKinds = (int)(Kind.CarSpawners | Kind.SoundSources | Kind.SoundRegions);
            var spawnersChanged = (show & objectKinds) != 0 && (edits != BuiltEdits || TdbSession.Version != BuiltTdb || selectionVersion != BuiltSelection || sounds != BuiltSounds || SpawnersPending);
            // Items edited or rebuilt since: the working copy, before any save. Waits (old flags) while a rebuild runs.
            var flagsReady = LiveItemFlags.Update();
            var focus = Viewer.EditorSelection?.FlagFocus;
            var itemsChanged = flagsReady && (LiveItemFlags.All != BuiltFlags || focus != BuiltFocus);
            if (itemsChanged || camera.TileX != BuiltTileX || camera.TileZ != BuiltTileZ || show != BuiltShow || spawnersChanged || TrackDbReload.Version != BuiltReload)
            {
                BuiltFlags = LiveItemFlags.All;
                BuiltFocus = focus;
                BuiltReload = TrackDbReload.Version;
                BuiltTdb = TdbSession.Version;
                BuiltShow = show;
                BuiltEdits = edits;
                BuiltSelection = selectionVersion;
                BuiltSounds = sounds;
                BuiltTileX = camera.TileX;
                BuiltTileZ = camera.TileZ;
                try
                {
                    Build(camera.TileX, camera.TileZ);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("ORE track item markers: {0}", error.Message);
                    BuiltLines = new List<(Vector3d, Vector3d, Color)>();
                    BuiltTriangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();
                    BuiltLabels = new List<LabelPrimitive>();
                }
            }
            var originX = camera.TileX * 2048.0;
            var originZ = camera.TileZ * 2048.0;
            Vector3 Xna(Vector3d p) => new Vector3((float)(p.X - originX), (float)p.Y, -(float)(p.Z - originZ));
            var identity = Matrix.Identity;
            if (BuiltTriangles.Count > 0)
            {
                var vertices = new VertexPositionColor[BuiltTriangles.Count * 6];
                for (var i = 0; i < BuiltTriangles.Count; i++)
                {
                    var (a, b, c, color) = BuiltTriangles[i];
                    vertices[i * 6] = new VertexPositionColor(Xna(a), color);
                    vertices[i * 6 + 1] = new VertexPositionColor(Xna(b), color);
                    vertices[i * 6 + 2] = new VertexPositionColor(Xna(c), color);
                    vertices[i * 6 + 3] = new VertexPositionColor(Xna(a), color);
                    vertices[i * 6 + 4] = new VertexPositionColor(Xna(c), color);
                    vertices[i * 6 + 5] = new VertexPositionColor(Xna(b), color);
                }
                frame.AddPrimitive(Material, new SignalPaths.Triangles(vertices), RenderPrimitiveGroup.World, ref identity);
            }
            if (BuiltLines.Count > 0)
            {
                var vertices = new VertexPositionColor[BuiltLines.Count * 2];
                for (var i = 0; i < BuiltLines.Count; i++)
                {
                    var (a, b, color) = BuiltLines[i];
                    vertices[i * 2] = new VertexPositionColor(Xna(a), color);
                    vertices[i * 2 + 1] = new VertexPositionColor(Xna(b), color);
                }
                frame.AddPrimitive(Material, new SignalPaths.Lines(vertices), RenderPrimitiveGroup.World, ref identity);
            }
            var labelMaterial = Viewer.WindowManager?.Label3DMaterial;
            if (labelMaterial != null)
                foreach (var label in BuiltLabels)
                    frame.AddPrimitive(labelMaterial, label, RenderPrimitiveGroup.Labels, ref identity);
        }

        void FindNodes()
        {
            NodeOfItem = new Dictionary<uint, int>();
            var nodes = Viewer.Simulator.TDB.TrackDB.TrackNodes;
            for (var n = 0; n < nodes.Length; n++)
            {
                var refs = nodes[n]?.TrVectorNode?.TrItemRefs;
                if (refs == null)
                    continue;
                foreach (var item in refs)
                    NodeOfItem[(uint)item] = n;
            }
        }

        void Build(int tileX, int tileZ)
        {
            if (NodeOfItem == null)
                FindNodes();
            var lines = new List<(Vector3d, Vector3d, Color)>();
            var triangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();
            var labels = new List<LabelPrimitive>();
            var items = Viewer.Simulator.TDB.TrackDB.TrItemTable;
            var centreX = tileX * 2048.0 + 1024;
            var centreZ = tileZ * 2048.0 + 1024;
            var labelMaterial = Viewer.WindowManager?.Label3DMaterial;

            var live = BuiltFlags;
            var livePlace = live?.SelectMany(f => f.Ids.Select(i => (Id: (uint)i, Flag: f))).ToDictionary(f => f.Id, f => f.Flag);
            if (live != null)
                foreach (var flag in live)
                {
                    var selected = flag.Same(BuiltFocus);
                    if (!flag.IsCrossover && !selected || !Shows(KindOf(flag.Kind))) continue;
                    var at = SignalPaths.World(flag.Pose.TileX, flag.Pose.TileZ, flag.Pose.P.X, flag.Pose.P.Y, flag.Pose.P.Z);
                    if (Math.Abs(at.X - centreX) > RangeM || Math.Abs(at.Z - centreZ) > RangeM) continue;
                    if (selected) AddMarker(at, SelectedMarker, triangles, 1.5f); else AddMarker(at, CrossoverMarker, triangles);
                    if (!flag.IsCrossover || labelMaterial == null) continue;
                    var place = new WorldPosition { TileX = flag.Pose.TileX, TileZ = flag.Pose.TileZ };
                    place.Location = flag.Pose.P;
                    labels.Add(new LabelPrimitive(labelMaterial, CrossoverText, Color.Black, LabelOffsetM) { Position = place, Text = flag.Label });
                }

            foreach (var item in items)
            {
                if (item == null)
                    continue;
                // Drawn above from the working copy, or deleted / moved there since the last save.
                if (live != null && item is CrossoverItem) continue;
                ORE.TrackDb.ItemFlag now = null;
                if (livePlace != null && !livePlace.TryGetValue(item.TrItemId, out now)) continue;
                var kind = item is PlatformItem ? Kind.Platforms : item is SidingItem ? Kind.Sidings : item is SpeedPostItem ? Kind.SpeedPosts
                    : item is LevelCrItem ? Kind.LevelCrossings : item is CrossoverItem ? Kind.Crossovers : item is HazzardItem ? Kind.Hazards : 0;
                if (kind == 0 || !Shows(kind))
                    continue;
                var at = now != null ? SignalPaths.World(now.Pose.TileX, now.Pose.TileZ, now.Pose.P.X, now.Pose.P.Y, now.Pose.P.Z)
                    : SignalPaths.World(item.TileX, item.TileZ, item.X, item.Y, item.Z);
                if (Math.Abs(at.X - centreX) > RangeM || Math.Abs(at.Z - centreZ) > RangeM)
                    continue;

                var place = now?.Pose ?? new ORE.TrackDb.TrackPose(item.TileX, item.TileZ, new Vector3(item.X, item.Y, item.Z), 0, 0, 0);
                if (item is PlatformItem platform)
                {
                    AddMarker(at, PlatformMarker, triangles);
                    AddLabel(labels, labelMaterial, place, PlatformLabel(platform), PlatformText);
                    if (platform.LinkedPlatformItemId > item.TrItemId)
                        AddTrackLine(item, platform.LinkedPlatformItemId, PlatformLine, lines, livePlace);
                }
                else if (item is SidingItem siding)
                {
                    AddMarker(at, SidingLine, triangles);
                    AddLabel(labels, labelMaterial, place, siding.ItemName, SidingText);
                    if (siding.LinkedSidingId > item.TrItemId)
                        AddTrackLine(item, siding.LinkedSidingId, SidingLine, lines, livePlace);
                }
                else if (item is SpeedPostItem post)
                {
                    AddMarker(at, SpeedPostMarker, triangles);
                    if (post.IsMilePost && post.SpeedInd != 0)
                        AddLabel(labels, labelMaterial, place, post.SpeedInd.ToString("0.###", CultureInfo.InvariantCulture), MilePostText);
                    else if ((post.IsLimit || post.IsWarning) && post.SpeedInd != 0)
                        AddLabel(labels, labelMaterial, place, post.SpeedInd.ToString("0", CultureInfo.InvariantCulture), SpeedText);
                }
                else if (item is LevelCrItem)
                    AddMarker(at, LevelCrossingMarker, triangles);
                else if (item is HazzardItem)
                {
                    AddMarker(at, HazardMarker, triangles);
                    AddLabel(labels, labelMaterial, place, item.TrItemId.ToString(CultureInfo.InvariantCulture), HazardText);
                }
                else if (item is CrossoverItem)
                {
                    AddMarker(at, CrossoverMarker, triangles);
                    AddLabel(labels, labelMaterial, place, "TR:" + item.TrItemId.ToString(CultureInfo.InvariantCulture), CrossoverText);
                }
            }
            if (Shows(Kind.Markers))
                AddRouteMarkers(centreX, centreZ, lines, triangles, labels, labelMaterial);
            if (Shows(Kind.SoundSources))
                AddSoundSources(tileX, tileZ, triangles, labels, labelMaterial);
            SpawnersPending = false;
            if (Shows(Kind.CarSpawners))
                AddCarSpawners(tileX, tileZ, lines, triangles, labels, labelMaterial);
            if (Shows(Kind.SoundRegions))
                AddSoundRegions(tileX, tileZ, lines, triangles, labels, labelMaterial);
            BuiltLines = lines;
            BuiltTriangles = triangles;
            BuiltLabels = labels;
        }

        /// <summary>"Station:Platform", or whichever of the two names exists.</summary>
        static string PlatformLabel(PlatformItem platform)
        {
            var station = platform.Station?.Trim() ?? "";
            var name = platform.ItemName?.Trim() ?? "";
            if (station.Length > 0 && name.Length > 0)
                return station + ":" + name;
            return name.Length > 0 ? name : station;
        }

        static readonly Color FlagColor = new Color(255, 90, 160);
        volatile List<ORE.RouteLocation> RouteFlags;
        bool FlagsReading;

        /// <summary>Reads the flags again (grid origin changed).</summary>
        public void RereadRouteFlags() { RouteFlags = null; FlagsReading = false; BuiltShow = -1; }

        /// <summary>G22: the places of the route's .mkr / .kml files as named flags on the ground (read once, in the background).</summary>
        void AddRouteMarkers(double centreX, double centreZ, List<(Vector3d, Vector3d, Color)> lines, List<(Vector3d, Vector3d, Vector3d, Color)> triangles, List<LabelPrimitive> labels, Label3DMaterial material)
        {
            var flags = RouteFlags;
            if (flags == null)
            {
                if (FlagsReading) return;
                FlagsReading = true;
                var folder = Viewer.Simulator.RoutePath;
                System.Threading.Tasks.Task.Run(() =>
                {
                    var read = new List<ORE.RouteLocation>();
                    try { read = ORE.RouteMarkers.Read(folder); }
                    catch (Exception error) { System.Diagnostics.Trace.TraceWarning("ORE markers: {0}", error.Message); }
                    RouteFlags = read;
                    BuiltShow = -1;   // drawn at the next frame
                });
                return;
            }
            foreach (var flag in flags)
            {
                var s = flag.Start;
                double x = s.TileX * 2048.0 + s.X, z = s.TileZ * 2048.0 + s.Z;
                if (Math.Abs(x - centreX) > RangeM || Math.Abs(z - centreZ) > RangeM) continue;
                var y = ORE.TerrainSession.Store?.Elevation(x, z) ?? s.Y;
                var foot = new Vector3d(x, y, z); var top = new Vector3d(x, y + 12, z);
                lines.Add((foot, top, FlagColor));
                triangles.Add((top, new Vector3d(x, y + 9.6, z), new Vector3d(x + 3.5, y + 10.8, z), FlagColor));
                if (material == null) continue;
                // "name  (file)": only the name on the flag.
                var name = flag.Text; var cut = name.LastIndexOf("  (", StringComparison.Ordinal);
                var position = new WorldPosition { TileX = s.TileX, TileZ = s.TileZ };
                position.Location = new Vector3(s.X, y + 12, s.Z);
                labels.Add(new LabelPrimitive(material, FlagColor, Color.Black, LabelOffsetM) { Position = position, Text = cut > 0 ? name.Substring(0, cut) : name });
            }
        }

        static void AddLabel(List<LabelPrimitive> labels, Label3DMaterial material, ORE.TrackDb.TrackPose place, string text, Color color)
        {
            if (material == null || string.IsNullOrEmpty(text))
                return;
            var position = new WorldPosition { TileX = place.TileX, TileZ = place.TileZ };
            position.Location = place.P;
            labels.Add(new LabelPrimitive(material, color, Color.Black, LabelOffsetM) { Position = position, Text = text });
        }

        /// <summary>Line along the track between two linked items on the same vector node.</summary>
        void AddTrackLine(TrItem first, uint otherId, Color color, List<(Vector3d, Vector3d, Color)> output, Dictionary<uint, ORE.TrackDb.ItemFlag> live)
        {
            if (live != null)
            {
                if (!live.TryGetValue(first.TrItemId, out var from) || !live.TryGetValue(otherId, out var to)) return;
                var run = LiveItemFlags.Along((int)first.TrItemId, (int)otherId) ?? new List<ORE.TrackDb.TrackPose> { from.Pose, to.Pose };
                Vector3d Spot(ORE.TrackDb.TrackPose p) => Raise(SignalPaths.World(p.TileX, p.TileZ, p.P.X, p.P.Y, p.P.Z), LineHeightM);
                for (var i = 1; i < run.Count; i++) output.Add((Spot(run[i - 1]), Spot(run[i]), color));
                return;
            }
            var items = Viewer.Simulator.TDB.TrackDB.TrItemTable;
            if (otherId >= items.Length || items[otherId] == null)
                return;
            var other = items[otherId];
            var a = SignalPaths.World(first.TileX, first.TileZ, first.X, first.Y, first.Z);
            var b = SignalPaths.World(other.TileX, other.TileZ, other.X, other.Y, other.Z);
            List<Vector3d> points = null;
            if (NodeOfItem.TryGetValue(first.TrItemId, out var node) && NodeOfItem.TryGetValue(otherId, out var otherNode) && node == otherNode)
                points = Viewer.EditorSignalPaths?.TrackBetween(node, a, b);
            if (points == null || points.Count < 2)
                points = new List<Vector3d> { a, b };
            for (var i = 1; i < points.Count; i++)
                output.Add((Raise(points[i - 1], LineHeightM), Raise(points[i], LineHeightM), color));
        }

        /// <summary>Yellow posts at the sound sources of the route's world sound files (WORLD\w-*.ws), label = .sms name.</summary>
        void AddSoundSources(int tileX, int tileZ, List<(Vector3d, Vector3d, Vector3d, Color)> triangles, List<LabelPrimitive> labels, Label3DMaterial labelMaterial)
        {
            var reach = (int)Math.Ceiling(RangeM / 2048);
            var items = Viewer.Simulator.TDB.TrackDB.TrItemTable;
            var selection = Viewer.EditorSelection;
            if (selection == null)
                SpawnersPending = true;
            for (var tx = tileX - reach; tx <= tileX + reach; tx++)
                for (var tz = tileZ - reach; tz <= tileZ + reach; tz++)
                {
                    if (selection != null && Math.Abs(tx - tileX) <= 1 && Math.Abs(tz - tileZ) <= 1)
                    {
                        // Near tiles: the editor's objects, with unsaved changes.
                        foreach (var obj in selection.ShownInTile(tx, tz))
                        {
                            if (!(obj.Source is SoundSourceObj sound))
                                continue;
                            var p = sound.Position;
                            AddPost(SignalPaths.World(tx, tz, p.X, p.Y, p.Z), triangles);
                            if (labelMaterial != null && sound.SoundFiles.Count > 0)
                            {
                                var position = new WorldPosition { TileX = tx, TileZ = tz };
                                position.Location = new Vector3(p.X, p.Y + SoundPostHeightM - LabelOffsetM, p.Z);
                                labels.Add(new LabelPrimitive(labelMaterial, SoundPost, Color.Black, LabelOffsetM) { Position = position, Text = (obj.Edited ? "*" : "") + string.Join(", ", sound.SoundFiles) });
                            }
                        }
                        continue;
                    }
                    var name = System.IO.Path.Combine(Viewer.Simulator.RoutePath, "WORLD", WorldFile.WorldFileNameFromTileCoordinates(tx, tz) + "s");
                    if (!System.IO.File.Exists(name))
                        continue;
                    WorldSoundFile file;
                    try
                    {
                        file = new WorldSoundFile(name, items);
                    }
                    catch (Exception error)
                    {
                        System.Diagnostics.Trace.TraceWarning("ORE sound sources {0}: {1}", name, error.Message);
                        continue;
                    }
                    var sources = file.TR_WorldSoundFile?.SoundSources;
                    if (sources == null)
                        continue;
                    foreach (var source in sources)
                    {
                        var at = SignalPaths.World(tx, tz, source.Position.X, source.Position.Y, source.Position.Z);
                        AddPost(at, triangles);
                        if (labelMaterial != null && source.SoundSourceFileNames != null && source.SoundSourceFileNames.Count > 0)
                        {
                            var position = new WorldPosition { TileX = tx, TileZ = tz };
                            position.Location = new Vector3(source.Position.X, source.Position.Y + SoundPostHeightM - LabelOffsetM, source.Position.Z);
                            labels.Add(new LabelPrimitive(labelMaterial, SoundPost, Color.Black, LabelOffsetM) { Position = position, Text = string.Join(", ", source.SoundSourceFileNames) });
                        }
                    }
                }
        }

        /// <summary>A thin yellow post standing at a point (two crossed faces).</summary>
        static void AddPost(Vector3d at, List<(Vector3d, Vector3d, Vector3d, Color)> output)
        {
            var w = SoundPostHalfWidthM;
            var top = at.Y + SoundPostHeightM;
            void Face(double dx, double dz)
            {
                var a = new Vector3d(at.X - dx, at.Y, at.Z - dz);
                var b = new Vector3d(at.X + dx, at.Y, at.Z + dz);
                var c = new Vector3d(at.X + dx, top, at.Z + dz);
                var d = new Vector3d(at.X - dx, top, at.Z - dz);
                output.Add((a, b, c, SoundPost));
                output.Add((a, c, d, SoundPost));
            }
            Face(w, 0);
            Face(0, w);
        }

        /// <summary>Car spawners: purple anchor box at the .w position, markers at its two .rdb items and a line along the road.</summary>
        void AddCarSpawners(int tileX, int tileZ, List<(Vector3d, Vector3d, Color)> lines, List<(Vector3d, Vector3d, Vector3d, Color)> triangles, List<LabelPrimitive> labels, Label3DMaterial labelMaterial)
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
            {
                SpawnersPending = true;
                return;
            }
            var roadItems = Viewer.Simulator.RDB?.RoadTrackDB?.TrItemTable;
            if (roadItems != null && RoadNodeOfItem == null)
            {
                RoadNodeOfItem = new Dictionary<int, int>();
                var nodes = Viewer.Simulator.RDB.RoadTrackDB.TrackNodes;
                for (var n = 0; nodes != null && n < nodes.Length; n++)
                {
                    var refs = nodes[n]?.TrVectorNode?.TrItemRefs;
                    if (refs == null)
                        continue;
                    foreach (var item in refs)
                        RoadNodeOfItem[item] = n;
                }
            }
            for (var tx = tileX - 1; tx <= tileX + 1; tx++)
                for (var tz = tileZ - 1; tz <= tileZ + 1; tz++)
                    foreach (var obj in selection.ShownInTile(tx, tz))
                    {
                        if (!(obj.Source is CarSpawnerObj spawner))
                            continue;
                        bool selected;
                        lock (selection.Lock)
                            selected = selection.Selected.Contains(obj);
                        var color = selected ? CarSpawnerSelected : CarSpawnerColor;
                        var t = obj.XnaMatrix.Translation;
                        var anchor = SignalPaths.World(obj.TileX, obj.TileZ, t.X, t.Y, -t.Z);
                        AddBox(anchor, color, lines);
                        if (labelMaterial != null)
                        {
                            var position = new WorldPosition { TileX = obj.TileX, TileZ = obj.TileZ };
                            position.Location = new Vector3(t.X, t.Y + AnchorHeightM - LabelOffsetM + 1f, -t.Z);
                            var text = string.IsNullOrEmpty(spawner.ListName) ? "Car spawner " + spawner.UID.ToString(CultureInfo.InvariantCulture) : spawner.ListName;
                            labels.Add(new LabelPrimitive(labelMaterial, CarSpawnerText, Color.Black, LabelOffsetM) { Position = position, Text = text });
                        }
                        if (roadItems == null)
                            continue;
                        var first = spawner.getTrItemID(0);
                        var second = spawner.getTrItemID(1);
                        TrItem a = first >= 0 && first < roadItems.Length ? roadItems[first] : null;
                        TrItem b = second >= 0 && second < roadItems.Length ? roadItems[second] : null;
                        if (a == null || b == null)
                            continue;
                        var pa = SignalPaths.World(a.TileX, a.TileZ, a.X, a.Y, a.Z);
                        var pb = SignalPaths.World(b.TileX, b.TileZ, b.X, b.Y, b.Z);
                        AddMarker(pa, color, triangles, selected && obj.PickedEnd == 0 ? 2f : 1f);
                        AddMarker(pb, color, triangles, selected && obj.PickedEnd == 1 ? 2f : 1f);
                        lines.Add((Raise(anchor, AnchorHeightM * 0.5f), Raise(pa, MarkerTopM), color));
                        List<Vector3d> points = null;
                        if (RoadNodeOfItem.TryGetValue(first, out var nodeA) && RoadNodeOfItem.TryGetValue(second, out var nodeB) && nodeA == nodeB)
                            points = Viewer.EditorSignalPaths?.RoadBetween(nodeA, pa, pb);
                        if (points == null || points.Count < 2)
                            points = new List<Vector3d> { pa, pb };
                        for (var i = 1; i < points.Count; i++)
                            lines.Add((Raise(points[i - 1], LineHeightM), Raise(points[i], LineHeightM), color));
                    }
        }

        /// <summary>Sound regions: a box at the region's marker, a marker at each of its track items and lines to them.</summary>
        void AddSoundRegions(int tileX, int tileZ, List<(Vector3d, Vector3d, Color)> lines, List<(Vector3d, Vector3d, Vector3d, Color)> triangles, List<LabelPrimitive> labels, Label3DMaterial labelMaterial)
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
            {
                SpawnersPending = true;
                return;
            }
            var types = Viewer.TrackTypes;
            for (var tx = tileX - 1; tx <= tileX + 1; tx++)
                for (var tz = tileZ - 1; tz <= tileZ + 1; tz++)
                    foreach (var obj in selection.ShownInTile(tx, tz))
                    {
                        if (!(obj.Source is SoundRegionObj region))
                            continue;
                        bool selected;
                        lock (selection.Lock)
                            selected = selection.Selected.Contains(obj);
                        var color = selected ? SoundRegionSelected : SoundRegionColor;
                        var p = region.Position;
                        var anchor = SignalPaths.World(tx, tz, p.X, p.Y, p.Z);
                        AddBox(anchor, color, lines, 1f, 2f);
                        if (labelMaterial != null)
                        {
                            var type = types != null && region.TrackType >= 0 && region.TrackType < types.Count ? types[region.TrackType].Label : "type " + region.TrackType;
                            var position = new WorldPosition { TileX = tx, TileZ = tz };
                            position.Location = new Vector3(p.X, p.Y + 2f - LabelOffsetM + 1f, p.Z);
                            labels.Add(new LabelPrimitive(labelMaterial, SoundRegionColor, Color.Black, LabelOffsetM) { Position = position, Text = "Sound region: " + type });
                        }
                        var items = selection.MarkerPositions(region);
                        for (var i = 0; i < items.Count; i++)
                        {
                            var item = items[i];
                            if (item == null)
                                continue;
                            var at = SignalPaths.World(item.Value.TileX, item.Value.TileZ, item.Value.P.X, item.Value.P.Y, item.Value.P.Z);
                            AddMarker(at, color, triangles, selected && obj.PickedEnd == i ? 2f : 1f);
                            lines.Add((Raise(anchor, 1f), Raise(at, MarkerTopM), color));
                        }
                    }
        }

        /// <summary>Edges of a box standing at a point (car spawner anchor, sound region marker; matches their pick boxes).</summary>
        static void AddBox(Vector3d at, Color color, List<(Vector3d, Vector3d, Color)> output, float halfWidth = AnchorHalfWidthM, float height = AnchorHeightM)
        {
            var w = halfWidth;
            var corners = new Vector3d[8];
            for (var i = 0; i < 8; i++)
                corners[i] = new Vector3d(at.X + ((i & 1) == 0 ? -w : w), at.Y + ((i & 4) == 0 ? 0 : height), at.Z + ((i & 2) == 0 ? -w : w));
            int[,] edges = { { 0, 1 }, { 1, 3 }, { 3, 2 }, { 2, 0 }, { 4, 5 }, { 5, 7 }, { 7, 6 }, { 6, 4 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }, { 0, 7 }, { 1, 6 } };
            for (var e = 0; e < edges.GetLength(0); e++)
                output.Add((corners[edges[e, 0]], corners[edges[e, 1]], color));
        }

        static Vector3d Raise(Vector3d p, float metres) => new Vector3d(p.X, p.Y + metres, p.Z);

        /// <summary>A pointer standing on the track: a downward triangle seen from every side (two crossed faces).</summary>
        static void AddMarker(Vector3d at, Color color, List<(Vector3d, Vector3d, Vector3d, Color)> output, float scale = 1f)
        {
            var tip = Raise(at, MarkerBottomM);
            var top = at.Y + MarkerBottomM + (MarkerTopM - MarkerBottomM) * scale;
            var w = MarkerHalfWidthM * scale;
            output.Add((tip, new Vector3d(at.X - w, top, at.Z), new Vector3d(at.X + w, top, at.Z), color));
            output.Add((tip, new Vector3d(at.X, top, at.Z - w), new Vector3d(at.X, top, at.Z + w), color));
        }
    }
}
