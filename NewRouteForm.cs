// ORE - Other Route Editor
// File: NewRouteForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:36 UTC  Created (user 2026-12-23: Create new route). Opened by the launcher's New route button.
//   2026-12-23 11:41 UTC  Map... picks the place on a world map (MapPickForm; user 2026-12-23).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Formats;
using ORE.Geo;

namespace ORE
{
    /// <summary>Name, place and template of a new route.</summary>
    public sealed class NewRouteForm : Form
    {
        sealed class RouteItem
        {
            public string Name, Path;
            public override string ToString() => Name;
        }

        readonly string RoutesFolder;
        readonly TableLayoutPanel Grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(12, 12) };
        readonly TextBox NameBox = new TextBox { Width = 340 }, FolderBox = new TextBox { Width = 200 }, PlaceBox = new TextBox { Width = 262 };
        readonly Button MapButton = new Button { Text = "Map...", Width = 72, Margin = new Padding(6, 2, 0, 0) };
        readonly TextBox DescriptionBox = new TextBox { Width = 340, Height = 54, Multiline = true, ScrollBars = ScrollBars.Vertical };
        readonly Label PlaceNote = new Label { AutoSize = true, MaximumSize = new Size(340, 0), ForeColor = SystemColors.GrayText };
        readonly ComboBox TemplateBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, MaxDropDownItems = 20 };
        readonly ComboBox TextureBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, MaxDropDownItems = 20 };
        readonly ComboBox TilesBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly ComboBox UnitsBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly UnitBox GroundBox = new UnitBox { Minimum = -500, Maximum = 6000, DecimalPlaces = 1, Increment = 10, Width = 90 };
        readonly CheckBox EverythingBox = new CheckBox { AutoSize = true, Text = "Also copy all its shapes, textures, sounds and the whole object list" };
        readonly Label Status = new Label { AutoSize = true, MaximumSize = new Size(480, 0), MinimumSize = new Size(0, 34) };
        readonly Button CreateButton = new Button { Text = "Create", AutoSize = true }, CancelButton_ = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        bool FolderTyped, Filling, Working;
        string TemplateProblem;
        OreStartLocation Place;

        /// <summary>The new route's folder.</summary>
        public string Created { get; private set; }

        public NewRouteForm(string routesFolder, IEnumerable<(string Name, string Path)> routes, string template)
        {
            RoutesFolder = routesFolder;
            Units.Refresh();
            GridOrigin.Use(null); // new routes follow Open Rails' grid
            Text = "ORE - new route";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);
            Controls.Add(Grid);

            Row("Route name", NameBox);
            Row("Folder in Routes", FolderBox);
            Row("Description", DescriptionBox);
            var placeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            placeRow.Controls.Add(PlaceBox); placeRow.Controls.Add(MapButton);
            Row("Starts at", placeRow);
            Row("", PlaceNote);
            Row("Template route", TemplateBox);
            Row("", new Label { AutoSize = true, MaximumSize = new Size(340, 0), ForeColor = SystemColors.GrayText,
                Text = "Signals, environments, track sounds, speed posts and the shapes they use are copied from this route. It is not changed." });
            Row("", EverythingBox);
            Row("Ground texture", TextureBox);
            Row("Ground height (m)", GroundBox);
            Row("Terrain", TilesBox);
            Row("Mile posts and speeds", UnitsBox);
            Grid.Controls.Add(Status); Grid.SetColumnSpan(Status, 2);
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
            buttons.Controls.Add(CreateButton); buttons.Controls.Add(CancelButton_);
            Grid.Controls.Add(buttons); Grid.SetColumnSpan(buttons, 2);
            AcceptButton = CreateButton; CancelButton = CancelButton_;

            var tips = new ToolTip();
            tips.SetToolTip(PlaceBox, "Latitude longitude (36.0123 -106.0456), or tile x z (tile -12308 14105)");
            tips.SetToolTip(MapButton, "World map (OpenStreetMap, with OpenRailwayMap's railway lines): zoom in and click the place");
            tips.SetToolTip(EverythingBox, "Can take several GB. Objects can also be brought over later with File > Import objects from another route");
            tips.SetToolTip(TilesBox, "More tiles can be made later: right-click > Create terrain tile. Heights come from the Height tab");

            TilesBox.Items.AddRange(new object[] { "1 tile (2 km)", "3 x 3 tiles", "5 x 5 tiles" });
            TilesBox.SelectedIndex = 0;
            UnitsBox.Items.AddRange(new object[] { "Miles and mph", "Kilometres and km/h" });
            UnitsBox.SelectedIndex = Units.Imperial ? 0 : 1;
            foreach (var (name, path) in routes) TemplateBox.Items.Add(new RouteItem { Name = name, Path = path });

            NameBox.TextChanged += (s, e) =>
            {
                if (!FolderTyped) { Filling = true; FolderBox.Text = NewRoute.FolderName(NameBox.Text); Filling = false; }
                Check();
            };
            FolderBox.TextChanged += (s, e) => { if (!Filling) FolderTyped = FolderBox.Text.Length > 0; Check(); };
            MapButton.Click += (s, e) => PickPlace();
            PlaceBox.TextChanged += (s, e) => { ReadPlace(); Check(); };
            TemplateBox.SelectedIndexChanged += (s, e) => { ReadTemplate(); Check(); };
            CreateButton.Click += (s, e) => Create();
            FormClosing += (s, e) => { if (Working) e.Cancel = true; };

            var chosen = TemplateBox.Items.Cast<RouteItem>().ToList().FindIndex(r => string.Equals(r.Path, template, StringComparison.OrdinalIgnoreCase));
            if (TemplateBox.Items.Count > 0) TemplateBox.SelectedIndex = Math.Max(0, chosen);
            ReadPlace();
            Check();
        }

        void Row(string label, Control control)
        {
            Grid.Controls.Add(UnitBox.Follow(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4) }));
            Grid.Controls.Add(control);
        }

        void ReadPlace()
        {
            Place = null;
            if (PlaceBox.Text.Trim().Length == 0) { PlaceNote.Text = "Latitude longitude, or tile x z, or pick it on the map"; return; }
            Place = RouteMarkers.ParseCoordinates(PlaceBox.Text, out var problem);
            if (Place == null) { PlaceNote.Text = problem; return; }
            var at = MstsGeo.ToLatLon(Place.TileX, Place.TileZ, Place.X, Place.Z);
            PlaceNote.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Tile {0} {1}, latitude {2:0.0000}, longitude {3:0.0000}", Place.TileX, Place.TileZ, at.Lat, at.Lon);
        }

        void PickPlace()
        {
            var now = Place == null ? (LatLon?)null : MstsGeo.ToLatLon(Place.TileX, Place.TileZ, Place.X, Place.Z);
            using (var map = new MapPickForm(now, TilesBox.SelectedIndex * 2 + 1))
                if (map.ShowDialog(this) == DialogResult.OK && map.Place is LatLon p)
                    PlaceBox.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.000000} {1:0.000000}", p.Lat, p.Lon);
        }

        void ReadTemplate()
        {
            TextureBox.Items.Clear();
            TemplateProblem = null;
            if (!(TemplateBox.SelectedItem is RouteItem route)) return;
            try
            {
                TemplateProblem = NewRoute.TemplateProblem(route.Path);
                TextureBox.Items.AddRange(NewRoute.GroundTextures(route.Path).ToArray<object>());
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException) { TemplateProblem = route.Name + ": " + error.Message; }
            if (TextureBox.Items.Count > 0) TextureBox.SelectedIndex = 0;
        }

        NewRouteOptions Options() => new NewRouteOptions
        {
            RoutesFolder = RoutesFolder, Name = NameBox.Text.Trim(), Folder = FolderBox.Text.Trim(), Description = DescriptionBox.Text, Template = (TemplateBox.SelectedItem as RouteItem)?.Path,
            CopyEverything = EverythingBox.Checked, TileX = Place?.TileX ?? 0, TileZ = Place?.TileZ ?? 0, X = Place?.X ?? 0, Z = Place?.Z ?? 0, Ground = (float)GroundBox.Value,
            Tiles = TilesBox.SelectedIndex * 2 + 1, GroundTexture = TextureBox.SelectedItem as string, Kilometres = UnitsBox.SelectedIndex == 1,
        };

        void Check()
        {
            if (Working) return;
            var problem = NameBox.Text.Trim().Length == 0 ? "Give the route a name." : Place == null ? "Give the place where the route starts." : TemplateBox.SelectedItem == null ? "ORE needs one route in this content folder to take the support files from."
                : TemplateProblem ?? NewRoute.Problem(Options());
            Status.Text = problem ?? "Makes Routes\\" + FolderBox.Text.Trim() + ".";
            CreateButton.Enabled = problem == null;
        }

        async void Create()
        {
            var options = Options();
            var notes = new List<string>();
            Working = true;
            foreach (Control c in Grid.Controls) if (c != Status) c.Enabled = false;
            Status.Text = "Working...";
            Exception failure = null;
            var progress = new Progress<string>(text => { if (Working) Status.Text = text; });
            string made = null;
            try { made = await Task.Run(() => NewRoute.Create(options, notes, ((IProgress<string>)progress).Report)); }
            catch (Exception error) { failure = error; }
            Working = false;
            foreach (var note in notes) OreLog.Step("New route: " + note);
            if (failure != null)
            {
                OreLog.Write("New route: " + failure);
                foreach (Control c in Grid.Controls) c.Enabled = true;
                Check();
                MessageBox.Show(this, "The route was not made: " + failure.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            OreLog.Step("New route: " + made);
            Created = made;
            MessageBox.Show(this, options.Name + " is ready in Routes\\" + options.Folder + ".\r\n\r\n" + string.Join("\r\n\r\n", notes)
                + "\r\n\r\ngraphic.ace and load.ace are plain pictures you can replace. More about the route: Route > Properties, after opening it.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
        }
    }
}
