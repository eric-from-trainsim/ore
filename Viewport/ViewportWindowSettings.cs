// ORE - Other Route Editor
// File: Viewport/ViewportWindowSettings.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 19:52 UTC  Created. Remembers the 3D window's position, size and maximized state in ORE.ini
//                         ([ViewportWindow] Left, Top, Width, Height, Maximized), separately from the
//                         Open Rails window settings so ORE never changes how Open Rails starts.
//   2026-12-15 21:01 UTC  FixedClientSize from the General setting viewportWindowSize; MakeResizable() forces a
//                         sizable border with a maximize box after the window is shown.
//   2026-12-15 21:12 UTC  Window size setting accepts any two numbers (1600x900, 1600 x 900, 1600,900).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-17 22:18 UTC  ReadInt / WriteInt: other window values in the same section (Object Placement panel width
//                         and floating place).
//   2026-12-28 04:42 UTC  ReadText / WriteText: the shape viewer's last folder.

using System;
using System.Drawing;
using System.Windows.Forms;
using ORTS.Common;

namespace ORE
{
    /// <summary>The 3D window's last position and size. Width/Height are the client (drawing) area.</summary>
    static class ViewportWindowSettings
    {
        const string Section = "ViewportWindow";

        static SettingsStore Store()
        {
            OreSettings.EnsureFileExists();
            return SettingsStore.GetSettingStore(OreSettings.FilePath, null, Section);
        }

        static int? GetInt(SettingsStore store, string name)
        {
            return store.GetUserValue(name, typeof(int)) as int?;
        }

        /// <summary>Fixed drawing-area size from the Settings page (General, "3D window size", e.g. 1600x900); null = auto.</summary>
        public static Size? FixedClientSize
        {
            get
            {
                var text = ORE.EditorSettings.Current.GetString("viewportWindowSize", "auto") ?? "";
                var match = System.Text.RegularExpressions.Regex.Match(text, @"(\d+)\D+(\d+)");
                if (match.Success && int.TryParse(match.Groups[1].Value, out var width) && int.TryParse(match.Groups[2].Value, out var height)
                    && width >= 320 && height >= 200)
                    return new Size(width, height);
                return null;
            }
        }

        /// <summary>Any whole-number value of the [ViewportWindow] section, or null.</summary>
        public static int? ReadInt(string name)
        {
            try { return GetInt(Store(), name); }
            catch (Exception error) { OreLog.Write("Viewport window setting " + name + " could not be read: " + error.Message); return null; }
        }

        public static void WriteInt(string name, int value)
        {
            try { Store().SetUserValue(name, value); }
            catch (Exception error) { OreLog.Write("Viewport window setting " + name + " could not be saved: " + error.Message); }
        }

        /// <summary>Any text of the [ViewportWindow] section, or null.</summary>
        public static string ReadText(string name)
        {
            try { return Store().GetUserValue(name, typeof(string)) as string; }
            catch (Exception error) { OreLog.Write("Viewport window setting " + name + " could not be read: " + error.Message); return null; }
        }

        public static void WriteText(string name, string value)
        {
            try { Store().SetUserValue(name, value); }
            catch (Exception error) { OreLog.Write("Viewport window setting " + name + " could not be saved: " + error.Message); }
        }

        /// <summary>A normal sizable window border with maximize box (Open Rails/MonoGame give a fixed one).</summary>
        public static void MakeResizable(Form form)
        {
            form.FormBorderStyle = FormBorderStyle.Sizable;
            form.MaximizeBox = true;
            form.MinimumSize = new Size(320, 240);
        }

        /// <summary>Saved client size, or null the first time.</summary>
        public static Size? ClientSize
        {
            get
            {
                try
                {
                    var store = Store();
                    var width = GetInt(store, "Width");
                    var height = GetInt(store, "Height");
                    if (width >= 320 && height >= 200)
                        return new Size(width.Value, height.Value);
                }
                catch (Exception error)
                {
                    OreLog.Write("Viewport window settings could not be read: " + error.Message);
                }
                return null;
            }
        }

        /// <summary>Move the 3D window to its saved place (if that place is still on a screen) and maximize it if it was.</summary>
        public static void Restore(Form form)
        {
            try
            {
                var store = Store();
                var left = GetInt(store, "Left");
                var top = GetInt(store, "Top");
                if (left.HasValue && top.HasValue)
                {
                    var titleBar = new Rectangle(left.Value, top.Value, Math.Max(100, form.Width), 30);
                    foreach (var screen in Screen.AllScreens)
                    {
                        if (screen.WorkingArea.IntersectsWith(titleBar))
                        {
                            form.StartPosition = FormStartPosition.Manual;
                            form.Location = new Point(left.Value, top.Value);
                            break;
                        }
                    }
                }
                if (GetInt(store, "Maximized") == 1 && !FixedClientSize.HasValue)
                    form.WindowState = FormWindowState.Maximized;
            }
            catch (Exception error)
            {
                OreLog.Write("Viewport window settings could not be applied: " + error.Message);
            }
        }

        /// <summary>Save where the 3D window is now (its normal place and size when maximized).</summary>
        public static void Save(Form form)
        {
            if (form.WindowState == FormWindowState.Minimized)
                return;
            try
            {
                var store = Store();
                var maximized = form.WindowState == FormWindowState.Maximized;
                var bounds = maximized ? form.RestoreBounds : form.Bounds;
                // Client size = window size minus borders and title bar (same difference in both states).
                var border = form.Size - form.ClientSize;
                store.SetUserValue("Left", bounds.Left);
                store.SetUserValue("Top", bounds.Top);
                if (!maximized)
                {
                    store.SetUserValue("Width", form.ClientSize.Width);
                    store.SetUserValue("Height", form.ClientSize.Height);
                }
                else if (bounds.Width > border.Width && bounds.Height > border.Height)
                {
                    store.SetUserValue("Width", bounds.Width - border.Width);
                    store.SetUserValue("Height", bounds.Height - border.Height);
                }
                store.SetUserValue("Maximized", maximized ? 1 : 0);
            }
            catch (Exception error)
            {
                OreLog.Write("Viewport window settings could not be saved: " + error.Message);
            }
        }
    }
}
