// ORE - Other Route Editor
// File: Viewport/EditorKeysInput.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:37 UTC  Created (P6 user key map). The updater-thread side of EditorKeys: Pressed(command) /
//                         Down(command) test the command's active bindings against the 3D view's keyboard (ORTS
//                         UserInput), with exact modifiers unless the binding says Any. With [Keys] UseOrtsCameraKeys the
//                         camera commands read Open Rails' own key settings instead (UserInput.IsDown(UserCommand)).
//                         MenuShortcut / Bind: menu items take their shortcut from the key map (moved here so the
//                         command table compiles without WinForms for the tests).
//   2026-12-22 18:49 UTC  Bind: textOnly for keys the 3D view handles itself (cut and fill, Y / Alt+Y).
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).
//   2026-12-23 19:00 UTC  Hint / Follow: buttons and pane titles show the key mapped now (user).
//   2026-12-27 02:36 UTC  PressedOtherThan: a key of any command outside some groups (leaves a spike path).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Input;
using ORTS.Common.Input;
using Orts.Viewer3D;

namespace ORE
{
    public static partial class EditorKeys
    {
        static readonly Dictionary<string, UserCommand> OrtsCamera = new Dictionary<string, UserCommand>(StringComparer.OrdinalIgnoreCase)
        {
            { "CameraForward", UserCommand.CameraZoomIn }, { "CameraBack", UserCommand.CameraZoomOut },
            { "CameraLeft", UserCommand.CameraPanLeft }, { "CameraRight", UserCommand.CameraPanRight },
            { "CameraUp", UserCommand.CameraPanUp }, { "CameraDown", UserCommand.CameraPanDown },
            { "CameraFast", UserCommand.CameraMoveFast }, { "CameraSlow", UserCommand.CameraMoveSlow },
        };

        /// <summary>Ctrl / Shift / Alt held now in the 3D view.</summary>
        public static KeyMods CurrentMods()
        {
            var mods = KeyMods.None;
            if (UserInput.IsKeyDown(Keys.LeftControl) || UserInput.IsKeyDown(Keys.RightControl)) mods |= KeyMods.Ctrl;
            if (UserInput.IsKeyDown(Keys.LeftShift) || UserInput.IsKeyDown(Keys.RightShift)) mods |= KeyMods.Shift;
            if (UserInput.IsKeyDown(Keys.LeftAlt) || UserInput.IsKeyDown(Keys.RightAlt)) mods |= KeyMods.Alt;
            return mods;
        }

        static bool ModsMatch(KeyChord chord, KeyMods now)
        {
            if (chord.Any) return true;
            // A binding on a modifier key itself (e.g. LeftShift) only asks for that key.
            if (IsModifierKey(chord.Key)) return true;
            return chord.Mods == now;
        }

        static bool IsModifierKey(Keys k) => k == Keys.LeftShift || k == Keys.RightShift || k == Keys.LeftControl || k == Keys.RightControl
            || k == Keys.LeftAlt || k == Keys.RightAlt;

        static bool UsesOrts(string name, out UserCommand command)
        {
            command = default;
            return UseOrtsCameraKeys && OrtsCamera.TryGetValue(name, out command);
        }

        /// <summary>Updater thread: the command's key went down this frame (with the right modifiers).</summary>
        public static bool Pressed(string name)
        {
            if (UsesOrts(name, out var oc)) return Report(name, UserInput.IsPressed(oc));
            var now = CurrentMods();
            foreach (var chord in Binding(name))
                if (UserInput.IsKeyPressed(chord.Key) && ModsMatch(chord, now)) return Report(name, true);
            return false;
        }

        /// <summary>Updater thread: a key was pressed that belongs to a command outside these groups. A chord with Ctrl, Shift or Alt of its
        /// own counts for its command, also when a camera key is in it (Ctrl+S); Esc is left to what is going on.</summary>
        public static bool PressedOtherThan(params string[] groups)
        {
            var now = CurrentMods();
            bool Hit(KeyChord chord) => UserInput.IsKeyPressed(chord.Key) && ModsMatch(chord, now);
            var own = new Lazy<bool>(() => All.Where(c => groups.Contains(c.Group)).Any(c => UsesOrts(c.Name, out var oc) ? UserInput.IsPressed(oc) : Binding(c.Name).Any(Hit)));
            foreach (var command in All)
            {
                if (groups.Contains(command.Group)) continue;
                foreach (var chord in Binding(command.Name))
                    if (chord.Key != Keys.Escape && Hit(chord) && (!chord.Any && chord.Mods != KeyMods.None || !own.Value)) return true;
            }
            return false;
        }

