// ORE - Other Route Editor
// File: LaunchForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 17:20 UTC  Created. Content folder picker, required subfolder check, Open Rails folder list, route list via ORTS.Menu.Route.GetRoutes.
//   2026-12-15 17:22 UTC  Recent folders list, Last Modified column, click-to-sort routes (newest first).
//   2026-12-15 17:24 UTC  Retargeted to .NET Framework 4.7.2 (removed FolderBrowserDialog.UseDescriptionForTitle).
//   2026-12-15 17:40 UTC  Prompt to create missing required folders when a content folder is chosen
//                         (Browse, Recent, Open Rails folders, or Enter in the path box).
//   2026-12-15 18:38 UTC  .NET 6: folder dialog shows its description as the title again (UseDescriptionForTitle).
//   2026-12-15 18:45 UTC  Added Settings... button (opens SettingsForm).
//   2026-12-15 19:58 UTC  Rebuilt in the layout of Open Rails Menu.exe: Folder / Route drop-downs, Starting at and
//                         Heading to from the route's paths (ORTS.Menu.Path.GetPaths), Time / Season / Weather,
//                         and a Details box. Starting at "(route default)" uses the .trk start. The Recent and
//                         Open Rails folder lists are merged into the Folder drop-down; the route list became
//                         the Route drop-down. New outputs SelectedStart, SelectedTime, SelectedSeason, SelectedWeather.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-15 23:38 UTC  "Heading to" replaced by "Location": the route's stations, platforms and sidings from the
//                         track database (.tdb). A chosen location is where the camera starts; otherwise the
//                         Starting at place (first path starting there) or the .trk default.
//   2026-12-16 01:45 UTC  Location list read by the shared RouteLocations.TrackItems (also used by the Position window).
//   2026-12-16 06:16 UTC  Third place drop-down "Marker": markers from the .mkr and .kml files in the route folder
//                         (RouteMarkers). A chosen marker wins over Location and Starting at.
//   2026-12-17 03:09 UTC  Designer form (user wants to rearrange it in Visual Studio): the controls and layout moved
//                         from BuildLayout() to LaunchForm.Designer.cs (InitializeComponent); the inline event
//                         lambdas became named handlers. Behaviour unchanged.
//   2026-12-17 03:24 UTC  No "Required folders and files" list (user); the check still sets the status line and still
//                         offers to create missing folders.
//   2026-12-17 03:56 UTC  Settings gets the chosen route, for its Saved Locations tab.
//   2026-12-17 05:02 UTC  Starting at and Location merged into one Starting at list, as in the Position window (user):
//                         "Path: (route default start)", "Path: " + each path start, then the stations, platforms and
//                         sidings. The last choice is remembered as before (LastLocation, else LastStartAt).

//   2026-12-20 14:07 UTC  User: with no marker, path or location chosen (route default), the editor opens at the last camera
//                         place saved for the route, if there is one.
//   2026-12-20 15:05 UTC  ORE logo in the lower left corner (Resources\ORE_Launcher.png, from ORE_Icon_Transparent_1024x1024.png).
//   2026-12-23 11:36 UTC  New route button (NewRouteForm), and a Read-only tick beside Open Route (user, T1).
//   2026-12-23 12:00 UTC  Markers are read again after Settings (grid origin).
//   2026-12-23 22:36 UTC  User: libraries in a subfolder; program files are looked for there (ProgramFolders).
//   2026-12-24 22:05 UTC  The build number is in the window bar (BuildInfo).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 20:38 UTC  The log says what the launcher found: window shown, content folder, what is missing, routes, errors that were
//                         passed over before (testers' logs ended at "Launcher: opening").
//   2026-12-28 06:36  User: Shape viewer button (ORE-ShapeViewer.exe).
//   2026-12-28 16:00 UTC  User: only folders a route can't do without are asked for and keep Open Route off; others are named in the status line.
//   2026-12-28 21:59 UTC  Open Route asks when another ORE has the route (RouteLockQuestion).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Path = System.IO.Path;
using MenuPath = ORTS.Menu.Path;
using ORTS.Menu;
using ORTS.Settings;
using Orts.Formats.Msts;

