// ORE - Other Route Editor
// File: Viewport/TileJobs.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 04:37 UTC  Created. User: right-click a tile in the plan view to have its heights and map imagery downloaded, its imagery
//                         cleared, or the tile taken out of the route; the requests queue up and run while ORE is used.
//                         One tile at a time. Downloading and working out happens in the background; the change itself is made
//                         on the window's thread by a timer of the queue's own, so it goes on with the plan view closed. Each
//                         tile is one undo step and no file is deleted before the save. User: no backups of deleted files, the .w stays,
//                         and the quad tree follows (TdIndex.Keep at the save takes the tile out).
//                         Neighbours in the queue get their heights from the same source, so no old strip is kept between them;
//                         when one drops out, the finished tiles beside it are blended to it afterwards.
//   2026-12-27 13:44 UTC  User: a job for several selected tiles at once (Toggle with a list).
//   2026-12-27 16:01 UTC  User: the waiting tiles go on in a separate program after ORE is closed. KeepForLater writes them down (DownloadQueue),
//                         TakeBack gets them when the route is opened, the downloaded ones first. While a tile is worked on, the route's
//                         queue is held, so ORE and the download program never work on the same tile. Heights come through TileFetch.
//   2026-12-29 16:49 UTC  User: placed objects show late. The work on a tile runs at a lower priority than the 3D view.
//   2026-12-30 04:48 UTC  User: Tile cleanup takes many tiles out at once, as one undo step (RemoveTiles).
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. Kind Imagery (pictures only) and AddImagery: what is left of it joins the queue when ORE closes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ORE.Downloads;
using ORE.Heights;
using ORE.Imagery;
using ORE.Terrain;
using Orts.Viewer3D;
using TerrainTile = ORE.Terrain.TerrainTile;

namespace ORE
{
    public enum TileJobKind { Download, ClearImagery, Remove, Blend, Imagery }

    /// <summary>What the Height tab is set to, taken when a tile is queued.</summary>
    public sealed class HeightChoice
    {
        public string Source;
        public List<DownloadKind> Downloads;
        public double LidarMetres;
        public ImportOptions Options;
        /// <summary>Tiles done with the same key meet without a fade.</summary>
        public string Key => Source + " " + LidarMetres + " " + Options.Offset + " " + Options.TypedOffset;
    }

    /// <summary>What the Map tab is set to, taken when a tile is queued. Problem = why it can't be used.</summary>
    public sealed class ImageryChoice
    {
        public ImageryService Service;
        public int Size, Zoom;
        public ImageryFormat Format;
        public string CacheRoot;
        public bool KeepPainted, Microtex;
        /// <summary>Makes the picture again although it was made with these settings (Map tab).</summary>
        public bool Overwrite;
        public string Problem;
    }

    public sealed class TileJob
    {
        public int X, Z;
        public TileJobKind Kind;
        /// <summary>The background part has started.</summary>
        public volatile bool Running;
        /// <summary>Why it did not work; the job stays in the list until it is asked for again or dismissed.</summary>
        public volatile string Problem;
        /// <summary>What it is doing now, and how far (0 to 1).</summary>
        public volatile string Step = "";
        public float Progress;

        internal HeightChoice Heights;
        internal ImageryChoice Imagery;
        internal readonly CancellationTokenSource Cancel = new CancellationTokenSource();
        /// <summary>The background part is over; the window's thread takes it from here.</summary>
        internal volatile bool Ready;
        internal ImportPlan Plan;
        internal string Texture;
        internal bool TextureMade;
        internal HashSet<(int, int)> Joined = new HashSet<(int, int)>();
        internal readonly List<string> Notes = new List<string>();

        public string Name => Kind == TileJobKind.Download ? "Heights and imagery" : Kind == TileJobKind.ClearImagery ? "Clear imagery" : Kind == TileJobKind.Remove ? "Remove tile" : Kind == TileJobKind.Imagery ? "Imagery" : "Blend edges";
        public string State => Problem != null ? Name + ": " + Problem : Running ? Name + ": " + Step + (Progress > 0.004f ? " " + (int)(Progress * 100) + " %" : "") : Name + ": waiting";
    }

    /// <summary>The queue of tiles from the plan view.</summary>
    public static class TileJobs
    {
        static readonly object Lock = new object();
        static readonly List<TileJob> List = new List<TileJob>();
        static System.Windows.Forms.Timer timer;
        static HeightLibrary library;

