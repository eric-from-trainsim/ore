// ORE - Other Route Editor
// File: Downloads/DownloadQueue.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 16:00 UTC  Created. User: the downloads of the plan view's queue go on in a separate program after ORE is closed.
//                         The waiting tiles of a route are kept in UserData\Downloads, one file per route. ORE writes it when it
//                         closes and takes it back when the route is opened; in between the download program (ORE-Downloads.exe)
//                         gets the files and marks the tiles. It never writes in the route.
//                         The program runs from a copy of its own in UserData\Downloads\Program, so ORE's files are not in use.
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. Overwrite: tiles from the Map tab may be made again (HeightSource is empty for them).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using ORE.Heights;
using ORE.Imagery;

namespace ORE.Downloads
{
    /// <summary>The settings a tile was queued with. Many tiles share them.</summary>
    public sealed class QueuedSettings
    {
        public string HeightSource;
        public List<DownloadKind> Downloads = new List<DownloadKind>();
        public double LidarMetres;
        public ImportOptions Options;

        /// <summary>The service without its key: that one is looked up in ImageryKeys.ini by the name.</summary>
        public string ServiceName, ServiceUrl;
        public int ServiceZoomOffset, ServiceSizeLimit, ServiceTrim;
        public int Size, Zoom;
        public ImageryFormat Format;
        public string CacheRoot;
        public bool KeepPainted, Microtex, Overwrite;

        public ImageryService Service()
        {
            var store = new ImageryServiceStore();
            store.Load();
            return new ImageryService
            {
                Name = ServiceName, Url = ServiceUrl, ZoomOffset = ServiceZoomOffset, SizeLimit = ServiceSizeLimit, Trim = ServiceTrim,
                Key = store.Services.FirstOrDefault(s => string.Equals(s.Name, ServiceName, StringComparison.OrdinalIgnoreCase))?.Key ?? "",
            };
        }
    }

    public sealed class QueuedTile
    {
        public int X, Z;
        /// <summary>The TileJobKind by name.</summary>
        public string Kind;
        /// <summary>Which of the queue's settings it has; -1 = needs none.</summary>
        public int Settings = -1;
        /// <summary>Its files are on the disk.</summary>
        public bool Fetched;
        public string Problem;

        [JsonIgnore] public bool ToFetch => Settings >= 0 && !Fetched;
    }

    /// <summary>A tile whose heights were laid before ORE closed: its neighbours in the queue have to meet it.</summary>
    public sealed class LaidTile
    {
        public int X, Z, Settings;
        public ulong Mark;
        public List<int[]> Joined = new List<int[]>();
    }

    /// <summary>The waiting tiles of one route.</summary>
    public sealed class QueuedRoute
    {
        public int Version = 1;
        public string RoutePath;
        public List<string> HeightFolders = new List<string>();
        public List<QueuedSettings> Settings = new List<QueuedSettings>();
        public List<QueuedTile> Tiles = new List<QueuedTile>();
        public List<LaidTile> Laid = new List<LaidTile>();
    }

    public static class DownloadQueue
    {
        public const string ProgramName = "ORE-Downloads.exe";
        const string DataArgument = "--data";

        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

        public static string Folder => Path.Combine(ProgramFolders.UserData, "Downloads");

        /// <summary>The route's queue file; the same however the path is written.</summary>
        public static string FileFor(string routePath)
        {
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(routePath));
            var hash = 14695981039346656037UL;
            foreach (var c in path.ToUpperInvariant()) hash = (hash ^ c) * 1099511628211UL;
            var name = string.Concat(Path.GetFileName(path).Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(Folder, name + "-" + hash.ToString("x16") + ".json");
        }

        // ------------------------------------------------------------------ files that say "in use" (gone with the program that holds them)

        static FileStream TryHold(string path)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Held while a tile of the route is worked on, by ORE or by the download program: never both. Null = the other one has it.</summary>
        public static IDisposable TryWork(string routePath) => TryHold(FileFor(routePath) + ".busy");

        /// <summary>Held by the download program as long as it runs.</summary>
        public static IDisposable TryRun() => TryHold(Path.Combine(Folder, "running.lock"));

