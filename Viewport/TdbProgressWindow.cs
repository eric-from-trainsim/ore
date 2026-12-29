// ORE - Other Route Editor
// File: Viewport/TdbProgressWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 17:26 UTC  Created. User: a progress indicator while the track database is checked or rebuilt.

using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    /// <summary>A small window with a bar, the step and the time while the track database is checked or rebuilt in the background.
    /// It appears when the work takes longer than half a second and goes by itself at the end. It does not take the keys from the
    /// 3D window. Hide only puts the window away; the work goes on.</summary>
    public sealed class TdbProgressWindow : Form
    {
        const int ShowAfter = 500;

        public readonly WorkProgress Progress = new WorkProgress();
        readonly IWin32Window Parent3D;
        readonly bool Modal3D;
        readonly Label Step = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        readonly Label Time = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        readonly ProgressBar Bar = new ProgressBar { Dock = DockStyle.Fill, Maximum = 1000 };
        readonly Button HideButton = new Button { Text = "Hide", AutoSize = true, Anchor = AnchorStyles.Right };
        readonly Timer Clock = new Timer { Interval = 100 };
        volatile bool Ended;
        bool Hidden;

        TdbProgressWindow(IWin32Window owner, string title, bool modal)
        {
            Parent3D = owner; Modal3D = modal;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedToolWindow; ControlBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font; Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(460, 110);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(10, 6, 10, 6) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            layout.Controls.Add(Step, 0, 0); layout.SetColumnSpan(Step, 2);
            layout.Controls.Add(Bar, 0, 1); layout.SetColumnSpan(Bar, 2);
            layout.Controls.Add(Time, 0, 2);
            if (!modal) layout.Controls.Add(HideButton, 1, 2);
            Controls.Add(layout);
            HideButton.Click += (s, e) => { Hidden = true; Hide(); };
            new ToolTip().SetToolTip(HideButton, "Put this window away; the work goes on and its result is shown at the end");
            Clock.Tick += (s, e) => Look();
        }

        protected override bool ShowWithoutActivation => !Modal3D;

        /// <summary>UI thread, before the work starts. The work follows Progress, and End is called when it is over.</summary>
        public static TdbProgressWindow Begin(IWin32Window owner, string title)
        {
            var window = new TdbProgressWindow(owner, title, false);
            window.Clock.Start();
            return window;
        }

        /// <summary>The work is over; any thread. The window goes at its next look.</summary>
        public void End() => Ended = true;

        /// <summary>Runs work on a thread of its own and comes back at its end; nothing else can be done meanwhile (a save).
        /// Its error, if any, is thrown here.</summary>
        public static void Run(IWin32Window owner, string title, Action work)
        {
            using (var window = new TdbProgressWindow(owner, title, true))
            {
                var task = Task.Run(() =>
                {
                    try { using (window.Progress.Follow()) work(); }
                    finally { window.Ended = true; }
                });
                try
                {
                    if (!task.Wait(ShowAfter))
                    {
                        window.Look();
                        window.Clock.Start();
                        window.ShowDialog(owner);
                        // Whatever closed the window: nothing goes on before the work has ended.
                        task.Wait();
                    }
                }
                catch (AggregateException e) { ExceptionDispatchInfo.Capture(e.InnerException ?? e).Throw(); }
            }
        }

        void Look()
        {
            if (Ended)
            {
                Clock.Stop();
                if (Modal3D) DialogResult = DialogResult.OK; else Dispose();
                return;
            }
            var time = Progress.Clock.Elapsed;
            if (!Modal3D && !Visible)
            {
                if (Hidden || time.TotalMilliseconds < ShowAfter) return;
                CenterOver();
                Show(Parent3D);
            }
            var (done, total) = Progress.Count;
            Step.Text = Progress.Text + (total > 0 ? ": " + done.ToString("N0", CultureInfo.InvariantCulture) + " of " + total.ToString("N0", CultureInfo.InvariantCulture) : "");
            // The bar never runs back.
            var now = Math.Max(Bar.Value, (int)(Progress.Fraction * Bar.Maximum));
            if (now != Bar.Value) Bar.Value = now;
            Time.Text = string.Format(CultureInfo.InvariantCulture, "{0} %, {1}:{2:00} so far", now * 100 / Bar.Maximum, (int)time.TotalMinutes, time.Seconds);
        }

        /// <summary>CenterParent works only for dialogs.</summary>
        void CenterOver()
        {
            if (!(Parent3D is Form form)) return;
            StartPosition = FormStartPosition.Manual;
            var b = form.Bounds;
            Location = new Point(b.Left + (b.Width - Width) / 2, b.Top + (b.Height - Height) / 2);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Modal3D && !Ended && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Clock.Dispose();
            base.Dispose(disposing);
        }
    }
}