        /// <summary>A tile whose heights the queue has written, to meet its neighbours. Mark tells if it was changed since.</summary>
        sealed class DoneTile { public HeightChoice Choice; public HashSet<(int, int)> Joined; public ulong Mark; }
        static readonly Dictionary<(int, int), DoneTile> DoneHeights = new Dictionary<(int, int), DoneTile>();

        /// <summary>Set by the editor: the settings of the Height and Map tabs, whether one of them is working, the message line.</summary>
        public static Func<HeightChoice> HeightSettings;
        public static Func<ImageryChoice> ImagerySettings;
        public static Func<bool> TabsBusy = () => false;
        public static Action<string, bool> Tell = (text, warning) => { };

        /// <summary>No tile is changed while this is set (the save, and the questions it asks).</summary>
        public static volatile bool Hold;

        /// <summary>Goes up when something on the map has to be drawn again.</summary>
        public static volatile int Version;

        public static List<TileJob> All { get { lock (Lock) return List.ToList(); } }
        public static TileJob Of(int x, int z) { lock (Lock) return List.FirstOrDefault(j => j.X == x && j.Z == z && j.Kind != TileJobKind.Blend); }
        /// <summary>Waiting and running ones.</summary>
        public static int Count { get { lock (Lock) return List.Count(j => j.Problem == null); } }

        /// <summary>A route was opened or is being left.</summary>
        public static void Reset()
        {
            lock (Lock)
            {
                foreach (var job in List) job.Cancel.Cancel();
                List.Clear();
                DoneHeights.Clear();
            }
            timer?.Stop();
            Hold = false;
            fromBefore = null;
            Version++;
        }

        // ------------------------------------------------------------------ the queue between two runs of ORE (window thread)

        /// <summary>What to say about the tiles taken back, once the route is there.</summary>
        static string fromBefore;

        /// <summary>Tiles whose files still have to be downloaded.</summary>
        public static int ToDownload { get { lock (Lock) return List.Count(j => j.Problem == null && Fetches(j.Kind)); } }
        static bool Fetches(TileJobKind kind) => kind == TileJobKind.Download || kind == TileJobKind.Imagery;

        /// <summary>Writes the waiting tiles down and empties the queue.</summary>
        public static void KeepForLater(string routePath)
        {
            var queue = new QueuedRoute { RoutePath = routePath, HeightFolders = TerrainSession.HeightsFolders().Select(Path.GetFullPath).ToList() };
            var known = new Dictionary<(HeightChoice, ImageryChoice), int>();
            int SettingsOf(HeightChoice heights, ImageryChoice imagery)
            {
                if (known.TryGetValue((heights, imagery), out var at)) return at;
                // Tiles from the Map tab get pictures only.
                var s = heights == null ? new QueuedSettings() : new QueuedSettings { HeightSource = heights.Source, Downloads = heights.Downloads, LidarMetres = heights.LidarMetres, Options = heights.Options };
                if (imagery != null)
                {
                    var service = imagery.Service;
                    s.ServiceName = service.Name; s.ServiceUrl = service.Url; s.ServiceZoomOffset = service.ZoomOffset; s.ServiceSizeLimit = service.SizeLimit; s.ServiceTrim = service.Trim;
                    s.Size = imagery.Size; s.Zoom = imagery.Zoom; s.Format = imagery.Format; s.KeepPainted = imagery.KeepPainted; s.Microtex = imagery.Microtex; s.Overwrite = imagery.Overwrite;
                    s.CacheRoot = Path.GetFullPath(string.IsNullOrWhiteSpace(imagery.CacheRoot) ? ImageryJob.DefaultCacheRoot : imagery.CacheRoot);
                }
                queue.Settings.Add(s);
                return known[(heights, imagery)] = queue.Settings.Count - 1;
            }
            lock (Lock)
            {
                // Blending the edges of a tile needs only what is in the route; it is asked for again when a tile drops out.
                foreach (var job in List.Where(j => j.Problem == null && j.Kind != TileJobKind.Blend))
                    queue.Tiles.Add(new QueuedTile { X = job.X, Z = job.Z, Kind = job.Kind.ToString(), Settings = Fetches(job.Kind) ? SettingsOf(job.Heights, job.Imagery) : -1 });
                foreach (var d in DoneHeights)
                    queue.Laid.Add(new LaidTile { X = d.Key.Item1, Z = d.Key.Item2, Settings = SettingsOf(d.Value.Choice, null), Mark = d.Value.Mark, Joined = d.Value.Joined.Select(t => new[] { t.Item1, t.Item2 }).ToList() });
            }
            if (queue.Tiles.Count == 0) return;
            DownloadQueue.Save(queue);
            Reset();
        }

