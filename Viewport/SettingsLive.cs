// ORE - Other Route Editor
// File: Viewport/SettingsLive.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 22:56 UTC  Created (user request): Tools > Settings... and what a change does while the route is open. Only the settings
//                         that were changed are applied, so a brush size or spacing chosen in a pane is not lost.
//                         Settings used only while a route or ORE starts are listed in WaitsFor, shown on the Settings page.
//   2026-12-25 03:20 UTC  User: the second grid is called Alternate.
//   2026-12-25 22:01 UTC  Map services imported on the Settings page show on the Map page at once.
//   2026-12-26 15:45 UTC  Overlapping track (showOverlapTrack, overlapTrackColor).
//   2026-12-26 17:11 UTC  User: no route-specific settings.
//   2026-12-27 13:52 UTC  User: camera height lock (cameraHeightLock).
//   2026-12-27 14:30 UTC  View > Tool icons follows its setting.
//   2026-12-27 17:55 UTC  showStatusBar.
//   2026-12-28 21:59 UTC  editingLock and editorName are read when a route opens.
//   2026-12-29 14:46 UTC  Topo map opacity is taken over.

using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE
{
    /// <summary>Which settings were changed, and which of them have to wait.</summary>
    public static class SettingsLive
    {
        public const string RouteOpens = "the next time a route opens", OreStarts = "the next time ORE starts";

        /// <summary>Settings that are only read at a start; every other one works at once.</summary>
        public static readonly IReadOnlyDictionary<string, string> WaitsFor = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["viewportWindowSize"] = RouteOpens,
            ["quickSignalStart"] = RouteOpens,
            ["showPlacementPanel"] = RouteOpens,
            ["editingLock"] = RouteOpens,
            ["editorName"] = RouteOpens,
            ["logFolder"] = OreStarts,
            ["logKeepCount"] = OreStarts,
            ["logKeepDays"] = OreStarts,
        };

        /// <summary>The value in use of every setting.</summary>
        public static Dictionary<string, string> Snapshot(EditorSettings settings) =>
            settings.Definitions.ToDictionary(d => d.Key, d => settings.GetText(d.Key), StringComparer.OrdinalIgnoreCase);

        public static HashSet<string> Changed(IDictionary<string, string> before, IDictionary<string, string> after) =>
            new HashSet<string>(after.Where(p => !before.TryGetValue(p.Key, out var was) || was != p.Value).Select(p => p.Key), StringComparer.OrdinalIgnoreCase);

        /// <summary>What is said after Save; label gives the name of a setting on the page. Null when nothing was changed.</summary>
        public static string Summary(ICollection<string> changed, Func<string, string> label)
        {
            if (changed.Count == 0) return null;
            var text = changed.Count == 1 ? "1 setting changed" : changed.Count + " settings changed";
            var waiting = changed.Where(WaitsFor.ContainsKey).GroupBy(k => WaitsFor[k]).ToList();
            return waiting.Count == 0 ? text + " and in use"
                : text + ". Used " + string.Join("; ", waiting.Select(g => g.Key + ": " + string.Join(", ", g.Select(label).OrderBy(s => s, StringComparer.OrdinalIgnoreCase))));
        }
    }
}

namespace Orts.Viewer3D.Processes
{
    using ORTS.Common;
    using Orts.Simulation;

    public partial class GameStateOreEditor
    {
        /// <summary>True while menu ticks follow the settings: the ticks must not be saved again (a route's own value would
        /// become the value for all routes).</summary>
        bool FollowingSettings;

        /// <summary>A choice made in a menu is kept for all routes.</summary>
        void KeepSetting(string key, string text)
        {
            if (FollowingSettings) return;
            ORE.EditorSettings.Current.TrySetText(key, text, out _);
            try { ORE.EditorSettings.Current.Save(); } catch (Exception error) { ORE.OreLog.Write("Setting " + key + " not saved: " + error.Message); }
        }

