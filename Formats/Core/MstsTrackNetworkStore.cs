// ORE - Other Route Editor
// File: Formats/Core/MstsTrackNetworkStore.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 19:08 UTC  Created (P1 storage layer). The MSTS file store of the track network: the route's .tdb, .rdb,
//                         .tit and .rit, read losslessly with StfDocument (TrackDatabaseFiles) into TdbModel. Save
//                         writes only the databases that changed, in the MSTS layout, with their item tables
//                         (.tit/.rit) rebuilt from the database, each original backed up first as
//                         <file>.YYYYMMDD-HHMM.bak. The code is moved unchanged from TdbSession (load, save, undo
//                         snapshots), so the files written are byte-for-byte the same as the P1 build's.
//   2026-12-17 21:22 UTC  Approved near-miss joins kept in <route>\ORE-approved-joins.txt (read on load, written on save with a .bak,
//                         part of the undo snapshot).
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORE.TrackDb;

namespace ORE.Formats
{
    public sealed class MstsTrackNetworkStore : ITrackNetworkStore
    {
        public string Name => "MSTS files (.tdb/.rdb/.tit/.rit)";

        public bool Exists(string routePath) => TrackDatabaseFiles.FindFiles(routePath).Any(p => string.Equals(Path.GetExtension(p), ".tdb", StringComparison.OrdinalIgnoreCase));

        public TrackNetworkSet Load(string routePath) => new MstsSet(this, routePath);

        /// <summary>ORE's list of approved near-miss joins, one join key per line, in the route folder.</summary>
        public const string JoinsFileName = "ORE-approved-joins.txt";

        public StoreResult Save(TrackNetworkSet set)
        {
            var result = new StoreResult();
            var mine = (MstsSet)set;
            if (mine.JoinsDirty)
                SaveJoins(mine, result);
            if (!(mine.Tdb?.Dirty ?? false) && !(mine.Rdb?.Dirty ?? false))
                return result;
            var paths = new List<string>();
            mine.Prepare(mine.Tdb, mine.TdbPath, mine.TitPath, paths);
            mine.Prepare(mine.Rdb, mine.RdbPath, mine.RitPath, paths);
            var stamp = RouteFileRules.Stamp();
            var problems = mine.Files.Save(paths, canonical: true);
            foreach (var path in paths)
            {
                var backup = BackupStore.Locate(RouteFileRules.BackupName(path, stamp));
                if (File.Exists(backup)) result.Backups.Add(backup);
            }
            result.Problems.AddRange(problems);
            result.FilesWritten += paths.Count - problems.Count;
            if (result.Problems.Count == 0)
            {
                if (mine.Tdb != null) mine.Tdb.Dirty = false;
                if (mine.Rdb != null) mine.Rdb.Dirty = false;
            }
            return result;
        }

        static void SaveJoins(MstsSet set, StoreResult result)
        {
            var path = Path.Combine(set.RoutePath, JoinsFileName);
            try
            {
                if (File.Exists(path))
                {
                    var (backup, made) = RouteFileRules.Backup(path, RouteFileRules.Stamp());
                    if (made) result.Backups.Add(backup);
                }
                var text = "# ORE (Other Route Editor): track ends joined as is although out of line (approved in a rebuild report).\r\n"
                    + "# One join per line: tileX tileZ UiD end|tileX tileZ UiD end\r\n"
                    + string.Concat(set.ApprovedJoins.OrderBy(k => k, StringComparer.Ordinal).Select(k => k + "\r\n"));
                RouteFileRules.WriteReplacing(path, new System.Text.UTF8Encoding(false).GetBytes(text));
                set.JoinsDirty = false;
                result.FilesWritten++;
            }
            catch (Exception error)
            {
                result.Problems.Add(JoinsFileName + ": " + error.Message);
            }
        }

        public StoreResult SaveCopy(TrackNetworkSet set, string targetFolder)
        {
            var result = new StoreResult();
            var mine = (MstsSet)set;
            Directory.CreateDirectory(targetFolder);
            var paths = new List<string>();
            mine.Prepare(mine.Tdb, mine.TdbPath, mine.TitPath, paths, force: true);
            mine.Prepare(mine.Rdb, mine.RdbPath, mine.RitPath, paths, force: true);
            foreach (var pair in mine.Files.Files)
            {
                try
                {
                    var text = paths.Contains(pair.Key) ? pair.Value.ToCanonicalText() : pair.Value.ToText();
                    RouteFileRules.WriteReplacing(Path.Combine(targetFolder, Path.GetFileName(pair.Key)), pair.Value.Encode(text));
                    result.FilesWritten++;
                }
                catch (Exception error)
                {
                    result.Problems.Add(Path.GetFileName(pair.Key) + ": " + error.Message);
                }
            }
            return result;
        }