        /// <summary>A route was opened: the tiles that waited when it was closed are in the queue again.</summary>
        public static void TakeBack(string routePath)
        {
            if (ORE.Formats.RouteAccess.ReadOnly || TerrainSession.Store == null) return;
            QueuedRoute queue;
            try { queue = DownloadQueue.Take(routePath); }
            catch (Exception error) { OreLog.Write("Tile jobs: the list from before: " + error.Message); return; }
            if (queue == null || queue.Tiles.Count == 0) return;
            var heights = queue.Settings.Select(s => new HeightChoice { Source = s.HeightSource, Downloads = s.Downloads, LidarMetres = s.LidarMetres, Options = s.Options }).ToList();
            var imagery = queue.Settings.Select(s => s.ServiceName == null ? null : new ImageryChoice { Service = s.Service(), Size = s.Size, Zoom = s.Zoom, Format = s.Format, CacheRoot = s.CacheRoot, KeepPainted = s.KeepPainted, Microtex = s.Microtex, Overwrite = s.Overwrite }).ToList();
            lock (Lock)
                foreach (var d in queue.Laid)
                    DoneHeights[(d.X, d.Z)] = new DoneTile { Choice = heights[d.Settings], Mark = d.Mark, Joined = new HashSet<(int, int)>(d.Joined.Select(t => (t[0], t[1]))) };
            foreach (var tile in queue.Tiles.OrderByDescending(t => t.Fetched))
                if (Enum.TryParse<TileJobKind>(tile.Kind, true, out var kind))
                    Add(new TileJob { X = tile.X, Z = tile.Z, Kind = kind, Heights = tile.Settings >= 0 ? heights[tile.Settings] : null, Imagery = tile.Settings >= 0 ? imagery[tile.Settings] : null });
            var ready = queue.Tiles.Count(t => t.Fetched);
            fromBefore = "The plan view's queue goes on: " + Count + (Count == 1 ? " tile" : " tiles") + (ready > 0 ? ", " + ready + " of them downloaded" : "");
            OreLog.Step("Tile jobs: " + fromBefore);
        }

        // ------------------------------------------------------------------ asking for a tile (window thread)

        /// <summary>Asks for the job, or takes it back when the tile has it already. Another job that still waits for the tile makes room.</summary>
        public static void Toggle(int x, int z, TileJobKind kind)
        {
            var there = Of(x, z);
            var same = there != null && there.Problem == null && there.Kind == kind;
            if (there != null) Drop(there);
            if (same) return;
            Ask(new[] { (x, z) }, kind);
        }

        /// <summary>The same for several tiles: when all of them have the job it is taken back, else the ones without it get it.</summary>
        public static void Toggle(ICollection<(int X, int Z)> tiles, TileJobKind kind)
        {
            bool Has((int X, int Z) t) => Of(t.X, t.Z) is TileJob job && job.Problem == null && job.Kind == kind;
            var missing = tiles.Where(t => !Has(t)).ToList();
            if (missing.Count > 0) { Ask(missing, kind); return; }
            foreach (var (x, z) in tiles) if (Of(x, z) is TileJob job) Drop(job);
        }

        static void Ask(IList<(int X, int Z)> tiles, TileJobKind kind)
        {
            if (ORE.Formats.RouteAccess.ReadOnly) { Tell(ORE.Formats.RouteAccess.Message, true); return; }
            if (TerrainSession.Store == null) { Tell("The route's terrain is not loaded", true); return; }
            HeightChoice heights = null;
            ImageryChoice imagery = null;
            if (kind == TileJobKind.Download)
            {
                heights = HeightSettings?.Invoke();
                imagery = ImagerySettings?.Invoke();
                if (heights == null || imagery == null) { Tell("The Height and Map tabs are not available", true); return; }
                if (imagery.Problem != null) { Tell("Map tab: " + imagery.Problem, true); return; }
            }
            foreach (var (x, z) in tiles)
            {
                if (Of(x, z) is TileJob there) Drop(there);
                Add(new TileJob { X = x, Z = z, Kind = kind, Heights = heights, Imagery = imagery });
            }
        }

