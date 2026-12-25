// ORE - Other Route Editor
// File: Viewport/SaveReminder.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:06 UTC  Created (user request): decides when to remind the user to save, after 25 changed items or
//                         15 minutes of active use with unsaved changes. Cleared by a save. No window code here, so
//                         Tests/P6Tests can run it; the bar itself is in SaveReminderBar.cs.

using System;

namespace ORE
{
    /// <summary>When is a save reminder due? Fed about once a second with the unsaved count and whether the user is active.</summary>
    public sealed class SaveReminder
    {
        /// <summary>Longest time one Tick may add, so a stall (a dialog, a long load) is not counted as use.</summary>
        public const double MaxStepSeconds = 5;

        /// <summary>Changes that were left out of the last save (Save can leave World or Terrain out).</summary>
        int leftOut;

        /// <summary>True from the moment the reminder is due until a save, or until nothing is unsaved any more.</summary>
        public bool Due { get; private set; }
        /// <summary>Changes since the last save.</summary>
        public int Changed { get; private set; }
        /// <summary>Active use since the first of those changes.</summary>
        public double ActiveSeconds { get; private set; }

        /// <summary>itemLimit / minuteLimit: 0 or less turns that reason off.</summary>
        public void Tick(double elapsedSeconds, int unsaved, bool active, int itemLimit, double minuteLimit)
        {
            leftOut = Math.Min(leftOut, Math.Max(0, unsaved)); // undone since that save
            Changed = Math.Max(0, unsaved) - leftOut;
            if (Changed == 0)
            {
                ActiveSeconds = 0;
                Due = false;
                return;
            }
            if (active && elapsedSeconds > 0)
                ActiveSeconds += Math.Min(elapsedSeconds, MaxStepSeconds);
            var byItems = itemLimit > 0 && Changed >= itemLimit;
            var byTime = minuteLimit > 0 && ActiveSeconds >= minuteLimit * 60;
            if (itemLimit <= 0 && minuteLimit <= 0)
                Due = false; // both turned off in Settings while the bar was up
            else if (byItems || byTime)
                Due = true;
        }

        /// <summary>A save went through; stillUnsaved = what the user left out of it.</summary>
        public void Saved(int stillUnsaved)
        {
            leftOut = Math.Max(0, stillUnsaved);
            Changed = 0;
            ActiveSeconds = 0;
            Due = false;
        }

        public string Text
        {
            get
            {
                var minutes = (int)(ActiveSeconds / 60);
                return "Reminder: " + Changed + (Changed == 1 ? " unsaved change" : " unsaved changes")
                    + (minutes >= 1 ? " over " + minutes + (minutes == 1 ? " minute" : " minutes") + " of editing" : "") + ". Save your work.";
            }
        }
    }
}
