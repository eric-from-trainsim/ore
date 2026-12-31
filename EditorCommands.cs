// ORE - Other Route Editor
// File: EditorCommands.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:36 UTC  Created (P6 user key map). One table of every ORE key command (name, group, mode, pressed or
//                         held, default key, preset keys, description). Every key check in the editor asks
//                         this table (EditorKeys.Pressed / Down) and the menus take their shortcut from it, so a rebind
//                         works everywhere at once. Bindings: "Ctrl+G", "Shift+X", "Any+NumPad8" (any modifiers; the
//                         command reads them itself, e.g. Ctrl = fine step), several per command separated by ", ".
//                         Stored in ORE.ini [Keys] (only changed commands), preset in [Keys] Preset (see Presets).
//                         Conflicts: the same key in the same mode, or with a Global command, is refused; different
//                         modes may share a key (user, P6 decision 3). Camera keys: ORE's own by default (today's keys);
//                         [Keys] UseOrtsCameraKeys = true takes forward / back / left / right / up / down / fast / slow
//                         from Open Rails' key settings (Camera Zoom In / Out, Pan Left / Right / Up / Down, Move Fast /
//                         Slow). MSTS editor.iom import (binary SIMIS, DirectInput scan code per MSRE command name).
//   2026-12-21 23:51 UTC  EnsureLoaded (pages read [Keys] first), KeyListText (Help > Keys), MarkdownTable (KEYS.md table).
//   2026-12-21 23:54 UTC  Tests: a held Any+ key and a pressed Ctrl / Alt chord on the same key (camera S, Ctrl+S save) are not
//                         a clash; editor.iom import keeps one command per key (camera before object nudge on NumPad).
//   2026-12-21 23:56 UTC  PlanView default F3 (F6 is Open Rails' station / siding labels key in the 3D view).
//   2026-12-22 17:58 UTC  ConsistForward (=) and ConsistBack (-).
//   2026-12-22 18:48 UTC  User: cut and fill to track is Y (was F), terrain to track is Alt+Y (was Shift+F). MSTS' TModify (Y, fit terrain to
//                         the track) now stands for cut and fill in the MSRE preset and the editor.iom import, not for the Height tool.
//   2026-12-22 18:51 UTC  MSTS guide gaps G1 and G3: AlignGround H, AlignSlope N, AlignReset O; Tilt* on NumPad 8 2 4 6 in Rotate mode.
//   2026-12-23 17:05 UTC  User: B = terrain brush on / off.
//   2026-12-23 19:00 UTC  User: P places one piece and goes back to Select; PlaceRepeat (Alt+P) keeps placing.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: third key preset renamed Classic; its older name in ORE.ini or a keys file is still understood.
//   2026-12-25 22:53 UTC  User: SelectNextTrack (Alt+N).
//   2026-12-26 01:05 UTC  Y applies at once (no preview).
//   2026-12-26 01:53 UTC  User: SelectPreviousTrack (Ctrl+N), the opposite way of Alt+N.
//   2026-12-26 20:04 UTC  User: CameraFast and CameraSlow texts.
//   2026-12-29 03:36 UTC  7 = eraser, 8 = brush round / square (terrain brush).
//   2026-12-29 18:18 UTC  User: PaintLineToggle (9), the line tool for painted materials.
//   2026-12-29 19:47 UTC  User: PaintCapture (0), the ground inside the brush becomes a material.
//   2026-12-31 21:18 UTC  User: CutFillInBrush (Shift+Y; Alt+Y is terrain to track), cut and fill for the track inside the brush.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework.Input;

namespace ORE
{
    public enum CommandKind { Pressed, Held }

    [Flags]
    public enum KeyMods { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

    /// <summary>One key with its modifiers. Any = the modifiers are not checked (the command reads them itself).</summary>
    public struct KeyChord : IEquatable<KeyChord>
    {
        public Keys Key;
        public KeyMods Mods;
        public bool Any;

        public KeyChord(Keys key, KeyMods mods = KeyMods.None, bool any = false) { Key = key; Mods = mods; Any = any; }

        public bool Equals(KeyChord other) => Key == other.Key && Mods == other.Mods && Any == other.Any;
        public override bool Equals(object obj) => obj is KeyChord k && Equals(k);
        public override int GetHashCode() => ((int)Key * 31 + (int)Mods) * 2 + (Any ? 1 : 0);

        /// <summary>True when the two can fire on the same key press.</summary>
        public bool Overlaps(KeyChord other) => Key == other.Key && (Any || other.Any || Mods == other.Mods);

        public override string ToString() => KeyNames.Format(this);
    }

    public sealed class EditorCommand
    {
        public string Name { get; }
        public string Group { get; }
        /// <summary>Global (always active) or the mode it works in: Select, Place, Terrain, Spike.</summary>
        public string Mode { get; }
        public CommandKind Kind { get; }
        public string DefaultKeys { get; }
        public string MsreName { get; }
        public string Description { get; }
        public EditorCommand(string name, string group, string mode, CommandKind kind, string defaultKeys, string msreName, string description)
        {
            Name = name; Group = group; Mode = mode; Kind = kind; DefaultKeys = defaultKeys ?? ""; MsreName = msreName ?? ""; Description = description;
        }
    }

    /// <summary>Key names in and out of binding text (case-insensitive).</summary>
    public static class KeyNames
    {
        static readonly Dictionary<string, Keys> Aliases = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase)
        {
            { "[", Keys.OemOpenBrackets }, { "]", Keys.OemCloseBrackets }, { ".", Keys.OemPeriod }, { ",", Keys.OemComma },
            { "/", Keys.OemQuestion }, { "`", Keys.OemTilde }, { "-", Keys.OemMinus }, { "=", Keys.OemPlus }, { ";", Keys.OemSemicolon },
            { "'", Keys.OemQuotes }, { "\\", Keys.OemPipe }, { "Backspace", Keys.Back }, { "Esc", Keys.Escape }, { "Del", Keys.Delete },
            { "Ins", Keys.Insert }, { "PgUp", Keys.PageUp }, { "PgDn", Keys.PageDown }, { "Return", Keys.Enter }, { "Plus", Keys.OemPlus },
            { "Minus", Keys.OemMinus }, { "Comma", Keys.OemComma }, { "Period", Keys.OemPeriod }, { "NumPad*", Keys.Multiply },
            { "NumPad+", Keys.Add }, { "NumPad-", Keys.Subtract }, { "NumPad/", Keys.Divide }, { "NumPad.", Keys.Decimal },
        };

