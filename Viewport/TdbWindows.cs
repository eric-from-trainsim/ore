// ORE - Other Route Editor
// File: Viewport/TdbWindows.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:53 UTC  Created (P1). TdbCheckWindow: results of Tools > Check TDB (TdbCheck.cs), one row per
//                         finding grouped by kind, tick rows and "Fix ticked" applies their fixes as one undo step
//                         (Ctrl+S writes the databases with .bak backups); double-click a row to look at the place;
//                         "Check again" reads the .w files again. At most 500 rows per group are listed.
//                         TdbReportWindow: report of a rebuild or of fixes (nodes replaced, items moved, items left
//                         unattached, links dropped, open ends), double-click a row to look at the place. Problem
//                         rows are also written to the warnings (F10) and the log.
//                         TdbRebuildDialog: Tools > Rebuild TDB choice (toggled pieces only / whole route / cancel).
//   2026-12-17 21:22 UTC  Report: near-miss join rows can be ticked and "Approve ticked joins" links them as is (TdbSession.ApproveJoins).
//   2026-12-18 03:57 UTC  User crash after Tick all + Fix ticked on a badly damaged TDB (6684 findings): ticking is one list
//                         update under the watchdog guard; more than 200 pieces to add / rebuild asks first and points
//                         to Tools > Rebuild TDB; the result list and report are filled under the guard.
//   2026-12-18 04:06 UTC  Rebuild dialog text: Whole route always adds every track / road piece in the .w files that is
//                         missing from the databases (user: "always the default, add what's not there").
//   2026-12-19 00:49 UTC  User: Check TDB rows for items on no track node get a trash can (Delete column): click deletes the item
//                         (TdbSession.DeleteItems, one undo step, Ctrl+S saves).
//   2026-12-21 04:25 UTC  Fix ticked: "delete the object" rows (.w item objects with a missing / placeholder TrItemId) are deleted
//                         here through the object selection (one Undo step); the other rows go to TdbSession.Fix as before.
//   2026-12-22 20:10 UTC  The check window takes a title (Check route objects uses it too).
//   2026-12-26 00:44 UTC  "Tick all" leaves out findings that are only fixed by hand (lines of deleted roads).
//   2026-12-26 02:17 UTC  "Tick all" ticks every finding with a fix again.
//   2026-12-26 15:45 UTC  User: overlaps are information: last in the list, gray, not counted as problems, left alone by "Tick all fixes".
//   2026-12-28 17:26 UTC  Fixes and approved joins show the progress window.
//   2026-12-28 17:45 UTC  Fix ticked renames a folder with track profiles (ProfileFolder).
//   2026-12-30 20:50 UTC  User: double-click also shows the piece in yellow, until another row, a new list or the window's end.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Orts.Simulation;
using ORE.TrackDb;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>Tools > Check TDB results.</summary>
    public sealed class TdbCheckWindow : Form
    {
        /// <summary>A very long list would block the 3D window (same thread) while it fills.</summary>
        const int MaxRowsPerGroup = 500;

        readonly Viewer Viewer;
        readonly Func<Action<List<TdbFinding>>, bool> Recheck;
        List<TdbFinding> Findings;
        readonly ListView List;
        readonly Label Status;
        readonly Button FixButton, TickButton, AgainButton, CloseButton;

        public TdbCheckWindow(Viewer viewer, List<TdbFinding> findings, Func<Action<List<TdbFinding>>, bool> recheck, string title = "check track database")
        {
            Viewer = viewer;
            Findings = findings;
            Recheck = recheck;
            Text = "ORE - " + title;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(1000, 420);
            MinimumSize = new Size(500, 200);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };

            List = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, ShowGroups = true };
            List.Columns.Add("DB", 60);
            List.Columns.Add("Problem", 600);
            List.Columns.Add("Fix", 180);
            List.Columns.Add("Delete", 56, HorizontalAlignment.Center);
            List.DoubleClick += (s, e) => GoToSelected();
            // User: a trash can in the row deletes an item that is on no track node (one undo step; Ctrl+S saves).
            List.MouseClick += (s, e) =>
            {
                var hit = List.HitTest(e.Location);
                if (hit.Item == null || hit.SubItem == null || hit.Item.SubItems.IndexOf(hit.SubItem) != 3) return;
                if (!(hit.Item.Tag is TdbFinding f) || !f.CanDeleteItems) return;
                var n = Orts.Viewer3D.TdbSession.DeleteItems(f);
                if (n > 0)
                {
                    hit.Item.Checked = false;
                    hit.Item.ForeColor = SystemColors.GrayText;
                    hit.Item.Font = new Font(List.Font, FontStyle.Strikeout);
                    hit.Item.SubItems[3].Text = "";
                    f.CanDeleteItems = false;
                    f.Fix = TdbFix.None;
                    hit.Item.SubItems[2].Text = "deleted (Undo restores)";
                    Status.Text = "Deleted " + n + " item" + (n > 1 ? "s" : "") + " - Ctrl+S saves";
                }
                else Status.Text = "Item not deleted (database busy or already gone)";
            };
            List.ItemCheck += (s, e) =>
            {
                // Rows without a fix can't be ticked.
                if (e.NewValue == CheckState.Checked && List.Items[e.Index].Tag is TdbFinding f && f.Fix == TdbFix.None)
                    e.NewValue = CheckState.Unchecked;
            };

            Status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 7, 0, 0) };
            FixButton = new Button { Text = "Fix ticked", AutoSize = true };
            TickButton = new Button { Text = "Tick all fixes", AutoSize = true };
            AgainButton = new Button { Text = "Check again", AutoSize = true };
            CloseButton = new Button { Text = "Close", AutoSize = true };
            var tips = new ToolTip();
            tips.SetToolTip(FixButton, "Apply the fixes of the ticked rows to the editor's track database (one undo step; Ctrl+S saves, with .bak backups)");
            tips.SetToolTip(TickButton, "Tick every listed row that has a fix (not the rows told for information)");
            tips.SetToolTip(AgainButton, "Read the route's .w files again and repeat the check");
            FixButton.Click += (s, e) => FixTicked();
            // Thousands of rows: one list update, and the watchdog is told the 3D window is busy (user crash on Packerland).
            TickButton.Click += (s, e) => Guarded(() =>
            {
                List.BeginUpdate();
                try { foreach (ListViewItem item in List.Items) if (item.Tag is TdbFinding f && f.Fix != TdbFix.None && !f.Info) item.Checked = true; }
                finally { List.EndUpdate(); }
            });
            AgainButton.Click += (s, e) => CheckAgain();
            FormClosed += (s, e) => Viewer.EditorSelection?.ShowFound(null);
            CloseButton.Click += (s, e) => Close();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4), WrapContents = false };
            buttons.Controls.Add(FixButton);
            buttons.Controls.Add(TickButton);
            buttons.Controls.Add(AgainButton);
            buttons.Controls.Add(CloseButton);
            buttons.Controls.Add(Status);
            Controls.Add(List);
            Controls.Add(buttons);
            ShowFindings("");
        }

        void ShowFindings(string prefix)
        {
            Viewer.EditorSelection?.ShowFound(null);
            var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            if (state != null)
                state.RunGuarded(() => Fill(prefix));
            else
                Fill(prefix);
        }

        void Fill(string prefix)
        {
            List.BeginUpdate();
            List.Items.Clear();
            List.Groups.Clear();
            var cut = 0;
            foreach (var group in Findings.GroupBy(f => (f.Database + " " + f.Group).Trim()))
            {
                var all = group.ToList();
                var listGroup = new ListViewGroup(group.Key + " (" + all.Count + ")");
                List.Groups.Add(listGroup);
                foreach (var finding in all.Take(MaxRowsPerGroup))
                {
                    var item = new ListViewItem(new[] { finding.Database, finding.Text, finding.Fix == TdbFix.None ? finding.Info ? "(information)" : "(look / fix by hand)" : finding.FixText, finding.CanDeleteItems ? "\U0001F5D1" : "" }, listGroup) { Tag = finding };
                    if (finding.Fix == TdbFix.None || finding.Info)
                        item.ForeColor = SystemColors.GrayText;
                    List.Items.Add(item);
                }
                cut += Math.Max(0, all.Count - MaxRowsPerGroup);
            }
            List.EndUpdate();
            var fixable = Findings.Count(f => f.Fix != TdbFix.None && !f.Info);
            var infos = Findings.Count(f => f.Info);
            var told = infos == 0 ? "" : " " + infos + " overlap(s) for information.";
            Status.Text = prefix + (Findings.Count == infos
                ? "No problems found." + told
                : string.Format("{0} finding(s), {1} with a fix.{2} Double-click a row to look at it.", Findings.Count - infos, fixable, told +
                    (cut > 0 ? " " + cut + " row(s) not listed (" + MaxRowsPerGroup + " per group)." : "")));
            TickButton.Enabled = fixable > 0;
            FixButton.Enabled = Findings.Any(f => f.Fix != TdbFix.None);
        }

        static void Guarded(Action work)
        {
            var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            if (state != null) state.RunGuarded(work); else work();
        }

        /// <summary>More pieces to add than this: suggest Tools > Rebuild TDB instead of fixing row by row.</summary>
        const int ManyPieces = 200;

        void FixTicked()
        {
            var ticked = List.CheckedItems.Cast<ListViewItem>().Select(i => (TdbFinding)i.Tag).Where(f => f.Fix != TdbFix.None).ToList();
            if (ticked.Count == 0)
            {
                Status.Text = "Tick the rows to fix first.";
                return;
            }
            var pieces = ticked.Where(f => f.Fix == TdbFix.Include || f.Fix == TdbFix.RebuildPieces).Sum(f => Math.Max(1, f.Pieces?.Count() ?? 1));
            if (pieces > ManyPieces)
            {
                var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
                Func<DialogResult> ask = () => MessageBox.Show(this,
                    pieces + " track pieces would be added or rebuilt one by one. For a database this damaged, Tools > Rebuild TDB is "
                    + "much faster and safer (it rebuilds the whole network from the .w files).\n\nFix the ticked rows anyway?",
                    "ORE - check track database", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if ((state != null ? state.AskModal(ask) : ask()) != DialogResult.Yes)
                {
                    Status.Text = "Not fixed. Use Tools > Rebuild TDB for this many pieces.";
                    return;
                }
            }
            // The folder is renamed at once: no step for Undo, nothing for Ctrl+S.
            var folderRows = ticked.Where(f => f.Fix == TdbFix.RenameProfiles).ToList();
            var folderTold = "";
            if (folderRows.Count > 0)
            {
                var why = ProfileFolder.Rename(Viewer.Simulator.RoutePath);
                folderTold = why == null ? "Folder renamed to " + ProfileFolder.RightName + "; File > Reopen shows the track with it. " : "Folder not renamed: " + why + ". ";
                ORE.OreLog.Step("Track profile folder: " + folderTold);
                ticked = ticked.Except(folderRows).ToList();
                if (why == null) Findings = Findings.Except(folderRows).ToList();
                if (ticked.Count == 0)
                {
                    ShowFindings(folderTold);
                    return;
                }
            }
            // .w objects are edited on this (the 3D window's) thread; the rest goes to the database in the background.
            var objectRows = ticked.Where(f => f.Fix == TdbFix.DeleteObjects).ToList();
            var objectsDeleted = 0;
            if (objectRows.Count > 0)
            {
                objectsDeleted = Viewer.EditorSelection?.DeleteObjectsByKey(objectRows.SelectMany(f => f.Objects)) ?? 0;
                ORE.OreLog.Step("Check TDB fix: " + objectsDeleted + " .w item object(s) deleted");
                ticked = ticked.Except(objectRows).ToList();
                if (ticked.Count == 0)
                {
                    Guarded(() =>
                    {
                        Findings = Findings.Except(objectRows).ToList();
                        ShowFindings(folderTold + objectsDeleted + " object(s) deleted (Edit > Undo takes them back; Ctrl+S saves). ");
                    });
                    return;
                }
            }
            FixButton.Enabled = false;
            Status.Text = "Fixing...";
            var bar = TdbProgressWindow.Begin(this, "ORE - track database fixes");
            System.Threading.Tasks.Task.Run(() =>
            {
                List<TdbRebuildResult> results = null;
                string error = null;
                try
                {
                    using (bar.Progress.Follow())
                        results = TdbSession.Fix(ticked, null);
                }
                catch (Exception e)
                {
                    error = e.Message;
                    ORE.OreLog.Step("Check TDB fix failed: " + e);
                }
                bar.End();
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed)
                            return;
                        if (error != null)
                        {
                            Status.Text = "Fix failed: " + error;
                            FixButton.Enabled = true;
                            return;
                        }
                        // Fixed rows go; the rest stay until Check again.
                        Guarded(() =>
                        {
                            Findings = Findings.Except(ticked).Except(objectRows).ToList();
                            ShowFindings(folderTold + ticked.Count + " fix(es) applied" + (objectsDeleted > 0 ? ", " + objectsDeleted + " object(s) deleted" : "")
                                + " (Edit > Undo takes them back; Ctrl+S saves). ");
                            if (results.Any(r => r.Rows.Any(row => row.IsProblem)))
                                TdbReportWindow.ShowReport(Owner, Viewer, "ORE - track database fixes", results);
                        });
                    }));
                }
                catch (InvalidOperationException)
                {
                }
            });
        }

        void CheckAgain()
        {
            AgainButton.Enabled = false;
            Status.Text = "Reading the .w files again...";
            var started = Recheck(findings =>
            {
                if (IsDisposed)
                    return;
                Findings = findings;
                AgainButton.Enabled = true;
                ShowFindings("");
            });
            if (!started)
                AgainButton.Enabled = true;
        }

        void GoToSelected()
        {
            if (List.SelectedItems.Count == 0 || !(List.SelectedItems[0].Tag is TdbFinding finding) || !finding.HasPlace)
                return;
            Viewer.EditorSelection?.ShowFound(finding);
            var p = finding.Place;
            Viewer.EditorCamera?.LookAt(new WorldLocation(p.TileX, p.TileZ, p.P.X, p.P.Y, p.P.Z));
        }
    }

    /// <summary>Report of a rebuild or of fixes.</summary>
    public sealed class TdbReportWindow : Form
    {
        const int MaxRows = 2000;
        readonly Viewer Viewer;

        public static void ShowReport(IWin32Window owner, Viewer viewer, string title, List<TdbRebuildResult> results)
        {
            // Problems also go to the warnings window (F10) and the log.
            foreach (var row in results.SelectMany(r => r.Rows).Where(r => r.IsProblem))
            {
                var place = row.HasPlace ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " {{{0} {1}}}", row.Place.TileX, row.Place.TileZ) : "";
                System.Diagnostics.Trace.TraceWarning("ORE TDB {0}: {1}{2}", row.Kind, row.Text, place);
            }
            var window = new TdbReportWindow(viewer, title, results);
            var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            if (state != null)
                state.RunGuarded(() => window.Show(owner));
            else
                window.Show(owner);
        }

        TdbReportWindow(Viewer viewer, string title, List<TdbRebuildResult> results)
        {
            Viewer = viewer;
            Text = title;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(950, 380);
            MinimumSize = new Size(400, 200);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };

            var rows = results.SelectMany(r => r.Rows).ToList();
            var joinRows = rows.Count(r => r.JoinKey != null);
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, CheckBoxes = joinRows > 0 };
            list.ItemCheck += (s, e) =>
            {
                // Only near-miss join rows can be ticked (approve the join as is).
                if (e.NewValue == CheckState.Checked && list.Items[e.Index].Tag is TdbReportRow r && r.JoinKey == null)
                    e.NewValue = CheckState.Unchecked;
            };
            list.Columns.Add("Kind", 110);
            list.Columns.Add("What", 620);
            list.Columns.Add("Place", 180);
            list.BeginUpdate();
            foreach (var row in rows.Take(MaxRows))
            {
                var place = row.HasPlace ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1}  {2:F1} {3:F1}", row.Place.TileX, row.Place.TileZ, row.Place.P.X, row.Place.P.Z) : "";
                var item = new ListViewItem(new[] { row.Kind, row.Text, place }) { Tag = row };
                if (!row.IsProblem)
                    item.Font = new Font(Font, FontStyle.Bold);
                list.Items.Add(item);
            }
            list.EndUpdate();
            list.DoubleClick += (s, e) =>
            {
                if (list.SelectedItems.Count == 0 || !(list.SelectedItems[0].Tag is TdbReportRow row) || !row.HasPlace)
                    return;
                Viewer.EditorCamera?.LookAt(new WorldLocation(row.Place.TileX, row.Place.TileZ, row.Place.P.X, row.Place.P.Y, row.Place.P.Z));
            };

            var status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 7, 0, 0) };
            status.Text = rows.Count(r => r.IsProblem) + " row(s) to look at." + (rows.Count > MaxRows ? " Only the first " + MaxRows + " are listed (all are in the log)." : "")
                + " Double-click a row to look at it. Edit > Undo takes the whole step back.";
            var close = new Button { Text = "Close", AutoSize = true };
            close.Click += (s, e) => Close();
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4), WrapContents = false };
            if (joinRows > 0)
            {
                var approve = new Button { Text = "Approve ticked joins", AutoSize = true };
                new ToolTip().SetToolTip(approve, "Join the ticked near-miss ends as they are (the kink stays), remember it for later rebuilds and rebuild those pieces now. One undo step; Ctrl+S saves.");
                approve.Click += (s, e) => ApproveTicked(list, status, approve);
                buttons.Controls.Add(approve);
            }
            buttons.Controls.Add(close);
            buttons.Controls.Add(status);
            Controls.Add(list);
            Controls.Add(buttons);
        }

        void ApproveTicked(ListView list, Label status, Button approve)
        {
            var keys = list.CheckedItems.Cast<ListViewItem>().Select(i => (i.Tag as TdbReportRow)?.JoinKey).Where(k => k != null).Distinct().ToList();
            if (keys.Count == 0)
            {
                status.Text = "Tick the near-miss join rows to approve first.";
                return;
            }
            if (TdbSession.Working)
            {
                status.Text = "The track database is busy; try again when it has finished.";
                return;
            }
            approve.Enabled = false;
            status.Text = "Joining...";
            TdbSession.Working = true;
            var owner = Owner;
            var bar = TdbProgressWindow.Begin(this, "ORE - approved joins");
            System.Threading.Tasks.Task.Run(() =>
            {
                List<TdbRebuildResult> results = null;
                string error = null;
                try { using (bar.Progress.Follow()) results = TdbSession.ApproveJoins(keys); }
                catch (Exception e) { error = e.Message; ORE.OreLog.Step("Approve joins failed: " + e); }
                finally { TdbSession.Working = false; bar.End(); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        if (error != null) { status.Text = "Not joined: " + error; approve.Enabled = true; return; }
                        foreach (ListViewItem item in list.CheckedItems)
                            item.ForeColor = SystemColors.GrayText;
                        status.Text = keys.Count + " join(s) approved and rebuilt (Edit > Undo takes them back; Ctrl+S saves).";
                        if (results.Any(r => r.Rows.Any(row => row.IsProblem)))
                            ShowReport(owner, Viewer, "ORE - track database rebuild (approved joins)", results);
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }
    }
    /// <summary>Tools > Rebuild TDB: which rebuild. Returns 0 = cancel, 1 = toggled pieces, 2 = whole route (every .w piece).</summary>
    public static class TdbRebuildDialog
    {
        public static int Ask(IWin32Window owner, int pending)
        {
            using (var form = new Form
            {
                Text = "ORE - rebuild track database",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                AutoScaleMode = AutoScaleMode.Font,
                Font = new Font("Segoe UI", 9f),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10),
            })
            {
                var result = 0;
                var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
                layout.Controls.Add(new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(520, 0),
                    Text = "Toggled pieces: rebuild the nodes around the " + pending + " track piece(s) toggled with Z and re-land the items on them. Node numbers elsewhere stay as they are."
                        + Environment.NewLine + Environment.NewLine
                        + "Whole route: read every .w file and build the track and road databases again the MSTS way: every track and road piece in the .w files goes in, including pieces missing from them now. Pieces taken out with Z (pending) stay out. Nodes are numbered again; item numbers stay. Items that can't be put back on track stay in the item table, unattached, for you to fix."
                        + Environment.NewLine + Environment.NewLine
                        + "Either way: Edit > Undo takes it back, Ctrl+S saves (with .bak backups).",
                });
                var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
                var partial = new Button { Text = "Toggled pieces (" + pending + ")", AutoSize = true, Enabled = pending > 0 };
                var whole = new Button { Text = "Whole route", AutoSize = true };
                var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                partial.Click += (s, e) => { result = 1; form.Close(); };
                whole.Click += (s, e) => { result = 2; form.Close(); };
                buttons.Controls.Add(partial);
                buttons.Controls.Add(whole);
                buttons.Controls.Add(cancel);
                layout.Controls.Add(buttons);
                form.Controls.Add(layout);
                form.CancelButton = cancel;
                form.AcceptButton = pending > 0 ? partial : whole;
                form.ShowDialog(owner);
                return result;
            }
        }
    }
}
