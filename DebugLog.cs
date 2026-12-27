// ORE - Other Route Editor
// File: DebugLog.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:17 UTC  Created (user 2026-12-23: an enhanced debug output option in Settings, saved to the existing log).
//                         Settings > General > Log level: minimal (no warnings), normal, debug. Debug lines go to OreLog marked "[debug <topic>]"; when it is off
//                         each hook costs one check of On. Topics: settings, key, menu, edit, select, tdb, dialog, message,
//                         file, slow, state, exception.
//   2026-12-27 02:36 UTC  Chosen: told of every menu item that is clicked (leaves a spike path).
//   2026-12-27 14:03 UTC  Memory: also the memory reserved by the program, which includes the graphics driver's part that Windows moved to disk.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace ORE
{
    public static class DebugLog
    {
        /// <summary>Log level debug. Checked before a hook makes its text.</summary>
        public static volatile bool On;

        /// <summary>Log level minimal: the log file gets ORE's own steps and errors, no warnings or information lines.</summary>
        public static volatile bool Minimal;

        const int MaxExceptions = 500;
        static readonly object Sync = new object();
        static readonly Dictionary<string, int> Exceptions = new Dictionary<string, int>(StringComparer.Ordinal);
        static bool Hooked;
        [ThreadStatic] static bool InHandler;

        /// <summary>Read the setting; at start, and after Settings is saved or a route's own settings are read.</summary>
        public static void Refresh() => Apply(EditorSettings.Current.GetString("logLevel", "normal").Trim());

        /// <summary>minimal, normal or debug.</summary>
        public static void Apply(string level)
        {
            var on = string.Equals(level, "debug", StringComparison.OrdinalIgnoreCase);
            var minimal = string.Equals(level, "minimal", StringComparison.OrdinalIgnoreCase);
            if (on == On && minimal == Minimal) return;
            Minimal = minimal;
            On = on;
            lock (Sync)
            {
                if (on && !Hooked) AppDomain.CurrentDomain.FirstChanceException += (s, e) => Thrown(e.Exception);
                Hooked |= on;
            }
            OreLog.Write("Log level " + (on ? "debug" : minimal ? "minimal (warnings are only in the Warnings window, F10)" : "normal"));
            if (!on) return;
            foreach (var d in EditorSettings.Current.Definitions)
            {
                var value = EditorSettings.Current.GetText(d.Key);
                if (value != d.DefaultText) Write("settings", d.Section + " / " + d.Key + " = " + value);
            }
        }

        public static void Write(string topic, string text)
        {
            if (On) OreLog.Write(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  [debug " + topic + "] " + text);
        }

        /// <summary>Every exception as it is thrown, also those that are caught and handled: the 1st, 10th, 100th ... time.</summary>
        static void Thrown(Exception error)
        {
            if (!On || InHandler) return;
            InHandler = true;
            try
            {
                var at = (error.StackTrace ?? "").Split('\n')[0].Trim();
                var key = error.GetType().Name + ": " + error.Message + "  " + at;
                int count;
                lock (Sync)
                {
                    if (!Exceptions.TryGetValue(key, out count) && Exceptions.Count >= MaxExceptions) return;
                    Exceptions[key] = ++count;
                }
                var step = 1;
                while (step < count && step < 1000000000) step *= 10;
                if (step == count) Write("exception", key + (count > 1 ? "  (" + count + " times)" : ""));
            }
            catch (Exception)
            {
                // Nothing thrown while an exception is being reported may reach the program.
            }
            finally
            {
                InHandler = false;
            }
        }

        /// <summary>A menu item was chosen (with the log off too); comes before the item does its work.</summary>
        public static event Action<ToolStripItem> Chosen;

        /// <summary>Write the menu items that are clicked, also in submenus that are filled when they open.</summary>
        public static void Watch(ToolStrip menu)
        {
            menu.ItemClicked += (s, e) => Clicked(e.ClickedItem);
            foreach (var item in menu.Items.OfType<ToolStripDropDownItem>()) Watch(item);
        }

        static void Watch(ToolStripDropDownItem item)
        {
            item.DropDownItemClicked += (s, e) => Clicked(e.ClickedItem);
            var known = new HashSet<ToolStripItem>();
            void Children()
            {
                foreach (var child in item.DropDownItems.OfType<ToolStripDropDownItem>())
                    if (known.Add(child)) Watch(child);
            }
            Children();
            item.DropDownOpened += (s, e) => { known.RemoveWhere(k => k.IsDisposed || k.OwnerItem != item); Children(); };
        }

        static void Clicked(ToolStripItem item)
        {
            if (item == null || !item.Enabled || (item is ToolStripDropDownItem d && d.HasDropDownItems)) return;
            Chosen?.Invoke(item);
            if (!On) return;
            var path = new List<string>();
            for (var i = item; i != null; i = i.OwnerItem) path.Insert(0, (i.Text ?? "").Replace("&", ""));
            Write("menu", string.Join(" > ", path));
        }

        /// <summary>Memory and thread numbers of the program.</summary>
        public static string Memory()
        {
            using (var p = Process.GetCurrentProcess())
                return string.Format(CultureInfo.InvariantCulture, "memory {0} MB (.NET {1} MB, reserved {7} MB), handles {2}, threads {3}, collections {4}/{5}/{6}",
                    p.WorkingSet64 >> 20, GC.GetTotalMemory(false) >> 20, p.HandleCount, p.Threads.Count, GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), p.PrivateMemorySize64 >> 20);
        }
    }
}