        sealed class MstsSet : TrackNetworkSet
        {
            readonly MstsTrackNetworkStore Owner;
            public readonly TrackDatabaseFiles Files;
            public readonly string TdbPath, RdbPath, TitPath, RitPath;

            public override ITrackNetworkStore Store => Owner;

            public MstsSet(MstsTrackNetworkStore owner, string routePath)
            {
                Owner = owner;
                RoutePath = routePath;
                Files = TrackDatabaseFiles.Load(routePath);
                Problems.AddRange(Files.Problems);
                string Find(string ext) => Files.Files.Keys.FirstOrDefault(k => string.Equals(Path.GetExtension(k), ext, StringComparison.OrdinalIgnoreCase));
                TdbPath = Find(".tdb");
                RdbPath = Find(".rdb");
                TitPath = Find(".tit");
                RitPath = Find(".rit");
                Tdb = TdbPath != null ? new TdbModel(Files.Files[TdbPath], false) : null;
                Rdb = RdbPath != null ? new TdbModel(Files.Files[RdbPath], true) : null;
                Problems.AddRange(Tdb?.ReadProblems ?? new List<string>());
                Problems.AddRange(Rdb?.ReadProblems ?? new List<string>());
                var joins = Path.Combine(routePath, JoinsFileName);
                try
                {
                    if (File.Exists(joins))
                        foreach (var line in File.ReadAllLines(joins))
                            if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                                ApprovedJoins.Add(line.Trim());
                }
                catch (Exception error)
                {
                    Problems.Add(JoinsFileName + ": " + error.Message);
                }
            }

            /// <summary>Put a changed database back into its document, and its item table into the .tit / .rit.</summary>
            public void Prepare(TdbModel model, string dbPath, string itemPath, List<string> paths, bool force = false)
            {
                if (model == null || (!model.Dirty && !force)) return;
                model.WriteToDocument();
                paths.Add(dbPath);
                if (itemPath != null && Files.Files.TryGetValue(itemPath, out var itemDoc))
                {
                    var table = model.ItemTableCopy();
                    var old = itemDoc.Block("TrItemTable");
                    if (old != null) itemDoc.Items[itemDoc.Items.IndexOf(old)] = table;
                    else itemDoc.Items.Add(table);
                    paths.Add(itemPath);
                }
            }

            public override StfDocument SeparateItemTable(bool road)
            {
                var path = road ? RitPath : TitPath;
                return path != null && Files.Files.TryGetValue(path, out var doc) ? doc : null;
            }

            sealed class State
            {
                public string TdbText, RdbText;
                public bool TdbDirty, RdbDirty;
                public HashSet<string> Joins;
                public bool JoinsDirty;
            }

            public override object CaptureState()
            {
                if (Tdb != null) Tdb.WriteToDocument();
                if (Rdb != null) Rdb.WriteToDocument();
                return new State
                {
                    TdbText = Tdb?.Document.ToText(), RdbText = Rdb?.Document.ToText(),
                    TdbDirty = Tdb?.Dirty ?? false, RdbDirty = Rdb?.Dirty ?? false,
                    Joins = new HashSet<string>(ApprovedJoins), JoinsDirty = JoinsDirty,
                };
            }

            public override void RestoreState(object state)
            {
                var s = (State)state;
                ApprovedJoins = new HashSet<string>(s.Joins);
                JoinsDirty = s.JoinsDirty;
                if (s.TdbText != null)
                {
                    var doc = StfDocument.Parse(s.TdbText);
                    doc.Encoding = Tdb.Document.Encoding;
                    Files.Files[TdbPath] = doc;
                    Tdb = new TdbModel(doc, false) { Dirty = s.TdbDirty };
                }
                if (s.RdbText != null)
                {
                    var doc = StfDocument.Parse(s.RdbText);
                    doc.Encoding = Rdb.Document.Encoding;
                    Files.Files[RdbPath] = doc;
                    Rdb = new TdbModel(doc, true) { Dirty = s.RdbDirty };
                }
            }
        }
    }
}