        static bool Report(string name, bool pressed)
        {
            if (pressed && DebugLog.On) DebugLog.Write("key", name);
            return pressed;
        }

        /// <summary>Updater thread: the command's key is held (with the right modifiers).</summary>
        public static bool Down(string name)
        {
            if (UsesOrts(name, out var oc)) return UserInput.IsDown(oc);
            var now = CurrentMods();
            foreach (var chord in Binding(name))
                if (UserInput.IsKeyDown(chord.Key) && ModsMatch(chord, now)) return true;
            return false;
        }

        // ------------------------------------------------------------------ menus

        /// <summary>WinForms shortcut for a command's first binding (XNA key codes are Windows virtual-key codes).</summary>
        public static System.Windows.Forms.Keys MenuShortcut(string name)
        {
            var b = Binding(name);
            if (b.Count == 0) return System.Windows.Forms.Keys.None;
            var c = b[0];
            var keys = (System.Windows.Forms.Keys)(int)c.Key;
            if ((c.Mods & KeyMods.Ctrl) != 0) keys |= System.Windows.Forms.Keys.Control;
            if ((c.Mods & KeyMods.Shift) != 0) keys |= System.Windows.Forms.Keys.Shift;
            if ((c.Mods & KeyMods.Alt) != 0) keys |= System.Windows.Forms.Keys.Alt;
            return keys;
        }

        /// <summary>" (E)" for a button or title, "" when the command has no key.</summary>
        public static string Hint(string name)
        {
            var keys = Binding(name);
            return keys.Count == 0 ? "" : " (" + KeyNames.Format(keys[0]) + ")";
        }

        /// <summary>Runs update now and whenever the key map changes, on the control's thread, until the control is gone.</summary>
        public static void Follow(System.Windows.Forms.Control owner, Action update)
        {
            update();
            void OnChanged()
            {
                if (owner.IsDisposed) return;
                if (owner.IsHandleCreated && owner.InvokeRequired) owner.BeginInvoke(update); else update();
            }
            Changed += OnChanged;
            owner.Disposed += (s, e) => Changed -= OnChanged;
        }

        /// <summary>Menu items with a shortcut: re-read when the key map changes. Plain keys without Ctrl / Alt / F-keys can't be
        /// WinForms shortcuts; those show as text only (the 3D view handles them).</summary>
        /// <param name="textOnly">The 3D view handles the key itself: show it, but never let the menu act on it too.</param>
        public static void Bind(System.Windows.Forms.ToolStripMenuItem item, string name, bool textOnly = false)
        {
            void Update()
            {
                if (textOnly) { item.ShortcutKeyDisplayString = BindingText(name); return; }
                var keys = MenuShortcut(name);
                var mods = keys & System.Windows.Forms.Keys.Modifiers;
                var code = keys & System.Windows.Forms.Keys.KeyCode;
                var valid = keys != System.Windows.Forms.Keys.None && (mods != 0 || (code >= System.Windows.Forms.Keys.F1 && code <= System.Windows.Forms.Keys.F24)
                    || code == System.Windows.Forms.Keys.Delete || code == System.Windows.Forms.Keys.Insert);
                try
                {
                    item.ShortcutKeys = valid ? keys : System.Windows.Forms.Keys.None;
                    item.ShortcutKeyDisplayString = valid ? null : BindingText(name);
                }
                catch (Exception) { item.ShortcutKeys = System.Windows.Forms.Keys.None; item.ShortcutKeyDisplayString = BindingText(name); }
            }
            Update();
            Changed += () =>
            {
                var owner = item.Owner;
                if (owner != null && owner.InvokeRequired) owner.BeginInvoke((Action)Update); else Update();
            };
        }
    }
}