        /// <summary>The rest of a Map tab download joins the queue: pictures only, the heights stay. A tile that is in the queue already keeps its job.</summary>
        public static void AddImagery(IEnumerable<(int X, int Z)> tiles, ImageryChoice imagery)
        {
            foreach (var (x, z) in tiles)
            {
                if (Of(x, z) is TileJob there) { if (there.Problem == null) continue; Drop(there); }
                Add(new TileJob { X = x, Z = z, Kind = TileJobKind.Imagery, Imagery = imagery });
            }
        }

        static void Add(TileJob job)
        {
            lock (Lock) List.Add(job);
            if (timer == null)
            {
                timer = new System.Windows.Forms.Timer { Interval = 300 };
                timer.Tick += (s, e) => Tick();
            }
            timer.Start();
            Version++;
        }

        /// <summary>Takes a job off the list; a running one is stopped.</summary>
        public static void Drop(TileJob job)
        {
            job.Cancel.Cancel();
            lock (Lock) List.Remove(job);
            if (job.Kind == TileJobKind.Download && job.Problem == null) BlendRound(job.X, job.Z);
            Version++;
        }

        public static void DropAll()
        {
            var tiles = new List<(int, int)>();
            lock (Lock)
            {
                foreach (var job in List) { job.Cancel.Cancel(); if (job.Kind == TileJobKind.Download && job.Problem == null) tiles.Add((job.X, job.Z)); }
                List.Clear();
            }
            foreach (var (x, z) in tiles) BlendRound(x, z);
            Version++;
        }

        /// <summary>A tile will not get its new heights: finished tiles that counted on it are blended to the heights it has.</summary>
        static void BlendRound(int x, int z)
        {
            List<TileJob> blend;
            lock (Lock)
                blend = DoneHeights.Where(d => d.Value.Joined.Contains((x, z)) && !List.Any(j => j.Kind == TileJobKind.Blend && !j.Running && j.X == d.Key.Item1 && j.Z == d.Key.Item2))
                    .Select(d => new TileJob { X = d.Key.Item1, Z = d.Key.Item2, Kind = TileJobKind.Blend, Heights = d.Value.Choice }).ToList();
            foreach (var job in blend) Add(job);
        }

        // ------------------------------------------------------------------ the queue (window thread)

        static bool ticking;

        static void Tick()
        {
            // A message box shown from here would let the timer in again.
            if (ticking) return;
            ticking = true;
            try { Step(); }
            catch (Exception error) { OreLog.Write("Tile jobs: " + error); }
            finally { ticking = false; }
        }

        static void Step()
        {
            TileJob job;
            lock (Lock) job = List.FirstOrDefault(j => j.Problem == null);
            if (job == null) { timer.Stop(); return; }
            if (!job.Running)
            {
                if (Hold || (job.Kind == TileJobKind.Download || job.Kind == TileJobKind.Blend) && (!TdbSession.Ready || TdbSession.Working) || TabsBusy()) return;
                if (fromBefore != null)
                {
                    if (!TdbSession.Ready) return;
                    Tell(fromBefore, false);
                    fromBefore = null;
                }
                // The download program lets go of the route within a second or two.
                var held = DownloadQueue.TryWork(TerrainSession.RoutePath);
                if (held == null) return;
                job.Running = true;
                job.Step = "starting";
                Version++;
                Task.Run(() =>
                {
                    // What is done in the 3D view goes first.
                    var thread = Thread.CurrentThread;
                    var before = thread.Priority;
                    thread.Priority = ThreadPriority.BelowNormal;
                    try { using (held) Prepare(job); }
                    catch (OperationCanceledException) { }
                    catch (Exception error)
                    {
                        OreLog.Write("Tile job " + job.X + " " + job.Z + ", " + job.Name + ": " + error);
                        job.Plan = null; job.Texture = null;
                        job.Notes.Add(error.Message);
                    }
                    finally { thread.Priority = before; }
                    job.Ready = true;
                });
                return;
            }
            // Never into the middle of a drag, a stroke or the work on the track database.
            if (!job.Ready || Hold || TdbSession.Working || System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None) return;
            string done = null;
            try { done = Finish(job); }
            catch (Exception error)
            {
                OreLog.Write("Tile job " + job.X + " " + job.Z + ", " + job.Name + ": " + error);
                job.Notes.Add(error.Message);
            }
            if (job.Notes.Count > 0 && job.Kind != TileJobKind.Blend) job.Problem = string.Join("; ", job.Notes);
            else lock (Lock) List.Remove(job);
            job.Running = false;
            Version++;
            var left = Count;
            var text = "Tile " + job.X + " " + job.Z + ": " + string.Join("; ", new[] { done }.Concat(job.Notes).Where(t => t != null));
            OreLog.Step("Tile jobs: " + text);
            if (job.Kind != TileJobKind.Blend || left == 0) Tell(text + (left > 0 ? " (" + left + " waiting)" : done != null ? " (Ctrl+S saves)" : ""), job.Problem != null);
        }

