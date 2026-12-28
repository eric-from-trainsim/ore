// ORE - Other Route Editor
// File: Viewport/ProgressWait.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 19:16 UTC  Created. User: ORE froze while saving. A save that deleted the 11,676 files of 584 removed tiles
//                         took 98 seconds without a sign of life. Such work now runs beside a small window with a progress bar.

using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>A window with a progress bar that stays until some work on files is done. The work runs on a thread of its own;
    /// it must not be broken off halfway, so the window has no Cancel and can't be closed before the end.</summary>
    public sealed class ProgressWait : Form
    {
        readonly string Text1;
        readonly int Total;
        readonly Label Line = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
        readonly ProgressBar Bar = new ProgressBar { Dock = DockStyle.Top, Height = 20 };
        readonly Timer Clock = new Timer { Interval = 100 };
        volatile int Done;
        Task Work;

        ProgressWait(string text, int total)
        {
            Text1 = text; Total = Math.Max(1, total);
            Text = "ORE"; FormBorderStyle = FormBorderStyle.FixedDialog; ControlBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(420, 72); Padding = new Padding(12);
            Bar.Maximum = Total;
            Controls.Add(Bar); Controls.Add(Line);
            Clock.Tick += (s, e) => Look();
            Look();
        }

        void Look()
        {
            var done = Math.Min(Done, Total);
            Bar.Value = done;
            Line.Text = Text1 + ": " + done.ToString("N0", CultureInfo.InvariantCulture) + " of " + Total.ToString("N0", CultureInfo.InvariantCulture);
            if (Work != null && Work.IsCompleted) { Clock.Stop(); DialogResult = DialogResult.OK; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Work != null && !Work.IsCompleted) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Clock.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>Runs the work, which reports how many of total are done, and comes back at its end. Its error, if any, is thrown here.</summary>
        public static DialogResult Run(IWin32Window owner, string text, int total, Action<Action<int>> work)
        {
            using (var form = new ProgressWait(text, total))
            {
                form.Work = Task.Run(() => work(n => form.Done = n));
                form.Clock.Start();
                form.ShowDialog(owner);
                // Whatever closed the window: nothing goes on before the work has ended.
                try { form.Work.Wait(); }
                catch (AggregateException e) { ExceptionDispatchInfo.Capture(e.InnerException ?? e).Throw(); }
                return DialogResult.OK;
            }
        }
    }
}