        /// <summary>Reading and writing the queue files, one program at a time.</summary>
        static T Alone<T>(Func<T> work)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                using (var held = TryHold(Path.Combine(Folder, "queue.lock")))
                    if (held != null) return work();
                if (clock.ElapsedMilliseconds > 10000) throw new IOException(Folder + " can't be used: another program holds it, or it can't be written to");
                Thread.Sleep(30);
            }
        }

        static QueuedRoute Read(string file)
        {
            if (!File.Exists(file)) return null;
            var queue = JsonSerializer.Deserialize<QueuedRoute>(File.ReadAllText(file), Json);
            return queue?.Version == 1 ? queue : null;
        }

        static void Write(string file, QueuedRoute queue)
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(queue, Json));
            File.Move(file + ".tmp", file, true);
        }

        // ------------------------------------------------------------------ ORE's side

        /// <summary>Keeps the waiting tiles. Tiles of an earlier list that was not taken back stay, unless they are in this one.</summary>
        public static void Save(QueuedRoute queue)
        {
            var file = FileFor(queue.RoutePath);
            Alone(() =>
            {
                QueuedRoute earlier = null;
                try { earlier = Read(file); } catch (JsonException) { }
                if (earlier != null)
                {
                    var first = queue.Settings.Count;
                    queue.Settings.AddRange(earlier.Settings);
                    foreach (var tile in earlier.Tiles.Where(t => !queue.Tiles.Any(q => q.X == t.X && q.Z == t.Z)))
                    {
                        if (tile.Settings >= 0) tile.Settings += first;
                        queue.Tiles.Add(tile);
                    }
                }
                Write(file, queue);
                return true;
            });
        }

        /// <summary>The route's list, or null. The file is gone afterwards: the download program leaves the route alone when it sees that.</summary>
        public static QueuedRoute Take(string routePath)
        {
            var file = FileFor(routePath);
            if (!File.Exists(file)) return null;
            return Alone(() =>
            {
                QueuedRoute queue;
                try { queue = Read(file); }
                catch (JsonException error)
                {
                    OreLog.Write("Tile jobs: the list " + file + " can't be read: " + error.Message);
                    File.Move(file, file + ".bad", true);
                    return null;
                }
                File.Delete(file);
                return queue;
            });
        }

        static readonly string[] ProgramFiles = { "ORE.dll", "ORE.runtimeconfig.json", "ORE.defaults.ini", "Orts.Common.dll", "BitMiracle.LibTiff.NET.dll", "laszip.net.dll", Path.Combine("Resources", "OpenRailEditor.ico") };

        /// <summary>Starts the download program from its own copy; when it runs already it is asked to show itself. Returns what went wrong, or null.</summary>
        public static string Start()
        {
            try
            {
                using (var free = TryRun())
                    if (free == null) { File.WriteAllText(ShowFile, ""); return null; }
                var place = Path.Combine(Folder, "Program");
                CopyIfOther(Path.Combine(ProgramFolders.Root, ProgramName), Path.Combine(place, ProgramName));
                foreach (var name in ProgramFiles) CopyIfOther(Path.Combine(ProgramFolders.Libraries, name), Path.Combine(place, ProgramFolders.LibrariesName, name));
                var start = new ProcessStartInfo(Path.Combine(place, ProgramName)) { UseShellExecute = false, WorkingDirectory = place };
                start.ArgumentList.Add(DataArgument);
                start.ArgumentList.Add(ProgramFolders.UserData);
                using (Process.Start(start)) { }
                return null;
            }
            catch (Exception error)
            {
                OreLog.Write("The download program did not start: " + error);
                return error.Message;
            }
        }

        static void CopyIfOther(string from, string to)
        {
            var source = new FileInfo(from);
            var there = new FileInfo(to);
            if (there.Exists && there.Length == source.Length && there.LastWriteTimeUtc == source.LastWriteTimeUtc) return;
            Directory.CreateDirectory(there.DirectoryName);
            File.Copy(from, to, true);
        }

        // ------------------------------------------------------------------ the download program's side

        /// <summary>Written to ask the running program to show its window.</summary>
        public static string ShowFile => Path.Combine(Folder, "show");

        /// <summary>The user data folder from the command line, or null when the program was started by hand.</summary>
        public static string DataFrom(string[] args)
        {
            var at = Array.FindIndex(args, a => string.Equals(a, DataArgument, StringComparison.OrdinalIgnoreCase));
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        /// <summary>All lists as they are now.</summary>
        public static List<QueuedRoute> All()
        {
            if (!Directory.Exists(Folder)) return new List<QueuedRoute>();
            return Alone(() =>
            {
                var list = new List<QueuedRoute>();
                foreach (var file in Directory.GetFiles(Folder, "*.json"))
                    try { if (Read(file) is QueuedRoute queue) list.Add(queue); }
                    catch (JsonException) { }
                return list;
            });
        }

        /// <summary>False when ORE has taken the route's list back.</summary>
        public static bool Waiting(string routePath) => File.Exists(FileFor(routePath));

        /// <summary>Writes down how a tile went, if the list is still there.</summary>
        public static void Mark(string routePath, int x, int z, bool fetched, string problem)
        {
            var file = FileFor(routePath);
            Alone(() =>
            {
                var queue = Read(file);
                var tile = queue?.Tiles.FirstOrDefault(t => t.X == x && t.Z == z);
                if (tile == null) return false;
                tile.Fetched = fetched;
                tile.Problem = problem;
                Write(file, queue);
                return true;
            });
        }
    }
}
