// ORE - Other Route Editor
// File: Formats/Core/BackupStore.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:16 UTC  Created (user 2026-12-23: optional backup folder for all .bak files, clean up of old backups).
//                         Every backup ORE makes goes through Copy(): beside the file, or in Settings > Cleanup >
//                         Backup folder under the file's own path (C:\Routes\X\WORLD\a.w -> <folder>\C\Routes\X\WORLD\).
//                         Relocate() moves a route's earlier backups there, Old() and Delete() clear old ones.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ORE.Formats
{
    /// <summary>Settings > Cleanup > Backup cleanup date: empty, 0, a number of days or a date.</summary>
    public readonly struct CleanupAge
    {
        public enum Kinds
        {
            /// <summary>Empty: ask about backups older than 30 days.</summary>
            Offer,
            /// <summary>0: never delete and never ask.</summary>
            Never,
            /// <summary>Delete backups made before Before without asking.</summary>
            Delete,
        }

        public const int OfferDays = 30;
        public readonly Kinds Kind;
        public readonly DateTime Before;

        CleanupAge(Kinds kind, DateTime before) { Kind = kind; Before = before; }

        /// <summary>False with an error text when it is not empty, a number of days or a date yyyy-mm-dd.</summary>
        public static bool TryParse(string text, DateTime now, out CleanupAge age, out string error)
        {
            text = (text ?? "").Trim();
            error = null;
            age = new CleanupAge(Kinds.Offer, now.AddDays(-OfferDays));
            if (text.Length == 0) return true;
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= 36500)
            {
                age = days == 0 ? new CleanupAge(Kinds.Never, DateTime.MinValue) : new CleanupAge(Kinds.Delete, now.AddDays(-days));
                return true;
            }
            if (DateTime.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                age = new CleanupAge(Kinds.Delete, date);
                return true;
            }
            error = "must be a date such as 2026-11-30, a number of days, or empty";
            return false;
        }
    }

    /// <summary>Where backups are kept, moving them there, and deleting old ones.</summary>
    public static class BackupStore
    {
        /// <summary>The backup folder now (empty = backups stay beside their files).</summary>
        public static Func<string> Folder = () => EditorSettings.Current.GetString("backupFolder", "");

        /// <summary>The place in the backup folder for a file or folder path; the path itself when no folder is set.</summary>
        public static string PlaceFor(string path)
        {
            var folder = (Folder() ?? "").Trim();
            if (folder.Length == 0) return path;
            // A relative folder would end up wherever ORE was started from.
            if (!Path.IsPathFullyQualified(folder)) return path;
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            var drive = string.Join("_", root.Split(new[] { '\\', '/', ':', '?', '.' }, StringSplitOptions.RemoveEmptyEntries));
            return Path.Combine(folder, drive, full.Substring(root.Length));
        }

        /// <summary>Copy a file to its backup. beside = the backup's path next to the file. When the backup folder can't be written
        /// (drive not connected, full) the copy goes beside the file, so a save is never without its backup. A backup that is
        /// there already (a second save in the same minute) is kept: it is the older one.</summary>
        public static (string Backup, bool Made) Copy(string path, string beside)
        {
            RouteAccess.Demand(path);
            var result = Make(path, beside);
            if (DebugLog.On) DebugLog.Write("file", (result.Made ? "backup " : "backup kept from this minute ") + result.Backup);
            return result;
        }

        static (string Backup, bool Made) Make(string path, string beside)
        {
            var place = PlaceFor(beside);
            if (File.Exists(place)) return (place, false);
            if (File.Exists(beside)) return (beside, false);
            if (!string.Equals(place, beside, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    CopyWhole(path, place);
                    return (place, true);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException)
                {
                    Trace.TraceWarning("ORE backup folder can't be used, the backup is kept beside the file: {0}", error.Message);
                }
            }
            File.Copy(path, beside);
            return (beside, true);
        }

        /// <summary>Where the backup with this path beside the file is now (in the backup folder or beside the file).</summary>
        public static string Locate(string beside)
        {
            var place = PlaceFor(beside);
            return File.Exists(place) ? place : beside;
        }

        /// <summary>Copy through a temporary name, so a copy that was cut off never looks like a backup.</summary>
        static void CopyWhole(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            var part = to + ".part";
            try
            {
                File.Copy(from, part, true);
                if (new FileInfo(part).Length != new FileInfo(from).Length) throw new IOException("The copy of " + from + " is not complete.");
                File.Move(part, to);
            }
            catch
            {
                try { File.Delete(part); } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>Move the route's backups that lie beside their files into the backup folder. Nothing happens when none is set.
        /// Returns how many moved, their size, and what went wrong.</summary>
        public static (int Moved, long Bytes, List<string> Problems) Relocate(string routePath)
        {
            var problems = new List<string>();
            var moved = 0;
            long bytes = 0;
            if (string.Equals(PlaceFor(routePath), routePath, StringComparison.OrdinalIgnoreCase)) return (0, 0, problems);
            foreach (var entry in RouteBackups.List(routePath).Where(e => !e.InBackupFolder))
            {
                try
                {
                    var place = PlaceFor(entry.BackupPath);
                    if (File.Exists(place)) continue; // two with the same time: both stay
                    CopyWhole(entry.BackupPath, place);
                    DeleteFile(entry.BackupPath);
                    moved++;
                    bytes += entry.Size;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    problems.Add(Path.GetFileName(entry.BackupPath) + ": " + error.Message);
                    if (problems.Count >= 10) break; // the folder is not there or full
                }
            }
            return (moved, bytes, problems);
        }

        /// <summary>The backups made before a time, without the newest backup of each file: that one is always kept.</summary>
        public static List<RouteBackups.Entry> Old(IEnumerable<RouteBackups.Entry> all, DateTime before) =>
            all.GroupBy(e => e.OriginalPath, StringComparer.OrdinalIgnoreCase).SelectMany(g => g.OrderByDescending(e => e.Time).Skip(1)).Where(e => e.Time < before).ToList();

        public static (int Deleted, long Bytes, List<string> Problems) Delete(IEnumerable<RouteBackups.Entry> entries)
        {
            var problems = new List<string>();
            var deleted = 0;
            long bytes = 0;
            foreach (var entry in entries)
            {
                try
                {
                    DeleteFile(entry.BackupPath);
                    deleted++;
                    bytes += entry.Size;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    problems.Add(Path.GetFileName(entry.BackupPath) + ": " + error.Message);
                }
            }
            return (deleted, bytes, problems);
        }

        static void DeleteFile(string path)
        {
            RouteAccess.Demand(path);
            // A backup of a read-only file is read-only too.
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }

        public static string SizeText(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }
}