        // ------------------------------------------------------------------ background part

        static void Prepare(TileJob job)
        {
            var store = TerrainSession.Store;
            if (job.Kind == TileJobKind.ClearImagery || job.Kind == TileJobKind.Remove)
            {
                job.Step = "reading";
                // Read here, so that the window doesn't wait for the files.
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        lock (TerrainSession.Lock) store.Tile(job.X + dx, job.Z + dz);
                if (job.Kind == TileJobKind.Remove) lock (TerrainSession.Lock) store.Tile(job.X, job.Z)?.LoadMaterials(out _);   // for undo after the save
                return;
            }
            if (job.Kind == TileJobKind.Imagery) { PrepareImagery(job); return; }
            PrepareHeights(job, store);
            if (job.Kind == TileJobKind.Download) PrepareImagery(job);
        }

        static HeightLibrary Library(bool again)
        {
            var folders = TerrainSession.HeightsFolders();
            if (library != null && !again && library.Folders.SequenceEqual(new HeightLibrary(folders).Folders)) return library;
            var made = TileFetch.Library(folders);
            var old = library; library = made; old?.Dispose();
            return made;
        }

        static void PrepareHeights(TileJob job, MstsTerrainStore store)
        {
            var cancel = job.Cancel.Token;
            var tile = new[] { (job.X, job.Z) };
            job.Step = "looking for heights";
            var lib = Library(false);
            var troubles = new List<string>();
            if (job.Kind == TileJobKind.Download && job.Heights.Downloads.Count > 0
                && TileFetch.Heights(job.X, job.Z, job.Heights.Downloads, job.Heights.LidarMetres, lib, text => job.Step = text, f => job.Progress = (float)f, troubles, cancel))
                lib = Library(true);
            job.Step = "working out the heights";
            var options = job.Heights.Options;
            job.Joined = JoinedTiles(job);
            var track = TerrainSession.TrackCorridorAll(options.TrackHalfWidth + options.Reach);
            var plan = HeightImport.Plan(store, lib, tile, options, track, TerrainSession.Lock, cancel, f => job.Progress = (float)f, job.Joined);
            job.Progress = 0;
            cancel.ThrowIfCancellationRequested();
            if (plan.Tiles.Count == 1 && plan.Tiles[0].NoData < plan.Tiles[0].Count * plan.Tiles[0].Count) job.Plan = plan;
            else job.Notes.Add("no heights for this tile" + (troubles.Count > 0 ? " (" + string.Join("; ", troubles.Take(3)) + ")" : plan.Skipped.Count > 0 ? " (" + plan.Skipped[0] + ")" : ""));
            foreach (var trouble in troubles) OreLog.Write("Tile job " + job.X + " " + job.Z + ": " + trouble);
        }

        /// <summary>Tiles that have, or will have, heights from the same source: nothing to fade to along the edge with them.</summary>
        static HashSet<(int, int)> JoinedTiles(TileJob job)
        {
            var joined = new HashSet<(int, int)>();
            Dictionary<(int, int), DoneTile> done;
            lock (Lock)
            {
                foreach (var j in List)
                    if (j != job && j.Kind == TileJobKind.Download && j.Problem == null && j.Heights.Key == job.Heights.Key) joined.Add((j.X, j.Z));
                done = new Dictionary<(int, int), DoneTile>(DoneHeights);
            }
            // A height offset taken at the track is another one in each tile: there the finished neighbour is what to meet.
            if (job.Heights.Options.Offset != OffsetMode.Median)
                foreach (var d in done)
                    if (d.Value.Choice.Key == job.Heights.Key && Math.Abs(d.Key.Item1 - job.X) <= 1 && Math.Abs(d.Key.Item2 - job.Z) <= 1 && d.Value.Mark == MarkOf(d.Key.Item1, d.Key.Item2)) joined.Add(d.Key);
            joined.Remove((job.X, job.Z));
            return joined;
        }

