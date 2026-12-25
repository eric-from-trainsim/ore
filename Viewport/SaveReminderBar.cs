// ORE - Other Route Editor
// File: Viewport/SaveReminderBar.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:06 UTC  Created (user request): status bar along the bottom of the 3D window with the save reminder and a
//                         Save now button. Hidden until SaveReminder says a reminder is due, and hidden again by a save.
//                         Limits: Settings > General saveReminderItems (25) and saveReminderMinutes (15).

using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>The save reminder bar. All calls on the UI (render) thread.</summary>
    public sealed class SaveReminderBar : IDisposable
    {
        /// <summary>No key or mouse input for this long = the user is away.</summary>
        const double IdleSeconds = 60;

        readonly SaveReminder Reminder = new SaveReminder();
        readonly Func<int> UnsavedCount;
        readonly StatusStrip Strip;
        readonly ToolStripStatusLabel Message;
        readonly Stopwatch Clock = Stopwatch.StartNew();
        double LastTick;

        public SaveReminderBar(Form gameForm, Func<int> unsavedCount, Action save)
        {
            UnsavedCount = unsavedCount;
            // A tool strip never takes the keyboard focus, so the 3D view keeps its keys.
            Strip = new StatusStrip { Name = "OreSaveReminder", Dock = DockStyle.Bottom, SizingGrip = false, Visible = false, ShowItemToolTips = true, BackColor = Color.FromArgb(255, 236, 160) };
            Message = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.Black };
            var saveNow = new ToolStripButton("Save now") { DisplayStyle = ToolStripItemDisplayStyle.Text, ForeColor = Color.Black, ToolTipText = "Same as File > Save" };
            saveNow.Font = new Font(saveNow.Font, FontStyle.Bold);
            saveNow.Click += (s, e) => save();
            Strip.Items.Add(Message);
            Strip.Items.Add(saveNow);
            gameForm.Controls.Add(Strip);
            EditorLayout.KeepViewLast();
        }

        /// <summary>Every frame; does its work about once a second.</summary>
        public void Update()
        {
            var now = Clock.Elapsed.TotalSeconds;
            if (now - LastTick < 1) return;
            var elapsed = now - LastTick;
            LastTick = now;
            var settings = EditorSettings.Current;
            Reminder.Tick(elapsed, UnsavedCount(), UserActive(), settings.GetInt("saveReminderItems", 25), settings.GetInt("saveReminderMinutes", 15));
            Show();
        }

        /// <summary>A save went through.</summary>
        public void Saved()
        {
            Reminder.Saved(UnsavedCount());
            Show();
        }

        void Show()
        {
            if (Strip.IsDisposed) return;
            if (Reminder.Due && Message.Text != Reminder.Text)
                Message.Text = Reminder.Text;
            if (Strip.Visible != Reminder.Due)
                Strip.Visible = Reminder.Due; // the 3D view gives up or takes back the bar's height
        }

        /// <summary>One of ORE's windows is in front and there was key or mouse input in the last minute.</summary>
        static bool UserActive()
        {
            if (Form.ActiveForm == null) return false;
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return true;
            return unchecked((uint)Environment.TickCount - info.Time) < IdleSeconds * 1000;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }

        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LastInputInfo info);

        public void Dispose() => Strip.Dispose();
    }
}