        static readonly Dictionary<Keys, string> Display = new Dictionary<Keys, string>
        {
            { Keys.OemOpenBrackets, "[" }, { Keys.OemCloseBrackets, "]" }, { Keys.OemPeriod, "." }, { Keys.OemComma, "," },
            { Keys.OemQuestion, "/" }, { Keys.OemTilde, "`" }, { Keys.OemMinus, "-" }, { Keys.OemPlus, "=" }, { Keys.OemSemicolon, ";" },
            { Keys.OemQuotes, "'" }, { Keys.OemPipe, "\\" }, { Keys.Back, "Backspace" }, { Keys.Multiply, "NumPad*" }, { Keys.Add, "NumPad+" },
            { Keys.Subtract, "NumPad-" }, { Keys.Divide, "NumPad/" }, { Keys.Decimal, "NumPad." },
        };

        public static bool TryParseKey(string text, out Keys key)
        {
            key = Keys.None;
            text = (text ?? "").Trim();
            if (text.Length == 0) return false;
            if (Aliases.TryGetValue(text, out key)) return true;
            if (text.Length == 1 && char.IsDigit(text[0])) { key = (Keys)Enum.Parse(typeof(Keys), "D" + text); return true; }
            if (text.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase)
                && text.Length == 4 && char.IsDigit(text[3]))
                text = "NumPad" + text[3];
            if (Enum.TryParse(text, true, out key) && Enum.IsDefined(typeof(Keys), key) && key != Keys.None) return true;
            key = Keys.None;
            return false;
        }

        public static string KeyName(Keys key) => Display.TryGetValue(key, out var s) ? s
            : key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString(CultureInfo.InvariantCulture)
            : key.ToString();

        public static string Format(KeyChord chord)
        {
            var sb = new StringBuilder();
            if (chord.Any) sb.Append("Any+");
            if ((chord.Mods & KeyMods.Ctrl) != 0) sb.Append("Ctrl+");
            if ((chord.Mods & KeyMods.Shift) != 0) sb.Append("Shift+");
            if ((chord.Mods & KeyMods.Alt) != 0) sb.Append("Alt+");
            sb.Append(KeyName(chord.Key));
            return sb.ToString();
        }

        public static string Format(IEnumerable<KeyChord> chords) => string.Join(", ", chords.Select(Format));

        /// <summary>One chord: modifiers then key, joined by '+' ("Ctrl+Shift+G", "Any+NumPad8", "Shift+[" , "Ctrl+=").</summary>
        public static bool TryParseChord(string text, out KeyChord chord, out string error)
        {
            chord = default;
            error = null;
            text = (text ?? "").Trim();
            if (text.Length == 0) { error = "empty key"; return false; }
            var parts = new List<string>();
            var rest = text;
            while (true)
            {
                var plus = rest.IndexOf('+', 1);   // a key may itself be "+" only as "NumPad+" / "Plus"
                if (plus < 0) { parts.Add(rest); break; }
                var head = rest.Substring(0, plus);
                if (head.EndsWith("NumPad", StringComparison.OrdinalIgnoreCase) && plus == rest.Length - 1) { parts.Add(rest); break; }
                parts.Add(head);
                rest = rest.Substring(plus + 1);
                if (rest.Length == 0) { error = "nothing after '+' in '" + text + "'"; return false; }
            }
            var mods = KeyMods.None;
            var any = false;
            for (var i = 0; i < parts.Count - 1; i++)
            {
                var m = parts[i].Trim();
                if (m.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || m.Equals("Control", StringComparison.OrdinalIgnoreCase)) mods |= KeyMods.Ctrl;
                else if (m.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= KeyMods.Shift;
                else if (m.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= KeyMods.Alt;
                else if (m.Equals("Any", StringComparison.OrdinalIgnoreCase)) any = true;
                else { error = "unknown modifier '" + m + "' in '" + text + "'"; return false; }
            }
            if (!TryParseKey(parts[parts.Count - 1], out var key)) { error = "unknown key '" + parts[parts.Count - 1].Trim() + "' in '" + text + "'"; return false; }
            if (any) mods = KeyMods.None;
            chord = new KeyChord(key, mods, any);
            return true;
        }

        /// <summary>Binding text: chords separated by ", " (empty = unbound).</summary>
        public static bool TryParseBinding(string text, out List<KeyChord> chords, out string error)
        {
            chords = new List<KeyChord>();
            error = null;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
            // Split on ", " (a bare "," key is written as "Comma").
            foreach (var piece in text.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!TryParseChord(piece, out var chord, out error)) return false;
                if (!chords.Contains(chord)) chords.Add(chord);
            }
            return true;
        }
    }

    /// <summary>The command table and the active bindings.</summary>
    public static partial class EditorKeys
    {
        public const string Section = "Keys";
        public static readonly string[] Presets = { "ORE", "MSRE", "Classic" };