        /// <summary>A number made from a tile's heights; 0 without a tile.</summary>
        static ulong MarkOf(int x, int z)
        {
            lock (TerrainSession.Lock)
            {
                var tile = TerrainSession.Store?.Tile(x, z);
                if (tile == null) return 0;
                var mark = 14695981039346656037UL;
                foreach (var h in tile.Raw) mark = (mark ^ h) * 1099511628211UL;
                return (mark ^ (ulong)BitConverter.SingleToInt32Bits(tile.Floor)) * 1099511628211UL | 1;
            }
        }

        static void PrepareImagery(TileJob job)
        {
            var choice = job.Imagery;
            job.Step = "imagery, " + choice.Service.Name;
            var run = new ImageryJob(choice.Service, TerrainSession.RoutePath, new[] { (job.X, job.Z) }, (job.X, job.Z), choice.Size, choice.Format, choice.CacheRoot, choice.Zoom) { Overwrite = choice.Overwrite };
            string said = null;
            run.Message += text => { if (run.Failed > 0 && said == null) said = text; };
            run.Progress += (done, total, part) => job.Progress = (float)part;
            run.TileReady += (x, z, name, result) => { job.Texture = name; job.TextureMade = result != null; };
            using (job.Cancel.Token.Register(run.Cancel)) run.RunAsync().Wait();
            job.Cancel.Token.ThrowIfCancellationRequested();
            job.Progress = 0;
            if (job.Texture == null) job.Notes.Add("no imagery: " + (said ?? "the service gave none"));
            else if (!choice.Microtex) ImageryPatches.EnsureFlatDetail(ImageryTextures.TerrTexFolder(TerrainSession.RoutePath));
        }

        // ------------------------------------------------------------------ the change itself (window thread)

        static string Finish(TileJob job)
        {
            switch (job.Kind)
            {
                case TileJobKind.Download:
                case TileJobKind.Imagery: return Lay(job);
                case TileJobKind.Blend: return Blend(job);
                case TileJobKind.ClearImagery: return ClearImagery(job);
                default: return Remove(job);
            }
        }

        static string Lay(TileJob job)
        {
            if (job.TextureMade) TerrainViewer.EditorTextures.Enqueue(Path.GetFileNameWithoutExtension(job.Texture));
            var store = TerrainSession.Store;
            var undo = new MstsTerrainStore.Snapshot(store);
            bool heights = false, imagery = false;
            var wasOut = TileFileList.IsRemoved(job.X, job.Z);
            lock (TerrainSession.Lock)
            {
                if (job.Plan != null) heights = HeightImport.Apply(store, undo, job.Plan) > 0;
                var tile = store.Tile(job.X, job.Z);
                if (job.Texture != null && tile == null && job.Kind == TileJobKind.Imagery) return "no terrain tile; texture kept in TERRTEX only";   // as on the Map tab
                if (job.Texture != null && tile == null) job.Notes.Add("no terrain to lay the imagery on; it is kept in TERRTEX");
                else if (job.Texture != null)
                {
                    var same = string.Equals(ImageryPatches.CurrentImagery(tile), job.Texture, StringComparison.OrdinalIgnoreCase) && job.Imagery.KeepPainted;
                    if (same) ImageryPatches.FitDetail(undo, tile, job.Imagery.Microtex);
                    else ImageryPatches.Apply(undo, tile, job.Texture, !job.Imagery.KeepPainted, job.Imagery.Microtex);
                    imagery = true;
                }
            }
            var what = heights && imagery ? "heights and imagery" : heights ? "heights" : imagery ? "imagery" : null;
            if (what != null)
            {
                var back = wasOut && heights;
                if (back) TileFileList.SetRemoved(job.X, job.Z, false);
                if (TerrainSession.Done(undo, what + " of tile " + job.X + " " + job.Z))
                {
                    if (back) { EditHistory.Done(new TileBackAction(job.X, job.Z)); EditHistory.CombineLast(2, what + " of tile " + job.X + " " + job.Z); }
                }
                else if (job.TextureMade) TerrainSession.Refresh(new[] { (job.X, job.Z) });
            }
            if (heights) lock (Lock) DoneHeights[(job.X, job.Z)] = new DoneTile { Choice = job.Heights, Joined = job.Joined, Mark = MarkOf(job.X, job.Z) };
            else if (job.Kind == TileJobKind.Download) BlendRound(job.X, job.Z);
            var bare = heights ? 100.0 * job.Plan.Tiles[0].NoData / (job.Plan.Tiles[0].Count * (double)job.Plan.Tiles[0].Count) : 0;
            return what == null ? null : what + " laid" + (bare >= 0.5 ? ", " + bare.ToString("0") + " % of the heights kept (no data there)" : "");
        }

