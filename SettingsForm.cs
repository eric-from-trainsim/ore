// ORE - Other Route Editor
// File: SettingsForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:45 UTC  Created. Settings page (one tab per group,
//                         token / value / description rows). Built from ORE.defaults.ini at run time;
//                         saves to ORE.ini through EditorSettings.
//   2026-12-15 19:45 UTC  Shows the full ORE.ini path; after Save, confirms how many values were saved
//                         (or shows exactly which did not save). Added Open ORE.ini button.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-17 03:56 UTC  "Saved Locations" tab (user): the chosen route's saved locations (ORE-saved.mkr) with
//                         Rename and Delete, saved to the file straight away. Opened from the launcher (route chosen
//                         there) and from the editor's Locations menu (opens on that tab).
//   2026-12-18 00:33 UTC  Choice settings shown as a drop-down list.
//   2026-12-18 04:59 UTC  "Settings for" drop-down (when a route is chosen): All routes (ORE.ini) or This route only
//                         (the route's ORE-route.ini [Settings]). In route mode a blue label = this route differs from
//                         All routes; Reset puts rows back to the All routes value. Save writes both.
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-21 23:41 UTC  P6: Keys tab (KeysPage) before Saved Locations; Save commits it first and refuses while keys clash.
//   2026-12-23 18:34 UTC  User: labels and tick boxes line up at the top of their row.
//   2026-12-23 22:56 UTC  Settings that only work at the next start of a route or of ORE say so (SettingsLive.WaitsFor).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: an older name of the second grid origin shows as alternate.
//   2026-12-25 22:01 UTC  User: General tab: Import TSRE settings (settings.txt); map services and gameRoot are kept at Save too.
//   2026-12-26 17:11 UTC  User: no route-specific settings. "Settings for" is gone; old values in a route's ORE-route.ini, which had won over a changed
//                         setting, are no longer used. The latitude / longitude origin row is the chosen route's.
//   2026-12-27 13:41 UTC  User: grade unit 1 in X. Choosing another grade unit converts Max grade change with it.
//   2026-12-27 15:25 UTC  User: tab Services, the addresses of the internet services; below them the imagery services' addresses, the same list as on the Map tab.
//   2026-12-27 20:17 UTC  User: Imagery service is a list of the saved services instead of a text box.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>
    /// The launcher's Settings page. Every row comes from ORE.defaults.ini, so adding a setting there
    /// adds it here. A label in bold means the value differs from the default.
    /// </summary>
    public class SettingsForm : Form
    {
        readonly EditorSettings Settings;
        readonly Dictionary<string, SettingEditor> Editors = new Dictionary<string, SettingEditor>(StringComparer.OrdinalIgnoreCase);
        readonly ToolTip Tips = new ToolTip { AutoPopDelay = 15000 };

        TabControl Tabs;
        readonly string RoutePath;
        ListView SavedList;
        KeysPage KeysTab;


        /// <summary>Taken from a TSRE settings.txt, kept at Save: map services by name, and a folder for the launcher's list.</summary>
        readonly Dictionary<string, SettingsTxtImport.FoundService> NewServices = new Dictionary<string, SettingsTxtImport.FoundService>(StringComparer.OrdinalIgnoreCase);
        string NewContentFolder;
        Label ImportNote;

        /// <summary>True when Save changed the list of map services.</summary>
        public bool ServicesChanged { get; private set; }

        /// <param name="routePath">Route whose saved locations the Saved Locations tab shows (null = none chosen).</param>
        /// <param name="openSavedLocations">Open on the Saved Locations tab.</param>
        public SettingsForm(EditorSettings settings, string routePath = null, bool openSavedLocations = false)
        {
            Settings = settings;
            RoutePath = routePath;
            BuildLayout();
            if (openSavedLocations)
                Tabs.SelectedIndex = Tabs.TabPages.Count - 1;
            foreach (var editor in Editors.Values)
                editor.SetText(OfRoute(editor) ? ORE.Geo.GridOrigin.ValueFor(RoutePath) : Settings.GetText(editor.Definition.Key));
        }

        /// <summary>The latitude / longitude origin is a fact about the route: with a route chosen its row is that route's.</summary>
        bool OfRoute(SettingEditor editor) =>
            RoutePath != null && string.Equals(editor.Definition.Key, ORE.Geo.GridOrigin.Key, StringComparison.OrdinalIgnoreCase);

        void BuildLayout()
        {
            Text = "ORE Settings";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9F);
            MinimumSize = new Size(760, 500);
            Size = new Size(980, 720);
            ShowInTaskbar = false;
            MinimizeBox = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 3 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var top = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = Padding.Empty };
            top.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 0, 3, 6),
                Text = "Defaults come from " + EditorSettings.DefaultsFilePath + ".\nOnly values you change are saved, to " +
                       OreSettings.FilePath + ". Bold labels differ from the default.",
            });
            root.Controls.Add(top, 0, 0);

            Tabs = new TabControl { Dock = DockStyle.Fill };
            if (Settings.LoadError != null)
            {
                var page = new TabPage("Error");
                page.Controls.Add(new Label { Dock = DockStyle.Fill, Padding = new Padding(12), Text = "The editor settings could not be loaded:\n\n" + Settings.LoadError });
                Tabs.TabPages.Add(page);
            }
            foreach (var section in Settings.Sections)
                Tabs.TabPages.Add(BuildTab(section));
            KeysTab = new KeysPage();
            Tabs.TabPages.Add(KeysTab);
            Tabs.TabPages.Add(BuildSavedLocationsTab());
            root.Controls.Add(Tabs, 0, 1);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
            var resetTab = new Button { Text = "Reset Tab", AutoSize = true };
            Tips.SetToolTip(resetTab, "Every row of this tab back to its default. The latitude / longitude origin of the chosen route stays.");
            resetTab.Click += (s, e) => ResetToDefaults(Tabs.SelectedTab?.Text);
            var resetAll = new Button { Text = "Reset All", AutoSize = true };
            resetAll.Click += (s, e) =>
            {
                var question = "Put every setting back to its default?";
                if (MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    ResetToDefaults(null);
            };
            var openIni = new Button { Text = "Open ORE.ini", AutoSize = true };
            openIni.Click += (s, e) =>
            {
                try
                {
                    OreSettings.EnsureFileExists();
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", "\"" + OreSettings.FilePath + "\"") { UseShellExecute = true });
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            var spacer = new Label { Width = 40 };
            var save = new Button { Text = "Save", AutoSize = true, Enabled = Settings.LoadError == null };
            save.Click += (s, e) => SaveAndClose();
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.AddRange(new Control[] { resetTab, resetAll, openIni, spacer, save, cancel });
            root.Controls.Add(buttons, 0, 2);

            Controls.Add(root);
            AcceptButton = save;
            CancelButton = cancel;
        }

        TabPage BuildTab(string section)
        {
            var page = new TabPage(section) { AutoScroll = true, Padding = new Padding(6) };
            var grid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                Dock = DockStyle.Top,
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            // Header row.
            var bold = new Font(Font, FontStyle.Bold);
            grid.Controls.Add(new Label { Text = "Setting", Font = bold, AutoSize = true, Anchor = AnchorStyles.Right }, 0, 0);
            grid.Controls.Add(new Label { Text = "Value", Font = bold, AutoSize = true }, 1, 0);
            grid.Controls.Add(new Label { Text = "Description", Font = bold, AutoSize = true }, 2, 0);

            var row = 1;
            if (string.Equals(section, GeneralTab, StringComparison.OrdinalIgnoreCase))
                AddImportRow(grid, row++);
            foreach (var definition in Settings.Definitions.Where(d => string.Equals(d.Section, section, StringComparison.OrdinalIgnoreCase)))
            {
                var editor = new SettingEditor(definition, this);
                Editors[definition.Key] = editor;

                var tip = definition.Key + " (default: " + (definition.DefaultText.Length == 0 ? "empty" : definition.DefaultText) + ")";
                Tips.SetToolTip(editor.Label, tip);
                grid.Controls.Add(editor.Label, 0, row);
                grid.Controls.Add(editor.Input, 1, row);
                grid.Controls.Add(new Label { Text = definition.Help + (SettingsLive.WaitsFor.TryGetValue(definition.Key, out var when) ? "\nUsed " + when + "." : ""), AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(6, 6, 3, 3) }, 2, row);
                row++;
            }
            if (string.Equals(section, ServiceAddresses.Section, StringComparison.OrdinalIgnoreCase))
                AddImageryRows(grid, row, bold);
            page.Controls.Add(grid);
            return page;
        }

        const string GeneralTab = "General";

        #region Imagery services on the Services tab

        readonly List<(ORE.Imagery.ImageryService Service, TextBox Box)> ImageryRows = new List<(ORE.Imagery.ImageryService, TextBox)>();

        void AddImageryRows(TableLayoutPanel grid, int row, Font bold)
        {
            var store = new ORE.Imagery.ImageryServiceStore();
            try { store.Load(); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { OreLog.Write("Settings: " + error.Message); return; }
            grid.Controls.Add(new Label { Text = "Map imagery", Font = bold, AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(3, 14, 6, 3) }, 0, row);
            grid.Controls.Add(new Label { Text = "The services of the Map tab in the tool pane, where their keys, sizes and zoom are set too. Keywords: {lat} {lon} {zoom} {res} or {z} {x} {y} or {xmin} {ymin} {xmax} {ymax} or {minlat} {minlon} {maxlat} {maxlon}, with {width} {height}; {key} = the key.",
                AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(6, 14, 3, 3) }, 2, row++);
            foreach (var service in store.Services)
            {
                var box = new TextBox { Width = 340, Text = service.Url };
                ImageryRows.Add((service, box));
                grid.Controls.Add(new Label { Text = service.Name, AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(3, 6, 6, 3) }, 0, row);
                grid.Controls.Add(box, 1, row);
                grid.Controls.Add(new Label { Text = service.Use == ORE.Imagery.ImageryUse.Overlay ? "Street map: View > OSM overlay and the world map" : "Imagery for the terrain", AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(6, 6, 3, 3) }, 2, row++);
            }
        }

        /// <summary>Reset Tab: the addresses ORE came with; a service the user added keeps its own.</summary>
        void ResetImageryRows()
        {
            var presets = ORE.Imagery.ImageryServiceStore.Presets();
            foreach (var (service, box) in ImageryRows)
                box.Text = presets.FirstOrDefault(p => string.Equals(p.Name, service.Name, StringComparison.OrdinalIgnoreCase))?.Url ?? service.Url;
        }

        /// <summary>Only addresses changed here are written, into the list as it is on the disk now.</summary>
        void SaveImageryRows()
        {
            var changed = ImageryRows.Where(r => r.Box.Text.Trim() != r.Service.Url).ToList();
            if (changed.Count == 0) return;
            var store = new ORE.Imagery.ImageryServiceStore();
            store.Load();
            foreach (var (service, box) in changed)
            {
                var kept = store.Services.FirstOrDefault(s => string.Equals(s.Name, service.Name, StringComparison.OrdinalIgnoreCase));
                if (kept != null) kept.Url = ORE.Imagery.ImageryService.TemplateOf(box.Text);
            }
            store.Save();
            foreach (var (service, box) in changed) service.Url = box.Text.Trim();
            OreLog.Step("Settings: imagery service addresses changed: " + string.Join(", ", changed.Select(r => r.Service.Name)));
            ServicesChanged = true;
        }

        #endregion

        #region Import of a TSRE settings.txt

        void AddImportRow(TableLayoutPanel grid, int row)
        {
            grid.Controls.Add(new Label { Text = "Settings of another editor", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(3, 9, 6, 3) }, 0, row);
            var import = new Button { Text = "Import TSRE settings...", AutoSize = true };
            import.Click += (s, e) => ImportSettingsTxt();
            grid.Controls.Add(import, 1, row);
            ImportNote = new Label { Text = ImportHelp, AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(6, 6, 3, 3) };
            grid.Controls.Add(ImportNote, 2, row);
        }

        const string ImportHelp = "Reads TSRE's settings.txt and shows every value ORE has too, on all tabs, map services and their keys included. You choose which to take over; Save keeps them.";

        void ImportSettingsTxt()
        {
            string path;
            using (var dialog = new OpenFileDialog { Title = "TSRE settings.txt", Filter = "TSRE settings (settings*.txt)|settings*.txt|Text files (*.txt)|*.txt" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                path = dialog.FileName;
            }
            SettingsTxtImport import;
            try
            {
                import = SettingsTxtImport.Read(path, Settings.GetDefinition);
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "Can't read " + path + ":\n\n" + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (import.IsEmpty && import.NotUsed.Count == 0)
            {
                MessageBox.Show(this, "No settings ORE knows in " + path + ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var choose = new SettingsTxtImportForm(path, import, CurrentText, key => Settings.GetDefinition(key).Label))
            {
                if (choose.ShowDialog(this) != DialogResult.OK) return;
                var count = 0;
                foreach (var chosen in choose.Chosen)
                {
                    count++;
                    if (chosen is SettingsTxtImport.Found found) Editors[found.Key].SetText(found.Text);
                    else if (chosen is SettingsTxtImport.FoundService service) NewServices[service.Name] = service;
                    else if (chosen is string folder) NewContentFolder = folder;
                }
                ImportNote.Text = count == 0 ? ImportHelp : (count == 1 ? "1 value" : count + " values") + " taken from settings.txt. Press Save to keep " + (count == 1 ? "it" : "them") + ", Cancel to drop " + (count == 1 ? "it." : "them.");
            }
        }

        /// <summary>A row's text as it is on the page, in the form it is stored in.</summary>
        string CurrentText(string key)
        {
            var editor = Editors[key];
            var text = editor.GetText();
            return EditorSettings.TryNormalize(editor.Definition.Type, text, out var normalized, out _) ? normalized : text;
        }

        /// <summary>Keep the imported map services and folder. Null when it worked, else what went wrong.</summary>
        string SaveImported()
        {
            try
            {
                SaveImageryRows();
                if (NewServices.Count > 0)
                {
                    var store = new ORE.Imagery.ImageryServiceStore();
                    store.Load();
                    SettingsTxtImport.Apply(NewServices.Values, store);
                    store.Save();
                    OreLog.Step("Settings: map services from settings.txt: " + string.Join(", ", NewServices.Keys));
                    NewServices.Clear();
                    ServicesChanged = true;
                }
                if (NewContentFolder != null)
                {
                    new OreSettings().AddRecentContentFolder(NewContentFolder);
                    NewContentFolder = null;
                }
                return null;
            }
            catch (Exception error)
            {
                return error.Message;
            }
        }

        #endregion

        const string SavedLocationsTab = "Saved Locations";

        /// <summary>The route's saved locations (ORE-saved.mkr): rename (double-click or F2) and delete, saved at once.</summary>
        TabPage BuildSavedLocationsTab()
        {
            var page = new TabPage(SavedLocationsTab) { Padding = new Padding(6) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.Controls.Add(layout);

            if (string.IsNullOrEmpty(RoutePath))
            {
                layout.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 6), Text = "Choose a route in the launcher first; saved locations belong to a route." }, 0, 0);
                return page;
            }
            layout.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 0, 3, 6),
                Text = "Saved camera views of this route, kept in " + SavedLocations.PathFor(RoutePath) + ".\n" +
                       "Changes here are written to that file straight away (Save and Cancel don't affect them). " +
                       "New ones are saved in the editor with right-click > Save current location, or Ctrl+L.",
            }, 0, 0);

            SavedList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, LabelEdit = true, HideSelection = false };
            SavedList.Columns.Add("Name", 280);
            SavedList.Columns.Add("Tile X, Z", 110);
            SavedList.Columns.Add("x", 80);
            SavedList.Columns.Add("y", 70);
            SavedList.Columns.Add("z", 80);
            SavedList.Columns.Add("Heading", 70);
            SavedList.Columns.Add("Pitch", 60);
            SavedList.AfterLabelEdit += SavedList_AfterLabelEdit;
            SavedList.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F2 && SavedList.SelectedItems.Count == 1)
                    SavedList.SelectedItems[0].BeginEdit();
                else if (e.KeyCode == Keys.Delete)
                    DeleteSavedLocations();
            };
            layout.Controls.Add(SavedList, 0, 1);

            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            var rename = new Button { Text = "Rename", AutoSize = true };
            rename.Click += (s, e) =>
            {
                if (SavedList.SelectedItems.Count == 1)
                    SavedList.SelectedItems[0].BeginEdit();
            };
            var delete = new Button { Text = "Delete", AutoSize = true };
            delete.Click += (s, e) => DeleteSavedLocations();
            buttons.Controls.Add(rename);
            buttons.Controls.Add(delete);
            layout.Controls.Add(buttons, 0, 2);
            Tips.SetToolTip(rename, "Rename the selected location (or double-click its name, or F2)");
            Tips.SetToolTip(delete, "Delete the selected locations (Del)");
            FillSavedLocations(null);
            return page;
        }

        void FillSavedLocations(string select)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            SavedList.BeginUpdate();
            SavedList.Items.Clear();
            try
            {
                foreach (var entry in SavedLocations.Read(RoutePath))
                {
                    var p = entry.Place;
                    var item = new ListViewItem(entry.Name) { Tag = entry.Name };
                    item.SubItems.Add(p.TileX.ToString(inv) + ", " + p.TileZ.ToString(inv));
                    item.SubItems.Add(p.X.ToString("F2", inv));
                    item.SubItems.Add(p.Y.ToString("F2", inv));
                    item.SubItems.Add(p.Z.ToString("F2", inv));
                    item.SubItems.Add(p.HasHeading ? p.HeadingDeg.ToString("F1", inv) : "-");
                    item.SubItems.Add(p.HasPitch ? p.PitchDeg.ToString("F1", inv) : "-");
                    SavedList.Items.Add(item);
                    if (string.Equals(entry.Name, select, StringComparison.OrdinalIgnoreCase))
                        item.Selected = true;
                }
            }
            catch (Exception error)
            {
                SavedList.Items.Add(new ListViewItem("Can't read " + SavedLocations.FileName + ": " + error.Message));
            }
            SavedList.EndUpdate();
        }

        void SavedList_AfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            e.CancelEdit = true;   // the list is refilled from the file instead
            if (e.Label == null || !(SavedList.Items[e.Item].Tag is string oldName))
                return;
            try
            {
                var name = SavedLocations.Rename(RoutePath, oldName, e.Label);
                BeginInvoke((Action)(() => FillSavedLocations(name)));
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "Not renamed: " + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void DeleteSavedLocations()
        {
            var names = SavedList.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag as string).Where(n => n != null).ToList();
            if (names.Count == 0)
                return;
            var question = names.Count == 1 ? "Delete the saved location \"" + names[0] + "\"?" : "Delete " + names.Count + " saved locations?";
            if (MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                foreach (var name in names)
                    SavedLocations.Delete(RoutePath, name);
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "Not deleted: " + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            FillSavedLocations(null);
        }

        void ResetToDefaults(string section)
        {
            foreach (var editor in Editors.Values)
                if (!OfRoute(editor) && (section == null || string.Equals(editor.Definition.Section, section, StringComparison.OrdinalIgnoreCase)))
                    editor.SetText(editor.Definition.DefaultText);
            if (section == null || string.Equals(section, ServiceAddresses.Section, StringComparison.OrdinalIgnoreCase)) ResetImageryRows();
        }

        /// <summary>The largest grade change is kept in the grade unit: another unit, the same grade.</summary>
        void GradeUnitChosen(string from, string to)
        {
            if (Editors.TryGetValue("maxGradeChange", out var limit)) limit.SetText(GradeUnits.Converted(limit.GetText(), from, to));
        }

        void SaveAndClose()
        {
            // Check everything first so nothing is half-saved.
            var problems = new List<string>();
            foreach (var editor in Editors.Values)
                if (!EditorSettings.TryNormalize(editor.Definition.Type, editor.GetText(), out _, out var error))
                    problems.Add(editor.Definition.Section + " / " + editor.Definition.Label + ": " + error);
                else if (ServiceAddresses.Problem(editor.Definition.Key, editor.GetText()) is string wrong)
                    problems.Add(editor.Definition.Section + " / " + editor.Definition.Label + ": " + wrong);
            problems.AddRange(ImageryRows.Where(r => !ServiceAddresses.IsWeb(r.Box.Text)).Select(r => ServiceAddresses.Section + " / " + r.Service.Name + ": must be an address that starts with https:// or http://"));
            if (problems.Count > 0)
            {
                MessageBox.Show(this, "Please correct these values:\n\n" + string.Join("\n", problems), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var keysProblem = KeysTab?.Commit();
            if (keysProblem != null)
            {
                Tabs.SelectedTab = KeysTab;
                MessageBox.Show(this, keysProblem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            foreach (var editor in Editors.Values.Where(e => !OfRoute(e)))
                Settings.TrySetText(editor.Definition.Key, editor.GetText(), out _);

            try
            {
                Settings.Save();
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "The settings could not be saved to " + OreSettings.FilePath + ":\n\n" + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            foreach (var editor in Editors.Values.Where(OfRoute))
            {
                try
                {
                    ORE.Geo.GridOrigin.Keep(RoutePath, editor.GetText());
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, editor.Definition.Label + " could not be saved to " + ORE.Formats.RoutePreferences.PathFor(RoutePath) + ":\n\n" + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            var importProblem = SaveImported();
            if (importProblem != null)
            {
                MessageBox.Show(this, "The settings are saved, but not the imagery services or the folder from settings.txt:\n\n" + importProblem, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var changed = Settings.ChangedCount;
            MessageBox.Show(this,
                (changed == 0 ? "All settings are at their defaults." : changed == 1 ? "1 setting differs from the default and was saved." : changed + " settings differ from the defaults and were saved.") +
                "\n\n" + OreSettings.FilePath,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);

            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>The label and input control for one setting.</summary>
        sealed class SettingEditor
        {
            public readonly SettingDefinition Definition;
            public readonly Label Label;
            public readonly Control Input;

            readonly SettingsForm Owner;
            readonly Font RegularFont;
            readonly Font BoldFont;
            CheckBox Check;
            TextBox Box;
            ComboBox Choice;
            /// <summary>Imagery service: the names of the services the Map tab has now.</summary>
            ComboBox Service;
            TextBox Box2;
            Panel Swatch;
            /// <summary>What was set or chosen last: the value before when another one is chosen by hand.</summary>
            string LastText;

            public SettingEditor(SettingDefinition definition, SettingsForm owner)
            {
                Definition = definition;
                Owner = owner;
                RegularFont = owner.Font;
                BoldFont = new Font(owner.Font, FontStyle.Bold);
                // At the top of the row, level with its input, also when the description takes several lines.
                Label = new Label { Text = definition.Label, AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(3, 6, 6, 3) };
                Input = BuildInput();
            }

            Control BuildInput()
            {
                switch (Definition.Type)
                {
                    case SettingType.Bool:
                        Check = new CheckBox { AutoSize = true, Text = "", Margin = new Padding(3, 6, 3, 3) };
                        Check.CheckedChanged += (s, e) => Changed();
                        return Check;

                    case SettingType.Int:
                    case SettingType.Float:
                        Box = new TextBox { Width = 90 };
                        Box.TextChanged += (s, e) => Changed();
                        return Box;

                    case SettingType.Float2:
                    {
                        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                        Box = new TextBox { Width = 90 };
                        Box2 = new TextBox { Width = 90 };
                        Box.TextChanged += (s, e) => Changed();
                        Box2.TextChanged += (s, e) => Changed();
                        panel.Controls.Add(Box);
                        panel.Controls.Add(Box2);
                        return panel;
                    }

                    case SettingType.Dir:
                    {
                        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                        Box = new TextBox { Width = 300 };
                        Box.TextChanged += (s, e) => Changed();
                        var browse = new Button { Text = "...", Width = 32, Height = Box.Height + 2 };
                        browse.Click += (s, e) =>
                        {
                            using (var dialog = new FolderBrowserDialog { Description = Definition.Label, UseDescriptionForTitle = true })
                            {
                                if (Directory.Exists(Box.Text))
                                    dialog.SelectedPath = Box.Text;
                                if (dialog.ShowDialog(Owner) == DialogResult.OK)
                                    Box.Text = dialog.SelectedPath;
                            }
                        };
                        panel.Controls.Add(Box);
                        panel.Controls.Add(browse);
                        return panel;
                    }

                    case SettingType.Color:
                    {
                        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                        Box = new TextBox { Width = 90 };
                        Box.TextChanged += (s, e) => Changed();
                        Swatch = new Panel { Width = 24, Height = Box.Height - 2, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(3, 4, 3, 3) };
                        var pick = new Button { Text = "Color...", AutoSize = true };
                        pick.Click += (s, e) =>
                        {
                            using (var dialog = new ColorDialog { FullOpen = true, Color = Swatch.BackColor })
                            {
                                if (dialog.ShowDialog(Owner) == DialogResult.OK)
                                    Box.Text = "#" + dialog.Color.R.ToString("X2") + dialog.Color.G.ToString("X2") + dialog.Color.B.ToString("X2");
                            }
                        };
                        panel.Controls.Add(Box);
                        panel.Controls.Add(Swatch);
                        panel.Controls.Add(pick);
                        return panel;
                    }

                    case SettingType.Choice:
                        Choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
                        Choice.Items.AddRange(Definition.Choices);
                        Choice.SelectedIndexChanged += (s, e) => Changed();
                        // Chosen by hand only, not when the form is filled or reset.
                        if (Definition.Key.Equals("gradeUnit", StringComparison.OrdinalIgnoreCase))
                        {
                            Choice.SelectionChangeCommitted += (s, e) => { Owner.GradeUnitChosen(LastText, GetText()); LastText = GetText(); };
                        }
                        return Choice;

                    case SettingType.String when Definition.Key.Equals("imagerySource", StringComparison.OrdinalIgnoreCase):
                        Service = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
                        try
                        {
                            var store = new ORE.Imagery.ImageryServiceStore();
                            store.Load();
                            Service.Items.AddRange(store.Services.Select(s => (object)s.Name).ToArray());
                        }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { OreLog.Write("Settings: " + error.Message); }
                        Service.SelectedIndexChanged += (s, e) => Changed();
                        return Service;

                    default: // String
                        Box = new TextBox { Width = 340 };
                        Box.TextChanged += (s, e) => Changed();
                        return Box;
                }
            }

            public string GetText()
            {
                if (Check != null)
                    return Check.Checked ? "true" : "false";
                if (Choice != null)
                    return Choice.SelectedItem as string ?? Definition.DefaultText;
                if (Service != null)
                    return Service.SelectedItem as string ?? Definition.DefaultText;
                if (Box2 != null)
                    return Box.Text.Trim() + ", " + Box2.Text.Trim();
                return Box.Text;
            }

            public void SetText(string text)
            {
                text = text ?? "";
                if (Check != null)
                    Check.Checked = text == "true";
                else if (Choice != null)
                {
                    var index = Array.FindIndex(Definition.Choices, c => string.Equals(c, text.Trim(), StringComparison.OrdinalIgnoreCase));
                    // The second grid had another name in earlier builds.
                    if (index < 0 && Definition.Key == ORE.Geo.GridOrigin.Key && ORE.Geo.GridOrigin.IsAlternateText(text))
                        index = Array.FindIndex(Definition.Choices, c => c == ORE.Geo.GridOrigin.Alternate);
                    if (index < 0) index = Array.FindIndex(Definition.Choices, c => c == Definition.DefaultText);
                    Choice.SelectedIndex = Math.Max(0, index);
                }
                else if (Service != null)
                {
                    var name = text.Trim().Length > 0 ? text.Trim() : Definition.DefaultText;
                    var index = Service.Items.Cast<string>().ToList().FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                    // A name that is not in the list (removed, or just imported and not saved yet) stays as it is.
                    Service.SelectedIndex = index >= 0 ? index : Service.Items.Add(name);
                }
                else if (Box2 != null)
                {
                    var parts = text.Split(',');
                    Box.Text = parts.Length > 0 ? parts[0].Trim() : "";
                    Box2.Text = parts.Length > 1 ? parts[1].Trim() : "";
                }
                else
                    Box.Text = text;
                LastText = GetText();
                Changed();
            }

            /// <summary>Show invalid values in red, changed-from-default labels in bold, and the colour swatch.</summary>
            void Changed()
            {
                var valid = EditorSettings.TryNormalize(Definition.Type, GetText(), out var normalized, out _);
                var invalidColor = Color.MistyRose;
                if (Box != null)
                    Box.BackColor = valid ? SystemColors.Window : invalidColor;
                if (Box2 != null)
                    Box2.BackColor = valid ? SystemColors.Window : invalidColor;
                Label.Font = valid && normalized == Definition.DefaultText ? RegularFont : BoldFont;
                if (Swatch != null)
                    Swatch.BackColor = valid ? ColorTranslator.FromHtml(normalized) : SystemColors.Control;
            }
        }
    }
}