        /// <summary>Every ORE key command. Defaults are exactly the keys ORE used before P6 (ORE preset).</summary>
        public static readonly IReadOnlyList<EditorCommand> All = new List<EditorCommand>
        {
            // File and edit (menu shortcuts)
            new EditorCommand("EditSave", "File", "Global", CommandKind.Pressed, "Ctrl+S", "EditSave", "Save every changed file (with the save checks)"),
            new EditorCommand("EditUndo", "Edit", "Global", CommandKind.Pressed, "Ctrl+Z", "EditUndo", "Undo"),
            new EditorCommand("EditRedo", "Edit", "Global", CommandKind.Pressed, "Ctrl+Y", "", "Redo"),
            new EditorCommand("Delete", "Edit", "Select", CommandKind.Pressed, "Delete", "delete", "Delete the selection"),
            new EditorCommand("Cut", "Edit", "Global", CommandKind.Pressed, "Ctrl+X", "", "Cut the selected objects"),
            new EditorCommand("Copy", "Edit", "Global", CommandKind.Pressed, "Ctrl+C", "Copy", "Copy the selected objects"),
            new EditorCommand("Paste", "Edit", "Global", CommandKind.Pressed, "Ctrl+V", "Paste", "Paste at the pointer"),
            new EditorCommand("SaveLocation", "View", "Global", CommandKind.Pressed, "Ctrl+L", "", "Keep the camera's place in the route's saved locations"),
            // Windows
            new EditorCommand("PropertiesWindow", "Windows", "Global", CommandKind.Pressed, "F2", "EditorEdit", "Properties pane (F2) on / off"),
            new EditorCommand("PositionWindow", "Windows", "Global", CommandKind.Pressed, "F5", "", "Position pane on / off"),
            new EditorCommand("WarningsWindow", "Windows", "Global", CommandKind.Pressed, "F10", "", "Warnings window on / off"),
            new EditorCommand("PlanView", "Windows", "Global", CommandKind.Pressed, "F3", "", "Plan view pane on / off"),
            // Modes
            new EditorCommand("EditorSelect", "Modes", "Global", CommandKind.Pressed, "E", "EditorSelect", "Select mode (also leaves terrain mode)"),
            new EditorCommand("EditorPlace", "Modes", "Global", CommandKind.Pressed, "Q", "EditorPlace", "Place one (as P, never ends Place mode)"),
            new EditorCommand("PlaceToggle", "Modes", "Global", CommandKind.Pressed, "P", "", "Place one: after a placement the pointer selects again; also ends Place mode"),
            new EditorCommand("PlaceRepeat", "Modes", "Global", CommandKind.Pressed, "Alt+P", "", "Place many: the piece stays ready after each placement; again = end"),
            new EditorCommand("RotateDragToggle", "Modes", "Global", CommandKind.Pressed, "R", "EditorRotate", "Rotate-drag mode on / off"),
            new EditorCommand("SnapToGridToggle", "Placement", "Global", CommandKind.Pressed, "Ctrl+G", "Snap to grid Toggle", "Grid snap on / off"),
            // Camera
            new EditorCommand("CameraForward", "Camera", "Global", CommandKind.Held, "Any+W, Any+Up", "EditUp", "Camera forward (Space + key = up)"),
            new EditorCommand("CameraBack", "Camera", "Global", CommandKind.Held, "Any+S, Any+Down", "EditDown", "Camera back (Space + key = down)"),
            new EditorCommand("CameraLeft", "Camera", "Global", CommandKind.Held, "Any+A, Any+Left", "EditLeft", "Camera left"),
            new EditorCommand("CameraRight", "Camera", "Global", CommandKind.Held, "Any+D, Any+Right", "EditRight", "Camera right"),
            new EditorCommand("CameraVertical", "Camera", "Global", CommandKind.Held, "Any+Space", "", "Held: forward / back keys move up / down"),
            new EditorCommand("CameraUp", "Camera", "Global", CommandKind.Held, "Any+PageUp", "zplus", "Camera up"),
            new EditorCommand("CameraDown", "Camera", "Global", CommandKind.Held, "Any+PageDown", "zminus", "Camera down"),
            new EditorCommand("CameraFast", "Camera", "Global", CommandKind.Held, "Any+LeftShift, Any+RightShift", "", "Held: camera 4 times faster"),
            new EditorCommand("CameraSlow", "Camera", "Global", CommandKind.Held, "Any+LeftControl, Any+RightControl", "", "Held: camera 10 times slower"),
            new EditorCommand("CameraSnapToggle", "Camera", "Global", CommandKind.Pressed, "C", "", "Camera follows the track on / off"),
            new EditorCommand("CameraLockHeight", "Camera", "Global", CommandKind.Pressed, ".", "", "Lock the camera height on / off"),
            new EditorCommand("EditorCameraCollisionToggle", "Camera", "Global", CommandKind.Pressed, "/", "EditorCameraCollisionToggle", "Camera sticks to the terrain on / off"),
            // Track and TDB
            new EditorCommand("TdbToggle", "Track database", "Global", CommandKind.Pressed, "Z", "", "Selected track pieces in / out of the TDB (cycle)"),
            new EditorCommand("TdbToggleNode", "Track database", "Global", CommandKind.Pressed, "Alt+Z", "", "Whole track nodes of the selection out of / back into the TDB"),
            new EditorCommand("ThrowSwitchAhead", "Track database", "Global", CommandKind.Pressed, "G", "", "Throw the switch ahead of the camera"),
            new EditorCommand("ThrowSwitchBehind", "Track database", "Global", CommandKind.Pressed, "Shift+G", "", "Throw the switch behind the camera"),
            new EditorCommand("ConsistForward", "Consist", "Global", CommandKind.Held, "Any+=", "", "Held: slide the placed consist forward (Shift fast, Ctrl slow)"),
            new EditorCommand("ConsistBack", "Consist", "Global", CommandKind.Held, "Any+-", "", "Held: slide the placed consist back (Shift fast, Ctrl slow)"),
            new EditorCommand("SelectNextTrack", "Track laying", "Global", CommandKind.Pressed, "Alt+N", "", "Add the next track piece to the selection, the way the camera looks"),
            new EditorCommand("SelectPreviousTrack", "Track laying", "Global", CommandKind.Pressed, "Ctrl+N", "", "Add the next track piece at the other end of the selection, against the way the camera looks"),
            new EditorCommand("SnapNextEnd", "Track laying", "Global", CommandKind.Pressed, "X", "EditorObjectSnappingToggle", "Track piece: snap to the next open end / next attach end"),
            new EditorCommand("SnapBothEnds", "Track laying", "Global", CommandKind.Pressed, "Shift+X", "", "Selected track piece: join both ends with the current end"),
            new EditorCommand("ItemFlipCycle", "Track items", "Global", CommandKind.Pressed, "Ctrl+F", "", "Signals / posts: flipped, shifted, both, original"),
            // Object move and placement
            new EditorCommand("NudgeForward", "Object move", "Select", CommandKind.Pressed, "Any+NumPad8", "EditUp", "Nudge the selection away from the camera (Ctrl = fine)"),
            new EditorCommand("NudgeBack", "Object move", "Select", CommandKind.Pressed, "Any+NumPad2", "EditDown", "Nudge the selection towards the camera (Ctrl = fine)"),
            new EditorCommand("NudgeLeft", "Object move", "Select", CommandKind.Pressed, "Any+NumPad4", "EditLeft", "Nudge the selection left (Ctrl = fine)"),
            new EditorCommand("NudgeRight", "Object move", "Select", CommandKind.Pressed, "Any+NumPad6", "EditRight", "Nudge the selection right (Ctrl = fine)"),
            new EditorCommand("NudgeUp", "Object move", "Select", CommandKind.Pressed, "Any+NumPad9", "", "Raise the selection (Ctrl = fine)"),
            new EditorCommand("NudgeDown", "Object move", "Select", CommandKind.Pressed, "Any+NumPad3", "", "Lower the selection (Ctrl = fine)"),
            new EditorCommand("RotateLeft", "Placement", "Place", CommandKind.Pressed, "Any+NumPad7", "", "Rotate the object being placed left"),
            new EditorCommand("RotateRight", "Placement", "Place", CommandKind.Pressed, "Any+NumPad1", "", "Rotate the object being placed right"),
            new EditorCommand("AlignGround", "Placement", "Global", CommandKind.Pressed, "H", "", "Selected objects to ground height"),
            new EditorCommand("AlignSlope", "Placement", "Global", CommandKind.Pressed, "N", "", "Selected objects square to the ground slope"),
            new EditorCommand("AlignReset", "Placement", "Global", CommandKind.Pressed, "O", "", "Reset pitch and roll of the selected objects"),
            new EditorCommand("TiltForward", "Placement", "Rotate", CommandKind.Pressed, "Any+NumPad8", "", "Rotate mode: front of the selected objects down (Ctrl = fine)"),
            new EditorCommand("TiltBack", "Placement", "Rotate", CommandKind.Pressed, "Any+NumPad2", "", "Rotate mode: front of the selected objects up (Ctrl = fine)"),
            new EditorCommand("TiltLeft", "Placement", "Rotate", CommandKind.Pressed, "Any+NumPad4", "", "Rotate mode: lean the selected objects to their left (Ctrl = fine)"),
            new EditorCommand("TiltRight", "Placement", "Rotate", CommandKind.Pressed, "Any+NumPad6", "", "Rotate mode: lean the selected objects to their right (Ctrl = fine)"),
            // Spike path
            new EditorCommand("SpikeHeightUp", "Spike path", "Spike", CommandKind.Pressed, "Any+NumPad9", "", "Spike height up (Ctrl = 0.1 m)"),
            new EditorCommand("SpikeHeightDown", "Spike path", "Spike", CommandKind.Pressed, "Any+NumPad3", "", "Spike height down (Ctrl = 0.1 m)"),
            new EditorCommand("SpikeRemoveLast", "Spike path", "Spike", CommandKind.Pressed, "Backspace", "", "Remove the last spike"),
            new EditorCommand("SpikeDelete", "Spike path", "Spike", CommandKind.Pressed, "Delete", "", "Delete the selected spike"),
            // Terrain
            new EditorCommand("CutFillToTrack", "Terrain", "Global", CommandKind.Pressed, "Y", "TModify", "Cut and fill to the selected track, at once"),
            new EditorCommand("TerrainToTrack", "Terrain", "Global", CommandKind.Pressed, "Alt+Y", "", "Terrain to track (no side slopes), at once"),
            new EditorCommand("CutFillInBrush", "Terrain", "Terrain", CommandKind.Pressed, "Shift+Y", "", "Cut and fill for the track inside the brush, at once"),
            new EditorCommand("BrushToggle", "Terrain", "Global", CommandKind.Pressed, "B", "", "Terrain brush on / off (painting, height, water)"),
            new EditorCommand("TerrainApply", "Terrain", "Terrain", CommandKind.Pressed, "Enter", "", "Apply the cut and fill / holes preview, paint the line"),
            new EditorCommand("TerrainCancel", "Terrain", "Terrain", CommandKind.Pressed, "Escape", "", "Drop the cut and fill / holes preview, or the line"),
            new EditorCommand("TerrainToolHeight", "Terrain", "Terrain", CommandKind.Pressed, "1", "", "Terrain tool: Height"),
            new EditorCommand("TerrainToolSamples", "Terrain", "Terrain", CommandKind.Pressed, "2", "EditorSampleSelect", "Terrain tool: Samples"),
            new EditorCommand("TerrainToolPaint", "Terrain", "Terrain", CommandKind.Pressed, "3", "EditorPencil", "Terrain tool: Patch"),
            new EditorCommand("TerrainToolMaterials", "Terrain", "Terrain", CommandKind.Pressed, "4", "", "Terrain tool: Materials"),
            new EditorCommand("TerrainToolHoles", "Terrain", "Terrain", CommandKind.Pressed, "5", "", "Terrain tool: Holes"),
            new EditorCommand("TerrainToolWater", "Terrain", "Terrain", CommandKind.Pressed, "6", "", "Terrain tool: Water"),
            new EditorCommand("TerrainEraser", "Terrain", "Terrain", CommandKind.Pressed, "7", "", "Materials: eraser on / off (takes paint off)"),
            new EditorCommand("PaintBrushShape", "Terrain", "Terrain", CommandKind.Pressed, "8", "", "Materials: brush round / square"),
            new EditorCommand("PaintLineToggle", "Terrain", "Terrain", CommandKind.Pressed, "9", "", "Materials: line between two clicks / freehand"),
            new EditorCommand("PaintCapture", "Terrain", "Terrain", CommandKind.Pressed, "0", "", "Materials: capture the ground inside the brush"),
            new EditorCommand("BrushSmaller", "Terrain", "Terrain", CommandKind.Pressed, "[", "", "Brush smaller"),
            new EditorCommand("BrushLarger", "Terrain", "Terrain", CommandKind.Pressed, "]", "", "Brush larger"),
            new EditorCommand("BrushWeaker", "Terrain", "Terrain", CommandKind.Pressed, "Shift+[", "", "Brush intensity down"),
            new EditorCommand("BrushStronger", "Terrain", "Terrain", CommandKind.Pressed, "Shift+]", "", "Brush intensity up"),
        };

