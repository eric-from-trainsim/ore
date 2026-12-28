// ORE - Other Route Editor
// File: Viewport/RouteCleanupWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 04:54 UTC  Created. User: a cleanup utility for files that are not used to show and play the route, activities included,
//                         and a list of files that are missing. Tools > Unused and missing files. The look is RouteUsage.cs; nothing
//                         is ticked at first, and ticked files can be moved to a folder or deleted.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Formats;
using Orts.Viewer3D;
using Timer = System.Windows.Forms.Timer;

namespace ORE
{
    public sealed class RouteCleanupWindow : Form
    {
        readonly string RoutePath, BasePath;
        /// <summary>Why a look or a change can't be made now (unsaved changes ...), or null.</summary>
        readonly Func<string> Blocked;
        readonly Func<Func<DialogResult>, DialogResult> Modal;
        readonly Action<string> ViewShape;
        readonly TabControl Tabs = new TabControl { Dock = DockStyle.Fill };
        readonly TabPage UnusedPage = new TabPage("Not used"), MissingPage = new TabPage("Missing");
        readonly DataGridView Groups, Files, Gaps;
        readonly TextBox Filter;
        readonly Label Status, Unread;
        readonly Button Again, Move_, Delete_, SaveList;
        readonly Timer Watch = new Timer { Interval = 150 };
        CancellationTokenSource Looking;
        // Handed over by the background look, taken in Watch.
        volatile RouteUsageResult Found;
        volatile string Doing, Problem;
        RouteUsageResult Result;
        DateTime LookedAt;
        readonly HashSet<CleanupFile> Ticked = new HashSet<CleanupFile>();
        List<CleanupGroup> Shown = new List<CleanupGroup>();
        List<CleanupFile> Rows = new List<CleanupFile>();
        List<MissingFile> GapRows = new List<MissingFile>();
        int SortBy = -1; bool Down;

        static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public RouteCleanupWindow(string routePath, string basePath, Func<string> blocked, Func<Func<DialogResult>, DialogResult> modal, Action<string> viewShape)
        {
            RoutePath = routePath; BasePath = basePath; Blocked = blocked; Modal = modal; ViewShape = viewShape;
            Text = "ORE - unused and missing files";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false; ShowIcon = false; MaximizeBox = true; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(960, 640);
            MinimumSize = new Size(620, 420);
            var tips = new ToolTip();

            Button Button_(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 3, 6, 3) };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                return b;
            }