        /// <summary>The Settings page over the 3D view (File and Tools menus, Edit saved locations).</summary>
        void ShowSettings(bool savedLocations = false)
        {
            HashSet<string> changed = null;
            var services = false;
            AskModal(() =>
            {
                var before = ORE.SettingsLive.Snapshot(ORE.EditorSettings.Current);
                using (var form = new ORE.SettingsForm(ORE.EditorSettings.Current, Viewer.Simulator.RoutePath, savedLocations))
                {
                    var answer = form.ShowDialog(GameForm);
                    services = form.ServicesChanged;
                    if (answer == System.Windows.Forms.DialogResult.OK)
                        changed = ORE.SettingsLive.Changed(before, ORE.SettingsLive.Snapshot(ORE.EditorSettings.Current));
                    return answer;
                }
            });
            if (services) ToolPane?.ReloadMapServices();   // first: the service in use may be a new one
            if (changed == null) return;
            FollowingSettings = true;
            try { ApplySettings(changed); }
            catch (Exception error)
            {
                ORE.OreLog.Write("Settings: not all applied: " + error);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "The settings are saved, but not all could be applied: " + error.Message);
                return;
            }
            finally { FollowingSettings = false; }
            var summary = ORE.SettingsLive.Summary(changed, key => ORE.EditorSettings.Current.GetDefinition(key)?.Label ?? key);
            if (summary != null) Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, summary);
        }

        /// <summary>Settings that are kept somewhere after they were read; the others are read whenever they are needed.</summary>
        void ApplySettings(HashSet<string> changed)
        {
            var settings = ORE.EditorSettings.Current;
            if (ORE.DebugLog.On) ORE.DebugLog.Write("settings", "changed: " + string.Join(", ", changed));
            ORE.DebugLog.Refresh();
            ShowTitle();
            ORE.Units.Refresh();
            if (ORE.Geo.GridOrigin.Use(Viewer.Simulator.RoutePath))
            {
                Orts.Viewer3D.OsmOverlay.Clear();
                Viewer.EditorTrackItems?.RereadRouteFlags();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Grid origin: " + (ORE.Geo.GridOrigin.IsAlternate ? "Alternate" : "Open Rails") + ". Run Map imagery or the height import again to move what is already there");
            }
            StartBackupCleanup(0);

            // View menu ticks.
            WorldBoundaryItem.Checked = settings.GetBool("showWorldBoundaries", true);
            TileBoundaryItem.Checked = settings.GetBool("showTileBoundaries", true);
            OverlapItem.Checked = settings.GetBool("showOverlapTrack", false);
            ToolIconsItem.Checked = settings.GetBool("showToolIcons", true);
            StatusBarItem.Checked = settings.GetBool("showStatusBar", true);
            LocationFlagsItem.Checked = settings.GetBool("showLocationFlags", true);
            ThumbnailsItem.Checked = settings.GetBool("previewThumbnails", true);

            // 3D view.
            if (changed.Contains("cameraHeightLock") && Viewer.EditorCamera != null) Viewer.EditorCamera.LockHeight = settings.GetBool("cameraHeightLock", false);
            Orts.Viewer3D.OsmOverlay.Opacity = Math.Max(0, Math.Min(100, settings.GetInt("osmOverlayOpacity", 85))) / 100f;
            Orts.Viewer3D.OsmOverlay.TopoOpacity = ORE.TopoMenu.OpacitySet;
            if (changed.Contains("weatherSoundVolume")) SoundStream.EditorWeatherVolumeChanged();
            if (changed.Contains("terrainGridColor") || changed.Contains("terrainGridTileColor")) TerrainGrid.Redraw = true;
            if (changed.Contains("tdbPendingColor") || changed.Contains("wireLineHeight"))
            {
                var height = settings.GetFloat("wireLineHeight", 6.8f);
                Viewer.EditorTrackLines?.SettingsChanged(height);
                Viewer.EditorNodeLabels?.SettingsChanged(height);
            }

            // Starting values of the tools and panes: only those that were changed.
            ORE.PlaceTool.LoadDefaults(changed);
            ORE.SpikeTool.LoadDefaults(changed);
            ORE.TerrainSession.LoadDefaults(changed);
            ToolPane?.SettingsChanged(changed);
            PlanView?.SettingsChanged(changed);
            foreach (var host in ORE.EditorLayout.AllHosts.ToList())
                if (host.Visible && changed.Contains(host.SettingKey)) host.ShowSaved();
            ORE.PlaceTool.NotifyChanged();
            ORE.SpikeTool.NotifyChanged();
            ORE.TerrainSession.NotifyChanged();
        }
    }
}