namespace ORE
{
    /// <summary>
    /// ORE launch page, laid out like the Open Rails menu (Menu.exe):
    ///  Content folder / Folder  -> Route -> Starting at (path starts + locations) -> Marker -> Time, Season, Weather -> Open Route.
    /// The content folder is checked for the required folders (ContentFolder),
    /// with an offer to create missing ones.
    /// </summary>
    public partial class LaunchForm : Form
    {
        /// <summary>The validated parent content folder chosen by the user.</summary>
        public string SelectedContentFolder { get; private set; }

        /// <summary>The route chosen by the user (Open Rails' own Route object).</summary>
        public Route SelectedRoute { get; private set; }

        /// <summary>Where the camera starts: first node of the chosen path, or the .trk default (HasStart = false).</summary>
        public OreStartLocation SelectedStart { get; private set; }

        /// <summary>Start time of day.</summary>
        public TimeSpan SelectedTime { get; private set; } = new TimeSpan(12, 0, 0);

        public SeasonType SelectedSeason { get; private set; } = SeasonType.Summer;

        public WeatherType SelectedWeather { get; private set; } = WeatherType.Clear;

        /// <summary>T1: open the route without writing to it, this time only.</summary>
        public bool SelectedReadOnly { get; private set; }

        /// <summary>A path start in the Starting at list ("Path: ..."); Start null = the route default start.</summary>
        sealed class PathStartItem
        {
            public string Start;
            public override string ToString() => "Path: " + (Start ?? "(route default start)");
        }
        const string NoMarker = "(none)";

        /// <summary>Markers read from each route's .mkr / .kml files, by route folder.</summary>
        readonly Dictionary<string, List<RouteLocation>> MarkerCache = new Dictionary<string, List<RouteLocation>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A station, platform or siding from the track database.</summary>
        sealed class LocationItem
        {
            public string Text;
            public int TileX, TileZ;
            public float X, Y, Z;
            public override string ToString() => Text;
        }

        /// <summary>Locations read from each route's .tdb, by route folder.</summary>
        readonly Dictionary<string, List<LocationItem>> LocationCache = new Dictionary<string, List<LocationItem>>(StringComparer.OrdinalIgnoreCase);

        readonly OreSettings Settings;
        readonly string[] Options;

        // The controls are declared and laid out in LaunchForm.Designer.cs.

        List<Folder> OrtsFolders = new List<Folder>();
        List<MenuPath> Paths = new List<MenuPath>();
        string LoadedRoutesFolder;
        string LastPromptedFolder;
        bool Updating;

        public LaunchForm(string[] options)
        {
            Options = options ?? new string[0];
            Settings = new OreSettings();
            InitializeComponent();
            if (!DesignMode)
            {
                Text = BuildInfo.Title("ORE - Other Route Editor");
                Icon = Icon.ExtractAssociatedIcon(System.Environment.ProcessPath);
                try
                {
                    var logo = Path.Combine(ProgramFolders.Libraries, "Resources", "ORE_Launcher.png");
                    if (File.Exists(logo))
                        using (var stream = new MemoryStream(File.ReadAllBytes(logo)))
                            LogoBox.Image = Image.FromStream(stream);
                }
                catch (Exception) { }
            }
            LoadOrtsFolders();
            LoadFolderCombo();
            LoadEnvironment();
            Shown += (s, e) => OreLog.Step("Launcher: window shown");

            var last = Settings.LastContentFolder;
            if (!string.IsNullOrEmpty(last))
                FolderTextBox.Text = last;
            else
                UpdateFolderState();
        }

        #region Control events (wired in LaunchForm.Designer.cs)

        void FolderTextBox_TextChanged(object sender, EventArgs e) => UpdateFolderState();

