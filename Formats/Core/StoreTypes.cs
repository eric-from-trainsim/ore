// ORE - Other Route Editor
// File: Formats/Core/StoreTypes.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 19:08 UTC  Created (P1 storage layer). The format-neutral side of ORE.Formats: StoreResult (what a save
//                         did), the track network store interface (ITrackNetworkStore) and the loaded set it works on
//                         (TrackNetworkSet: track and road database models). The editor only talks to these; the
//                         MSTS files (.tdb/.rdb/.tit/.rit) are one store (MstsTrackNetworkStore). A later store
//                         (SQLite, JSON, a future Open Rails format) implements the same interface, and
//                         StoreConverter copies a route network from any store to any other and checks the result.
//                         Shared file rules for every store: RouteFileRules (backup name, write through a temp file).
//   2026-12-17 21:22 UTC  TrackNetworkSet.ApprovedJoins / JoinsDirty: approved near-miss joins travel with the network.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ORE.TrackDb;

namespace ORE.Formats
{
    /// <summary>What one save did. Every store returns this, whatever it writes.</summary>
    public sealed class StoreResult
    {
        /// <summary>Files (or tables) written.</summary>
        public int FilesWritten;
        /// <summary>Objects written (world store).</summary>
        public int ObjectsSaved;
        /// <summary>Backup copies made before writing.</summary>
        public readonly List<string> Backups = new List<string>();
        /// <summary>Anything not written, one line each.</summary>
        public readonly List<string> Problems = new List<string>();
        /// <summary>Tiles whose files were written (world and sound stores; the 3D view reloads them).</summary>
        public readonly List<(int TileX, int TileZ)> Tiles = new List<(int, int)>();
        public bool Ok => Problems.Count == 0;
    }

    /// <summary>The track and road databases as loaded from one store. The editor works on Tdb and Rdb only.</summary>
    public abstract class TrackNetworkSet
    {
        /// <summary>Track database (null when the route has none).</summary>
        public TdbModel Tdb { get; protected set; }
        /// <summary>Road database (null when the route has none).</summary>
        public TdbModel Rdb { get; protected set; }
        /// <summary>Problems met while loading (one line each).</summary>
        public readonly List<string> Problems = new List<string>();
        /// <summary>The store this set came from.</summary>
        public abstract ITrackNetworkStore Store { get; }
        /// <summary>The route folder it was loaded from.</summary>
        public string RoutePath { get; protected set; }
        /// <summary>Near-miss joins the user approved as is (TdbBuilder join keys); kept by the store with the network.</summary>
        public HashSet<string> ApprovedJoins = new HashSet<string>();
        /// <summary>ApprovedJoins changed since load / save.</summary>
        public bool JoinsDirty;

        /// <summary>A separate item table kept beside a database (MSTS .tit / .rit) for the consistency check, or null
        /// when the store keeps none.</summary>
        public abstract StfDocument SeparateItemTable(bool road);

        /// <summary>The whole state, for undo of rebuilds and fixes.</summary>
        public abstract object CaptureState();
        /// <summary>Put back a state from CaptureState (replaces Tdb / Rdb).</summary>
        public abstract void RestoreState(object state);
    }

    /// <summary>Where a route's track and road network is kept.</summary>
    public interface ITrackNetworkStore
    {
        /// <summary>Short name for logs and reports ("MSTS files").</summary>
        string Name { get; }
        /// <summary>True when the route folder has this store's data.</summary>
        bool Exists(string routePath);
        TrackNetworkSet Load(string routePath);
        /// <summary>Write what changed back where it was loaded from, with backups.</summary>
        StoreResult Save(TrackNetworkSet set);
        /// <summary>Write the whole set into another folder (no backups; used by StoreConverter).</summary>
        StoreResult SaveCopy(TrackNetworkSet set, string targetFolder);
    }

    /// <summary>File rules shared by every file-based store.</summary>
    public static class RouteFileRules
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Time stamp for backup names: local time of the save, YYYYMMDD-HHMM.</summary>
        public static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);

        /// <summary>The backup name of a file: "&lt;file&gt;.YYYYMMDD-HHMM.bak" beside it (BackupStore puts it in the backup folder when one is set).</summary>
        public static string BackupName(string path, string stamp) => path + "." + stamp + ".bak";

        /// <summary>Copy path to its backup; several saves in the same minute keep the first copy.
        /// Returns the backup path, and whether a copy was made now.</summary>
        public static (string Backup, bool Made) Backup(string path, string stamp)
        {
            return BackupStore.Copy(path, BackupName(path, stamp));
        }

        /// <summary>Write through a temporary file, so a failed write never leaves half a file.</summary>
        public static void WriteReplacing(string path, byte[] bytes, string tempSuffix = ".oretmp")
        {
            if (DebugLog.On) DebugLog.Write("file", "write " + path + ", " + bytes.Length + " bytes");
            RouteAccess.Demand(path);
            var temp = path + tempSuffix;
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
    }
}
