// ORE - Other Route Editor
// File: Viewport/LayoutManager.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:46 UTC  Created (P6 saved layout; user: global layout, a per-route tick, named layouts).
//                         A layout = which panes are open, each pane's side (left / right / floating), floating window
//                         places and sizes, pane heights and the left / right region widths. The working layout lives
//                         where it always did (ORE.ini [ViewportWindow] + the *DockSide settings) plus "<pane>Open"
//                         flags written when the window closes and read at start. Window > Hide all panes / Show
//                         panes again / Reset layout. Named layouts: ORE.ini [Layout.<name>] (names in [Layouts]).
//                         "Layout for this route only" tick: the route's ORE-route.ini [Layout] holds its own layout,
//                         applied when the route opens and saved when it closes.
//   2026-12-22 17:52 UTC  NotRestored removed: the Terrain pane is a page of the tool pane now.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ORE.Formats;
using ORTS.Common;

namespace ORE
{
    public static class LayoutManager
    {
        const string NamesSection = "Layouts";
        const string RouteSection = "Layout";
        static readonly string[] RegionKeys = { "LeftRegionWidth", "RightRegionWidth" };
        static readonly string[] PaneSizeSuffixes = { "Height", "FloatLeft", "FloatTop", "FloatWidth", "FloatHeight" };
        static List<EditorLayout.DockHost> hiddenByHideAll;

        static SettingsStore Store(string section)
        {
            OreSettings.EnsureFileExists();
            return SettingsStore.GetSettingStore(OreSettings.FilePath, null, section);
        }

