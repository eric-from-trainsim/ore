// ORE - Other Route Editor
// File: Viewport/BackupCleanup.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:16 UTC  Created (user 2026-12-23). In the background after a route opens (and after its settings change):
//                         backups are moved to the backup folder when one is set, then backups before the cleanup date
//                         are deleted; without a date ORE offers those older than 30 days, once in 30 days per route.
//                         File > Clean up backups does the same by hand.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 18:34 UTC  User: the age is a number of days (backupKeepDays); backupAsk = ask first, or delete in the background.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ORE;
using ORE.Formats;

namespace Orts.Viewer3D.Processes
{
    public partial class GameStateOreEditor
    {
        const string CleanupAskedKey = "BackupsAsked";
        int BackupCleanupRunning;

        /// <summary>Start the background work. wait = seconds to leave the disk to the route that is loading.</summary>
        void StartBackupCleanup(int wait)
        {
            if (RouteAccess.ReadOnly || Interlocked.Exchange(ref BackupCleanupRunning, 1) != 0) return;
            var route = Start.RoutePath;
            var thread = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(wait * 1000);
                    CleanBackups(route);
                }
                catch (Exception error)
                {
                    OreLog.Write("Backup cleanup failed: " + error.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref BackupCleanupRunning, 0);
                }
            }) { Name = "ORE backup cleanup", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        void CleanBackups(string route)
        {
            var (moved, movedBytes, problems) = BackupStore.Relocate(route);
            if (moved > 0) OreLog.Step("Backups: " + moved + " moved to the backup folder (" + BackupStore.SizeText(movedBytes) + ")");
            foreach (var problem in problems) OreLog.Write("Backups: not moved: " + problem);

            var days = KeepDays;
            if (days <= 0) return;
            var before = DateTime.Now.AddDays(-days);
            var old = BackupStore.Old(RouteBackups.List(route), before);
            if (old.Count == 0) return;
            if (!EditorSettings.Current.GetBool("backupAsk", true))
            {
                var (deleted, bytes, failed) = BackupStore.Delete(old);
                OreLog.Step("Backups: " + deleted + " from before " + before.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " deleted (" + BackupStore.SizeText(bytes) + ")");
                foreach (var problem in failed) OreLog.Write("Backups: not deleted: " + problem);
                return;
            }
            if (AskedLately(route)) return;
            try { GameForm.BeginInvoke((Action)(() => OfferCleanup(route, old, days))); }
            catch (InvalidOperationException) { } // the window closed meanwhile
        }

        /// <summary>Settings > Cleanup, in days; 0 = never. Limited so the date stays valid.</summary>
        static int KeepDays => Math.Min(36500, EditorSettings.Current.GetInt("backupKeepDays", 30));

        static bool AskedLately(string route)
        {
            var line = RoutePreferences.Read(route).Get(RoutePreferences.CleanupSection).FirstOrDefault(l => l.StartsWith(CleanupAskedKey, StringComparison.OrdinalIgnoreCase));
            return line != null && DateTime.TryParseExact(line.Substring(line.IndexOf('=') + 1).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asked)
                && asked > DateTime.Now.AddDays(-CleanupAge.OfferDays) && asked <= DateTime.Now;
        }

        void OfferCleanup(string route, List<RouteBackups.Entry> old, int days)
        {
            var answer = AskModal(() => MessageBox.Show(GameForm, old.Count + " backup file(s) of this route are older than " + days + " days and take " + BackupStore.SizeText(old.Sum(e => e.Size))
                + ".\r\n\r\nDelete them now? The newest backup of every file is kept. This can't be undone.\r\n\r\nORE asks again in " + CleanupAge.OfferDays + " days. File > Clean up backups does it at any time, and Settings > Cleanup can do it by itself.",
                "ORE - old backups", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2));
            try
            {
                RoutePreferences.Update(route, p => p.Set(RoutePreferences.CleanupSection, new[] { CleanupAskedKey + " = " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }));
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
            {
                OreLog.Write("Backups: the question's date was not saved: " + error.Message);
            }
            if (answer == DialogResult.Yes) DeleteBackups(old);
        }

        void DeleteBackups(List<RouteBackups.Entry> old)
        {
            RunGuarded(() =>
            {
                var (deleted, bytes, problems) = BackupStore.Delete(old);
                OreLog.Step("Backups: " + deleted + " deleted (" + BackupStore.SizeText(bytes) + ")");
                if (problems.Count > 0) MessageBox.Show(GameForm, "Not deleted:\r\n\r\n" + string.Join("\r\n", problems.Take(20)), "ORE", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else Tell(deleted + " old backup(s) deleted, " + BackupStore.SizeText(bytes) + " freed", false);
            });
        }

        /// <summary>File > Clean up backups.</summary>
        void CleanBackupsByHand()
        {
            if (ReadOnlyStop()) return;
            if (BackupCleanupRunning != 0) { Tell("ORE is moving or checking the backups now; try again shortly", true); return; }
            List<RouteBackups.Entry> chosen = null;
            RunGuarded(() =>
            {
                var all = RouteBackups.List(Start.RoutePath);
                if (all.Count == 0) { MessageBox.Show(GameForm, "This route has no .bak files from ORE.", "ORE", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                using (var form = new GapDialog("clean up backups", "Delete"))
                {
                    form.Note("This route has " + all.Count + " backup files, " + BackupStore.SizeText(all.Sum(e => e.Size)) + ". The newest backup of every file is always kept. Deleting can't be undone.");
                    var box = form.Row("Older than (days or a date)", new TextBox { Width = 120 });
                    var result = form.Note("");
                    void Show()
                    {
                        var ok = CleanupAge.TryParse(box.Text, DateTime.Now, out var age, out var error);
                        chosen = ok && age.Kind == CleanupAge.Kinds.Delete ? BackupStore.Old(all, age.Before) : new List<RouteBackups.Entry>();
                        result.Text = !ok ? "The value " + error + "." : chosen.Count + " file(s), " + BackupStore.SizeText(chosen.Sum(e => e.Size)) + ", will be deleted.";
                        result.ForeColor = ok ? SystemColors.ControlText : Color.Firebrick;
                        form.Ok.Enabled = chosen.Count > 0;
                    }
                    box.TextChanged += (s, e) => Show();
                    box.Text = (KeepDays > 0 ? KeepDays : CleanupAge.OfferDays).ToString(CultureInfo.InvariantCulture);
                    if (form.Ask(GameForm) != DialogResult.OK) chosen = null;
                }
            });
            if (chosen != null && chosen.Count > 0) DeleteBackups(chosen);
        }
    }
}