        /// <summary>Preset keys that differ from ORE's. Commands not named keep their ORE key unless it clashes (then unbound).</summary>
        public static readonly Dictionary<string, Dictionary<string, string>> PresetKeys = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            { "ORE", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) },
            { "MSRE", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "EditorSelect", "F2" }, { "RotateDragToggle", "F4" }, { "EditorPlace", "F5" }, { "PropertiesWindow", "F6" },
                    { "SnapToGridToggle", "G" }, { "SnapNextEnd", "X" }, { "EditorCameraCollisionToggle", "/" },
                    { "EditSave", "Ctrl+S" }, { "EditUndo", "`" }, { "EditRedo", "Ctrl+`" }, { "Copy", "Ctrl+C" }, { "Paste", "Ctrl+V" },
                    { "Delete", "Delete" }, { "CameraForward", "Any+NumPad8" }, { "CameraBack", "Any+NumPad2" },
                    { "CameraLeft", "Any+NumPad4" }, { "CameraRight", "Any+NumPad6" }, { "CameraUp", "Any+PageUp" }, { "CameraDown", "Any+PageDown" },
                    { "PlanView", "F11" },
                }
            },
            { "Classic", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "EditorSelect", "E" }, { "RotateDragToggle", "R" }, { "TdbToggle", "Z" },
                    { "NudgeForward", "Any+NumPad8, Any+8" }, { "NudgeBack", "Any+NumPad2, Any+2" }, { "NudgeLeft", "Any+NumPad4, Any+4" },
                    { "NudgeRight", "Any+NumPad6, Any+6" }, { "NudgeUp", "Any+NumPad9, Any+9" }, { "NudgeDown", "Any+NumPad3, Any+3" },
                    { "RotateLeft", "Any+NumPad7, Any+7" },
                }
            },
        };

        static readonly Dictionary<string, EditorCommand> ByName = All.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, List<KeyChord>> active;
        static readonly object Lock = new object();

        public static EditorCommand Find(string name) => ByName.TryGetValue(name ?? "", out var c) ? c : null;

        /// <summary>Changed in Settings > Keys; menus re-read their shortcuts.</summary>
        public static event Action Changed;
        public static int Version { get; private set; }

        public static string Preset { get; private set; } = "ORE";
        public static bool UseOrtsCameraKeys { get; private set; }
        /// <summary>User bindings that differ from the preset (command -> binding text), as stored in ORE.ini.</summary>
        public static Dictionary<string, string> UserBindings { get; private set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Commands the last load left unbound because of a clash, with the reason.</summary>
        public static List<string> LoadNotes { get; } = new List<string>();

        static Dictionary<string, List<KeyChord>> Active
        {
            get
            {
                lock (Lock)
                {
                    if (active == null) Load();
                    return active;
                }
            }
        }

        /// <summary>The preset's keys for every command (ORE defaults, preset overrides, clashing ORE keys unbound).</summary>
        public static Dictionary<string, List<KeyChord>> PresetBindings(string preset, List<string> notes = null)
        {
            var result = new Dictionary<string, List<KeyChord>>(StringComparer.OrdinalIgnoreCase);
            PresetKeys.TryGetValue(preset ?? "ORE", out var overrides);
            overrides = overrides ?? PresetKeys["ORE"];
            foreach (var c in All)
            {
                var text = overrides.TryGetValue(c.Name, out var o) ? o : c.DefaultKeys;
                KeyNames.TryParseBinding(text, out var chords, out _);
                result[c.Name] = chords;
            }
            // ORE keys that now clash with a preset key are unbound (preset keys win).
            foreach (var c in All.Where(c => !overrides.ContainsKey(c.Name)))
            {
                var clash = FirstConflict(c, result[c.Name], result, name => overrides.ContainsKey(name));
                if (clash != null)
                {
                    notes?.Add(c.Name + " (" + KeyNames.Format(result[c.Name]) + ") left unbound: the " + preset + " preset uses that key for " + clash);
                    result[c.Name] = new List<KeyChord>();
                }
            }
            return result;
        }

        /// <summary>The first other command (filtered) whose binding overlaps one of chords in the same mode or Global.</summary>
        public static string FirstConflict(EditorCommand command, IEnumerable<KeyChord> chords, IDictionary<string, List<KeyChord>> bindings, Func<string, bool> consider = null)
        {
            foreach (var other in All)
            {
                if (string.Equals(other.Name, command.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (consider != null && !consider(other.Name)) continue;
                if (!SameScope(command, other)) continue;
                if (!bindings.TryGetValue(other.Name, out var theirs)) continue;
                foreach (var mine in chords)
                    foreach (var t in theirs)
                        if (mine.Overlaps(t) && !CameraModifierPair(command, other) && !HeldAnyVersusModified(command, mine, other, t)) return other.Name;
            }
            return null;
        }

        static bool SameScope(EditorCommand a, EditorCommand b) =>
            a.Mode == "Global" || b.Mode == "Global" || string.Equals(a.Mode, b.Mode, StringComparison.OrdinalIgnoreCase);

        /// <summary>Held modifier commands (camera fast / slow) read Shift / Ctrl, which every chord with that modifier also holds: not a clash.</summary>
        static bool CameraModifierPair(EditorCommand a, EditorCommand b) =>
            a.Name == "CameraFast" || a.Name == "CameraSlow" || b.Name == "CameraFast" || b.Name == "CameraSlow";

        /// <summary>A held "Any+" key (camera S) and a pressed Ctrl / Alt chord on the same key (Ctrl+S save) both act, as
        /// before P6: the held command just moves while the pressed one fires once. Not counted as a clash.</summary>
        static bool HeldAnyVersusModified(EditorCommand a, KeyChord ka, EditorCommand b, KeyChord kb)
        {
            bool Pair(EditorCommand held, KeyChord h, EditorCommand pressed, KeyChord p) =>
                held.Kind == CommandKind.Held && h.Any && pressed.Kind == CommandKind.Pressed && !p.Any && (p.Mods & (KeyMods.Ctrl | KeyMods.Alt)) != 0;
            return Pair(a, ka, b, kb) || Pair(b, kb, a, ka);
        }

        /// <summary>Every clash in a set of bindings: (command, other command).</summary>
        public static List<(string A, string B)> Conflicts(IDictionary<string, List<KeyChord>> bindings)
        {
            var list = new List<(string, string)>();
            for (var i = 0; i < All.Count; i++)
                for (var j = i + 1; j < All.Count; j++)
                {
                    var a = All[i]; var b = All[j];
                    if (!SameScope(a, b) || CameraModifierPair(a, b)) continue;
                    if (!bindings.TryGetValue(a.Name, out var ka) || !bindings.TryGetValue(b.Name, out var kb)) continue;
                    if (ka.Any(x => kb.Any(y => x.Overlaps(y) && !HeldAnyVersusModified(a, x, b, y)))) list.Add((a.Name, b.Name));
                }
            return list;
        }

        /// <summary>Preset + user bindings. A user binding that clashes is dropped (preset key kept) and noted.</summary>
        public static Dictionary<string, List<KeyChord>> Compose(string preset, IDictionary<string, string> user, List<string> notes)
        {
            var result = PresetBindings(preset, notes);
            foreach (var pair in user)
            {
                var command = Find(pair.Key);
                if (command == null) { notes?.Add("[Keys] " + pair.Key + ": no such command (ignored)"); continue; }
                if (!KeyNames.TryParseBinding(pair.Value, out var chords, out var error)) { notes?.Add("[Keys] " + pair.Key + ": " + error + " (ignored)"); continue; }
                result[command.Name] = chords;
            }
            foreach (var (a, b) in Conflicts(result))
                notes?.Add("Key clash: " + a + " and " + b + " share " + KeyNames.Format(result[a].Where(x => result[b].Any(y => x.Overlaps(y)))));
            return result;
        }

        // ------------------------------------------------------------------ storage (ORE.ini [Keys])

        /// <summary>A saved preset name: one of Presets, ORE when empty, Classic for the name earlier builds gave that preset.</summary>
        public static string PresetName(string text) => string.IsNullOrWhiteSpace(text) ? "ORE" :
            Presets.FirstOrDefault(p => p.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Classic";

        static readonly string[] ReservedNames = { "Preset", "UseOrtsCameraKeys" };

        /// <summary>Read ORE.ini [Keys] and make it the active key map.</summary>
        public static void Load()
        {
            var user = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var preset = "ORE";
            var orts = false;
            try
            {
                OreSettings.EnsureFileExists();
                var store = ORTS.Common.SettingsStore.GetSettingStore(OreSettings.FilePath, null, Section);
                foreach (var name in store.GetUserNames())
                {
                    var value = store.GetUserValue(name, typeof(string)) as string;
                    if (value == null) continue;
                    if (name.Equals("Preset", StringComparison.OrdinalIgnoreCase)) preset = PresetName(value);
                    else if (name.Equals("UseOrtsCameraKeys", StringComparison.OrdinalIgnoreCase)) orts = value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                    else user[name] = value;
                }
            }
            catch (Exception error)
            {
                OreLog.Write("Keys: ORE.ini [Keys] could not be read, ORE keys used: " + error.Message);
            }
            Apply(preset, user, orts, false);
        }

        /// <summary>Make a key map active (and optionally write it to ORE.ini). Returns the notes (clashes, bad lines).</summary>
        public static List<string> Apply(string preset, IDictionary<string, string> user, bool useOrtsCameraKeys, bool save)
        {
            var notes = new List<string>();
            var composed = Compose(preset, user, notes);
            lock (Lock)
            {
                Preset = preset;
                UseOrtsCameraKeys = useOrtsCameraKeys;
                UserBindings = new Dictionary<string, string>(user, StringComparer.OrdinalIgnoreCase);
                active = composed;
                LoadNotes.Clear();
                LoadNotes.AddRange(notes);
                Version++;
            }
            foreach (var n in notes) OreLog.Write("Keys: " + n);
            if (save) Save();
            Changed?.Invoke();
            return notes;
        }

        /// <summary>Write the preset, the camera choice and the changed commands to ORE.ini [Keys] (others removed).</summary>
        public static void Save()
        {
            OreSettings.EnsureFileExists();
            var store = ORTS.Common.SettingsStore.GetSettingStore(OreSettings.FilePath, null, Section);
            foreach (var name in store.GetUserNames())
                if (!ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase) && !UserBindings.ContainsKey(name))
                    store.DeleteUserValue(name);
            store.SetUserValue("Preset", Preset);
            store.SetUserValue("UseOrtsCameraKeys", UseOrtsCameraKeys ? "true" : "false");
            foreach (var pair in UserBindings)
                store.SetUserValue(pair.Key, pair.Value);
            OreLog.Step("Keys: saved preset " + Preset + ", " + UserBindings.Count + " changed command(s), Open Rails camera keys " + (UseOrtsCameraKeys ? "on" : "off"));
        }

        /// <summary>The active binding of a command (empty = unbound).</summary>
        public static IReadOnlyList<KeyChord> Binding(string name) => Active.TryGetValue(name, out var c) ? c : (IReadOnlyList<KeyChord>)new KeyChord[0];

        public static string BindingText(string name) => KeyNames.Format(Binding(name));

        /// <summary>Reads ORE.ini [Keys] now if not read yet (pages that show Preset / UserBindings).</summary>
        public static void EnsureLoaded() { var _ = Active; }

        static readonly HashSet<string> OrtsCameraCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "CameraForward", "CameraBack", "CameraLeft", "CameraRight", "CameraUp", "CameraDown", "CameraFast", "CameraSlow" };

        static string ShownKey(EditorCommand c) => UseOrtsCameraKeys && OrtsCameraCommands.Contains(c.Name) ? "(Open Rails key settings)"
            : Binding(c.Name).Count == 0 ? "(none)" : BindingText(c.Name);

        /// <summary>Help > Keys: every command, grouped, with its key now.</summary>
        public static string KeyListText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Preset " + Preset + (UserBindings.Count > 0 ? ", " + UserBindings.Count + " changed key(s)" : "") + ". File > Settings > Keys changes them.");
            sb.AppendLine("\"Any+\" = works with Shift / Ctrl held too. Mode = where the key works (Global = everywhere).");
            foreach (var group in All.GroupBy(c => c.Group))
            {
                sb.AppendLine();
                sb.AppendLine(group.Key);
                foreach (var c in group)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0,-24} {1,-28} {2,-8} {3}", ShownKey(c), c.Name, c.Mode, c.Description));
            }
            return sb.ToString();
        }

        /// <summary>KEYS.md key table (Markdown) for a preset with no user changes.</summary>
        public static string MarkdownTable(string preset = "ORE")
        {
            var bindings = PresetBindings(preset);
            var sb = new StringBuilder();
            foreach (var group in All.GroupBy(c => c.Group))
            {
                sb.AppendLine("### " + group.Key);
                sb.AppendLine();
                sb.AppendLine("| Key (" + preset + ") | Command | Mode | What it does | MSRE name |");
                sb.AppendLine("|---|---|---|---|---|");
                foreach (var c in group)
                    sb.AppendLine("| " + (bindings[c.Name].Count == 0 ? "(none)" : KeyNames.Format(bindings[c.Name]).Replace("|", "\\|")) + " | " + c.Name + " | " + c.Mode + " | "
                        + c.Description.Replace("|", "/") + " | " + (c.MsreName ?? "") + " |");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ export / import

        /// <summary>A keys file: "; comment", "Preset = X", "UseOrtsCameraKeys = true", "Command = binding" (all commands written).</summary>
        public static string ExportText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("; ORE key map, exported " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            sb.AppendLine("Preset = " + Preset);
            sb.AppendLine("UseOrtsCameraKeys = " + (UseOrtsCameraKeys ? "true" : "false"));
            foreach (var c in All)
                sb.AppendLine(c.Name + " = " + BindingText(c.Name) + (UserBindings.ContainsKey(c.Name) ? "" : "    ; preset"));
            return sb.ToString();
        }

        /// <summary>Parse a keys file: commands that differ from the file's preset become user bindings.</summary>
        public static (string Preset, bool Orts, Dictionary<string, string> User, List<string> Notes) ParseExport(string text)
        {
            var preset = "ORE"; var orts = false;
            var lines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var notes = new List<string>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.Trim();
                var semi = line.IndexOf("    ;", StringComparison.Ordinal);
                if (semi >= 0) line = line.Substring(0, semi).Trim();
                if (line.Length == 0 || line.StartsWith(";")) continue;
                var eq = line.IndexOf('=');
                // "Ctrl+=" style keys: the separator is the FIRST " = ".
                var sep = line.IndexOf(" = ", StringComparison.Ordinal);
                if (sep > 0) eq = sep + 1;
                if (eq <= 0) { notes.Add("Line ignored: " + line); continue; }
                var name = line.Substring(0, eq).Trim();
                var value = line.Substring(eq + 1).Trim();
                if (name.Equals("Preset", StringComparison.OrdinalIgnoreCase)) preset = PresetName(value);
                else if (name.Equals("UseOrtsCameraKeys", StringComparison.OrdinalIgnoreCase)) orts = value.Equals("true", StringComparison.OrdinalIgnoreCase);
                else lines[name] = value;
            }
            var basis = PresetBindings(preset);
            var user = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in lines)
            {
                var c = Find(pair.Key);
                if (c == null) { notes.Add("Unknown command ignored: " + pair.Key); continue; }
                if (!KeyNames.TryParseBinding(pair.Value, out var chords, out var error)) { notes.Add(pair.Key + ": " + error); continue; }
                if (!chords.SequenceEqual(basis[c.Name])) user[c.Name] = KeyNames.Format(chords);
            }
            return (preset, orts, user, notes);
        }

        /// <summary>MSTS editor.iom (binary SIMIS JINX0i0b): one entry per binding, DirectInput scan code + UTF-16 command name.
        /// Returns MSRE command name -> scan code (several names may share a code).</summary>
        public static List<(string Name, int Scan)> ReadIom(byte[] data)
        {
            var list = new List<(string, int)>();
            if (data == null || data.Length < 40) return list;
            var header = Encoding.ASCII.GetString(data, 0, Math.Min(32, data.Length));
            if (!header.StartsWith("SIMISA@", StringComparison.Ordinal)) throw new InvalidDataException("not a SIMIS file (compressed .iom files are not supported)");
            // Scan for entries: [nameLen byte=0][uint16 scan][uint16 1][uint16 count][count UTF-16 chars][uint32 0]
            for (var i = 32; i + 7 < data.Length; i++)
            {
                if (data[i] != 0) continue;
                var scan = BitConverter.ToUInt16(data, i + 1);
                var one = BitConverter.ToUInt16(data, i + 3);
                var count = BitConverter.ToUInt16(data, i + 5);
                if (one != 1 || count == 0 || count > 64 || scan == 0 || scan > 0xFF) continue;
                var end = i + 7 + count * 2;
                if (end + 4 > data.Length) continue;
                var name = Encoding.Unicode.GetString(data, i + 7, count * 2);
                if (!name.All(ch => ch >= 32 && ch < 127)) continue;
                list.Add((name, scan));
                i = end + 3;
            }
            return list;
        }

        /// <summary>DirectInput scan code -> XNA key (the keys MSTS key files use).</summary>
        public static Keys ScanToKey(int scan)
        {
            switch (scan)
            {
                case 0x01: return Keys.Escape;
                case 0x02: return Keys.D1; case 0x03: return Keys.D2; case 0x04: return Keys.D3; case 0x05: return Keys.D4; case 0x06: return Keys.D5;
                case 0x07: return Keys.D6; case 0x08: return Keys.D7; case 0x09: return Keys.D8; case 0x0A: return Keys.D9; case 0x0B: return Keys.D0;
                case 0x0C: return Keys.OemMinus; case 0x0D: return Keys.OemPlus; case 0x0E: return Keys.Back; case 0x0F: return Keys.Tab;
                case 0x10: return Keys.Q; case 0x11: return Keys.W; case 0x12: return Keys.E; case 0x13: return Keys.R; case 0x14: return Keys.T;
                case 0x15: return Keys.Y; case 0x16: return Keys.U; case 0x17: return Keys.I; case 0x18: return Keys.O; case 0x19: return Keys.P;
                case 0x1A: return Keys.OemOpenBrackets; case 0x1B: return Keys.OemCloseBrackets; case 0x1C: return Keys.Enter;
                case 0x1E: return Keys.A; case 0x1F: return Keys.S; case 0x20: return Keys.D; case 0x21: return Keys.F; case 0x22: return Keys.G;
                case 0x23: return Keys.H; case 0x24: return Keys.J; case 0x25: return Keys.K; case 0x26: return Keys.L; case 0x27: return Keys.OemSemicolon;
                case 0x28: return Keys.OemQuotes; case 0x29: return Keys.OemTilde; case 0x2B: return Keys.OemPipe;
                case 0x2C: return Keys.Z; case 0x2D: return Keys.X; case 0x2E: return Keys.C; case 0x2F: return Keys.V; case 0x30: return Keys.B;
                case 0x31: return Keys.N; case 0x32: return Keys.M; case 0x33: return Keys.OemComma; case 0x34: return Keys.OemPeriod; case 0x35: return Keys.OemQuestion;
                case 0x37: return Keys.Multiply; case 0x39: return Keys.Space;
                case 0x3B: return Keys.F1; case 0x3C: return Keys.F2; case 0x3D: return Keys.F3; case 0x3E: return Keys.F4; case 0x3F: return Keys.F5;
                case 0x40: return Keys.F6; case 0x41: return Keys.F7; case 0x42: return Keys.F8; case 0x43: return Keys.F9; case 0x44: return Keys.F10;
                case 0x47: return Keys.NumPad7; case 0x48: return Keys.NumPad8; case 0x49: return Keys.NumPad9; case 0x4A: return Keys.Subtract;
                case 0x4B: return Keys.NumPad4; case 0x4C: return Keys.NumPad5; case 0x4D: return Keys.NumPad6; case 0x4E: return Keys.Add;
                case 0x4F: return Keys.NumPad1; case 0x50: return Keys.NumPad2; case 0x51: return Keys.NumPad3; case 0x52: return Keys.NumPad0; case 0x53: return Keys.Decimal;
                case 0x57: return Keys.F11; case 0x58: return Keys.F12;
                case 0xC7: return Keys.Home; case 0xC8: return Keys.Up; case 0xC9: return Keys.PageUp; case 0xCB: return Keys.Left; case 0xCD: return Keys.Right;
                case 0xCF: return Keys.End; case 0xD0: return Keys.Down; case 0xD1: return Keys.PageDown; case 0xD2: return Keys.Insert; case 0xD3: return Keys.Delete;
                default: return Keys.None;
            }
        }

        /// <summary>User bindings from an MSTS editor.iom: ORE commands whose MSRE name is in the file get its key
        /// (camera / nudge / modifier-reading commands as Any+key; MSRE Ctrl rules: Copy / Paste / EditSave keep Ctrl).</summary>
        public static (Dictionary<string, string> User, List<string> Notes) FromIom(byte[] data)
        {
            var user = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var notes = new List<string>();
            var entries = ReadIom(data);
            notes.Add(entries.Count + " binding(s) read from editor.iom");
            var ctrlCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Copy", "Paste", "EditSave" };
            foreach (var c in All.Where(c => c.MsreName.Length > 0))
            {
                var keys = entries.Where(e => e.Name.Equals(c.MsreName, StringComparison.OrdinalIgnoreCase)).Select(e => ScanToKey(e.Scan)).Where(k => k != Keys.None).Distinct().ToList();
                if (keys.Count == 0) continue;
                var chords = keys.Select(k => ctrlCommands.Contains(c.Name) ? new KeyChord(k, KeyMods.Ctrl)
                    : c.DefaultKeys.StartsWith("Any+", StringComparison.OrdinalIgnoreCase) ? new KeyChord(k, KeyMods.None, true) : new KeyChord(k)).ToList();
                // MSRE uses one key for two of ORE's commands in places (NumPad 8/2/4/6 = camera and object move):
                // the first command listed (camera before nudge) keeps it, the other is left on the preset key.
                var taken = FirstConflict(c, chords, user.ToDictionary(p => p.Key, p => { KeyNames.TryParseBinding(p.Value, out var k, out _); return k; }, StringComparer.OrdinalIgnoreCase));
                if (taken != null) { notes.Add(c.Name + ": MSRE key " + KeyNames.Format(chords) + " is already " + taken + " here, so it keeps the preset key"); continue; }
                user[c.Name] = KeyNames.Format(chords);
                notes.Add(c.Name + " = " + user[c.Name] + " (MSRE " + c.MsreName + ")");
            }
            return (user, notes);
        }

    }
}
