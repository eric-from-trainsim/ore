// ORE - Other Route Editor
// File: Formats/Core/RouteLock.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 21:59 UTC  Created (user 2026-12-28: an editing lock for routes on a shared drive; who comes later opens read-only,
//                         and a lock left behind by a crash can be taken over).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ORE.Formats
{
    /// <summary>What a lock file says: who edits the route, on which computer, since when, and when that ORE last wrote it.</summary>
    public sealed class RouteLockInfo
    {
        public string Id = Guid.NewGuid().ToString("N"), User = "", Computer = "";
        public int Process;
        public long ProcessStart;
        public DateTime Since = DateTime.UtcNow, Seen = DateTime.UtcNow;
        /// <summary>The locks this one was taken over from.</summary>
        public List<string> Took = new List<string>();

        public string Who => (User.Length > 0 ? User : "Somebody") + (Computer.Length > 0 ? " on " + Computer : "");

        const string Times = "yyyy-MM-dd HH:mm:ss";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string Line(string text) => (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

        public string ToText() => "# ORE has this route open for editing. ORE deletes this file when the route is closed.\r\n"
            + "Id=" + Id + "\r\nUser=" + Line(User) + "\r\nComputer=" + Line(Computer) + "\r\nProcess=" + Process.ToString(Inv) + "\r\nProcessStart=" + ProcessStart.ToString(Inv)
            + "\r\nSince=" + Since.ToString(Times, Inv) + "\r\nSeen=" + Seen.ToString(Times, Inv) + "\r\nTook=" + string.Join(",", Took) + "\r\n";

        /// <summary>Null when the text is not a whole lock (Took is its last line).</summary>
        public static RouteLockInfo Parse(string text)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in (text ?? "").Split('\n'))
            {
                var equals = line.IndexOf('=');
                if (equals > 0 && !line.StartsWith("#")) values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            string Get(string key) => values.TryGetValue(key, out var v) ? v : "";
            DateTime Time(string key) => DateTime.TryParseExact(Get(key), Times, Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : DateTime.MinValue;
            if (Get("Id").Length == 0 || !values.ContainsKey("Took")) return null;
            int.TryParse(Get("Process"), NumberStyles.Integer, Inv, out var process);
            long.TryParse(Get("ProcessStart"), NumberStyles.Integer, Inv, out var start);
            return new RouteLockInfo
            {
                Id = Get("Id"), User = Get("User"), Computer = Get("Computer"), Process = process, ProcessStart = start, Since = Time("Since"), Seen = Time("Seen"),
                Took = Get("Took").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
            };
        }
    }

    /// <summary>
    /// ORE-editing.lock in the route folder. The first ORE that opens a route for editing writes it; an ORE that finds the lock of
    /// another one opens read-only or takes it over. A sync service (Dropbox, OneDrive, Google Drive) brings the file to the other
    /// computers with a delay, so two can start at once: every file whose name starts with ORE-editing is read (the services put a second
    /// version beside the first), and both sides come to the same answer about who keeps the lock (Beats).
    /// </summary>
    public static class RouteLock
    {
        public const string FileName = "ORE-editing.lock";
        const string Pattern = "ORE-editing*.lock";

        /// <summary>Settings (replaced in tests).</summary>
        public static Func<bool> Wanted = () => EditorSettings.Current.GetBool("editingLock", true);
        public static Func<string> UserName = () => { var name = EditorSettings.Current.GetString("editorName", "").Trim(); return name.Length > 0 ? name : Environment.UserName; };
        public static Func<string> ComputerName = () => Environment.MachineName;
        public static Action<string> Log = text => { };

        /// <summary>How often the lock is looked at and how often it is written again as a sign of life.</summary>
        public static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(15), SignEvery = TimeSpan.FromMinutes(5);
        /// <summary>Without a sign of life for this long the lock is probably left over.</summary>
        public static readonly TimeSpan OldAfter = TimeSpan.FromMinutes(15);

        static readonly object Sync = new object();
        static string Route;
        static RouteLockInfo Mine;
        static Timer Watch;
        static bool FreeTold, FailureTold;
        static string News;
        static volatile bool blocked;

        /// <summary>Another ORE has the route: nothing is written to it from here.</summary>
        public static bool Blocked => blocked;
        /// <summary>True when this ORE had the lock and lost it while the route was open.</summary>
        public static bool Lost { get; private set; }
        /// <summary>Who has the route (null = not known).</summary>
        public static RouteLockInfo Holder { get; private set; }
        public static bool Held { get { lock (Sync) return Mine != null; } }

        /// <summary>Something to tell the user since the last call, or null.</summary>
        public static string TakeNews() => Interlocked.Exchange(ref News, null);

        static string PathIn(string route) => Path.Combine(route, FileName);

        // ------------------------------------------------------------------ reading

        /// <summary>All lock files of a route; null when the folder can't be read just now.</summary>
        static List<(string Path, RouteLockInfo Lock)> ReadAll(string route)
        {
            try
            {
                if (!Directory.Exists(route)) return null;
                var result = new List<(string, RouteLockInfo)>();
                foreach (var path in Directory.GetFiles(route, Pattern, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }))
                {
                    RouteLockInfo found = null;
                    // Half a file can be there while the sync service or the other ORE writes it.
                    for (var i = 0; i < 4 && found == null; i++)
                    {
                        if (i > 0) Thread.Sleep(100);
                        try
                        {
                            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var reader = new StreamReader(stream, Encoding.UTF8))
                                found = RouteLockInfo.Parse(reader.ReadToEnd());
                        }
                        catch (FileNotFoundException) { break; }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                    }
                    if (found == null && !File.Exists(path)) continue;
                    result.Add((path, found ?? new RouteLockInfo { Id = "", Since = File.GetLastWriteTimeUtc(path), Seen = File.GetLastWriteTimeUtc(path) }));
                }
                return result;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
        }

        /// <summary>The lock was written on this computer by an ORE that no longer runs (it crashed or was stopped).</summary>
        static bool Dead(RouteLockInfo info)
        {
            if (info.Process == 0 || !string.Equals(info.Computer, ComputerName(), StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using (var process = Process.GetProcessById(info.Process))
                    return Math.Abs(process.StartTime.ToUniversalTime().Ticks - info.ProcessStart) > TimeSpan.TicksPerSecond * 5;
            }
            catch (ArgumentException) { return true; }
            catch (Exception) { return false; } // another user's program: it runs, more can't be seen
        }

        /// <summary>Who edits the route now, apart from this ORE; null = nobody.</summary>
        public static RouteLockInfo Look(string route)
        {
            lock (Sync)
                return ReadAll(route)?.Select(f => f.Lock).Where(l => l.Id != Mine?.Id && !Dead(l)).OrderByDescending(l => l.Seen).FirstOrDefault();
        }

        /// <summary>Of two locks, which one keeps the route: one that was taken over from the other, else the older one. The same on every computer.</summary>
        public static bool Beats(RouteLockInfo a, RouteLockInfo b)
        {
            if (a.Took.Contains(b.Id)) return true;
            if (b.Took.Contains(a.Id)) return false;
            return a.Since != b.Since ? a.Since < b.Since : string.CompareOrdinal(a.Id, b.Id) < 0;
        }

        // ------------------------------------------------------------------ taking and giving back

        /// <summary>Lock the route for this ORE. over = also when another one has it. False = another one has it (Holder).
        /// A folder that can't be written has no lock: the route opens, and saving there fails anyway.</summary>
        public static bool Take(string route, bool over)
        {
            route = Path.GetFullPath(route).TrimEnd('\\', '/');
            lock (Sync)
            {
                var there = ReadAll(route) ?? new List<(string Path, RouteLockInfo Lock)>();
                var others = there.Where(f => f.Lock.Id != Mine?.Id && !Dead(f.Lock)).ToList();
                if (others.Count > 0 && !over) { StayOut(route, others.OrderByDescending(f => f.Lock.Seen).First().Lock); return false; }
                Route = route;
                using (var self = Process.GetCurrentProcess())
                    Mine = new RouteLockInfo { User = UserName(), Computer = ComputerName(), Process = self.Id, ProcessStart = self.StartTime.ToUniversalTime().Ticks };
                Mine.Took = there.SelectMany(f => new[] { f.Lock.Id }.Concat(f.Lock.Took)).Where(id => id.Length > 0 && id != Mine.Id).Distinct().Take(50).ToList();
                foreach (var f in there) if (over || Dead(f.Lock)) Remove(f.Path);
                try { Write(over ? FileMode.Create : FileMode.CreateNew); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    // On a network drive another ORE can be first in this very moment.
                    var first = ReadAll(route)?.Select(f => f.Lock).FirstOrDefault(l => l.Id != Mine.Id && !Dead(l));
                    if (first != null && !over) { StayOut(route, first); return false; }
                    Mine = null;
                    if (!FailureTold) Log("Editing lock not written: " + error.Message);
                    FailureTold = true;
                }
                if (Mine != null) Log("Editing lock " + (over && others.Count > 0 ? "taken over from " + others[0].Lock.Who : "written"));
                Holder = null; Lost = false; FreeTold = false; blocked = false;
                StartWatch();
                return true;
            }
        }

        /// <summary>Another ORE has the route and keeps it: this one is read-only, and says so when the route becomes free.</summary>
        public static void StayOut(string route, RouteLockInfo holder)
        {
            lock (Sync)
            {
                Route = Path.GetFullPath(route).TrimEnd('\\', '/');
                Mine = null; Holder = holder; FreeTold = false; blocked = true;
                Log("Editing lock: read-only, " + holder.Who + " has the route");
                StartWatch();
            }
        }

        /// <summary>The route is closed: the lock goes, unless another ORE has it by now.</summary>
        public static void Release()
        {
            lock (Sync)
            {
                Watch?.Dispose(); Watch = null;
                if (Mine != null)
                    foreach (var f in ReadAll(Route) ?? new List<(string Path, RouteLockInfo Lock)>())
                        if (f.Lock.Id == Mine.Id) Remove(f.Path);
                Mine = null; Route = null; Holder = null; Lost = false; blocked = false; FailureTold = false; News = null;
            }
        }

        static void StartWatch()
        {
            Watch ??= new Timer(state => { try { Check(); } catch (Exception error) { Log("Editing lock not checked: " + error.Message); } }, null, LookEvery, LookEvery);
        }

        static void Remove(string path)
        {
            try { File.Delete(path); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log("Editing lock: " + Path.GetFileName(path) + " not deleted: " + error.Message); }
        }

        static void Write(FileMode mode)
        {
            Mine.Seen = DateTime.UtcNow;
            var bytes = new UTF8Encoding(false).GetBytes(Mine.ToText());
            using (var stream = new FileStream(PathIn(Route), mode, FileAccess.Write, FileShare.Read))
                stream.Write(bytes, 0, bytes.Length);
        }

        /// <summary>Is the lock still this one's? Every 15 seconds, and before each save. Also writes the sign of life.</summary>
        public static void Check()
        {
            lock (Sync)
            {
                if (Route == null) return;
                var all = ReadAll(Route);
                if (all == null) return; // drive not there just now
                var others = all.Where(f => f.Lock.Id != Mine?.Id && !Dead(f.Lock)).ToList();
                if (blocked)
                {
                    var now = others.OrderByDescending(f => f.Lock.Seen).FirstOrDefault().Lock;
                    if (now != null) { Holder = now; FreeTold = false; return; }
                    if (FreeTold) return;
                    FreeTold = true;
                    News = (Holder?.Who ?? "The other editor") + " has closed the route. File > Reopen opens it for editing.";
                    Holder = null;
                    Log("Editing lock: the route is free again");
                    return;
                }
                if (Mine == null) return;
                var rival = others.Select(f => f.Lock).FirstOrDefault(l => l.Id.Length > 0 && Beats(l, Mine));
                var main = all.Any(f => f.Lock.Id == Mine.Id && string.Equals(Path.GetFileName(f.Path), FileName, StringComparison.OrdinalIgnoreCase));
                // No lock at all: somebody took it and has closed the route again, or deleted the file. Files may have changed.
                if (rival != null || !main && others.Count == 0)
                {
                    // The winner's lock takes the place of this one. Deleting the file could reach the other computer as "no lock".
                    if (rival != null)
                        foreach (var f in all.Where(f => f.Lock.Id == Mine.Id))
                            if (!string.Equals(Path.GetFileName(f.Path), FileName, StringComparison.OrdinalIgnoreCase)) Remove(f.Path);
                            else
                                try { File.WriteAllText(f.Path, rival.ToText(), new UTF8Encoding(false)); }
                                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log("Editing lock: " + error.Message); }
                    Mine = null; Holder = rival; Lost = true; blocked = true; FreeTold = rival == null;
                    News = (rival != null ? rival.Who + " is editing this route now." : "The editing lock of this route was removed from outside ORE.")
                        + " This window is read-only. With unsaved changes, Save offers to take the route back.";
                    Log("Editing lock lost: " + (rival != null ? rival.Who : "the file is gone"));
                    return;
                }
                foreach (var f in others.Where(f => f.Lock.Id.Length > 0 && !string.Equals(Path.GetFileName(f.Path), FileName, StringComparison.OrdinalIgnoreCase))) Remove(f.Path);
                if (main && DateTime.UtcNow - Mine.Seen < SignEvery) return;
                try { Write(FileMode.Create); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log("Editing lock: no sign of life written: " + error.Message); }
            }
        }

        // ------------------------------------------------------------------ words

        /// <summary>"3 minutes ago" for a UTC time.</summary>
        public static string Ago(DateTime utc)
        {
            var minutes = (int)Math.Max(0, (DateTime.UtcNow - utc).TotalMinutes);
            return minutes < 1 ? "less than a minute ago" : minutes == 1 ? "1 minute ago" : minutes < 120 ? minutes + " minutes ago"
                : minutes < 2880 ? minutes / 60 + " hours ago" : minutes / 1440 + " days ago";
        }

        /// <summary>The question when a route is opened that another ORE has.</summary>
        public static string Describe(RouteLockInfo holder)
        {
            var here = string.Equals(holder.Computer, ComputerName(), StringComparison.OrdinalIgnoreCase);
            var old = DateTime.UtcNow - holder.Seen > OldAfter;
            return (here ? "This route is already open for editing in another ORE window on this computer." : holder.Who + " has this route open for editing.")
                + "\n\nOpened " + holder.Since.ToLocalTime().ToString("g") + ", last sign of life " + Ago(holder.Seen) + "."
                + (here ? "" : old
                    ? "\n\nORE writes a sign of life every " + (int)SignEvery.TotalMinutes + " minutes. The lock was probably left behind by a crash, or that computer is asleep or offline."
                    : "\n\nTake over only when you know that nobody is working there: two people saving the same route overwrite each other's work.");
        }
    }
}
