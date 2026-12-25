// ORE - Other Route Editor
// File: Viewport/TurntableCheckWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 05:51 UTC  Created. Results of Tools > Check turntables (TurntableCheck.cs): one row per finding with
//                         its fix; tick rows and "Fix ticked" applies their fixes (each undoable, Ctrl+S saves
//                         turntables.dat with a .bak). Double-click a row to move the camera to the track piece.
//                         "Check again" reads the .w files again.
//   2026-12-17 06:31 UTC  The comparison runs in the background (user: the check hung the 3D window and ORE closed).
//   2026-12-17 06:41 UTC  At most 500 rows listed (filling thousands blocked the 3D window and ORE closed).
//   2026-12-17 06:41 UTC  The list is filled under watchdog dispensation (GameStateOreEditor.RunGuarded).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    public sealed class TurntableCheckWindow : Form
    {
        readonly Viewer Viewer;
        readonly Func<Action<TurntableCheck.ScanResult>, bool> Rescan;
        TurntableCheck.ScanResult Scan;
        List<TurntableCheck.Finding> Findings = new List<TurntableCheck.Finding>();
        readonly ListView List;
        readonly Label Status;
        readonly Button FixButton, AgainButton, CloseButton;

        public TurntableCheckWindow(Viewer viewer, TurntableCheck.ScanResult scan, Func<Action<TurntableCheck.ScanResult>, bool> rescan)
        {
            Viewer = viewer;
            Scan = scan;
            Rescan = rescan;
            Text = "ORE - turntable check";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(900, 360);
            MinimumSize = new Size(500, 200);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };

            List = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };
            List.Columns.Add("", 70);
            List.Columns.Add("Table", 260);
            List.Columns.Add("Problem", 380);
            List.Columns.Add("Fix", 170);
            List.DoubleClick += (s, e) => GoToSelected();

            Status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 7, 0, 0) };
            FixButton = new Button { Text = "Fix ticked", AutoSize = true };
            AgainButton = new Button { Text = "Check again", AutoSize = true };
            CloseButton = new Button { Text = "Close", AutoSize = true };
            new ToolTip().SetToolTip(FixButton, "Apply the fixes of the ticked rows to turntables.dat (undoable; Ctrl+S saves, with a .bak)");
            new ToolTip().SetToolTip(AgainButton, "Read the route's .w files again and repeat the check");
            FixButton.Click += (s, e) => FixTicked();
            AgainButton.Click += (s, e) => CheckAgain();
            CloseButton.Click += (s, e) => Close();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4), WrapContents = false };
            buttons.Controls.Add(FixButton);
            buttons.Controls.Add(AgainButton);
            buttons.Controls.Add(CloseButton);
            buttons.Controls.Add(Status);
            Controls.Add(List);
            Controls.Add(buttons);
            Refill();
        }

        /// <summary>Compare again (no new .w read) and show the findings.</summary>
        void Refill(string prefix = "")
        {
            // Compare off the 3D window's thread (it is also this window's thread): a long run there hangs the viewer.
            FixButton.Enabled = false;
            Status.Text = prefix + "Checking...";
            var scan = Scan;
            var simulator = Viewer.Simulator;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<TurntableCheck.Finding> findings = null;
                string error = null;
                try
                {
                    findings = TurntableCheck.Check(simulator, scan);
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed)
                            return;
                        if (error != null)
                        {
                            Findings = new List<TurntableCheck.Finding>();
                            List.Items.Clear();
                            Status.Text = "Check failed: " + error;
                            return;
                        }
                        Findings = findings;
                        var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
                        if (state != null)
                            state.RunGuarded(() => ShowFindings(prefix));
                        else
                            ShowFindings(prefix);
                    }));
                }
                catch (InvalidOperationException)
                {
                    // Window closed meanwhile.
                }
            });
        }

        void ShowFindings(string prefix)
        {
            List.BeginUpdate();
            List.Items.Clear();
            foreach (var finding in Findings.Take(MaxRows))
            {
                var item = new ListViewItem(new[] { finding.Severity.ToString(), finding.Table, finding.Problem, finding.FixText ?? "(fix by hand)" }) { Tag = finding };
                item.ForeColor = finding.Severity == TurntableCheck.Severity.Error ? Color.DarkRed : finding.Severity == TurntableCheck.Severity.Warning ? Color.DarkOrange : SystemColors.WindowText;
                item.Checked = false;
                List.Items.Add(item);
            }
            List.EndUpdate();
            var fixable = Findings.Count(f => f.Fix != null);
            Status.Text = prefix + (Findings.Count == 0
                ? string.Format("No problems: {0} .w files, {1} table(s) in turntables.dat.", Scan.WorldFiles, TurntableEdits.CountInfo().Blocks)
                : string.Format("{0} finding(s), {1} with a fix. {2} .w files read.{3}", Findings.Count, fixable, Scan.WorldFiles,
                    Scan.Problems.Count > 0 ? " " + Scan.Problems.Count + " .w file(s) could not be read (see the log)." : ""));
            if (Findings.Count > MaxRows)
                Status.Text += " Only the first " + MaxRows + " are listed.";
            FixButton.Enabled = fixable > 0;
        }

        /// <summary>A very long list would block the 3D window (same thread) while it fills.</summary>
        const int MaxRows = 500;

        void FixTicked()
        {
            var ticked = List.CheckedItems.Cast<ListViewItem>().Select(i => (TurntableCheck.Finding)i.Tag).Where(f => f.Fix != null).ToList();
            if (ticked.Count == 0)
            {
                Status.Text = "Tick the rows to fix first.";
                return;
            }
            // The count fix last, after entries were added or removed.
            var done = 0;
            foreach (var finding in ticked.OrderBy(f => f.Table == "turntables.dat" ? 1 : 0))
            {
                try
                {
                    if (finding.Fix())
                        done++;
                }
                catch (Exception error)
                {
                    ORE.OreLog.Step("Turntable check fix failed: " + error.Message);
                }
            }
            Refill(done + " fix(es) applied - Ctrl+S writes turntables.dat; File > Reopen shows them in 3D. ");
        }

        void CheckAgain()
        {
            AgainButton.Enabled = false;
            Status.Text = "Reading the .w files again...";
            var started = Rescan(scan =>
            {
                if (IsDisposed)
                    return;
                Scan = scan;
                AgainButton.Enabled = true;
                Refill();
            });
            if (!started)
                AgainButton.Enabled = true;
        }

        void GoToSelected()
        {
            if (List.SelectedItems.Count == 0 || !(List.SelectedItems[0].Tag is TurntableCheck.Finding finding) || finding.Place == null)
                return;
            Viewer.EditorCamera?.LookAt(finding.Place.Value);
        }
    }
}
