// ORE - Other Route Editor
// File: Viewport/ObjectPlacement.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:28 UTC  Created (P2 object placement). The tools behind the Object Placement panel:
//                           PlaceTool    shared state: chosen library entry, mode (Select, Place, Auto-place,
//                                        Rotate drag), place rotation, stick target, random transform, grid / angle
//                                        snap, auto-place settings, the route's library and favorites/recent lists.
//                           Place mode   (P) a green box (the shape's size) follows the pointer on the ground; a left
//                                        click places one object: stick to track / road
//                                        (heading from the line, position too unless "rotation only"), snap to
//                                        snapable objects (.sd ESD_Snapable:
//                                        ends at the bounding box's X ends), grid snap, random rotation/offset from
//                                        the .ref (RandomRotX/Y/Z, RandomTranslationX/Y/Z). One Undo step per click.
//                           Auto-place   a click near a track or road line places copies every step metres:
//                                        whole node, forward or back (across junctions), one- or
//                                        two-point rotation, sideways/up/along offsets and extra rotation. One Undo
//                                        step per batch; "Delete last placed" removes the last batch.
//                           Rotate       NumPad 7 / 1 turn the selection (or the place rotation in Place mode) by
//                                        the rotation step (Ctrl = a tenth); R = Rotate drag mode (drag left/right).
//                                        Each object about its own centre, or about the selection's centre when the
//                                        panel's "Around selection centre" is ticked. Angle snap rounds headings.
//                           Align        height (back on the ground), normal (tilt to the terrain slope), reset
//                                        rotation (keep heading), to track (nearest track/road heading).
//                         New objects use the paste path (WorldEdits.AddObject, written on Ctrl+S). A tile without a
//                         .w gets an empty .w and .ws when its terrain (.t) exists (user, P2 Q6); otherwise the
//                         placement is refused with a message.
//   2026-12-17 22:34 UTC  User: a .w without a .t is allowed (temporary until terrain editing, P5). The empty .w/.ws are
//                         made on any tile; a tile without terrain gets one warning saying its .t is still missing.
//   2026-12-18 00:34 UTC  User: placing did nothing. A click in Place / Auto-place mode now always says why when nothing is
//                         placed (no entry chosen, kind not placeable yet, no ground under the pointer, the shape could
//                         not be read), and each placement click is written to the log ("ORE place: ...").
//   2026-12-18 00:44 UTC  User log: every Place failed reading the temporary .w ("Input string was not in a correct format"):
//                         the Open Rails WorldFile reader takes the tile numbers from the path after "\\WORLD\\W", so the
//                         temporary file now sits in %TEMP%\ORE-place\WORLD. A ghost that fails is no longer retried (and
//                         logged) every frame.
//   2026-12-18 01:32 UTC  LoadRoute adds tsection.dat's track shapes to the library (class "(Track shapes)") and logs how many
//                         track / Global\SHAPES shapes were found and where Global\SHAPES is.
//   2026-12-18 02:36 UTC  Align to ground slope: pitch sign fixed (user: it tilted the wrong way front to back).
//   2026-12-18 03:13 UTC  Rotate90() for the right-click Rotate 90° item (user).
//   2026-12-18 05:20 UTC  ShowSnapOptions = false: grid / angle snap hidden (user: not needed); code kept. Snapable objects stays.
//   2026-12-18 14:06 UTC  P3: track shapes are placed by TrackLaying.cs (snap to open ends, X = next attach end); PlaceNow
//                         writes the junction tile into JNodePosn and marks laid pieces pending TDB / RDB add. The ghost box
//                         turns red when a placement would be refused. Track shapes can't be auto-placed.
//   2026-12-18 14:27 UTC  P3 Spike path: HandleSpikeInput runs first while the tool is on; PrepareSpikeFrame draws it; PlaceRequest.OnPlaced
//                         (UI thread callback with the placed objects; spike paths record them and replace old ones).
//   2026-12-18 22:49 UTC  Select mode: X on a selected unlocked track piece snaps / turns it onto the nearest open end (HandleSelectedTrackX).
//   2026-12-18 22:52 UTC  ApplyPendingPlacement runs PendingUiActions (X fitting a dynamic track between two open ends).
//   2026-12-18 23:10 UTC  PrepareDynPreview (live F2 dynamic track preview).
//   2026-12-19 19:40 UTC  P4: track item entries (signals, speed posts, platforms, sidings, car spawners, sound regions,
//                         level crossings, hazards, pickups) are placed on a track line with their TrItems (TrackItems.cs),
//                         object and items one Undo step.
//   2026-12-21 16:47 UTC  P5: HandlePlaceInput gives terrain mode and F (cut and fill) the input first (TerrainInput.cs).
//   2026-12-21 23:38 UTC  P6: rotate keys are the key map's RotateLeft / RotateRight commands (EditorKeys).
//   2026-12-22 17:58 UTC  The consist on track takes its clicks and drags first (ConsistInput.cs).
//   2026-12-22 18:51 UTC  MSTS guide gaps G1 to G3: Align keys H / N / O; Align to the track's grade and Centre on track; tilt keys in Rotate mode.
//   2026-12-22 20:06 UTC  BatchLabel: placements queued together as one undo step (posts at intervals).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 19:00 UTC  User: after a placement the pointer goes back to Select; PlaceTool.Repeat (Alt+P) keeps the piece ready.
//   2026-12-23 22:56 UTC  Settings changed while a route is open: only the changed starting values are taken over.
//   2026-12-24 21:49 UTC  ApplyTransform: a pose in another tile takes the object there (TileMove.cs).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 22:53 UTC  Alt+N selects the next track piece.
//   2026-12-26 00:44 UTC  New objects never get a UiD the track or road database still names in that tile (a deleted road that kept its line).
//   2026-12-26 01:53 UTC  Ctrl+N selects the next track piece the other way.
//   2026-12-27 05:09 UTC  EXPERIMENTAL-OSM: a request with a different block for every place (forests from a map file).
//   2026-12-29 02:37 UTC  User: entries of forests.dat can be placed: class "(forest)", with the size and number of trees of the Forest tab.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Orts.Formats.Msts;
using ORE.Formats;
using ORE.TrackDb;
using ORTS.Common;
using Orts.Simulation;
using MstsWorldFile = Orts.Formats.Msts.WorldFile;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace ORE
{
    public enum StickTarget { Off, Track, Road, TrackAndRoad, Snapable }

    public enum ToolMode { Select, Place, AutoPlace, RotateDrag }

    /// <summary>Shared state of the placement tools (set on the UI thread, read on the updater thread).</summary>
    public static partial class PlaceTool
    {
        public static volatile ToolMode Mode = ToolMode.Select;
        /// <summary>User: Place mode ends after one placement (P), or stays for the next one (Alt+P).</summary>
        public static volatile bool Repeat;
        static volatile LibraryEntry entry;
        public static volatile int EntryVersion;
        public static LibraryEntry Entry
        {
            get => entry;
            set { entry = value; EntryVersion++; Changed?.Invoke(); }
        }

        /// <summary>Place rotation (compass degrees), kept from one placement to the next; relative to the track
        /// heading when sticking to track or road.</summary>
        public static float HeadingDeg;
        public static volatile StickTarget Stick = StickTarget.Off;
        public static volatile bool StickRotationOnly;
        /// <summary>Use the entry's random rotation and translation ranges from the .ref.</summary>
        public static volatile bool UseRefRandom = true;
        /// <summary>Extra random heading (+/- degrees) and sideways offset (+/- metres) per placement.</summary>
        public static float RandomHeading, RandomOffset;
        /// <summary>User 2026-12-18: grid snap and angle snap aren't needed, so the panel and Ctrl+G don't offer them
        /// (Stick to snapable objects, from the .sd ESD_Snapable, stays). The code stays; set true to show them again.</summary>
        public const bool ShowSnapOptions = false;
        public static volatile bool Grid;
        public static volatile bool AngleSnap;
        public static volatile bool RotateAroundCentre;

        /// <summary>Size (metres) and number of trees of the next forest.</summary>
        public static float ForestWidth { get; private set; } = 50;
        public static float ForestDepth { get; private set; } = 50;
        public static int ForestTrees { get; private set; } = 50;

        public static void SetForest(float width, float depth, int trees)
        {
            ForestWidth = Math.Max(1, width); ForestDepth = Math.Max(1, depth); ForestTrees = Math.Max(1, trees);
            string N(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            WorldBlocks.ForestArea = N(ForestWidth) + " " + N(ForestDepth);
            WorldBlocks.ForestTrees = ForestTrees.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // The box under the pointer is made again.
            if (IsForest(entry)) EntryVersion++;
        }

        public static bool IsForest(LibraryEntry e) => e != null && e.Kind.Equals("Forest", StringComparison.OrdinalIgnoreCase);

        // Auto-placement.
        /// <summary>0 = whole node, 1 = forward from the click, 2 = back from the click.</summary>
        public static volatile int AutoRange = 1;
        public static float AutoStep = 50;
        public static volatile bool AutoTwoPoint = true;
        /// <summary>0 = tracks, 1 = roads, 2 = both.</summary>
        public static volatile int AutoTarget;
        /// <summary>Offsets: X sideways (right of the line), Y up, Z along; rotation X/Y/Z in degrees.</summary>
        public static Vector3 AutoOffset, AutoRotation;

        public static ReferenceLibrary Library;
        public static LibraryUserLists Lists = new LibraryUserLists();
        public static string RoutePath;

        /// <summary>Raised (any thread) when the mode, entry or lists change; the panel marshals to its thread.</summary>
        public static event Action Changed;
        public static void NotifyChanged() => Changed?.Invoke();

        public static float GridSize => Math.Max(0.01f, EditorSettings.Current.GetFloat("gridSize", 0.5f));
        public static float AngleStep => Math.Max(0.1f, EditorSettings.Current.GetFloat("angleSnap", 15f));
        public static float RotateStep => Math.Max(0.01f, EditorSettings.Current.GetFloat("rotateStep", 5f));
        public static float StickRadius => Math.Max(0.1f, EditorSettings.Current.GetFloat("placeStickRadius", 5f));
        public static float SnapRadius => Math.Max(0.1f, EditorSettings.Current.GetFloat("snapableRadius", 20f));
        public static float AutoMaxLength => Math.Max(1f, EditorSettings.Current.GetInt("maxAutoPlacement", 999));
        public static int RecentUsedCount => Math.Max(1, EditorSettings.Current.GetInt("recentUsedCount", 30));

        /// <summary>Defaults from ORE.ini (once, when the route opens).</summary>
        public static void LoadDefaults(ICollection<string> changed = null)
        {
            var s = EditorSettings.Current;
            bool Use(string key) => changed == null || changed.Contains(key);
            if (Use("snapableOnlyRot")) StickRotationOnly = s.GetBool("snapableOnlyRot", false);
            if (Use("autoPlaceStep")) AutoStep = Math.Max(0.1f, s.GetFloat("autoPlaceStep", 50f));
            if (Use("autoPlaceTwoPointRotation")) AutoTwoPoint = s.GetBool("autoPlaceTwoPointRotation", true);
            var target = (s.GetString("autoPlaceTarget", "tracks") ?? "").Trim().ToLowerInvariant();
            if (Use("autoPlaceTarget")) AutoTarget = target.StartsWith("road") ? 1 : target.StartsWith("both") ? 2 : 0;
            if (Use("forestWidth") || Use("forestDepth") || Use("forestTrees"))
                SetForest(Use("forestWidth") ? s.GetFloat("forestWidth", 50f) : ForestWidth, Use("forestDepth") ? s.GetFloat("forestDepth", 50f) : ForestDepth,
                    Use("forestTrees") ? s.GetInt("forestTrees", 50) : ForestTrees);
            LoadTrackDefaults(changed);
        }

        /// <summary>Load the route's library and lists (background thread is fine).</summary>
        public static void LoadRoute(string routePath, IEnumerable<TrackShapeInfo> trackShapeFiles = null)
        {
            RoutePath = routePath;
            try
            {
                var library = RouteStores.References.Load(routePath);
                if (trackShapeFiles != null)
                {
                    var (listed, missing) = MstsReferenceStore.AddTrackShapes(library, trackShapeFiles, routePath);
                    Trace.TraceInformation("ORE library: {0} track shapes from tsection.dat{1}; {2} other shapes in Global\\SHAPES ({3})",
                        listed, missing > 0 ? ", " + missing + " named there but not found in Global\\SHAPES or the route's SHAPES" : "",
                        library.Entries.Count(e => e.Class == ReferenceLibrary.GlobalClass),
                        MstsReferenceStore.GlobalShapesFolder(routePath) ?? "Global\\SHAPES not found");
                }
                MstsReferenceStore.AddDynamicEntries(library);
                Orts.Viewer3D.TrackItemLibrary.AddEntries(library, routePath);
                try { ForestTypes.AddTo(library, routePath); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { library.Problems.Add("forests.dat not read: " + error.Message); }
                Library = library;
                foreach (var problem in Library.Problems)
                    Trace.TraceWarning("ORE library: {0}", problem);
                Trace.TraceInformation("ORE library: {0} entries ({1} placeable) from {2}", Library.Entries.Count,
                    Library.Entries.Count(e => e.Placeable), Library.RefPath ?? "SHAPES only");
            }
            catch (Exception error)
            {
                Library = new ReferenceLibrary();
                Trace.TraceWarning("ORE library: not read: {0}", error.Message);
            }
            try
            {
                Lists = RouteStores.Favorites.Load(routePath);
            }
            catch (Exception error)
            {
                Lists = new LibraryUserLists();
                Trace.TraceWarning("ORE favorites: not read: {0}", error.Message);
            }
            Changed?.Invoke();
        }

        public static void SaveLists()
        {
            if (RoutePath == null || ORE.Formats.RouteAccess.ReadOnly) return;
            var result = RouteStores.Favorites.Save(RoutePath, Lists);
            foreach (var problem in result.Problems)
                Trace.TraceWarning("ORE favorites: {0}", problem);
        }

        /// <summary>An entry was placed: first in Recently used.</summary>
        public static void Used(LibraryEntry e)
        {
            if (e == null) return;
            Lists.Used(e.Key, RecentUsedCount);
            SaveLists();
            Changed?.Invoke();
        }

        public static bool ToggleFavorite(LibraryEntry e)
        {
            if (e == null) return false;
            var added = !Lists.IsFavorite(e.Key);
            if (added) Lists.AddFavorite(e.Key); else Lists.RemoveFavorite(e.Key);
            SaveLists();
            Changed?.Invoke();
            return added;
        }

        /// <summary>The library entry a placed object can be made from; a forest is known by its tree picture and tree size.</summary>
        public static LibraryEntry EntryFor(Orts.Formats.Msts.WorldObject source)
        {
            if (!(source is Orts.Formats.Msts.ForestObj forest)) return EntryForFile(source?.FileName);
            if (Library == null || string.IsNullOrEmpty(forest.TreeTexture)) return null;
            var known = Library.Entries.Where(e => IsForest(e) && e.Filename.Equals(forest.TreeTexture, StringComparison.OrdinalIgnoreCase)).ToList();
            string N(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            var size = forest.treeSize == null ? "" : N(forest.treeSize.Width) + " " + N(forest.treeSize.Height);
            return known.FirstOrDefault(e => e.Extra.TryGetValue("TreeSize", out var t) && t == size) ?? known.FirstOrDefault();
        }

        /// <summary>The library entry for a placed object's file name (for "Add to favorites" on an object).</summary>
        public static LibraryEntry EntryForFile(string fileName)
        {
            if (Library == null || string.IsNullOrEmpty(fileName)) return null;
            return Library.Entries.FirstOrDefault(e => !e.Browsed && e.Filenames.Any(f => f.Equals(fileName, StringComparison.OrdinalIgnoreCase)))
                ?? Library.Entries.FirstOrDefault(e => e.Filenames.Any(f => f.Equals(fileName, StringComparison.OrdinalIgnoreCase)));
        }

        static string Until => Repeat ? "; keeps placing until Esc" : "; one placement, " + EditorKeys.BindingText("PlaceRepeat") + " keeps placing";

        public static string ModeText
        {
            get
            {
                switch (Mode)
                {
                    case ToolMode.Place:
                        if (Entry?.IsTrackShape == true)
                            return "Lay track: click to lay " + Entry.DisplayName + "; snaps to open ends (posts); " + EditorKeys.BindingText("SnapNextEnd") + " = next attach end; NumPad 7/1 turn when free" + Until;
                        return "Place: click to place " + (Entry?.DisplayName ?? "(choose an entry)") + "; NumPad 7/1 turn" + Until;
                    case ToolMode.AutoPlace: return "Auto-place: click near a track or road line; Esc ends";
                    case ToolMode.RotateDrag: return "Rotate: drag left/right to turn the selection; " + EditorKeys.BindingText("RotateDragToggle") + " or Esc ends";
                    default: return "Select / Move";
                }
            }
        }
    }
}

namespace Orts.Viewer3D
{
    using ORE;

    /// <summary>One placement: tile, position in the tile (MSTS, Y absolute) and heading/pitch/roll in degrees.</summary>
    public struct PlacePose
    {
        public int TileX, TileZ;
        public Vector3 P;
        public Vector3 Hpr;

        public PlacePose Normalized()
        {
            var r = this;
            while (r.P.X > 1024) { r.P.X -= 2048; r.TileX++; }
            while (r.P.X < -1024) { r.P.X += 2048; r.TileX--; }
            while (r.P.Z > 1024) { r.P.Z -= 2048; r.TileZ++; }
            while (r.P.Z < -1024) { r.P.Z += 2048; r.TileZ--; }
            return r;
        }
    }

    public partial class ObjectSelection
    {
        sealed class PlaceRequest
        {
            public LibraryEntry Entry;
            public List<PlacePose> Poses;
            public string Label;
            public bool AutoBatch;
            /// <summary>Placed by a click in Place mode (which ends then, unless Repeat).</summary>
            public bool Click;
            /// <summary>P3: a track piece (pending TDB / RDB add after placing).</summary>
            public bool Track;
            /// <summary>P3: per pose, the sections of a Dyntrack to make there (null = the entry's own block).</summary>
            public List<List<DynSection>> DynSections;
            public bool DynRoad;
            public string DynProfile;
            /// <summary>P3: called on the UI thread with the placed objects (spike paths record them, replace old ones).</summary>
            public Action<List<EditorObject>> OnPlaced;
            /// <summary>P4: a track item object (its TrItems are added on the UI thread, one undo with the object).</summary>
            public ItemPlan Item;
            /// <summary>Requests queued together with the same text here become one undo step.</summary>
            public string BatchLabel;
            public string ItemTemplate;
            /// <summary>Per pose, the block of the object to make there.</summary>
            public List<string> Templates; // EXPERIMENTAL-OSM
            public IEditAction ItemUndo;
        }

        readonly List<PlaceRequest> PendingPlacements = new List<PlaceRequest>();
        /// <summary>Selection changes waiting for the UI thread: rotate / align (one Undo step each).</summary>
        readonly List<(List<EditorObject> Objects, Func<EditorObject, PlacePose, PlacePose?> Change, string Verb, bool Merge)> PendingTransforms
            = new List<(List<EditorObject>, Func<EditorObject, PlacePose, PlacePose?>, string, bool)>();

        // Ghost (updater thread writes, PrepareFrame reads; under Lock).
        bool GhostValid;
        /// <summary>The ghost shows a placement that would be refused (drawn red).</summary>
        bool GhostBad;
        PlacePose GhostPose;
        readonly List<PlacePose> GhostTrail = new List<PlacePose>();
        EditorObject GhostObject;
        int GhostEntryVersion = -1;
        static readonly Color GhostColor = Color.LimeGreen;
        static readonly Color TrailColor = Color.GreenYellow;

        /// <summary>The objects of the last auto-place batch ("Delete last placed").</summary>
        List<EditorObject> LastAutoBatch = new List<EditorObject>();
        public int LastAutoBatchCount { get { lock (Lock) return LastAutoBatch.Count(o => !o.Deleted); } }

        // Rotate drag.
        bool RotateDragging;
        int RotateLastX;
        RaiseAction LastRotate;
        DateTime LastRotateTime;

        static readonly string[] RotateKeys = { "RotateLeft", "RotateRight" };
        static readonly string[] RotateModeKeys = { "RotateLeft", "RotateRight", "TiltForward", "TiltBack", "TiltLeft", "TiltRight" };
        string HeldRotateKey;
        DateTime RotateHeldSince, RotateLastRepeat;

        // ------------------------------------------------------------------ geometry helpers

        /// <summary>XNA rotation of a heading (compass, clockwise), pitch and roll in degrees (same as ApplyEdit).</summary>
        static Matrix XnaRotation(Vector3 hprDeg)
        {
            var r = hprDeg * (float)(Math.PI / 180);
            return Matrix.CreateFromYawPitchRoll(-r.X, r.Y, r.Z);
        }

        /// <summary>A local MSTS vector turned by heading/pitch/roll, in MSTS coordinates.</summary>
        static Vector3 RotateLocal(Vector3 v, Vector3 hprDeg)
        {
            var x = Vector3.Transform(new Vector3(v.X, v.Y, -v.Z), XnaRotation(hprDeg));
            return new Vector3(x.X, x.Y, -x.Z);
        }

        static STFQDirectionItem QDirectionOf(Vector3 hprDeg)
        {
            var r = hprDeg * (float)(Math.PI / 180);
            var q = Quaternion.CreateFromYawPitchRoll(-r.X, r.Y, r.Z);
            return new STFQDirectionItem(new TWorldDirection(q.X, q.Y, -q.Z, q.W));
        }

        static float Wrap360(float deg)
        {
            deg %= 360f;
            return deg < 0 ? deg + 360f : deg;
        }

        static TrackPose PoseOf(int tileX, int tileZ, Vector3 p) => new TrackPose(tileX, tileZ, p, 0, 0, 0);

        float GroundAt(PlacePose pose)
        {
            var g = GroundAtWorld(pose.TileX, pose.TileZ, pose.P.X, pose.P.Z);
            return float.IsNaN(g) ? pose.P.Y : g;
        }

        // ------------------------------------------------------------------ snapable ends

        sealed class SnapInfo
        {
            public bool Snapable;
            public float MinX, MaxX, AvgZ;
        }

        readonly Dictionary<string, SnapInfo> SnapInfos = new Dictionary<string, SnapInfo>(StringComparer.OrdinalIgnoreCase);

        SnapInfo SnapInfoOf(string shapePath)
        {
            if (string.IsNullOrEmpty(shapePath)) return null;
            lock (SnapInfos)
                if (SnapInfos.TryGetValue(shapePath, out var known)) return known;
            var info = new SnapInfo();
            var sd = ReadShapeDescriptor(shapePath + "d");
            var box = sd?.ESD_Bounding_Box;
            if (sd != null && sd.ESD_Snapable && box?.Min != null && box.Max != null)
            {
                info.Snapable = true;
                info.MinX = box.Min.X;
                info.MaxX = box.Max.X;
                info.AvgZ = (box.Min.Z + box.Max.Z) / 2;
            }
            lock (SnapInfos)
                SnapInfos[shapePath] = info;
            return info;
        }

        /// <summary>Snap a new snapable object to the nearest end of a snapable object within the snap radius
        /// (the new object continues the old one along its X axis, with the old object's rotation).</summary>
        bool TrySnap(SnapInfo mine, ref PlacePose pose, bool rotationOnly)
        {
            if (mine == null || !mine.Snapable) return false;
            var radius = PlaceTool.SnapRadius;
            var bestD = radius;
            PlacePose? best = null;
            List<EditorObject> around;
            lock (Lock)
                around = ObjectsAround(pose.TileX, pose.TileZ).Where(o => o.Source is StaticObj || o.Source.GetType() == typeof(BaseObj)).ToList();
            foreach (var obj in around)
            {
                var info = SnapInfoOf(obj.ShapePath);
                if (info == null || !info.Snapable) continue;
                var hpr = HeadingPitchRoll(obj);
                var heading = new Vector3(hpr.X, 0, 0);
                var objectPos = obj.Source.Position;
                foreach (var end in new[] { 0, 1 })
                {
                    var local = new Vector3(end == 0 ? info.MinX : info.MaxX, 0, info.AvgZ);
                    var offset = RotateLocal(local, heading);
                    var ex = (obj.TileX - pose.TileX) * 2048f + objectPos.X + offset.X;
                    var ez = (obj.TileZ - pose.TileZ) * 2048f + objectPos.Z + offset.Z;
                    var d = (float)Math.Sqrt((ex - pose.P.X) * (ex - pose.P.X) + (ez - pose.P.Z) * (ez - pose.P.Z));
                    if (d >= bestD) continue;
                    bestD = d;
                    var result = pose;
                    result.Hpr = heading;
                    if (!rotationOnly)
                    {
                        // Our opposite end goes onto this end.
                        var mineLocal = new Vector3(end == 0 ? mine.MaxX : mine.MinX, 0, mine.AvgZ);
                        var mineOffset = RotateLocal(mineLocal, heading);
                        result.P = new Vector3(ex - mineOffset.X, objectPos.Y + offset.Y - mineOffset.Y, ez - mineOffset.Z);
                    }
                    best = result;
                }
            }
            if (best == null) return false;
            pose = best.Value;
            return true;
        }

        // ------------------------------------------------------------------ prototypes

        readonly Dictionary<string, WorldObject> Prototypes = new Dictionary<string, WorldObject>(StringComparer.Ordinal);

        /// <summary>The Open Rails world object for a new block (read from a temporary .w with the Open Rails reader).</summary>
        WorldObject PrototypeOf(string blockText)
        {
            lock (Prototypes)
                if (Prototypes.TryGetValue(blockText, out var known)) return known;
            // The Open Rails reader takes the tile numbers from the path after "\\WORLD\\W", so the file must sit in a WORLD folder.
            var folder = Path.Combine(Path.GetTempPath(), "ORE-place", "WORLD");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "w+000000+000000.w");
            var text = WorldBlocks.WorldHeader + "\r\n\r\nTr_Worldfile (\r\n\t" + blockText + "\r\n)";
            lock (Prototypes)
            {
                File.WriteAllText(path, text, new UnicodeEncoding(false, true));
                var world = new MstsWorldFile(path);
                WorldEdits.FixTrackObjFlags(world);
                var obj = world.Tr_Worldfile?.FirstOrDefault();
                if (obj == null)
                    throw new InvalidOperationException("the new object block could not be read back");
                Prototypes[blockText] = obj;
                return obj;
            }
        }

        /// <summary>An object (not in any tile) used to work out the shape's box for the ghost.</summary>
        void EnsureGhost(LibraryEntry entry)
        {
            if (GhostEntryVersion == PlaceTool.EntryVersion) return;   // built, or failed once (no retry every frame)
            GhostEntryVersion = PlaceTool.EntryVersion;
            GhostObject = null;
            try
            {
                var template = WorldBlocks.NewObjectBlock(entry, entry.Filename, 1);
                if (template == null) return;
                var source = WorldEdits.CloneObject(PrototypeOf(template));
                var ghost = new EditorObject { Source = source, WorldFilePath = "", TileX = 0, TileZ = 0 };
                ghost.XnaMatrix = Matrix.Identity;
                SetShapePath(ghost);
                if (source is TransferObj transfer)
                {
                    ghost.Box = new XnaBox(new Vector3(-transfer.Width / 2, 0, -transfer.Height / 2), new Vector3(transfer.Width / 2, 0.2f, transfer.Height / 2));
                    ghost.BoxReady = true;
                }
                else
                    EnsureBox(ghost);
                if (!ghost.BoxReady)
                {
                    ghost.Box = new XnaBox(new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
                    ghost.BoxReady = true;
                }
                GhostObject = ghost;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE place: {0}: {1}", entry.DisplayName, error.Message);
            }
        }

        // ------------------------------------------------------------------ updater thread: input

        /// <summary>Updater thread: Place / Auto-place / Rotate drag input. True when the left mouse button was used.</summary>
        bool HandlePlaceInput()
        {
            // A click that places the consist, or a drag on it (ConsistInput.cs).
            if (HandleConsistInput())
                return true;
            // P5 terrain mode and F (TerrainInput.cs) take the mouse first.
            if (HandleTerrainInput())
                return true;
            // P3 Spike path (SpikePath.cs) takes the mouse while it runs.
            if (HandleSpikeInput())
                return true;
            HandleRotateKeys();
            HandleAlignKeys();
            HandleItemKeys();
            lock (Lock) { TrackGhostValid = false; GhostBad = false; ItemGhostValid = false; }
            var mode = PlaceTool.Mode;
            if (mode == ToolMode.RotateDrag)
                return HandleRotateDrag();
            if (mode == ToolMode.Select)
            {
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                HandleSelectedTrackX();
                return false;
            }
            var entry = PlaceTool.Entry;
            var x = UserInput.MouseX;
            var y = UserInput.MouseY;
            var clicked = UserInput.IsMouseLeftButtonPressed && InsideView(x, y);
            if (entry == null || !entry.Placeable || !InsideView(x, y))
            {
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                if (clicked)
                {
                    var why = entry == null ? "choose a library entry in the Object Placement panel first"
                        : entry.Kind + " entries can't be placed yet (" + entry.DisplayName + ")";
                    Trace.TraceInformation("ORE place: click ignored: {0}", why);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + why);
                }
                return clicked;
            }
            var itemKind = TrackItemLibrary.KindOf(entry);
            if (itemKind == ItemKind.None)
                EnsureGhost(entry);
            var ground = GroundAtScreen(x, y);
            if (ground == null)
            {
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                if (clicked)
                {
                    Trace.TraceInformation("ORE place: click ignored: no ground under the pointer at {0},{1}", x, y);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: no ground under the pointer");
                }
                return clicked;
            }
            var start = new PlacePose { TileX = ground.Value.TileX, TileZ = ground.Value.TileZ, P = ground.Value.Location, Hpr = new Vector3(PlaceTool.HeadingDeg, 0, 0) };

            if (itemKind != ItemKind.None)
            {
                // P4: track items go on a track (or road) line with their track database items.
                if (mode == ToolMode.Place)
                    return HandleItemPlace(entry, itemKind, start, clicked);
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                if (clicked)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Track items can't be auto-placed here; use Place" + EditorKeys.Hint("PlaceToggle") + ", or Tools > Auto-place signals");
                return clicked;
            }

            if (entry.IsTrackShape)
            {
                if (mode == ToolMode.Place)
                    return HandleTrackPlace(entry, start, clicked);
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                if (clicked)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Track shapes can't be auto-placed; use Place" + EditorKeys.Hint("PlaceToggle") + " to lay them");
                return clicked;
            }

            if (mode == ToolMode.Place)
            {
                var pose = ComputePlacePose(entry, start);
                lock (Lock)
                {
                    GhostPose = pose;
                    GhostValid = true;
                    GhostTrail.Clear();
                }
                if (UserInput.IsMouseLeftButtonPressed)
                {
                    Trace.TraceInformation("ORE place: {0} ({1}) at tile {2} {3} x {4:F2} y {5:F2} z {6:F2} heading {7:F1}",
                        entry.DisplayName, entry.Filename, pose.TileX, pose.TileZ, pose.P.X, pose.P.Y, pose.P.Z, pose.Hpr.X);
                    lock (Lock)
                        PendingPlacements.Add(new PlaceRequest { Entry = entry, Poses = new List<PlacePose> { ApplyRandom(entry, pose) }, Label = "place " + entry.DisplayName, Click = true });
                    return true;
                }
                return false;
            }

            // Auto-place.
            var points = AutoPlacePoints(start);
            lock (Lock)
            {
                GhostTrail.Clear();
                if (points != null) GhostTrail.AddRange(points.Take(400));
                GhostValid = points != null && points.Count > 0;
                if (GhostValid) GhostPose = points[0];
            }
            if (UserInput.IsMouseLeftButtonPressed)
            {
                if (points != null && points.Count > 0)
                    lock (Lock)
                        PendingPlacements.Add(new PlaceRequest
                        {
                            Entry = entry,
                            Poses = points.Select(p => ApplyRandom(entry, p)).ToList(),
                            Label = "auto-place " + points.Count + " x " + entry.DisplayName,
                            AutoBatch = true,
                        });
                else
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Auto-place: no track or road line near the pointer");
                return true;
            }
            return false;
        }

        /// <summary>Where a single placement goes: stick to track / road, snap, grid; Y on the ground.</summary>
        PlacePose ComputePlacePose(LibraryEntry entry, PlacePose pose)
        {
            var stick = PlaceTool.Stick;
            var stuck = false;
            if (stick == StickTarget.Track || stick == StickTarget.Road || stick == StickTarget.TrackAndRoad)
            {
                var hit = NearestLine(stick == StickTarget.Track ? 0 : stick == StickTarget.Road ? 1 : 2, pose, PlaceTool.StickRadius);
                if (hit != null)
                {
                    var h = hit.Value.Pose;
                    pose.Hpr = new Vector3(Wrap360(MathHelper.ToDegrees(h.AY) + PlaceTool.HeadingDeg), 0, 0);
                    if (!PlaceTool.StickRotationOnly)
                    {
                        pose.TileX = h.TileX;
                        pose.TileZ = h.TileZ;
                        pose.P = h.P;
                    }
                    stuck = true;
                }
            }
            else if (stick == StickTarget.Snapable && GhostObject != null)
            {
                var mine = SnapInfoOf(GhostObject.ShapePath);
                var before = pose;
                if (TrySnap(mine, ref pose, PlaceTool.StickRotationOnly))
                {
                    pose = pose.Normalized();
                    return pose;   // keeps the snapped object's height
                }
                pose = before;
            }
            if (PlaceTool.Grid && !stuck)
            {
                var g = PlaceTool.GridSize;
                var wx = pose.TileX * 2048.0 + pose.P.X;
                var wz = pose.TileZ * 2048.0 + pose.P.Z;
                wx = Math.Round(wx / g) * g;
                wz = Math.Round(wz / g) * g;
                pose.P.X = (float)(wx - pose.TileX * 2048.0);
                pose.P.Z = (float)(wz - pose.TileZ * 2048.0);
            }
            if (PlaceTool.AngleSnap && !stuck)
                pose.Hpr.X = Wrap360((float)Math.Round(pose.Hpr.X / PlaceTool.AngleStep) * PlaceTool.AngleStep);
            pose = pose.Normalized();
            pose.P.Y = GroundAt(pose);
            return pose;
        }

        /// <summary>Random rotation and offset for one placement (the .ref ranges and the panel's extra ranges).</summary>
        PlacePose ApplyRandom(LibraryEntry entry, PlacePose pose)
        {
            var rot = Vector3.Zero;
            var move = Vector3.Zero;
            if (PlaceTool.UseRefRandom && entry.RandomRotation != null)
            {
                var r = entry.RandomRotation;
                rot = new Vector3(WorldBlocks.Between(r[2], r[3]), WorldBlocks.Between(r[0], r[1]), WorldBlocks.Between(r[4], r[5]));
            }
            if (PlaceTool.UseRefRandom && entry.RandomTranslation != null)
            {
                var t = entry.RandomTranslation;
                move = new Vector3(WorldBlocks.Between(t[0], t[1]), WorldBlocks.Between(t[2], t[3]), WorldBlocks.Between(t[4], t[5]));
            }
            if (PlaceTool.RandomHeading > 0) rot.X += WorldBlocks.Between(-PlaceTool.RandomHeading, PlaceTool.RandomHeading);
            if (PlaceTool.RandomOffset > 0)
            {
                move.X += WorldBlocks.Between(-PlaceTool.RandomOffset, PlaceTool.RandomOffset);
                move.Z += WorldBlocks.Between(-PlaceTool.RandomOffset, PlaceTool.RandomOffset);
            }
            if (rot == Vector3.Zero && move == Vector3.Zero) return pose;
            var offset = RotateLocal(move, new Vector3(pose.Hpr.X, 0, 0));
            pose.P += new Vector3(offset.X, 0, offset.Z);
            pose.Hpr = new Vector3(Wrap360(pose.Hpr.X + rot.X), pose.Hpr.Y + rot.Y, pose.Hpr.Z + rot.Z);
            pose = pose.Normalized();
            pose.P.Y = GroundAt(pose) + move.Y;
            return pose;
        }

        /// <summary>Nearest line of the editor's track (0), road (1) or both (2) databases.</summary>
        static TrackSearch.Hit? NearestLine(int target, PlacePose pose, float radius)
        {
            if (!TdbSession.Ready || TdbSession.Working || TdbSession.Catalog == null) return null;
            try
            {
                var place = PoseOf(pose.TileX, pose.TileZ, pose.P);
                return TrackSearch.Nearest(target == 1 ? null : TdbSession.Tdb, target == 0 ? null : TdbSession.Rdb, TdbSession.Catalog, place, radius);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE place: track search failed: {0}", error.Message);
                return null;
            }
        }

        /// <summary>Auto-placement points for a click near a line (null when there is no line near).</summary>
        List<PlacePose> AutoPlacePoints(PlacePose click)
        {
            var hit = NearestLine(PlaceTool.AutoTarget, click, PlaceTool.SnapRadius);
            if (hit == null) return null;
            List<TrackPose> line;
            try
            {
                line = TrackSearch.PlacementPoints(TdbSession.Catalog, hit.Value, PlaceTool.AutoRange, PlaceTool.AutoStep, PlaceTool.AutoMaxLength);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE auto-place: {0}", error.Message);
                return null;
            }
            var result = new List<PlacePose>();
            for (var i = 0; i < line.Count; i++)
            {
                var p = line[i];
                float heading;
                if (PlaceTool.AutoTwoPoint && line.Count > 1)
                {
                    // Aimed at the next point (the last one at the point before).
                    var a = i + 1 < line.Count ? p : line[i - 1];
                    var b = i + 1 < line.Count ? line[i + 1] : p;
                    var d = TrackGeometry.Delta(a, b);
                    heading = MathHelper.ToDegrees((float)Math.Atan2(d.X, d.Z));
                }
                else
                    heading = MathHelper.ToDegrees(p.AY);
                var hpr = new Vector3(Wrap360(heading + PlaceTool.AutoRotation.Y + PlaceTool.HeadingDeg), PlaceTool.AutoRotation.X, PlaceTool.AutoRotation.Z);
                var offset = RotateLocal(new Vector3(PlaceTool.AutoOffset.X, 0, PlaceTool.AutoOffset.Z), new Vector3(heading, 0, 0));
                var pose = new PlacePose { TileX = p.TileX, TileZ = p.TileZ, P = p.P + new Vector3(offset.X, 0, offset.Z), Hpr = hpr }.Normalized();
                pose.P.Y = GroundAt(pose) + PlaceTool.AutoOffset.Y;
                result.Add(pose);
            }
            return result;
        }

        // ------------------------------------------------------------------ rotate keys and drag

        void HandleRotateKeys()
        {
            if (AltDown)
            {
                HeldRotateKey = null;
                return;
            }
            var now = DateTime.UtcNow;
            string fire = null;
            foreach (var key in PlaceTool.Mode == ToolMode.RotateDrag ? RotateModeKeys : RotateKeys)
                if (ORE.EditorKeys.Pressed(key))
                {
                    fire = key;
                    HeldRotateKey = key;
                    RotateHeldSince = now;
                    RotateLastRepeat = now;
                    break;
                }
            if (fire == null && HeldRotateKey != null)
            {
                if (!ORE.EditorKeys.Down(HeldRotateKey))
                    HeldRotateKey = null;
                else if ((now - RotateHeldSince).TotalSeconds >= RepeatDelayS && (now - RotateLastRepeat).TotalSeconds >= RepeatIntervalS)
                {
                    fire = HeldRotateKey;
                    RotateLastRepeat = now;
                }
            }
            if (fire == null) return;
            var step = PlaceTool.RotateStep * (CtrlDown ? 0.1f : 1f);
            if (fire.StartsWith("Tilt", StringComparison.Ordinal))
            {
                // Pitch: front up is positive; roll: right side up is positive (leaning left).
                QueueTilt(fire == "TiltBack" ? step : fire == "TiltForward" ? -step : 0, fire == "TiltLeft" ? step : fire == "TiltRight" ? -step : 0);
                return;
            }
            var delta = fire == "RotateLeft" ? -step : step;   // 7 = turn left (anticlockwise), 1 = right
            if (PlaceTool.Mode == ToolMode.Place || PlaceTool.Mode == ToolMode.AutoPlace)
            {
                PlaceTool.HeadingDeg = Wrap360(PlaceTool.HeadingDeg + delta);
                return;
            }
            QueueRotate(delta, true);
        }

        /// <summary>Tilts each selected object about its own axes (degrees). A run of presses is one Undo step.</summary>
        void QueueTilt(float pitch, float roll)
        {
            List<EditorObject> objects;
            lock (Lock)
                objects = Selected.Where(o => Movable(o) && !o.IsSound).ToList();
            if (objects.Count == 0) return;
            PlacePose? Change(EditorObject o, PlacePose p)
            {
                p.Hpr.Y = MathHelper.Clamp(p.Hpr.Y + pitch, -89.9f, 89.9f);
                p.Hpr.Z = MathHelper.ToDegrees(MathHelper.WrapAngle(MathHelper.ToRadians(p.Hpr.Z + roll)));
                return p;
            }
            lock (Lock)
                PendingTransforms.Add((objects, Change, "tilt", true));
        }

        /// <summary>To ground (H), square to the slope (N), reset pitch and roll (O).</summary>
        void HandleAlignKeys()
        {
            foreach (var back in new[] { false, true })
            {
                if (!ORE.EditorKeys.Pressed(back ? "SelectPreviousTrack" : "SelectNextTrack")) continue;
                var text = SelectNextTrack(back, out var found);
                Viewer.Simulator.Confirmer?.Message(found ? ConfirmLevel.Information : ConfirmLevel.Warning, text);
            }
            foreach (var (key, kind) in new[] { ("AlignGround", AlignKind.Height), ("AlignSlope", AlignKind.Normal), ("AlignReset", AlignKind.ResetRotation) })
            {
                if (!ORE.EditorKeys.Pressed(key)) continue;
                var n = Align(kind);
                var what = kind == AlignKind.Height ? "To ground height" : kind == AlignKind.Normal ? "To ground slope" : "Reset pitch and roll";
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, n > 0 ? what + ": " + n + " object" + (n > 1 ? "s" : "") : what + ": nothing movable selected");
            }
        }

        bool HandleRotateDrag()
        {
            var x = UserInput.MouseX;
            if (UserInput.IsMouseLeftButtonPressed && InsideView(x, UserInput.MouseY))
            {
                RotateDragging = true;
                RotateLastX = x;
                return true;
            }
            if (RotateDragging && UserInput.IsMouseLeftButtonDown)
            {
                var dx = x - RotateLastX;
                if (dx != 0)
                {
                    RotateLastX = x;
                    QueueRotate(dx * 0.5f, true);
                }
                return true;
            }
            if (RotateDragging)
            {
                RotateDragging = false;
                return true;
            }
            return false;
        }

        /// <summary>Queue a turn of the movable selection by delta degrees (clockwise).</summary>
        /// <summary>Right-click Rotate 90°: turn the selected objects 90 degrees clockwise (one Undo step). Returns how many.</summary>
        public int Rotate90()
        {
            int count;
            lock (Lock)
                count = Selected.Count(o => Movable(o) && !o.IsSound);
            if (count > 0) QueueRotate(90f, false);
            return count;
        }

        void QueueRotate(float delta, bool merge)
        {
            List<EditorObject> objects;
            lock (Lock)
                objects = Selected.Where(o => Movable(o) && !o.IsSound).ToList();
            if (objects.Count == 0) return;
            Vector3 pivotWorld = Vector3.Zero;
            var aroundCentre = PlaceTool.RotateAroundCentre && objects.Count > 1;
            if (aroundCentre)
            {
                foreach (var o in objects)
                    pivotWorld += new Vector3(o.TileX * 2048f + o.Source.Position.X, 0, o.TileZ * 2048f + o.Source.Position.Z);
                pivotWorld /= objects.Count;
            }
            var snap = PlaceTool.AngleSnap;
            var stepAngle = PlaceTool.AngleStep;
            PlacePose? Change(EditorObject o, PlacePose p)
            {
                var h = Wrap360(p.Hpr.X + delta);
                if (snap && !aroundCentre) h = Wrap360((float)Math.Round(h / stepAngle) * stepAngle);
                var turned = h - p.Hpr.X;
                p.Hpr.X = h;
                if (aroundCentre)
                {
                    var a = MathHelper.ToRadians(turned);
                    var wx = o.TileX * 2048f + p.P.X - pivotWorld.X;
                    var wz = o.TileZ * 2048f + p.P.Z - pivotWorld.Z;
                    var nx = wx * (float)Math.Cos(a) + wz * (float)Math.Sin(a);
                    var nz = -wx * (float)Math.Sin(a) + wz * (float)Math.Cos(a);
                    p.P.X = pivotWorld.X + nx - o.TileX * 2048f;
                    p.P.Z = pivotWorld.Z + nz - o.TileZ * 2048f;
                    p.P.Y = GroundAtWorld(o.TileX, o.TileZ, p.P.X, p.P.Z) + (o.Source.Position.Y - GroundAtWorld(o.TileX, o.TileZ, o.Source.Position.X, o.Source.Position.Z));
                }
                return p;
            }
            lock (Lock)
                PendingTransforms.Add((objects, Change, "rotate", merge));
        }

        // ------------------------------------------------------------------ align commands (UI thread asks)

        public enum AlignKind { Height, Normal, ResetRotation, ToTrack, ToTrackGrade, CentreOnTrack }

        /// <summary>Align the movable selection (any thread; applied on the UI thread as one Undo step).</summary>
        public int Align(AlignKind kind)
        {
            List<EditorObject> objects;
            lock (Lock)
                objects = Selected.Where(o => Movable(o) && !o.IsSound).ToList();
            if (objects.Count == 0) return 0;
            PlacePose? Change(EditorObject o, PlacePose p)
            {
                switch (kind)
                {
                    case AlignKind.Height:
                        p.P.Y = GroundAt(p);
                        return p;
                    case AlignKind.ResetRotation:
                        p.Hpr = new Vector3(p.Hpr.X, 0, 0);
                        return p;
                    case AlignKind.Normal:
                    {
                        // Terrain slope 1 m around the object, in the object's own forward/right directions.
                        var fwd = RotateLocal(new Vector3(0, 0, 1), new Vector3(p.Hpr.X, 0, 0));
                        var right = RotateLocal(new Vector3(1, 0, 0), new Vector3(p.Hpr.X, 0, 0));
                        float H(Vector3 d) => GroundAtWorld(o.TileX, o.TileZ, p.P.X + d.X, p.P.Z + d.Z);
                        var pitch = MathHelper.ToDegrees((float)Math.Atan2(H(fwd) - H(-fwd), 2));
                        var roll = MathHelper.ToDegrees((float)Math.Atan2(H(right) - H(-right), 2));
                        if (float.IsNaN(pitch) || float.IsNaN(roll)) return null;
                        p.Hpr = new Vector3(p.Hpr.X, pitch, roll);   // user: pitch sign was reversed
                        p.P.Y = GroundAt(p);
                        return p;
                    }
                    case AlignKind.ToTrack:
                    case AlignKind.ToTrackGrade:
                    case AlignKind.CentreOnTrack:
                    {
                        var hit = NearestLine(2, new PlacePose { TileX = o.TileX, TileZ = o.TileZ, P = p.P }, PlaceTool.SnapRadius);
                        if (hit == null) return null;
                        var line = hit.Value.Pose;
                        if (kind == AlignKind.CentreOnTrack)
                        {
                            // Sideways onto the centre line; the height stays (a bridge under the track, a gantry over it).
                            p.P.X = (line.TileX - o.TileX) * 2048f + line.P.X;
                            p.P.Z = (line.TileZ - o.TileZ) * 2048f + line.P.Z;
                            return p;
                        }
                        var track = Wrap360(MathHelper.ToDegrees(line.AY));
                        // Keep the object's way round: whichever of the two line directions is nearer.
                        var diff = Math.Abs(MathHelper.WrapAngle(MathHelper.ToRadians(track - p.Hpr.X)));
                        var against = diff > MathHelper.PiOver2;
                        p.Hpr = new Vector3(against ? Wrap360(track + 180) : track, kind == AlignKind.ToTrackGrade ? TrackGeometry.PitchAlong(line, against) : 0, 0);
                        return p;
                    }
                }
                return null;
            }
            var verb = kind == AlignKind.Height ? "height align" : kind == AlignKind.Normal ? "normal align" : kind == AlignKind.ResetRotation ? "reset rotation" : kind == AlignKind.CentreOnTrack ? "centre on track" : "align to track";
            lock (Lock)
                PendingTransforms.Add((objects, Change, verb, false));
            return objects.Count;
        }

        // ------------------------------------------------------------------ UI thread: apply

        /// <summary>UI thread, every frame: placements, rotations and aligns waiting from the updater thread.</summary>
        public void ApplyPendingPlacement()
        {
            List<PlaceRequest> places;
            List<(List<EditorObject> Objects, Func<EditorObject, PlacePose, PlacePose?> Change, string Verb, bool Merge)> transforms;
            lock (Lock)
            {
                places = PendingPlacements.ToList();
                PendingPlacements.Clear();
                transforms = PendingTransforms.ToList();
                PendingTransforms.Clear();
            }
            var batchDone = 0;
            foreach (var request in places)
            {
                try
                {
                    if (request.Item != null && !PrepareItem(request))
                        continue;
                    var (placed, problems) = PlaceNow(request);
                    if (request.ItemUndo != null)
                    {
                        if (placed.Count > 0)
                        {
                            EditHistory.Done(request.ItemUndo);
                            EditHistory.CombineLast(2, request.Label);
                            if (request.BatchLabel != null) batchDone++;
                            if (request.Item?.Replace != null) FinishReplace(request, 1);
                        }
                        else request.ItemUndo.Undo();
                    }
                    foreach (var problem in problems.Distinct().Take(5))
                        Trace.TraceWarning("ORE place: {0}", problem);
                    if (placed.Count > 0)
                    {
                        request.OnPlaced?.Invoke(placed);
                        PlaceTool.Used(request.Entry);
                        if (request.Click && !PlaceTool.Repeat && PlaceTool.Mode == ToolMode.Place)
                        {
                            PlaceTool.Mode = ToolMode.Select;
                            PlaceTool.NotifyChanged();
                        }
                        if (request.AutoBatch)
                            lock (Lock) LastAutoBatch = placed;
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, request.Label + (problems.Count > 0 ? " (" + problems.Count + " not placed, see F10)" : ""));
                    }
                    else if (problems.Count > 0)
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + problems[0]);
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE place failed: {0}", error);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + error.Message + " (details in F10)");
                }
            }
            // A run of posts is one undo step.
            if (batchDone > 0 && places.All(r => r.BatchLabel == places[0].BatchLabel))
            {
                EditHistory.CombineLast(batchDone, places[0].BatchLabel);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, places[0].BatchLabel);
            }
            List<Action> uiActions;
            lock (Lock)
            {
                uiActions = PendingUiActions.ToList();
                PendingUiActions.Clear();
            }
            foreach (var action in uiActions)
            {
                try
                {
                    action();
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE track: {0}", error.Message);
                }
            }
            foreach (var t in transforms)
            {
                try
                {
                    ApplyTransform(t.Objects, t.Change, t.Verb, t.Merge);
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE {0} failed: {1}", t.Verb, error.Message);
                }
            }
        }

        void ApplyTransform(List<EditorObject> objects, Func<EditorObject, PlacePose, PlacePose?> change, string verb, bool merge)
        {
            var befores = new List<ObjectState>();
            var afters = new List<ObjectState>();
            var changed = new List<EditorObject>();
            var stopped = 0;
            lock (Lock)
            {
                foreach (var obj in objects.Select(Latest).Where(o => Movable(o) && !o.IsSound))
                {
                    var w = obj.Source;
                    var pose = new PlacePose { TileX = obj.TileX, TileZ = obj.TileZ, P = new Vector3(w.Position.X, w.Position.Y, w.Position.Z), Hpr = HeadingPitchRoll(obj) };
                    var result = change(obj, pose);
                    if (result == null) continue;
                    var r = result.Value;
                    // In the coordinates of the object's present tile; CrossTileBorders takes it to the other one.
                    r.P.X += (r.TileX - obj.TileX) * 2048f;
                    r.P.Z += (r.TileZ - obj.TileZ) * 2048f;
                    if (TileBorder.Outside(r.P.X, r.P.Z) && StaysInTile(obj) != null)
                    {
                        stopped++;
                        r.P.X = MathHelper.Clamp(r.P.X, -1024f, 1024f);
                        r.P.Z = MathHelper.Clamp(r.P.Z, -1024f, 1024f);
                    }
                    var before = ObjectState.Capture(w);
                    w.Position.X = (float)Math.Round(r.P.X, 3);
                    w.Position.Y = (float)Math.Round(r.P.Y, 3);
                    w.Position.Z = (float)Math.Round(r.P.Z, 3);
                    w.Matrix3x3 = null;
                    w.QDirection = QDirectionOf(r.Hpr);
                    befores.Add(before);
                    afters.Add(ObjectState.Capture(w));
                    changed.Add(obj);
                    Commit(obj, before);
                }
            }
            if (stopped > 0)
                Trace.TraceWarning("ORE: {0} object(s) stopped at the edge of their tile; objects with track items, turntables and overlay track stay in theirs", stopped);
            if (changed.Count == 0) return;
            var now = DateTime.UtcNow;
            if (merge && LastRotate != null && (now - LastRotateTime).TotalSeconds < 1.5 && EditHistory.IsLast(LastRotate) && LastRotate.SameObjects(changed))
                LastRotate.Extend(afters);
            else
            {
                var action = new RaiseAction(this, changed, befores, afters, verb);
                EditHistory.Done(action);
                LastRotate = merge ? action : null;
            }
            LastRotateTime = now;
            CrossTileBorders(changed);
        }

        /// <summary>The .w path of a tile.</summary>
        string WorldPathOf(int tileX, int tileZ) =>
            Path.Combine(Viewer.Simulator.RoutePath, "WORLD", string.Format(System.Globalization.CultureInfo.InvariantCulture, "w{0:+000000;-000000}{1:+000000;-000000}.w", tileX, tileZ));

        /// <summary>Does the tile have terrain (.t in TILES)?</summary>
        bool TileHasTerrain(int tileX, int tileZ)
        {
            try
            {
                var tiles = Path.Combine(Viewer.Simulator.RoutePath, "TILES");
                return File.Exists(Path.Combine(tiles, TileName.FromTileXZ(tileX, tileZ, TileName.Zoom.Small) + ".t"));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Make an empty .w (and .ws) for a tile with no world file. A tile without terrain is allowed too
        /// (user: temporary until P5 creates its .t); it gets a warning.</summary>
        string CreateWorldFile(int tileX, int tileZ)
        {
            var path = WorldPathOf(tileX, tileZ);
            if (File.Exists(path)) return null;
            if (ORE.Formats.RouteAccess.ReadOnly) return "tile " + tileX + " " + tileZ + " has no .w file, and none is made in a read-only route";
            if (!TileHasTerrain(tileX, tileZ))
                Trace.TraceWarning("ORE place: tile {0} {1} has no terrain (.t); its new .w is kept without one until terrain editing adds the .t", tileX, tileZ);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, WorldBlocks.EmptyWorldFile(), new UnicodeEncoding(false, true));
            var ws = Path.ChangeExtension(path, ".ws");
            if (!File.Exists(ws))
                File.WriteAllText(ws, WorldBlocks.EmptyWorldSoundFile(), new UnicodeEncoding(false, true));
            Trace.TraceInformation("ORE place: created empty {0} for tile {1} {2}", Path.GetFileName(path), tileX, tileZ);
            WorldEdits.RequestReload(tileX, tileZ);
            return null;
        }

        (List<EditorObject> Placed, List<string> Problems) PlaceNow(PlaceRequest request)
        {
            var placed = new List<EditorObject>();
            var problems = new List<string>();
            var entry = request.Entry;
            for (var poseIndex = 0; poseIndex < request.Poses.Count; poseIndex++)
            {
                var pose = request.Poses[poseIndex].Normalized();
                var dynSections = request.DynSections != null && poseIndex < request.DynSections.Count ? request.DynSections[poseIndex] : null;
                var path = WorldPathOf(pose.TileX, pose.TileZ);
                if (!File.Exists(path))
                {
                    var why = CreateWorldFile(pose.TileX, pose.TileZ);
                    if (why != null)
                    {
                        problems.Add(why);
                        continue;
                    }
                }
                string template;
                if (dynSections != null)
                {
                    // P3: dynamic track; its sections get route TSECTION.DAT numbers (reused when identical).
                    var (pathId, ids) = TdbSession.UseDynamicSections(dynSections);
                    template = DynamicTrackBlocks.Block(1, dynSections, ids, pathId, request.DynRoad, request.DynProfile);
                }
                else if (request.ItemTemplate != null)
                    template = request.ItemTemplate;
                else if (request.Templates != null)
                    template = request.Templates[poseIndex]; // EXPERIMENTAL-OSM
                else
                    template = entry == null || entry.IsDynamic ? null : WorldBlocks.NewObjectBlock(entry, WorldBlocks.NextFilename(entry), 1, pose.TileX, pose.TileZ);
                if (template == null)
                {
                    problems.Add((entry?.Kind ?? "these") + " objects can't be placed yet");
                    break;
                }
                var copy = WorldEdits.CloneObject(PrototypeOf(template));
                copy.Position.X = pose.P.X;
                // Track joins need the exact height; other objects are rounded to millimetres as before.
                copy.Position.Y = request.Track ? pose.P.Y : (float)Math.Round(pose.P.Y, 3);
                copy.Position.Z = pose.P.Z;
                copy.Matrix3x3 = null;
                copy.QDirection = QDirectionOf(pose.Hpr);
                EditorObject obj;
                var inFile = WorldFileWriter.MaxUid(path);
                lock (Lock)
                {
                    var list = GetTile(pose.TileX, pose.TileZ);
                    var used = Math.Max(inFile, list.Where(o => !o.IsSound).Select(o => o.Source.UID).DefaultIfEmpty(0u).Max());
                    // Objects added earlier in this session but not saved (pasted / placed) count as well.
                    var added = WorldEdits.AddedIn(pose.TileX, pose.TileZ).Keys.DefaultIfEmpty(0u).Max();
                    copy.UID = Math.Max(Math.Max(used, added), TdbSession.HighestUidIn(pose.TileX, pose.TileZ)) + 1;
                    obj = new EditorObject { Source = copy, WorldFilePath = path, TileX = pose.TileX, TileZ = pose.TileZ };
                    obj.XnaMatrix = PlacementMatrix(copy);
                    SetShapePath(obj);
                    var updated = new List<EditorObject>(list) { obj };
                    Tiles[(pose.TileX, pose.TileZ)] = updated;
                }
                WorldEdits.AddObject(pose.TileX, pose.TileZ, copy, template);
                WorldEdits.Record(pose.TileX, pose.TileZ, copy, null);
                placed.Add(obj);
            }
            if (placed.Count > 0)
            {
                lock (Lock)
                {
                    Selected.Clear();
                    if (placed.Count <= 50) Selected.AddRange(placed);
                    else Selected.Add(placed.Last());
                    Focus = placed.Last();
                    RememberRecent(placed.Last());
                    Version++;
                }
                EditHistory.Done(new PlaceAction(this, placed, request.Label));
                if (request.Track)
                    TdbSession.AddPlaced(placed);
            }
            return (placed, problems);
        }

        /// <summary>Remove the last auto-placed batch (one Undo step).</summary>
        public int DeleteLastPlaced()
        {
            List<EditorObject> batch;
            lock (Lock)
                batch = LastAutoBatch.Where(o => !o.Deleted).ToList();
            if (batch.Count == 0) return 0;
            SetDeleted(batch, true);
            EditHistory.Done(new PlaceAction(this, batch, "delete last placed", deleteAction: true));
            lock (Lock) LastAutoBatch = new List<EditorObject>();
            return batch.Count;
        }

        /// <summary>Undo removes the placed objects again, redo brings them back (or the reverse for a delete).</summary>
        sealed class PlaceAction : IEditAction
        {
            readonly ObjectSelection Selection;
            readonly List<EditorObject> Objects;
            readonly string Label;
            readonly bool IsDelete;
            public PlaceAction(ObjectSelection selection, List<EditorObject> objects, string label, bool deleteAction = false)
            {
                Selection = selection;
                Objects = objects;
                Label = label;
                IsDelete = deleteAction;
            }
            public string Description => Label;
            public void Undo() => Selection.SetDeleted(Objects, !IsDelete);
            public void Redo() => Selection.SetDeleted(Objects, IsDelete);
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Updater thread, under Lock: the green ghost box (and the auto-place points).</summary>
        void PreparePlaceGhost(RenderFrame frame)
        {
            PrepareTrackGhost(frame);
            PrepareSpikeFrame(frame);
            PrepareDynPreview(frame);
            PrepareItemGhost(frame);
            PrepareMeasure(frame);
            if (!GhostValid || GhostObject == null || !GhostObject.BoxReady) return;
            var camera = Viewer.Camera;
            Matrix MatrixOf(PlacePose p) => XnaRotation(p.Hpr) * Matrix.CreateTranslation((p.TileX - camera.TileX) * 2048f + p.P.X, p.P.Y, -((p.TileZ - camera.TileZ) * 2048f + p.P.Z));
            if (GhostTrail.Count > 0)
            {
                foreach (var p in GhostTrail)
                {
                    var m = MatrixOf(p);
                    frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(GhostObject.Box, TrailColor)), RenderPrimitiveGroup.World, ref m);
                }
                return;
            }
            var matrix = MatrixOf(GhostPose);
            frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(GhostObject.Box, GhostBad ? Color.Red : GhostColor)), RenderPrimitiveGroup.World, ref matrix);
        }

        /// <summary>The objects that were selected most recently (newest first), for the panel's Recently selected tab.</summary>
        public List<EditorObject> RecentlySelected()
        {
            lock (Lock)
                return Recent.Where(o => !o.Deleted).ToList();
        }
    }
}
