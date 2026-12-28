// ORE - Other Route Editor
// File: Viewport/ShapeViewerKeys.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:37  Created. User: a button bar at the bottom with the Open Rails key of each named part that moves.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ORTS.Common.Input;
using ORTS.Settings;

namespace ORE
{
    /// <summary>A button for every kind of part that Open Rails moves with a key. The keys are those of the Open Rails settings, and work here
    /// too. A button is grey when nothing shown has such parts.</summary>
    sealed class MotionKeysBar : FlowLayoutPanel
    {
        sealed class Entry { public CheckBox Button; public KeyedMotion[] Kinds; public Keys Key; public string Tip; }

        readonly List<Entry> Entries = new List<Entry>();
        readonly ToolTip Tips = new ToolTip();
        List<ShownFile> Files = new List<ShownFile>();
        bool Filling;

        /// <summary>Something was switched on or off here.</summary>
        public event Action Switched;

        public MotionKeysBar()
        {
            Dock = DockStyle.Bottom; AutoSize = true; Padding = new Padding(4, 2, 0, 2);
            UserCommandInput[] commands = null;
            try { commands = new UserSettings(new string[0]).Input.Commands; }
            catch (Exception error) { Trace.TraceWarning("The key settings of Open Rails were not read: {0}", error.Message); }
            foreach (var kinds in KeyedMotion.All.GroupBy(k => k.Command))
            {
                var first = kinds.First();
                var input = first.Command == null ? null : commands?[(int)first.Command.Value] as UserCommandKeyInput;
                var text = KeyOf(input) == Microsoft.Xna.Framework.Input.Keys.None ? "" : Short(input.ToString());
                var button = new CheckBox { Appearance = Appearance.Button, AutoSize = true, Text = first.Label + (text.Length > 0 ? " (" + text + ")" : ""), Margin = new Padding(0, 2, 3, 2), UseMnemonic = false, Enabled = false, TextAlign = ContentAlignment.MiddleCenter };
                var entry = new Entry
                {
                    Button = button, Kinds = kinds.ToArray(), Key = Of(input),
                    Tip = "Parts whose names begin with " + string.Join(", ", kinds.SelectMany(k => k.Names)) + (first.Command == null ? ", and what turns with them; in Open Rails they turn while the train runs" : ""),
                };
                button.CheckedChanged += (s, e) => { if (!Filling) Switch(entry, button.Checked); };
                Tips.SetToolTip(button, entry.Tip);
                Entries.Add(entry);
                Controls.Add(button);
            }
        }

        static string Short(string keys) => keys.Replace("Control", "Ctrl").Replace(" + ", "+");

        /// <summary>The settings name a key by its place on the keyboard, or by its letter.</summary>
        static Microsoft.Xna.Framework.Input.Keys KeyOf(UserCommandKeyInput input) => input == null ? 0
            : input.VirtualKey != Microsoft.Xna.Framework.Input.Keys.None ? input.VirtualKey : InputSettings.GetScanCodeKeys(input.ScanCode);

        static Keys Of(UserCommandKeyInput input) => input == null ? Keys.None
            : KeyOf(input) == 0 ? Keys.None : (Keys)(int)KeyOf(input) | (input.Shift ? Keys.Shift : 0) | (input.Control ? Keys.Control : 0) | (input.Alt ? Keys.Alt : 0);

        IEnumerable<ShownMotion> Motions(Entry entry) => Files.SelectMany(f => f.Motions).Where(m => m.Key != null && entry.Kinds.Contains(m.Key));

        void Switch(Entry entry, bool on)
        {
            foreach (var m in Motions(entry)) m.Mode = !on ? MotionMode.Off : m.Key.Runs ? MotionMode.Loop : MotionMode.On;
            Switched?.Invoke();
        }

        public void Set(List<ShownFile> files) { Files = files; Follow(); }

        /// <summary>The buttons as the animations are now.</summary>
        public void Follow()
        {
            Filling = true;
            foreach (var e in Entries)
            {
                var motions = Motions(e).ToList();
                e.Button.Enabled = motions.Count > 0;
                e.Button.Checked = motions.Any(m => m.Mode != MotionMode.Off);
            }
            Filling = false;
        }

        /// <summary>Its key was pressed.</summary>
        public bool Press(Keys keys)
        {
            var entry = Entries.FirstOrDefault(e => e.Key == keys && e.Key != Keys.None && e.Button.Enabled);
            if (entry == null) return false;
            entry.Button.Checked = !entry.Button.Checked;
            return true;
        }

        protected override void Dispose(bool disposing) { if (disposing) Tips.Dispose(); base.Dispose(disposing); }
    }
}