        static string Blend(TileJob job)
        {
            lock (Lock) if (!DoneHeights.TryGetValue((job.X, job.Z), out var done) || done.Mark != MarkOf(job.X, job.Z)) return null;
            if (job.Plan == null) return null;
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            lock (TerrainSession.Lock) HeightImport.Apply(TerrainSession.Store, undo, job.Plan);
            TerrainSession.Done(undo, "blend the edges of tile " + job.X + " " + job.Z);
            lock (Lock) DoneHeights[(job.X, job.Z)] = new DoneTile { Choice = job.Heights, Joined = job.Joined, Mark = MarkOf(job.X, job.Z) };
            return "edges blended to the tile that was left out";
        }

        static List<LeavingFile> Leaving(TileJob job, IEnumerable<string> files) =>
            files.Select(f => new LeavingFile { Path = f, TileX = job.X, TileZ = job.Z }).ToList();

        static string ClearImagery(TileJob job)
        {
            var store = TerrainSession.Store;
            var undo = new MstsTerrainStore.Snapshot(store);
            var patches = 0;
            lock (TerrainSession.Lock)
            {
                var tile = store.Tile(job.X, job.Z);
                if (tile != null)
                    patches = TileFiles.ClearPictures(store, undo, tile, () => ORE.Formats.NewRoute.GroundTextures(TerrainSession.RoutePath).FirstOrDefault(t => !TileFiles.IsAnyPicture(t)));
            }
            var files = Leaving(job, TileFiles.Pictures(TerrainSession.RoutePath, job.X, job.Z, false));
            var text = "clear imagery of tile " + job.X + " " + job.Z;
            var steps = 0;
            if (TerrainSession.Done(undo, text)) steps++;
            if (files.Count > 0) { Out(new LeavingAction(text, files, null)); steps++; }
            EditHistory.CombineLast(steps, text);
            return steps == 0 ? "no imagery to clear" : "imagery cleared; " + files.Count + (files.Count == 1 ? " picture file goes" : " picture files go") + " at the save";
        }

        static void Out<T>(T action) where T : IEditAction
        {
            action.Redo();
            EditHistory.Done(action);
        }

        static string Remove(TileJob job)
        {
            var store = TerrainSession.Store;
            var route = TerrainSession.RoutePath;
            TerrainTile tile;
            lock (TerrainSession.Lock) tile = store.Tile(job.X, job.Z);
            var files = TileFiles.Terrain(route, job.X, job.Z).Concat(TileFiles.Pictures(route, job.X, job.Z, true)).ToList();
            if (tile == null && files.Count == 0) return "nothing there to remove";
            var text = "remove tile " + job.X + " " + job.Z;
            Out(new LeavingAction(text, Leaving(job, files), (job.X, job.Z, tile)));
            lock (Lock) DoneHeights.Remove((job.X, job.Z));
            return "terrain and pictures taken out of the route; " + files.Count + (files.Count == 1 ? " file goes" : " files go") + " at the save, the .w stays";
        }

        /// <summary>Takes these tiles and files out of the route at once (Tile cleanup): one undo step until the save, which deletes the files for good.
        /// tiles = the ones whose terrain goes.</summary>
        public static void RemoveTiles(ICollection<(int X, int Z)> tiles, List<LeavingFile> files, string text)
        {
            foreach (var (x, z) in tiles) if (Of(x, z) is TileJob job) Drop(job);
            Out(new ManyLeaving(text, files, tiles.Select(t => (t.X, t.Z, TerrainSession.Store.Loaded(t.X, t.Z))).ToList()));
            lock (Lock) foreach (var (x, z) in tiles) DoneHeights.Remove((x, z));
        }

        sealed class ManyLeaving : IEditAction
        {
            readonly List<LeavingFile> files;
            /// <summary>Tile = as it was in memory, null when it had not been read.</summary>
            readonly List<(int X, int Z, TerrainTile Tile)> tiles;
            public string Description { get; }
            public ManyLeaving(string description, List<LeavingFile> files, List<(int, int, TerrainTile)> tiles) { Description = description; this.files = files; this.tiles = tiles; }