        /// <summary>The working layout as name = value pairs.</summary>
        public static Dictionary<string, string> Snapshot()
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in RegionKeys)
            {
                var v = ViewportWindowSettings.ReadInt(key);
                if (v.HasValue) values[key] = v.Value.ToString(CultureInfo.InvariantCulture);
            }
            foreach (var host in EditorLayout.AllHosts)
            {
                foreach (var suffix in PaneSizeSuffixes)
                {
                    var v = ViewportWindowSettings.ReadInt(host.Key + suffix);
                    if (v.HasValue) values[host.Key + suffix] = v.Value.ToString(CultureInfo.InvariantCulture);
                }
                values[host.Key + "Side"] = host.Visible ? host.Side.ToString().ToLowerInvariant() : EditorSettings.Current.GetString(host.SettingKey, "right");
                values[host.Key + "Open"] = host.Visible ? "1" : "0";
            }
            return values;
        }

        /// <summary>Make a layout the working one and show the panes it has open (UI thread).</summary>
        public static void Apply(IDictionary<string, string> values)
        {
            foreach (var pair in values)
            {
                if (pair.Key.EndsWith("Side", StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    ViewportWindowSettings.WriteInt(pair.Key, number);
            }
            var hosts = EditorLayout.AllHosts.ToList();
            foreach (var host in hosts) host.Hide();
            foreach (var host in hosts)
            {
                if (values.TryGetValue(host.Key + "Side", out var side) && side.Length > 0)
                    EditorSettings.Current.TrySetText(host.SettingKey, side, out _);
            }
            try { EditorSettings.Current.Save(); } catch (Exception error) { OreLog.Write("Layout: pane sides not saved: " + error.Message); }
            foreach (var host in hosts.OrderBy(h => h.Order))
                if (values.TryGetValue(host.Key + "Open", out var open) && open == "1")
                    host.ShowSaved();
            hiddenByHideAll = null;
            EditorLayout.KeepViewLast();
        }

        // ------------------------------------------------------------------ start and close

        /// <summary>At start, after every pane exists: the route's own layout when ticked, then the open flags.</summary>
        public static void RestoreAtStart(string routePath)
        {
            try
            {
                if (UsesRouteLayout(routePath))
                {
                    var route = ReadRoute(routePath);
                    if (route.Count > 0) { Apply(route); return; }
                }
                var anyFlag = false;
                foreach (var host in EditorLayout.AllHosts)
                {
                    var open = ViewportWindowSettings.ReadInt(host.Key + "Open");
                    if (!open.HasValue) continue;
                    anyFlag = true;
                    if (open.Value == 1 && !host.Visible) host.ShowSaved();
                    else if (open.Value == 0 && host.Visible) host.Hide();
                }
                if (anyFlag) EditorLayout.KeepViewLast();
            }
            catch (Exception error)
            {
                OreLog.Write("Layout: saved layout not applied: " + error.Message);
            }
        }

        /// <summary>When the window closes: open flags into the working layout, and the route's copy when ticked.</summary>
        public static void SaveAtClose(string routePath)
        {
            try
            {
                var values = Snapshot();
                foreach (var host in EditorLayout.AllHosts)
                    ViewportWindowSettings.WriteInt(host.Key + "Open", host.Visible ? 1 : 0);
                if (!ORE.Formats.RouteAccess.ReadOnly && UsesRouteLayout(routePath)) WriteRoute(routePath, values, true);
            }
            catch (Exception error)
            {
                OreLog.Write("Layout: layout not saved: " + error.Message);
            }
        }

        // ------------------------------------------------------------------ Window menu actions

        public static void HideAll()
        {
            var open = EditorLayout.AllHosts.Where(h => h.Visible).ToList();
            if (open.Count == 0) return;
            hiddenByHideAll = open;
            foreach (var host in open) host.Hide();
        }

        /// <summary>Panes hidden by Hide all come back; with nothing hidden that way, every pane is shown.</summary>
        public static void ShowAgain()
        {
            var hosts = hiddenByHideAll ?? EditorLayout.AllHosts.ToList();
            hiddenByHideAll = null;
            foreach (var host in hosts.OrderBy(h => h.Order)) if (!host.Visible) host.ShowSaved();
            EditorLayout.KeepViewLast();
        }

        public static bool CanShowAgain => hiddenByHideAll != null;

        /// <summary>Back to the first-run layout: sizes forgotten, sides from the defaults, Object placement and Position open.</summary>
        public static void Reset(params string[] openKeys)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var store = Store("ViewportWindow");
                foreach (var key in RegionKeys) store.DeleteUserValue(key);
                foreach (var host in EditorLayout.AllHosts)
                {
                    foreach (var suffix in PaneSizeSuffixes.Concat(new[] { "Open" })) store.DeleteUserValue(host.Key + suffix);
                    values[host.Key + "Side"] = EditorSettings.Current.GetDefinition(host.SettingKey)?.DefaultText ?? "right";
                    values[host.Key + "Open"] = openKeys.Contains(host.Key, StringComparer.OrdinalIgnoreCase) ? "1" : "0";
                }
            }
            catch (Exception error)
            {
                OreLog.Write("Layout: reset could not clear sizes: " + error.Message);
            }
            Apply(values);
        }

        // ------------------------------------------------------------------ named layouts (ORE.ini)

        public static List<string> Names()
        {
            try
            {
                var text = Store(NamesSection).GetUserValue("Names", typeof(string)) as string;
                return (text ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).Where(n => n.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception) { return new List<string>(); }
        }

        static void WriteNames(IEnumerable<string> names) => Store(NamesSection).SetUserValue("Names", string.Join("|", names));

        static string Clean(string name) => new string((name ?? "").Trim().Where(c => !"[]|=;\r\n".Contains(c)).ToArray());

        /// <summary>Save the working layout under a name (replacing one of the same name, any case). Returns the name used.</summary>
        public static string SaveNamed(string name)
        {
            name = Clean(name);
            if (name.Length == 0) throw new ArgumentException("A layout needs a name.");
            var names = Names();
            var existing = names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) { name = existing; DeleteValues("Layout." + existing); }
            else names.Add(name);
            var store = Store("Layout." + name);
            foreach (var pair in Snapshot()) store.SetUserValue(pair.Key, pair.Value);
            WriteNames(names);
            return name;
        }

        public static bool ApplyNamed(string name)
        {
            var values = ReadSection("Layout." + name);
            if (values.Count == 0) return false;
            Apply(values);
            return true;
        }

        public static void DeleteNamed(string name)
        {
            DeleteValues("Layout." + name);
            WriteNames(Names().Where(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        static Dictionary<string, string> ReadSection(string section)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var store = Store(section);
                foreach (var key in store.GetUserNames())
                    if (store.GetUserValue(key, typeof(string)) is string v) values[key] = v;
            }
            catch (Exception error) { OreLog.Write("Layout: " + section + " not read: " + error.Message); }
            return values;
        }

        static void DeleteValues(string section)
        {
            try
            {
                var store = Store(section);
                foreach (var key in store.GetUserNames()) store.DeleteUserValue(key);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ per-route layout (ORE-route.ini [Layout])

        public static bool UsesRouteLayout(string routePath)
        {
            if (routePath == null || !RoutePreferences.Exists(routePath)) return false;
            return RoutePreferences.Read(routePath).Get(RouteSection).Any(l => l.Replace(" ", "").Equals("UseRouteLayout=true", StringComparison.OrdinalIgnoreCase));
        }

        static Dictionary<string, string> ReadRoute(string routePath)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in RoutePreferences.Read(routePath).Get(RouteSection))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                if (key.Equals("UseRouteLayout", StringComparison.OrdinalIgnoreCase)) continue;
                values[key] = line.Substring(eq + 1).Trim();
            }
            return values;
        }

        static void WriteRoute(string routePath, IDictionary<string, string> values, bool use)
        {
            RoutePreferences.Update(routePath, prefs => prefs.Set(RouteSection,
                new[] { "UseRouteLayout=" + (use ? "true" : "false") }.Concat(values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "=" + p.Value))));
        }

        /// <summary>The tick: on = the working layout is copied to the route now (and kept there on close); off = the route's copy is no longer used.</summary>
        public static void SetRouteLayout(string routePath, bool use)
        {
            if (use) WriteRoute(routePath, Snapshot(), true);
            else RoutePreferences.Update(routePath, prefs => prefs.Set(RouteSection, new[] { "UseRouteLayout=false" }.Concat(prefs.Get(RouteSection).Where(l => !l.StartsWith("UseRouteLayout", StringComparison.OrdinalIgnoreCase)))));
        }
    }
}
