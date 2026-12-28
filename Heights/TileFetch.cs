// ORE - Other Route Editor
// File: Heights/TileFetch.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 16:00 UTC  Created from TileJobs.PrepareHeights: gets the height files of one tile. Used by the plan view's queue and by
//                         the download program that goes on after ORE is closed.
//   2026-12-28 06:02 UTC  Notes of the downloader (tries again) can go to a log.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ORE.Heights
{
    public static class TileFetch
    {
        /// <summary>The height files of these folders; what is read from point clouds is kept in the first folder's cache.</summary>
        public static HeightLibrary Library(IList<string> folders)
        {
            var made = new HeightLibrary(folders, Path.Combine(folders[0], "cache"));
            made.Scan();
            return made;
        }

        /// <summary>Downloads the height files a tile still needs into the library's first folder. True when files came in.
        /// What did not work goes into troubles.</summary>
        public static bool Heights(int x, int z, IEnumerable<DownloadKind> kinds, double lidarMetres, HeightLibrary library, Action<string> step, Action<double> progress,
            List<string> troubles, CancellationToken cancel, Action<string> log = null)
        {
            var got = false;
            using (var loader = new HeightDownloader(library.Folders[0]) { Log = log ?? (_ => { }) })
                foreach (var kind in kinds)
                {
                    cancel.ThrowIfCancellationRequested();
                    List<DownloadItem> items;
                    try { items = loader.Plan(new[] { (x, z) }, kind, library, lidarMetres, cancel); }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
                    catch (Exception error) { troubles.Add(kind + ": " + error.Message); continue; }
                    for (var i = 0; i < items.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        step("heights, " + items[i].Kind + " " + DownloadItem.FormatSize(items[i].Bytes) + (items.Count > 1 ? " (" + (i + 1) + " of " + items.Count + ")" : ""));
                        progress(0);
                        if (loader.Run(items[i], progress, cancel, out var problem)) got = true;
                        else if (!cancel.IsCancellationRequested) troubles.Add(items[i].Description + ": " + problem);
                    }
                }
            progress(0);
            cancel.ThrowIfCancellationRequested();
            return got;
        }
    }
}