            public void Redo()
            {
                TileFileList.Add(files.Where(f => File.Exists(f.Path)));
                foreach (var t in tiles) TileFileList.SetRemoved(t.X, t.Z, true);
                lock (TerrainSession.Lock) foreach (var t in tiles) TerrainSession.Store.Remove(t.X, t.Z);
                After(tiles.Select(t => (t.X, t.Z)).ToList());
            }

            public void Undo()
            {
                TileFileList.TakeBack(files);
                // What a save has deleted can't come back.
                var lost = new HashSet<(int, int)>(files.Where(f => !f.IsPicture && !f.IsWorld && f.Gone && !File.Exists(f.Path)).Select(f => (f.TileX, f.TileZ)));
                var back = tiles.Where(t => !lost.Contains((t.X, t.Z))).ToList();
                foreach (var t in back) TileFileList.SetRemoved(t.X, t.Z, false);
                lock (TerrainSession.Lock)
                    foreach (var t in back)
                        if (t.Tile != null) TerrainSession.Store.AddNew(t.Tile); else TerrainSession.Store.LookAgain(t.X, t.Z);
                foreach (var f in files.Where(f => f.IsPicture && !f.Gone)) TerrainViewer.EditorTextures.Enqueue(Path.GetFileNameWithoutExtension(f.Path));
                After(back.Select(t => (t.X, t.Z)).ToList());
                var gone = files.Count(f => f.Gone && !File.Exists(f.Path));
                if (gone > 0) Tell(gone + (gone == 1 ? " file was" : " files were") + " deleted at the save and can't come back", true);
            }

            static void After(List<(int X, int Z)> changed)
            {
                TerrainSession.Edits++;
                // Only tiles near the camera have something to draw again; the others are read when they come into view.
                TerrainSession.RefreshGone(changed);
                TileJobs.Version++;
            }
        }

        /// <summary>Files on their way out of the route, and the terrain tile they belong to (null: only files).</summary>
        sealed class LeavingAction : IEditAction
        {
            readonly List<LeavingFile> files;
            readonly (int X, int Z, TerrainTile Tile)? tile;
            public string Description { get; }

            public LeavingAction(string description, List<LeavingFile> files, (int, int, TerrainTile)? tile) { Description = description; this.files = files; this.tile = tile; }

            public void Redo()
            {
                TileFileList.Add(files);
                if (tile is (int, int, TerrainTile) t)
                {
                    TileFileList.SetRemoved(t.X, t.Z, true);
                    lock (TerrainSession.Lock) TerrainSession.Store.Remove(t.X, t.Z);
                }
                After();
            }

            public void Undo()
            {
                var gone = TileFileList.TakeBack(files);
                if (tile is (int, int, TerrainTile) t)
                {
                    TileFileList.SetRemoved(t.X, t.Z, false);
                    if (t.Tile != null)
                        lock (TerrainSession.Lock)
                        {
                            // Its files were deleted by a save: the next save writes them again.
                            if (gone > 0) t.Tile.WriteWhole();
                            TerrainSession.Store.AddNew(t.Tile);
                        }
                }
                foreach (var f in files.Where(f => f.IsPicture)) TerrainViewer.EditorTextures.Enqueue(Path.GetFileNameWithoutExtension(f.Path));
                After();
                var lost = files.Count(f => f.IsPicture && f.Gone);
                if (lost > 0) Tell(lost + (lost == 1 ? " picture was" : " pictures were") + " deleted at the save and can't come back; download the imagery again", true);
            }

            void After()
            {
                TerrainSession.Edits++;
                TerrainSession.Refresh(tile is (int, int, TerrainTile) t ? new[] { (t.X, t.Z) } : files.Select(f => (f.TileX, f.TileZ)).Distinct().ToArray());
                TileJobs.Version++;
            }
        }

        /// <summary>Heights were laid on a tile that had been taken out: undo takes it out again.</summary>
        sealed class TileBackAction : IEditAction
        {
            readonly int x, z;
            public TileBackAction(int x, int z) { this.x = x; this.z = z; }
            public string Description => "tile " + x + " " + z + " back";
            public void Undo() { TileFileList.SetRemoved(x, z, true); TerrainSession.Refresh(new[] { (x, z) }); }
            public void Redo() => TileFileList.SetRemoved(x, z, false);
        }
    }
}