        /// <summary>Marker changed.</summary>
        void PlaceCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!Updating)
                ShowDetails();
        }

        void SettingsButton_Click(object sender, EventArgs e) => ShowSettings();

        /// <summary>Its own program: the launcher stays, and the viewer stays when a route is opened.</summary>
        void ShapeViewerButton_Click(object sender, EventArgs e)
        {
            var problem = ShapeViewerProgram.Start(FolderTextBox.Text.Trim(), (RouteCombo.SelectedItem as Route)?.Path);
            OreLog.Step("Launcher: shape viewer " + (problem ?? "started"));
            if (problem != null) MessageBox.Show(this, "The shape viewer did not start:\n" + problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void OpenButton_Click(object sender, EventArgs e) => OpenSelectedRoute();

        #endregion

        #region Folder

        /// <summary>Read the content folders already configured in Open Rails (read only).</summary>
        void LoadOrtsFolders()
        {
            try
            {
                var folderSettings = new FolderSettings(Options);
                OrtsFolders = folderSettings.Folders
                    .Select(f => new Folder(f.Key, f.Value))
                    .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                OreLog.Step("Launcher: " + OrtsFolders.Count + " content folder(s) from Open Rails");
            }
            catch (Exception error)
            {
                OreLog.Step("Launcher: Open Rails' folder list not read: " + error.Message);
                OrtsFolders = new List<Folder>();
            }
        }

        /// <summary>Folder drop-down: the folders set up in Open Rails, then recently used folders.</summary>
        void LoadFolderCombo()
        {
            Updating = true;
            FolderCombo.Items.Clear();
            FolderCombo.Items.Add("(choose a folder, or browse above)");
            foreach (var folder in OrtsFolders)
                FolderCombo.Items.Add(new FolderItem("Open Rails: " + folder.Name + "  -  " + folder.Path, folder.Path));
            foreach (var recent in Settings.RecentContentFolders)
                if (!OrtsFolders.Any(f => SamePath(f.Path, recent)))
                    FolderCombo.Items.Add(new FolderItem("Recent: " + recent, recent));
            FolderCombo.SelectedIndex = FindFolderIndex(FolderTextBox?.Text);
            Updating = false;
        }

        int FindFolderIndex(string path)
        {
            for (var i = 1; i < FolderCombo.Items.Count; i++)
                if (FolderCombo.Items[i] is FolderItem item && SamePath(item.Path, path))
                    return i;
            return 0;
        }

        void FolderCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Updating)
                return;
            if (FolderCombo.SelectedItem is FolderItem item)
            {
                FolderTextBox.Text = item.Path;
                PromptCreateMissing(item.Path);
            }
        }

        void BrowseButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose folder containing 'Global' and 'Routes'";
                dialog.UseDescriptionForTitle = true;
                dialog.ShowNewFolderButton = false;
                if (Directory.Exists(FolderTextBox.Text))
                    dialog.SelectedPath = FolderTextBox.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    FolderTextBox.Text = dialog.SelectedPath;
                    PromptCreateMissing(dialog.SelectedPath);
                }
            }
        }

        void FolderTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true; // Enter here confirms the path; it must not press Open Route.
            LastPromptedFolder = null;
            PromptCreateMissing(FolderTextBox.Text.Trim());
        }

        /// <summary>
        /// When the chosen content folder exists but required subfolders are missing, offer to create them.
        /// Required files (Global\tsection.dat) cannot be created by ORE, so they are only reported.
        /// </summary>
        void PromptCreateMissing(string path)
        {
            path = (path ?? "").Trim();
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                return;
            if (SamePath(path, LastPromptedFolder))
                return;
            LastPromptedFolder = path;

            var checks = ContentFolder.Check(path);
            var missingFolders = checks.Where(c => !c.Exists && !c.IsFile).Select(c => c.RelativePath).ToList();
            var missingFiles = checks.Where(c => !c.Exists && c.IsFile).Select(c => c.RelativePath).ToList();
            if (missingFolders.Count == 0 && missingFiles.Count == 0)
                return;

            var fileNote = missingFiles.Count == 0 ? "" :
                "\n\nThese required files are also missing and cannot be created by ORE:\n    " +
                string.Join("\n    ", missingFiles) +
                "\nCopy them from an existing Open Rails or MSTS content folder.";

            if (missingFolders.Count == 0)
            {
                MessageBox.Show(this, "The content folder is missing required files." + fileNote, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var answer = MessageBox.Show(this,
                "These required folders are missing from\n" + path + "\n\n    " + string.Join("\n    ", missingFolders) +
                "\n\nCreate them now?" + fileNote,
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
                return;

            var failures = ContentFolder.CreateMissingFolders(path);
            if (failures.Count > 0)
                MessageBox.Show(this, "Some folders could not be created:\n\n" + string.Join("\n", failures), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

            LoadedRoutesFolder = null; // Routes may have just been created; reload the list.
            UpdateFolderState();
        }

        string lastState;

        /// <summary>The state of the chosen folder in the log, once for each change.</summary>
        void LogState(string path, List<ContentFolder.ContentCheck> checks)
        {
            var missing = checks.Where(c => !c.Exists).Select(c => c.RelativePath).ToList();
            var usual = ContentFolder.MissingUsual(path);
            var state = string.IsNullOrWhiteSpace(path) ? "no content folder chosen"
                : !Directory.Exists(path) ? "content folder " + path + " does not exist"
                : "content folder " + path + ", " + RouteCombo.Items.Count + " route(s), " + (missing.Count == 0 ? "nothing missing" : "missing: " + string.Join(", ", missing) + " (Open Route stays off)")
                    + (usual.Count == 0 ? "" : "; not there, not needed to open a route: " + string.Join(", ", usual));
            if (state == lastState) return;
            lastState = state;
            OreLog.Step("Launcher: " + state);
        }

        /// <summary>Re-check the required folders and files and, when the Routes folder is present, reload the routes.</summary>
        void UpdateFolderState()
        {
            var path = FolderTextBox.Text.Trim();

            Updating = true;
            FolderCombo.SelectedIndex = FindFolderIndex(path);
            Updating = false;

            // Required folders and files (the list on the form was removed; the status line and the prompt remain).
            var checks = ContentFolder.Check(path);

            var routesFolder = Directory.Exists(path) ? Path.Combine(path, "Routes") : null;
            if (routesFolder != null && Directory.Exists(routesFolder))
            {
                if (!SamePath(routesFolder, LoadedRoutesFolder))
                    LoadRoutes(path, routesFolder);
            }
            else
            {
                RouteCombo.Items.Clear();
                LoadedRoutesFolder = null;
                ShowPaths();
            }

            var missing = checks.Count(c => !c.Exists);
            if (string.IsNullOrWhiteSpace(path))
                StatusLabel.Text = "Choose a content folder.";
            else if (!Directory.Exists(path))
                StatusLabel.Text = "That folder does not exist.";
            else if (missing > 0)
                StatusLabel.Text = missing == 1 ? "1 required folder or file is missing." : $"{missing} required folders or files are missing.";
            else
                StatusLabel.Text = RouteCombo.Items.Count == 1 ? "Content folder OK. 1 route found." : $"Content folder OK. {RouteCombo.Items.Count} routes found.";
            var usual = missing == 0 ? ContentFolder.MissingUsual(path) : new List<string>();
            if (usual.Count > 0) StatusLabel.Text += " No " + string.Join(", ", usual) + " folder.";

            LogState(path, checks);
            UpdateOpenButton();
        }

        #endregion

        #region Route

        /// <summary>
        /// Read the routes with Open Rails' own loader (ORTS.Menu.Route.GetRoutes), which looks in every
        /// subfolder of Routes and reads the route name from its .trk file.
        /// </summary>
        void LoadRoutes(string contentFolder, string routesFolder)
        {
            var previous = (RouteCombo.SelectedItem as Route)?.Path ?? Settings.LastRoutePath;

            Cursor = Cursors.WaitCursor;
            Updating = true;
            RouteCombo.BeginUpdate();
            RouteCombo.Items.Clear();
            try
            {
                var routes = Route.GetRoutes(new Folder(Path.GetFileName(NormalizePath(contentFolder)), contentFolder))
                    .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
                foreach (var route in routes)
                    RouteCombo.Items.Add(route); // Route.ToString() is its name from the .trk
                LoadedRoutesFolder = routesFolder;

                var index = 0;
                for (var i = 0; i < RouteCombo.Items.Count; i++)
                    if (SamePath(((Route)RouteCombo.Items[i]).Path, previous))
                        index = i;
                if (RouteCombo.Items.Count > 0)
                    RouteCombo.SelectedIndex = index;
            }
            catch (Exception error)
            {
                LoadedRoutesFolder = null;
                OreLog.Write("Launcher: routes not read: " + error);
                MessageBox.Show(this, "Could not read the routes:\n\n" + error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                RouteCombo.EndUpdate();
                Updating = false;
                Cursor = Cursors.Default;
            }

            LoadPaths();

            // A folder that passes the check goes to the top of the Recent list.
            if (LoadedRoutesFolder != null && ContentFolder.IsValid(contentFolder))
                RememberRecentFolder(contentFolder);
        }

        void RouteCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Updating)
                return;
            LoadPaths();
            UpdateOpenButton();
        }

        void RememberRecentFolder(string folder)
        {
            try
            {
                Settings.AddRecentContentFolder(folder);
                LoadFolderCombo();
            }
            catch (Exception)
            {
                // Not being able to write ORE.ini must not stop the launcher.
            }
        }

        #endregion

        #region Starting at / Heading to

        /// <summary>Read the selected route's paths with Open Rails' ORTS.Menu.Path.GetPaths (player and AI paths).</summary>
        void LoadPaths()
        {
            Paths = new List<MenuPath>();
            if (RouteCombo.SelectedItem is Route route)
            {
                Cursor = Cursors.WaitCursor;
                try
                {
                    Paths = MenuPath.GetPaths(route, true).Where(p => p != null).ToList();
                }
                catch (Exception error)
                {
                    OreLog.Step("Launcher: paths of " + route.Path + " not read: " + error.Message);
                    Paths = new List<MenuPath>();
                }
                finally
                {
                    Cursor = Cursors.Default;
                }
            }
            ShowPaths();
        }

        /// <summary>
        /// Starting at: "Path: (route default start)", "Path: " + each distinct path start (Menu.exe's list), then the
        /// route's stations, platforms and sidings from its track database (.tdb). Stations are placed at their first platform.
        /// </summary>
        void ShowPaths()
        {
            Updating = true;
            StartAtCombo.Items.Clear();
            StartAtCombo.Items.Add(new PathStartItem());
            foreach (var place in Paths.Select(p => p.Start).Distinct().OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase))
                StartAtCombo.Items.Add(new PathStartItem { Start = place });
            if (RouteCombo.SelectedItem is Route route)
                foreach (var location in GetLocations(route))
                    StartAtCombo.Items.Add(location);

            // The last choice: a location if one was chosen, else a path start.
            var index = 0;
            for (var i = 1; i < StartAtCombo.Items.Count; i++)
            {
                var item = StartAtCombo.Items[i];
                if (!string.IsNullOrEmpty(Settings.LastLocation) && item is LocationItem location && location.Text == Settings.LastLocation)
                {
                    index = i;
                    break;
                }
                if (string.IsNullOrEmpty(Settings.LastLocation) && !string.IsNullOrEmpty(Settings.LastStartAt) && item is PathStartItem start && start.Start == Settings.LastStartAt)
                {
                    index = i;
                    break;
                }
            }
            StartAtCombo.SelectedIndex = index;
            StartAtCombo.Enabled = RouteCombo.SelectedItem != null;
            Updating = false;
            ShowMarkers();
        }

        void StartAtCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!Updating)
                ShowDetails();
        }

        /// <summary>The first path that starts at the chosen "Path:" place, or null for the route default or a location.</summary>
        MenuPath StartPath
        {
            get
            {
                if (!(StartAtCombo.SelectedItem is PathStartItem item) || item.Start == null)
                    return null;
                return Paths.Where(p => p.Start == item.Start).OrderBy(p => p.End, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault();
            }
        }

        /// <summary>The station, platform or siding chosen in the Starting at list, or null for a path start.</summary>
        LocationItem StartLocation => StartAtCombo.SelectedItem as LocationItem;

        /// <summary>Count of stations, platforms and sidings in the Starting at list.</summary>
        int LocationCount => StartAtCombo.Items.OfType<LocationItem>().Count();

        void ShowMarkers()
        {
            Updating = true;

            // Marker: places from the .mkr / .kml files in the route's own folder.
            MarkerCombo.Items.Clear();
            MarkerCombo.Items.Add(NoMarker);
            if (RouteCombo.SelectedItem is Route markerRoute)
            {
                if (!MarkerCache.TryGetValue(markerRoute.Path, out var markers))
                    MarkerCache[markerRoute.Path] = markers = RouteMarkers.Read(markerRoute.Path);
                foreach (var marker in markers)
                    MarkerCombo.Items.Add(marker);
            }
            var markerIndex = 0;
            for (var i = 1; i < MarkerCombo.Items.Count; i++)
                if (MarkerCombo.Items[i].ToString() == Settings.LastMarker)
                    markerIndex = i;
            MarkerCombo.SelectedIndex = markerIndex;
            MarkerCombo.Enabled = MarkerCombo.Items.Count > 1;
            Updating = false;
            ShowDetails();
        }

        List<LocationItem> GetLocations(Route route)
        {
            if (LocationCache.TryGetValue(route.Path, out var cached))
                return cached;
            Cursor = Cursors.WaitCursor;
            try
            {
                var list = RouteLocations.TrackItems(route.Path)
                    .Select(l => new LocationItem { Text = l.Text, TileX = l.Start.TileX, TileZ = l.Start.TileZ, X = l.Start.X, Y = l.Start.Y, Z = l.Start.Z })
                    .ToList();
                LocationCache[route.Path] = list;
                return list;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        #endregion

        #region Time / Season / Weather

        void LoadEnvironment()
        {
            foreach (var hour in Enumerable.Range(0, 24))
                TimeCombo.Items.Add(string.Format(CultureInfo.InvariantCulture, "{0}:00", hour));
            TimeCombo.Text = Settings.LastTime;

            SeasonCombo.Items.AddRange(new object[] { SeasonType.Spring, SeasonType.Summer, SeasonType.Autumn, SeasonType.Winter });
            WeatherCombo.Items.AddRange(new object[] { WeatherType.Clear, WeatherType.Snow, WeatherType.Rain });
            SeasonCombo.SelectedItem = Enum.IsDefined(typeof(SeasonType), Settings.LastSeason) ? (SeasonType)Settings.LastSeason : SeasonType.Summer;
            WeatherCombo.SelectedItem = Enum.IsDefined(typeof(WeatherType), Settings.LastWeather) ? (WeatherType)Settings.LastWeather : WeatherType.Clear;
        }

        static bool TryParseTime(string text, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            var parts = (text ?? "").Trim().Split(':');
            if (parts.Length < 1 || parts.Length > 3)
                return false;
            var numbers = new int[3];
            for (var i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i]))
                    return false;
            if (numbers[0] < 0 || numbers[0] > 23 || numbers[1] < 0 || numbers[1] > 59 || numbers[2] < 0 || numbers[2] > 59)
                return false;
            time = new TimeSpan(numbers[0], numbers[1], numbers[2]);
            return true;
        }

        #endregion

        #region Details

        /// <summary>Route and start details, as in Menu.exe's details panel.</summary>
        void ShowDetails()
        {
            var text = new StringBuilder();
            if (RouteCombo.SelectedItem is Route route)
            {
                text.AppendLine("Route: " + route.Name);
                if (!string.IsNullOrEmpty(route.RouteID))
                    text.AppendLine("Route ID: " + route.RouteID);
                text.AppendLine("Folder: " + route.Path);
                text.AppendLine("Paths: " + Paths.Count);
                text.AppendLine();
                if (!string.IsNullOrEmpty(route.Description))
                {
                    text.AppendLine(route.Description.Replace("\n", Environment.NewLine));
                    text.AppendLine();
                }

                var path = StartPath;
                if (MarkerCombo.SelectedItem is RouteLocation marker)
                {
                    text.AppendLine("Marker: " + marker.Text);
                    text.AppendLine($"Start: tile {marker.Start.TileX}, {marker.Start.TileZ}  x {marker.Start.X:0.0}  z {marker.Start.Z:0.0}  (height from the terrain)");
                }
                else if (StartLocation is LocationItem location)
                {
                    text.AppendLine("Location: " + location.Text);
                    text.AppendLine($"Start: tile {location.TileX}, {location.TileZ}  x {location.X:0.0}  z {location.Z:0.0}");
                }
                else if (path != null)
                {
                    text.AppendLine("Starting at: " + path.Start + "  (path " + path.Name + ", " + Path.GetFileName(path.FilePath) + ")");
                    var start = OreStartLocation.FromPath(path.FilePath, path.Start);
                    text.AppendLine(start.HasStart
                        ? $"Start: tile {start.TileX}, {start.TileZ}  x {start.X:0.0}  z {start.Z:0.0}" + (start.HasHeading ? $"  heading {start.HeadingDeg:0}°" : "")
                        : "Start: the path has no readable first node, so the route default start (.trk) is used.");
                }
                else
                {
                    text.AppendLine("Starting at: route default start (RouteStart in the .trk file).");
                    if (Paths.Count == 0)
                        text.AppendLine("This route has no paths.");
                }
                text.AppendLine("Locations (stations, platforms, sidings): " + LocationCount);
                text.AppendLine("Markers (.mkr / .kml in the route folder): " + (MarkerCombo.Items.Count - 1));
            }
            DetailsBox.Text = text.ToString();
        }

        #endregion

        #region Open

        void ShowSettings()
        {
            using (var form = new SettingsForm(EditorSettings.Current, (RouteCombo.SelectedItem as Route)?.Path))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    MarkerCache.Clear();   // the grid origin is a setting
                    LoadFolderCombo(); // the Recent list length is a setting
                }
            }
        }

        void UpdateOpenButton()
        {
            OpenButton.Enabled = ContentFolder.IsValid(FolderTextBox.Text.Trim()) && RouteCombo.SelectedItem is Route;
            NewRouteButton.Enabled = ContentFolder.IsValid(FolderTextBox.Text.Trim());
        }

        /// <summary>New route: made from the files of a route on the list, then chosen here.</summary>
        void NewRouteButton_Click(object sender, EventArgs e)
        {
            var folder = FolderTextBox.Text.Trim();
            var routesFolder = Path.Combine(folder, "Routes");
            using (var form = new NewRouteForm(routesFolder, RouteCombo.Items.OfType<Route>().Select(r => (r.Name, r.Path)), (RouteCombo.SelectedItem as Route)?.Path))
            {
                if (form.ShowDialog(this) != DialogResult.OK || form.Created == null) return;
                LoadRoutes(folder, routesFolder);
                for (var i = 0; i < RouteCombo.Items.Count; i++)
                    if (RouteCombo.Items[i] is Route route && SamePath(route.Path, form.Created)) RouteCombo.SelectedIndex = i;
                UpdateFolderState();
            }
        }

        void OpenSelectedRoute()
        {
            var folder = FolderTextBox.Text.Trim();
            if (!ContentFolder.IsValid(folder) || !(RouteCombo.SelectedItem is Route route))
                return;

            if (!TryParseTime(TimeCombo.Text, out var time))
            {
                MessageBox.Show(this, "The time must look like 12:00.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                TimeCombo.Focus();
                return;
            }

            if (!RouteLockQuestion.Open(this, route.Path, ReadOnlyBox.Checked)) return;

            var path = StartPath;
            var location = StartLocation;
            SelectedContentFolder = folder;
            SelectedRoute = route;
            var chosenMarker = MarkerCombo.SelectedItem as RouteLocation;
            SelectedStart = chosenMarker != null ? chosenMarker.Start
                : location != null
                ? new OreStartLocation { HasStart = true, TileX = location.TileX, TileZ = location.TileZ, X = location.X, Y = location.Y, Z = location.Z }
                : path != null ? OreStartLocation.FromPath(path.FilePath, path.Start)
                : OreStartLocation.LastCamera(route.Path) ?? OreStartLocation.RouteDefault();
            SelectedTime = time;
            SelectedReadOnly = ReadOnlyBox.Checked;
            SelectedSeason = SeasonCombo.SelectedItem is SeasonType season ? season : SeasonType.Summer;
            SelectedWeather = WeatherCombo.SelectedItem is WeatherType weather ? weather : WeatherType.Clear;

            try
            {
                Settings.LastContentFolder = SelectedContentFolder;
                Settings.LastRoutePath = SelectedRoute.Path;
                Settings.LastStartAt = path != null ? path.Start : "";
                Settings.LastPathFile = path != null ? path.FilePath : "";
                Settings.LastLocation = location != null ? location.Text : "";
                Settings.LastMarker = chosenMarker != null ? chosenMarker.Text : "";
                Settings.LastTime = TimeCombo.Text.Trim();
                Settings.LastSeason = (int)SelectedSeason;
                Settings.LastWeather = (int)SelectedWeather;
                Settings.AddRecentContentFolder(SelectedContentFolder);
            }
            catch (Exception)
            {
                // Not being able to remember the choice must not stop the route opening.
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        #endregion

        static string NormalizePath(string path)
        {
            return (path ?? "").Trim().TrimEnd('\\', '/');
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Folder drop-down entry: a folder set up in Open Rails, or a recently used one.</summary>
        sealed class FolderItem
        {
            public readonly string Text;
            public readonly string Path;
            public FolderItem(string text, string path) { Text = text; Path = path; }
            public override string ToString() => Text;
        }
    }
}