            Groups = MakeGrid(true);
            Groups.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = 28, ThreeState = true, Resizable = DataGridViewTriState.False });
            AddText(Groups, "Kind of file", 100, true); AddText(Groups, "Files", 60, false, true); AddText(Groups, "Size", 75, false, true); AddText(Groups, "Ticked", 60, false, true);
            Groups.CellValueNeeded += GroupValue;
            Groups.CellToolTipTextNeeded += (s, e) => { if (e.RowIndex >= 0 && e.RowIndex < Shown.Count) e.ToolTipText = RouteUsage.Title(Shown[e.RowIndex]); };
            Groups.CellContentClick += (s, e) => { if (e.ColumnIndex == 0 && e.RowIndex >= 0) TickGroup(Shown[e.RowIndex]); };
            Groups.CellContentDoubleClick += (s, e) => { if (e.ColumnIndex == 0 && e.RowIndex >= 0) TickGroup(Shown[e.RowIndex]); };
            Groups.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space && Groups.CurrentRow != null) { TickGroup(Shown[Groups.CurrentRow.Index]); e.Handled = true; } };
            Groups.SelectionChanged += (s, e) => ListFiles();

            Files = MakeGrid(true); Files.MultiSelect = true;
            Files.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = 28, Resizable = DataGridViewTriState.False });
            AddText(Files, "File", 100, true); AddText(Files, "Size", 75, false, true); AddText(Files, "Date", 110, false); AddText(Files, "Why it is here", 190, false);
            Files.CellValueNeeded += FileValue;
            Files.CellContentClick += (s, e) => { if (e.ColumnIndex == 0 && e.RowIndex >= 0) TickFile(e.RowIndex); };
            Files.CellContentDoubleClick += (s, e) => { if (e.ColumnIndex == 0 && e.RowIndex >= 0) TickFile(e.RowIndex); };
            Files.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space) { TickRows(null); e.Handled = true; } };
            Files.ColumnHeaderMouseClick += (s, e) => { if (e.ColumnIndex == 0) return; Down = SortBy == e.ColumnIndex && !Down; SortBy = e.ColumnIndex; ListFiles(); };
            Files.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex != 0) Open(Rows[e.RowIndex]); };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Tick the selected files", null, (s, e) => TickRows(true));
            menu.Items.Add("Untick the selected files", null, (s, e) => TickRows(false));
            menu.Items.Add(new ToolStripSeparator());
            var view = menu.Items.Add("Show in the shape viewer", null, (s, e) => { if (Current is CleanupFile f) ViewShape?.Invoke(f.Path); });
            menu.Items.Add("Show in the folder", null, (s, e) => { if (Current is CleanupFile f) Explore(f); });
            menu.Opening += (s, e) => { view.Enabled = Current is CleanupFile f && f.Path.EndsWith(".s", StringComparison.OrdinalIgnoreCase); e.Cancel = Current == null; };
            Files.ContextMenuStrip = menu;
            Files.CellMouseDown += (s, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !Files.Rows[e.RowIndex].Selected) { Files.ClearSelection(); Files.CurrentCell = Files[1, e.RowIndex]; } };

            Gaps = MakeGrid(true);
            AddText(Gaps, "Kind", 130, false); AddText(Gaps, "Missing file", 100, true); AddText(Gaps, "Asked for by", 330, false); AddText(Gaps, "Times", 55, false, true);
            Gaps.CellValueNeeded += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= GapRows.Count) return;
                var m = GapRows[e.RowIndex];
                e.Value = e.ColumnIndex == 0 ? m.Kind : e.ColumnIndex == 1 ? m.Name : e.ColumnIndex == 2 ? string.Join(", ", m.AskedBy) + (m.AskedBy.Count >= 5 ? ", ..." : "") : N(m.Times);
            };

            Filter = new TextBox { Width = 180, Margin = new Padding(0, 5, 10, 3) };
            tips.SetToolTip(Filter, "Only files with this text in their name");
            Filter.TextChanged += (s, e) => { ListFiles(); ListGaps(); };

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new Size(900, 480), SplitterDistance = 190, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.Controls.Add(Groups); split.Panel2.Controls.Add(Files);
            UnusedPage.Controls.Add(split);
            MissingPage.Controls.Add(Gaps);
            Tabs.TabPages.Add(UnusedPage); Tabs.TabPages.Add(MissingPage);

            Again = Button_("Look again", "Reads the route again from its saved files", Look);
            Move_ = Button_("Move ticked files...", "To a folder you choose, with the subfolders they have in the route. To undo it, copy them back", () => Take(true));
            Delete_ = Button_("Delete ticked files...", "Deletes them for good, without backups", () => Take(false));
            SaveList = Button_("Save list...", "Both lists as a text file", Save);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(8, 4, 8, 4) };
            top.Controls.AddRange(new Control[] { Again, new Label { Text = "Filter", AutoSize = true, Margin = new Padding(8, 8, 4, 3) }, Filter, Move_, Delete_, SaveList });
            Unread = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(10, 3, 10, 3), Font = new Font(Font, FontStyle.Bold), Visible = false, Cursor = Cursors.Hand };
            tips.SetToolTip(Unread, "Click for the list");
            Unread.Click += (s, e) => { if (Result != null) ReportWindow.Show(this, "ORE - files that could not be read", string.Join("\r\n", Result.Unread)); };
            Status = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 40, Padding = new Padding(10, 4, 10, 4), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(Tabs); Controls.Add(Unread); Controls.Add(top); Controls.Add(Status);
            Watch.Tick += (s, e) => TakeOver();
            Watch.Start();
            Buttons();
            Load += (s, e) => Look();
        }

        static DataGridView MakeGrid(bool virtually) => new DataGridView
        {
            Dock = DockStyle.Fill, VirtualMode = virtually, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
            MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, ShowCellToolTips = true, StandardTab = true,
        };

        static void AddText(DataGridView grid, string name, int width, bool fill, bool right = false)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = name, Width = width, SortMode = DataGridViewColumnSortMode.Programmatic };
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 160; }
            if (right) c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.Columns.Add(c);
        }

        // ------------------------------------------------------------------ the look

        void Look()
        {
            if (Looking != null) { Looking.Cancel(); return; } // the button says Stop
            var why = Blocked();
            if (why != null) { Status.Text = why; return; }
            var world = new[] { "WORLD", "TILES", "SHAPES", "SOUND", "ACTIVITIES" }.Select(f => Path.Combine(RoutePath, f)).Where(Directory.Exists)
                .SelectMany(f => new DirectoryInfo(f).EnumerateFiles()).Where(f => !f.Extension.Equals(".raw", StringComparison.OrdinalIgnoreCase) && !f.Extension.Equals(".bak", StringComparison.OrdinalIgnoreCase) && OnlineFiles.IsOnlineOnly(f)).ToList();
            if (world.Count > 20 && Modal(() => MessageBox.Show(this, N(world.Count) + " files of the route (" + RouteCleanup.Size(world.Sum(f => f.Length)) + ") are only online. The look has to download the ones it reads, which can take long.\r\n\r\nGo on?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question)) != DialogResult.Yes)
            {
                Status.Text = "Not looked: files are only online."; return;
            }
            Looking = new CancellationTokenSource();
            var stop = Looking.Token;
            Found = null; Problem = null; Doing = "Looking...";
            LookedAt = DateTime.UtcNow;
            if (DebugLog.On) DebugLog.Write("cleanup", "look at " + RoutePath);
            Task.Run(() =>
            {
                try { Found = RouteUsage.Look(RoutePath, BasePath, stop, text => Doing = text); }
                catch (OperationCanceledException) { Problem = "Stopped."; }
                catch (AggregateException e) when (e.InnerExceptions.All(x => x is OperationCanceledException)) { Problem = "Stopped."; }
                catch (Exception e) { Trace.TraceWarning("ORE unused files: {0}", e); Problem = "The look failed: " + (e.InnerException ?? e).Message; }
            });
            Buttons();
        }

        void TakeOver()
        {
            if (Looking == null) return;
            var found = Found; var problem = Problem;
            if (found == null && problem == null) { if (Status.Text != Doing) Status.Text = Doing; return; }
            Looking.Dispose(); Looking = null; Found = null; Problem = null;
            if (found != null)
            {
                Result = found; Ticked.Clear();
                foreach (var m in found.Missing) Trace.TraceWarning("ORE missing file: {0} {1}, asked for by {2}", m.Kind, m.Name, string.Join(", ", m.AskedBy));
                foreach (var u in found.Unread) Trace.TraceWarning("ORE unused files: could not read {0}", u);
                if (DebugLog.On) DebugLog.Write("cleanup", found.FilesLooked + " files, " + found.Files.Count + " listed, " + found.Missing.Count + " missing, " + found.Unread.Count + " unread");
                Fill();
            }
            Buttons();
            Status.Text = problem ?? Summary();
        }

        string Summary() => Result == null ? "" : N(Result.FilesLooked) + " files in the route (" + RouteCleanup.Size(Result.BytesLooked) + "), " + N(Result.FilesUsed) + " in use. Listed: " + N(Result.Files.Count) + ", " + RouteCleanup.Size(Result.Files.Sum(f => f.Size))
            + ". Ticked: " + N(Ticked.Count) + ", " + RouteCleanup.Size(Ticked.Sum(f => f.Size)) + ".";

        void Fill()
        {
            Unread.Visible = Result.Unread.Count > 0;
            Unread.Text = Result.Unread.Count + (Result.Unread.Count == 1 ? " file" : " files") + " could not be read, so files that only they use are listed as not used. Be careful with what you delete. Click here for the list.";
            var keep = Groups.CurrentRow != null && Groups.CurrentRow.Index < Shown.Count ? Shown[Groups.CurrentRow.Index] : (CleanupGroup?)null;
            Shown = Result.Files.Select(f => f.Group).Distinct().OrderBy(g => g).ToList();
            Groups.RowCount = 0; Groups.RowCount = Shown.Count;
            if (keep != null && Shown.Contains(keep.Value)) Groups.CurrentCell = Groups[1, Shown.IndexOf(keep.Value)];
            UnusedPage.Text = "Not used (" + N(Result.Files.Count) + ")";
            MissingPage.Text = "Missing (" + N(Result.Missing.Count) + ")";
            ListFiles(); ListGaps();
        }

        void Buttons()
        {
            Again.Text = Looking != null ? "Stop" : "Look again";
            Move_.Enabled = Delete_.Enabled = Looking == null && Ticked.Count > 0;
            SaveList.Enabled = Looking == null && Result != null;
        }

        // ------------------------------------------------------------------ the lists

        CleanupFile Current => Files.CurrentRow != null && Files.CurrentRow.Index < Rows.Count ? Rows[Files.CurrentRow.Index] : null;

        void ListFiles()
        {
            if (Result == null) return;
            var row = Groups.CurrentRow?.Index ?? -1;
            var list = row < 0 || row >= Shown.Count ? new List<CleanupFile>() : Result.Files.Where(f => f.Group == Shown[row] && f.Relative.IndexOf(Filter.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            switch (SortBy)
            {
                case 1: list = list.OrderBy(f => f.Relative, StringComparer.OrdinalIgnoreCase).ToList(); break;
                case 2: list = list.OrderBy(f => f.Size).ToList(); break;
                case 3: list = list.OrderBy(f => f.Time).ToList(); break;
                case 4: list = list.OrderBy(f => f.Why).ThenBy(f => f.Relative, StringComparer.OrdinalIgnoreCase).ToList(); break;
            }
            if (Down) list.Reverse();
            for (var i = 1; i < Files.Columns.Count; i++) Files.Columns[i].HeaderCell.SortGlyphDirection = i != SortBy ? SortOrder.None : Down ? SortOrder.Descending : SortOrder.Ascending;
            Files.RowCount = 0; Rows = list; Files.RowCount = list.Count;
        }

        void ListGaps()
        {
            if (Result == null) return;
            var list = Result.Missing.Where(m => (m.Kind + " " + m.Name + " " + string.Join(" ", m.AskedBy)).IndexOf(Filter.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            Gaps.RowCount = 0; GapRows = list; Gaps.RowCount = list.Count;
        }

        void GroupValue(object sender, DataGridViewCellValueEventArgs e)
        {
            if (Result == null || e.RowIndex < 0 || e.RowIndex >= Shown.Count) return;
            var files = Result.Files.Where(f => f.Group == Shown[e.RowIndex]);
            switch (e.ColumnIndex)
            {
                case 0: var ticked = files.Count(Ticked.Contains); e.Value = ticked == 0 ? CheckState.Unchecked : ticked == files.Count() ? CheckState.Checked : CheckState.Indeterminate; break;
                case 1: e.Value = RouteUsage.Title(Shown[e.RowIndex]); break;
                case 2: e.Value = N(files.Count()); break;
                case 3: e.Value = RouteCleanup.Size(files.Sum(f => f.Size)); break;
                case 4: e.Value = N(files.Count(Ticked.Contains)); break;
            }
        }

        void FileValue(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= Rows.Count) return;
            var f = Rows[e.RowIndex];
            switch (e.ColumnIndex)
            {
                case 0: e.Value = Ticked.Contains(f); break;
                case 1: e.Value = f.Relative; break;
                case 2: e.Value = RouteCleanup.Size(f.Size); break;
                case 3: e.Value = f.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); break;
                case 4: e.Value = f.Why; break;
            }
        }

        void TickFile(int row) { if (!Ticked.Remove(Rows[row])) Ticked.Add(Rows[row]); Changed(); }

        void TickRows(bool? on)
        {
            var rows = Files.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i < Rows.Count).Select(i => Rows[i]).ToList();
            var set = on ?? !rows.All(Ticked.Contains);
            foreach (var f in rows) if (set) Ticked.Add(f); else Ticked.Remove(f);
            Changed();
        }

        void TickGroup(CleanupGroup group)
        {
            var files = Result.Files.Where(f => f.Group == group).ToList();
            var set = !files.All(Ticked.Contains);
            foreach (var f in files) if (set) Ticked.Add(f); else Ticked.Remove(f);
            Changed();
        }

        void Changed() { Groups.Invalidate(); Files.Invalidate(); Buttons(); Status.Text = Summary(); }

        void Open(CleanupFile f)
        {
            if (ViewShape != null && f.Path.EndsWith(".s", StringComparison.OrdinalIgnoreCase)) ViewShape(f.Path); else Explore(f);
        }

        void Explore(CleanupFile f)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + f.Path + "\"") { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { Status.Text = e.Message; }
        }

        // ------------------------------------------------------------------ what is done with the ticked files

        void Take(bool move)
        {
            var files = Result.Files.Where(Ticked.Contains).ToList();
            if (files.Count == 0) return;
            string Say(string text) => Status.Text = text;
            if (RouteAccess.ReadOnly) { Say(RouteAccess.Message + " " + RouteAccess.HowTo); return; }
            if (Blocked() is string why) { Say(why); return; }
            if (RouteCleanup.ChangedSince(RoutePath, LookedAt) is string changed) { Say(changed + " was written after the look. Press Look again first: a file of the list may be in use now."); return; }
            string target = null;
            if (move)
            {
                using (var dialog = new FolderBrowserDialog { Description = "A folder outside the route. ORE makes a new folder in it for these files.", UseDescriptionForTitle = true })
                {
                    if (Modal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
                    var chosen = Path.GetFullPath(dialog.SelectedPath).TrimEnd('\\', '/') + "\\";
                    if (chosen.StartsWith(Path.GetFullPath(RoutePath).TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase)) { Say("Choose a folder outside the route."); return; }
                    target = Path.Combine(chosen, Path.GetFileName(RoutePath.TrimEnd('\\', '/')) + " unused files " + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture));
                }
            }
            var groups = files.GroupBy(f => f.Group).Select(g => "   " + N(g.Count()) + "   " + RouteUsage.Title(g.Key));
            var care = new List<string>();
            if (files.Any(f => f.Group == CleanupGroup.TilesWithoutWorld)) care.Add("Terrain tiles without a .w file are still shown in Open Rails. Without them there is a hole in the ground.");
            if (files.Any(f => f.Group == CleanupGroup.Paths)) care.Add("Paths can still be chosen in Open Rails to explore the route.");
            if (files.Any(f => f.Group == CleanupGroup.SecondFormat)) care.Add("MSTS can't show a texture without its .ace file.");
            if (files.Any(f => f.Group == CleanupGroup.Library)) care.Add("Files of the library can then no longer be placed in the editor.");
            if (files.Any(f => f.Group == CleanupGroup.Other)) care.Add("ORE does not know what the other files are for.");
            if (Result.Unread.Count > 0) care.Add(Result.Unread.Count + " files could not be read: what only they use is in the list too.");
            var text = (move ? "Move " : "Delete ") + N(files.Count) + (files.Count == 1 ? " file" : " files") + " (" + RouteCleanup.Size(files.Sum(f => f.Size)) + ")" + (move ? " to\r\n" + target : "") + "?\r\n\r\n" + string.Join("\r\n", groups)
                + (care.Count > 0 ? "\r\n\r\n" + string.Join("\r\n", care) : "") + (move ? "\r\n\r\nTo undo it, copy them back into the route folder." : "\r\n\r\nNo backups are made. This can't be undone.");
            if (Modal(() => MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, move ? MessageBoxIcon.Question : MessageBoxIcon.Warning, move ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2)) != DialogResult.Yes) return;

            (List<CleanupFile> Gone, List<string> Problems) done = (new List<CleanupFile>(), new List<string>());
            try { Modal(() => ProgressWait.Run(this, move ? "Moving files" : "Deleting files", files.Count, n => done = RouteCleanup.Take(files, target, n))); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { done.Problems.Add(e.Message); }
            var gone = new HashSet<CleanupFile>(done.Gone);
            Result.Files.RemoveAll(gone.Contains); Ticked.ExceptWith(gone);
            Result.FilesLooked -= gone.Count; Result.BytesLooked -= gone.Sum(f => f.Size);
            Trace.TraceInformation("ORE unused files: {0} {1} files, {2}{3}", move ? "moved" : "deleted", gone.Count, RouteCleanup.Size(gone.Sum(f => f.Size)), move ? ", to " + target : "");
            foreach (var p in done.Problems) Trace.TraceWarning("ORE unused files: {0}", p);
            Fill(); Buttons();
            Say((move ? "Moved " : "Deleted ") + N(gone.Count) + " files, " + RouteCleanup.Size(gone.Sum(f => f.Size)) + (move ? ", to " + target : "") + "." + (done.Problems.Count > 0 ? " " + done.Problems.Count + " could not be " + (move ? "moved" : "deleted") + "." : ""));
            if (done.Problems.Count > 0) Modal(() => { ReportWindow.Show(this, "ORE - files that stayed", string.Join("\r\n", done.Problems)); return DialogResult.OK; });
        }

        void Save()
        {
            using (var dialog = new SaveFileDialog { Filter = "Text|*.txt", FileName = Path.GetFileName(RoutePath.TrimEnd('\\', '/')) + " unused and missing files.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (Modal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
                try { File.WriteAllText(dialog.FileName, RouteCleanup.Report(RoutePath, Result)); Status.Text = "Saved: " + dialog.FileName; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Status.Text = "Not saved: " + e.Message; }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { Looking?.Cancel(); Watch.Stop(); base.OnFormClosed(e); }
        protected override void Dispose(bool disposing) { if (disposing) Watch.Dispose(); base.Dispose(disposing); }
    }
}
