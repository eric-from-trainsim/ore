// ORE - Other Route Editor
// File: Viewport/TerrainPanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:48 UTC  Created (P5 terrain, build step 3). The Terrain pane (dock system: left, right or floating,
//                         terrainDockSide): terrain mode on / off, the six tools (1-6), brush size / intensity / falloff /
//                         mode / set-height target / Keep 8 m heights / track lock, Samples set and flatten, Paint (TERRTEX
//                         list, picked texture, rotate / mirror / tiling / error bias for the patch under the pointer),
//                         Materials (library list, add a material, imagery = id 0), Holes (apply, drop marks, restore all
//                         on the tile), Water (level for the tile under the pointer), and cut and fill values with Plan (F),
//                         Terrain to track (Shift+F) and Apply.
//   2026-12-21 17:45 UTC  P8: Paint group gains Restore imagery (the tile's map imagery back on the patch under the pointer).
//   2026-12-22 17:48 UTC  Materials: brush type (Solid / Airbrush) and Paint along selected.
//   2026-12-22 18:48 UTC  User: a picture of the chosen texture (Paint) and material (Materials); Browse... and Add from file... take a texture
//                         from any folder and copy it into TERRTEX. Key names from the key map (Y / Alt+Y).
//   2026-12-22 20:04 UTC  Samples: smooth and raise; Paint: block copy, random turns, texture for the route; Water: four corners, sloping river.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).
//   2026-12-23 17:05 UTC  User: a tab per tool instead of buttons, Paint is called Patch, Materials has Browse... with the picture above the list, and
//                         a large button shows whether the brush is on (key B). Cut and fill is on the Height tab.
//   2026-12-23 19:00 UTC  Buttons and the brush bar follow a change of the key map.
//   2026-12-26 01:05 UTC  User: Y does no preview; the two buttons here still do and are called Preview (no key).
//   2026-12-26 03:32 UTC  User: Water tab, buttons that turn water on or off for the whole tile.
//   2026-12-27 14:55 UTC  User: Patch and Materials as on the Objects tab: the picture, the texture's details and the buttons to the right of the list, which
//                         //                         uses the width of the pane. A material's texture is in the tip of its row.
//   2026-12-29 03:36 UTC  User: Materials has a tick for the eraser and a brush shape, round or square.
//   2026-12-29 18:18 UTC  User: Materials has a choice for the stroke, freehand or a line between two clicks.
//   2026-12-29 19:47 UTC  User: Materials has a button that captures the ground inside the brush as a material.
//   2026-12-31 14:11 UTC  User: Ballast below rail takes negative values (ground above the rail). Preset 1 to 3 for cut and fill, and for the brush:
//                         a click uses the preset, Ctrl + click saves the values shown to it (TerrainPresets).
//   2026-12-31 14:17 UTC  User: the preset buttons keep their size; a name that is too long is cut off.
//   2026-12-31 14:31 UTC  User: Materials, Paint along selected: match the heading or orientation, rotation and size of the texture.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORE.Terrain;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class TerrainPanel : UserControl
    {
        readonly ObjectSelection Selection;
        readonly CheckBox ModeBox, LockBox, Keep8Box, EraserBox, MatchBox;
        readonly ToolTabControl Tabs;
        readonly FlowLayoutPanel[] Bodies = new FlowLayoutPanel[6];
        readonly GroupBox BrushGroup;
        readonly NumericUpDown SizeBox, IntensityBox, TargetBox, SampleHeightBox, TilingBox, BiasBox, WaterBox;
        readonly NumericUpDown FormationBox, ReachBox, BallastBox, TurnBox, ScaleBox;
        readonly ComboBox FalloffBox, PaintBrushBox, PaintShapeBox, StrokeBox, ModeCombo, CutBox, FillBox;
        readonly ListBox TextureList, MaterialList;
        readonly Label PickedLabel, StatusLabel;
        readonly TexturePreview PaintPreview, MaterialPreview;
        static string browseFolder;
        /// <summary>Puts the names from the settings on the preset buttons.</summary>
        Action namePresets;
        bool filling;

        static readonly string[] Slopes = { "0.25", "0.5", "0.75", "1", "1.25", "1.5", "1.75", "2" };

        public TerrainPanel(ObjectSelection selection)
        {
            Selection = selection;
            Dock = DockStyle.Fill;
            Font = new Font("Segoe UI", 9f);

            // User: one tab per tool. Showing a tab only chooses the tool; the brush is turned on with B or the button above.
            Tabs = new ToolTabControl { Dock = DockStyle.Fill, Multiline = true };
            var names = new[] { "1 Height", "2 Samples", "3 Patch", "4 Materials", "5 Holes", "6 Water" };
            for (var i = 0; i < 6; i++)
            {
                var page = new TabPage(names[i]) { AutoScroll = true, UseVisualStyleBackColor = true };
                Bodies[i] = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(4) };
                page.Controls.Add(Bodies[i]);
                Tabs.TabPages.Add(page);
            }
            Tabs.SelectedIndexChanged += (s, e) =>
            {
                if (Tabs.SelectedIndex < 0) return;
                var kind = (TerrainToolKind)Tabs.SelectedIndex;
                BrushGoesTo(kind);
                if (filling) return;
                TerrainSession.Tool = kind;
                TerrainSession.NotifyChanged();
            };
            Controls.Add(Tabs);

            ModeBox = new CheckBox { Appearance = Appearance.Button, Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.Flat };
            ModeBox.CheckedChanged += (s, e) =>
            {
                if (filling || ModeBox.Checked == TerrainSession.Active) return;
                var editor = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
                if (editor != null) editor.ToggleBrush();
                else { TerrainSession.Active = ModeBox.Checked; TerrainSession.NotifyChanged(); }
            };
            new ToolTip().SetToolTip(ModeBox, "On: clicks and drags in the 3D view use the tool on the tab, and the pointer is a brush. Off: clicks select objects");
            Controls.Add(ModeBox);

            TableLayoutPanel Table(string title, TerrainToolKind kind, out GroupBox box)
            {
                box = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Width = 330, Padding = new Padding(6) };
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
                t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                box.Controls.Add(t);
                Bodies[(int)kind].Controls.Add(box);
                return t;
            }
            void Row(TableLayoutPanel t, string caption, Control c)
            {
                t.RowCount++;
                if (caption == null) { t.Controls.Add(c, 0, t.RowCount - 1); t.SetColumnSpan(c, 2); return; }
                t.Controls.Add(UnitBox.Follow(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }), 0, t.RowCount - 1);
                t.Controls.Add(c, 1, t.RowCount - 1);
            }
            NumericUpDown Num(decimal min, decimal max, decimal step, int decimals, decimal value) =>
                new NumericUpDown { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals, Value = Math.Max(min, Math.Min(max, value)), Width = 90 };
            // Lengths: metric inside, feet on screen when chosen.
            NumericUpDown Len(decimal min, decimal max, decimal step, int decimals, decimal value) =>
                new UnitBox { Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals, Value = Math.Max(min, Math.Min(max, value)), Width = 90 };
            Button Btn(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 2, 4, 2) };
                new ToolTip().SetToolTip(b, tip);
                b.Click += (s, e) => { try { click(); } catch (Exception ex) { Status(ex.Message); } };
                return b;
            }
            // User: the list with the picture, the details and the buttons to the right of it, as wide as the pane.
            Control Beside(TerrainToolKind kind, ListBox list, TexturePreview preview, params Button[] buttons)
            {
                const int Gap = 6;
                var all = new Panel { Margin = new Padding(0, 2, 0, 2) };
                all.Controls.Add(list); all.Controls.Add(preview); all.Controls.AddRange(buttons);
                var body = Bodies[(int)kind];
                void Arrange()
                {
                    // The page may show its scroll bar at any time: room for it is always left.
                    var width = Math.Max(210, body.Parent.Width - SystemInformation.VerticalScrollBarWidth - 30);
                    var side = Math.Max(76, Math.Min(ShapeThumbnails.Height + 2, width * 2 / 5));
                    var y = preview.Arrange(width - side, side);
                    foreach (var b in buttons)
                    {
                        b.AutoSize = false;
                        b.AutoEllipsis = true;
                        b.SetBounds(width - side, y, side, TextRenderer.MeasureText("X", b.Font).Height + 11);
                        y = b.Bottom + 3;
                    }
                    list.SetBounds(0, 0, width - side - Gap, y - 3);
                    all.Size = new Size(width, y - 2);
                }
                body.Parent.SizeChanged += (s, e) => Arrange();
                all.FontChanged += (s, e) => Arrange();
                Arrange();
                // A row that is cut off can be read in its tip.
                var tip = new ToolTip();
                var shown = -1;
                list.MouseMove += (s, e) =>
                {
                    var i = list.IndexFromPoint(e.Location);
                    if (i == shown) return;
                    shown = i;
                    tip.SetToolTip(list, i < 0 || i >= list.Items.Count ? null : list.Items[i] is MaterialItem m ? m.Tip : list.Items[i].ToString());
                };
                return all;
            }
            FlowLayoutPanel Buttons(params Button[] buttons) { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(310, 0) }; f.Controls.AddRange(buttons); return f; }

            // User: a click uses the preset, Ctrl + click saves the values shown to it.
            FlowLayoutPanel Presets(Func<int, string> name, Func<string> current, Func<int, string> saved, Action<int> use, Action<int> save)
            {
                var buttons = new Button[TerrainPresets.Count];
                var tip = new ToolTip { AutoPopDelay = 15000 };
                // One size for all, whatever their names are; a name that does not fit is cut off.
                var size = new Size(Math.Max(75, TextRenderer.MeasureText("Preset 1", Font).Width + 14), TextRenderer.MeasureText("X", Font).Height + 11);
                string Caption(int n)
                {
                    bool Fits(string t) => TextRenderer.MeasureText(t, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width <= size.Width - 10;
                    var text = name(n);
                    if (Fits(text)) return text;
                    while (text.Length > 1 && !Fits(text + "...")) text = text.Substring(0, text.Length - 1);
                    return text.TrimEnd() + "...";
                }
                for (var i = 0; i < buttons.Length; i++)
                {
                    var n = i + 1;
                    var b = buttons[i] = new Button { Text = Caption(n), Size = size, UseMnemonic = false, Margin = new Padding(0, 2, 4, 2) };
                    namePresets += () => b.Text = Caption(n);
                    b.MouseEnter += (s, e) => tip.SetToolTip(b, name(n) + "\n" + Units.Say("Click: use " + saved(n) + ".") + "\nCtrl + click: save the values shown now to this preset.\nValues and names can be changed in Settings > Presets.");
                    b.Click += (s, e) =>
                    {
                        try
                        {
                            var keep = (ModifierKeys & Keys.Control) != 0;
                            if (keep) save(n);
                            else { use(n); Reload(); }
                            Status(name(n) + (keep ? " saved: " : " in use: ") + current() + ".");
                        }
                        catch (Exception ex) { Status(ex.Message); }
                    };
                }
                var row = Buttons(buttons);
                row.MinimumSize = new Size(245, 0);   // the three side by side, also where the rows above are narrower
                return row;
            }

            // Brush (all brush tools).
            var brush = Table("Brush", TerrainToolKind.Height, out BrushGroup);
            SizeBox = Len(1, 500, 1, 1, 20); SizeBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.Brush.Radius = (float)SizeBox.Value; };
            Row(brush, "Size (radius, m)  [ ]", SizeBox);
            IntensityBox = Num(0.01m, 50, 0.1m, 2, 0.5m); IntensityBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.Brush.Intensity = (float)IntensityBox.Value; };
            Row(brush, "Intensity  Shift+[ ]", IntensityBox);
            FalloffBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            FalloffBox.Items.AddRange(new object[] { "Smooth", "Linear", "Flat" });
            FalloffBox.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.Brush.Falloff = (BrushFalloff)FalloffBox.SelectedIndex; };
            Row(brush, "Falloff", FalloffBox);
            Row(brush, null, Presets(TerrainPresets.BrushName, () => TerrainPresets.Describe(TerrainSession.Brush), n => TerrainPresets.Describe(TerrainPresets.Brush(n)), TerrainPresets.UseBrush, TerrainPresets.SaveBrush));

            var height = Table("Height", TerrainToolKind.Height, out _);
            ModeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            ModeCombo.Items.AddRange(new object[] { "Raise (Shift lowers)", "Lower", "Raise to limit", "Set height", "Flatten", "Smooth" });
            ModeCombo.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.Brush.Mode = (BrushMode)ModeCombo.SelectedIndex; };
            Row(height, "Mode", ModeCombo);
            TargetBox = Len(-1000, 9000, 0.1m, 2, 0); TargetBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.Brush.Target = (float)TargetBox.Value; };
            Row(height, "Set height (m, Alt+click picks)", TargetBox);
            Keep8Box = new CheckBox { Text = "Keep 8 m heights (finer grids)", AutoSize = true };
            Keep8Box.CheckedChanged += (s, e) => { if (!filling) TerrainSession.Brush.Keep8mHeights = Keep8Box.Checked; };
            Row(height, null, Keep8Box);
            LockBox = new CheckBox { Text = "Track lock (ground under track stays)", AutoSize = true };
            LockBox.CheckedChanged += (s, e) => { if (!filling) TerrainSession.TrackLock = LockBox.Checked; };
            Row(height, null, LockBox);

            var samples = Table("Samples", TerrainToolKind.Samples, out _);
            Row(samples, null, new Label { Text = "Click a sample or drag a rectangle; Shift adds.", AutoSize = true, ForeColor = SystemColors.GrayText });
            SampleHeightBox = Len(-1000, 9000, 0.1m, 2, 0);
            Row(samples, "Height (m)", SampleHeightBox);
            Row(samples, null, Buttons(
                Btn("Set selected", "Give the selected samples this height (one undo step)", () => Selection.TerrainSetSamples((float)SampleHeightBox.Value)),
                Btn("Flatten selected", "Give the selected samples their average height", () => Selection.TerrainSetSamples(null)),
                Btn("Smooth selected", "Each selected sample gets the mean of itself and its neighbours", () => Selection.TerrainSmoothSamples()),
                Btn("Raise by height", "Add the height above to every selected sample (a negative height lowers them)", () => Selection.TerrainRaiseSamples((float)SampleHeightBox.Value))));

            var paint = Table("Patch textures", TerrainToolKind.Patch, out _);
            PickedLabel = new Label { AutoSize = true, MaximumSize = new Size(300, 0) };
            Row(paint, null, PickedLabel);
            PaintPreview = new TexturePreview(this);
            TextureList = new ListBox { IntegralHeight = false };
            TextureList.SelectedIndexChanged += (s, e) =>
            {
                if (filling || TextureList.SelectedItem == null) return;
                TerrainSession.PutTexture = TextureList.SelectedItem.ToString();
                TerrainSession.NotifyChanged();
            };
            Row(paint, null, Beside(TerrainToolKind.Patch, TextureList, PaintPreview, Btn("Browse...", "Choose a texture in any folder; a copy goes into the route's TERRTEX folder (with its Snow, Spring and Autumn versions)", BrowseTexture)));
            TilingBox = Num(0.1m, 64, 0.5m, 2, 1);
            BiasBox = Num(0, 10, 0.1m, 2, 1);
            Row(paint, "Repeats across patch", TilingBox);
            Row(paint, "Error bias", BiasBox);
            Row(paint, null, Buttons(
                Btn("Rotate 90", "Turn the texture of the patch under the pointer", () => Selection.TerrainPatchOp("rotate texture", (u, t, x, z) => TerrainEdits.Rotate(u, t, x, z))),
                Btn("Mirror X", "Mirror east-west", () => Selection.TerrainPatchOp("mirror texture", (u, t, x, z) => TerrainEdits.Mirror(u, t, x, z, false))),
                Btn("Mirror Y", "Mirror north-south", () => Selection.TerrainPatchOp("mirror texture", (u, t, x, z) => TerrainEdits.Mirror(u, t, x, z, true))),
                Btn("Set tiling", "Repeats of the texture across the patch under the pointer", () => { var k = (float)TilingBox.Value; Selection.TerrainPatchOp("texture tiling", (u, t, x, z) => TerrainEdits.SetTiling(u, t, x, z, k)); }),
                Btn("Set error bias", "Error bias of the patch under the pointer", () => { var k = (float)BiasBox.Value; Selection.TerrainPatchOp("error bias", (u, t, x, z) => TerrainEdits.SetErrorBias(u, t, x, z, k)); }),
                Btn("Restore imagery", "Put the tile's map imagery back on the patch under the pointer", () => Selection.TerrainRestoreImagery())));
            var blockSize = Num(1, 32, 1, 0, 4);
            Row(paint, "Block (patches a side)", blockSize);
            Row(paint, null, Buttons(
                Btn("Copy block", "Copy the textures of a square of patches; the patch under the pointer is its north-west corner", () => Selection.TerrainCopyBlock((int)blockSize.Value)),
                Btn("Paste block", "Paste the copied block; the patch under the pointer becomes its north-west corner", () => Selection.TerrainPasteBlock()),
                Btn("Random turns", "Turn and mirror the patches under the brush at random", () => Selection.TerrainRandomize(false)),
                Btn("Random turns: tile", "Turn and mirror every patch of the tile under the pointer at random", () => Selection.TerrainRandomize(true)),
                Btn("Texture for route...", "Put the texture chosen above on the whole route: instead of the texture under the pointer, or on every patch", TextureForRoute)));

            var mats = Table("Materials (procedural)", TerrainToolKind.Materials, out _);
            MaterialList = new ListBox { IntegralHeight = false };
            MaterialList.SelectedIndexChanged += (s, e) =>
            {
                if (filling || MaterialList.SelectedItem == null) return;
                TerrainSession.Material = (MaterialList.SelectedItem as MaterialItem)?.Uid ?? 0;
                TerrainSession.Eraser = false;
                TerrainSession.NotifyChanged();
            };
            MaterialPreview = new TexturePreview(this);
            var capture = Btn("Capture", "Click this, then click the ground in the 3D view: what the brush covers there becomes a new material to paint with. Map picture, patch texture and paint count, objects and water don't.", Capture);
            EditorKeys.Follow(capture, () => capture.Text = "Capture" + EditorKeys.Hint("PaintCapture"));
            Row(mats, null, Beside(TerrainToolKind.Materials, MaterialList, MaterialPreview,
                Btn("Browse...", "Choose a texture in any folder to paint with the brush; a copy goes into the route's TERRTEX folder (with its Snow, Spring and Autumn versions) and it joins the materials in the list", BrowseMaterial),
                Btn("From Patch", "Make the texture chosen on the Patch tab a material and paint with it", AddMaterial),
                capture));
            EraserBox = new CheckBox { AutoSize = true };
            EditorKeys.Follow(EraserBox, () => EraserBox.Text = "Eraser: take paint off" + EditorKeys.Hint("TerrainEraser"));
            EraserBox.CheckedChanged += (s, e) => { if (filling) return; TerrainSession.Eraser = EraserBox.Checked; TerrainSession.NotifyChanged(); };
            new ToolTip().SetToolTip(EraserBox, "The brush removes painted materials, so the map picture or patch texture under them shows again. Size, type and shape of the brush stay the same.");
            Row(mats, null, EraserBox);
            StrokeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            StrokeBox.Items.AddRange(new object[] { "Freehand", "" });
            EditorKeys.Follow(StrokeBox, () => { var was = filling; filling = true; StrokeBox.Items[1] = "Line, two clicks" + EditorKeys.Hint("PaintLineToggle"); filling = was; });
            StrokeBox.SelectedIndexChanged += (s, e) => { if (filling || StrokeBox.SelectedIndex < 0) return; TerrainSession.PaintLine = StrokeBox.SelectedIndex == 1; TerrainSession.NotifyChanged(); };
            new ToolTip().SetToolTip(StrokeBox, "Line: click where it starts and where it ends, then drag the ends or the middle to adjust it. A click elsewhere paints it. Size, type, shape, material and eraser can be changed until then. Round brush: round ends. Square: ends cut off where you clicked.");
            Row(mats, "Stroke", StrokeBox);
            PaintBrushBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            PaintBrushBox.Items.AddRange(new object[] { "Solid", "Airbrush" });
            PaintBrushBox.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.PaintBrush = (PaintBrushType)PaintBrushBox.SelectedIndex; };
            new ToolTip().SetToolTip(PaintBrushBox, "Solid: full cover to the edge. Airbrush: soft edge, builds up with each pass; Intensity (0 to 1) is the cover per pass at the centre.");
            Row(mats, "Brush type", PaintBrushBox);
            PaintShapeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            PaintShapeBox.Items.AddRange(new object[] { "Round", "Square" });
            PaintShapeBox.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.PaintShape = (PaintBrushShape)PaintShapeBox.SelectedIndex; };
            new ToolTip().SetToolTip(PaintShapeBox, "Square: the sides lie along and across the view, so turn the camera to line up an edge. Hold Ctrl in a stroke to keep it on a straight line.");
            Row(mats, "Brush shape", PaintShapeBox);
            Row(mats, null, new Label { Text = "Shift erases while held; Alt+click picks a material. Ctrl keeps a line, or a stroke of the square brush, along or across the view.", AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = SystemColors.GrayText });
            var along = Table("Paint along selected", TerrainToolKind.Materials, out _);
            MatchBox = new CheckBox { Text = "Match vector heading / shape orientation", AutoSize = true };
            MatchBox.CheckedChanged += (s, e) => { if (!filling) TerrainSession.PaintMatch = MatchBox.Checked; };
            new ToolTip().SetToolTip(MatchBox, "The top of the texture points along the track or road, or the way the shape faces. Off: it points north. On a curve the texture turns in steps.");
            Row(along, null, MatchBox);
            TurnBox = Num(-360, 360, 5, 0, 0);
            TurnBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.PaintTurn = (int)TurnBox.Value; };
            new ToolTip().SetToolTip(TurnBox, "Turns the texture clockwise, on top of the heading when that is matched, else from north");
            Row(along, "Rotation (degrees)", TurnBox);
            ScaleBox = Num(MaterialTurn.MinSize, MaterialTurn.MaxSize, 5, 0, 100);
            var span = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 0, 0), ForeColor = SystemColors.GrayText };
            void ShowSpan() => span.Text = "= " + Units.Length((double)ScaleBox.Value * 1.28, 1) + " wide";
            ScaleBox.ValueChanged += (s, e) => { ShowSpan(); if (!filling) TerrainSession.PaintSize = (int)ScaleBox.Value; };
            Units.Changed += ShowSpan;
            span.Disposed += (s, e) => Units.Changed -= ShowSpan;
            ShowSpan();
            new ToolTip().SetToolTip(ScaleBox, "How large the texture lies on the ground: 100 % = once over a terrain patch (128 m, 420 ft), smaller = finer and repeated more often");
            var scaleRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            scaleRow.Controls.AddRange(new Control[] { ScaleBox, span });
            Row(along, "Texture size (%)", scaleRow);
            Row(along, null, Buttons(Btn("Paint along selected", "One pass along every selected object (right-click the ground for the nearest track or road vector)", () => Selection.PaintAlongSelected())));

            var holes = Table("Holes", TerrainToolKind.Holes, out _);
            Row(holes, null, new Label { Text = "Click marks the corner nearest the pointer (orange: will hide, green: will come back). Shift+click restores a hidden corner.", AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = SystemColors.GrayText });
            Row(holes, null, Buttons(
                Btn("Apply (Enter)", "Cut / restore the marked corners (one undo step)", () => Selection.TerrainApply()),
                Btn("Restore all on tile", "Bring back every hidden triangle of the tile under the pointer", () => Selection.TerrainRestoreHoles())));

            var water = Table("Water", TerrainToolKind.Water, out _);
            Row(water, null, new Label { Text = "Brush turns water on for patches, Shift turns it off. Alt+click sets the tile's level from the ground.", AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = SystemColors.GrayText });
            Row(water, null, Buttons(
                Btn("Water on, whole tile", "Every patch of the tile under the pointer (the last place the pointer was in the 3D view)", () => Selection.TerrainTileWater(true)),
                Btn("Water off, whole tile", "Every patch of the tile under the pointer (the last place the pointer was in the 3D view)", () => Selection.TerrainTileWater(false))));
            WaterBox = Len(-1000, 9000, 0.1m, 2, 0);
            Row(water, "Level (m)", WaterBox);
            Row(water, null, Buttons(Btn("Set level on tile", "All four corners of the tile under the pointer", () => Selection.TerrainWaterLevel((float)WaterBox.Value)),
                Btn("Slope from here", "Sloping river, step 1: the water has the level above at the pointer", () => Selection.TerrainSlopeWater((float)WaterBox.Value, false)),
                Btn("Slope to here", "Sloping river, step 2: every tile with water between the two places slopes evenly to the level above at the pointer", () => Selection.TerrainSlopeWater((float)WaterBox.Value, true))));
            var corners = new[] { Len(-1000, 9000, 0.1m, 2, 0), Len(-1000, 9000, 0.1m, 2, 0), Len(-1000, 9000, 0.1m, 2, 0), Len(-1000, 9000, 0.1m, 2, 0) };
            var cornerNames = new[] { "South-west (m)", "South-east (m)", "North-east (m)", "North-west (m)" };
            for (var i = 0; i < 4; i++) Row(water, cornerNames[i], corners[i]);
            Row(water, null, Buttons(
                Btn("Read corners", "The four corner levels of the tile under the pointer", () => { var w = Selection.TerrainWaterCorners(); if (w != null) for (var i = 0; i < 4 && i < w.Length; i++) corners[i].Value = Math.Max(-1000, Math.Min(9000, (decimal)w[i])); }),
                Btn("Set corners", "The four corner levels of the tile under the pointer", () => Selection.TerrainSetWaterCorners((float)corners[0].Value, (float)corners[1].Value, (float)corners[2].Value, (float)corners[3].Value))));

            var cut = Table("Cut and fill to track or object", TerrainToolKind.Height, out _);
            FormationBox = Len(0.5m, 30, 0.5m, 1, 3); FormationBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.CutFill.FormationHalfWidth = (float)FormationBox.Value; };
            Row(cut, "Formation each side (m)", FormationBox);
            CutBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
            FillBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
            foreach (var sl in Slopes) { CutBox.Items.Add(sl + ":1"); FillBox.Items.Add(sl + ":1"); }
            CutBox.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.CutFill.CutSlope = float.Parse(Slopes[CutBox.SelectedIndex], CultureInfo.InvariantCulture); };
            FillBox.SelectedIndexChanged += (s, e) => { if (!filling) TerrainSession.CutFill.FillSlope = float.Parse(Slopes[FillBox.SelectedIndex], CultureInfo.InvariantCulture); };
            Row(cut, "Cut slope (H:V)", CutBox);
            Row(cut, "Fill slope (H:V)", FillBox);
            ReachBox = Len(2, 200, 1, 0, 40); ReachBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.CutFill.Reach = (float)ReachBox.Value; };
            Row(cut, "Reach (m)", ReachBox);
            BallastBox = Len(-(decimal)CutFillSettings.BallastLimit, (decimal)CutFillSettings.BallastLimit, 0.05m, 2, 0.5m); BallastBox.ValueChanged += (s, e) => { if (!filling) TerrainSession.CutFill.Ballast = (float)BallastBox.Value; };
            new ToolTip().SetToolTip(BallastBox, "A negative value puts the ground above the rail.");
            Row(cut, "Ballast below rail (m)", BallastBox);
            Row(cut, null, Presets(TerrainPresets.CutFillName, () => TerrainPresets.Describe(TerrainSession.CutFill), n => TerrainPresets.Describe(TerrainPresets.CutFill(n)), TerrainPresets.UseCutFill, TerrainPresets.SaveCutFill));
            Row(cut, null, Buttons(
                Btn("Preview cut and fill", "Preview cut and fill for the selected track, buildings or platforms", () => Selection.PlanCutFillForSelection(false)),
                Btn("Preview terrain to track", "Preview: only the ground right under the selected track or object", () => Selection.PlanCutFillForSelection(true)),
                Btn("Apply", "Apply the preview (one undo step)", () => Selection.TerrainApply())));

            StatusLabel = new Label { UseMnemonic = false, Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(4, 2, 4, 0), AutoEllipsis = true, ForeColor = SystemColors.GrayText };
            Controls.Add(StatusLabel);
            // A list with the keyboard takes letters as a search; the brush key must not choose another texture.
            foreach (var list in new[] { TextureList, MaterialList })
                list.KeyPress += (s, e) => { if (string.Equals(e.KeyChar.ToString(), EditorKeys.BindingText("BrushToggle"), StringComparison.OrdinalIgnoreCase)) e.Handled = true; };

            TerrainSession.Changed += () => { if (IsHandleCreated) BeginInvoke((Action)Reload); };
            EditorKeys.Follow(this, () =>
            {
                Reload();
            });
        }

        /// <summary>Size, intensity and falloff are shared: the group moves to the tab in front when its tool uses the brush.</summary>
        void BrushGoesTo(TerrainToolKind kind)
        {
            if (kind == TerrainToolKind.Samples || kind == TerrainToolKind.Holes) return;
            var body = Bodies[(int)kind];
            if (BrushGroup.Parent == body) return;
            body.Controls.Add(BrushGroup);
            body.Controls.SetChildIndex(BrushGroup, 0);
        }

        /// <summary>Tabs that leave the arrow keys to the camera.</summary>
        sealed class ToolTabControl : TabControl
        {
            static bool Arrow(Keys key) => (key & Keys.KeyCode) == Keys.Left || (key & Keys.KeyCode) == Keys.Right || (key & Keys.KeyCode) == Keys.Up || (key & Keys.KeyCode) == Keys.Down;
            protected override bool ProcessDialogKey(Keys keyData) => Arrow(keyData) && Focused || base.ProcessDialogKey(keyData);
            protected override void OnKeyDown(KeyEventArgs e) { if (Arrow(e.KeyData)) e.Handled = true; else base.OnKeyDown(e); }
        }

        void Status(string text) => StatusLabel.Text = Units.Say(text);

        sealed class MaterialItem
        {
            public uint Uid; public string Text, Tip;
            public override string ToString() => Text;
        }

        /// <summary>Patch: a texture from any folder becomes the one to put on patches.</summary>
        void BrowseTexture()
        {
            var name = PickTexture(out var said);
            if (name == null) return;
            TerrainSession.PutTexture = name;
            filling = true;
            try { TextureList.SelectedIndex = TextureList.FindStringExact(name); }
            finally { filling = false; }
            TerrainSession.NotifyChanged();
            Reload();
            Status(said);
        }

        /// <summary>Materials: a texture from any folder becomes the material the brush paints. The Patch texture stays as it is.</summary>
        void BrowseMaterial()
        {
            var name = PickTexture(out var said);
            if (name != null) UseAsMaterial(name, said + " ");
        }

        /// <summary>Picks a texture file anywhere; one from outside the route is copied into TERRTEX first. Its name there, or null.</summary>
        string PickTexture(out string said)
        {
            said = null;
            var route = TerrainSession.RoutePath;
            if (route == null) return null;
            var editor = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            DialogResult Ask(Func<DialogResult> show) => editor != null ? editor.AskModal(show) : show();
            var terrtex = TerrainTextures.Folder(route);
            string file;
            using (var dialog = new OpenFileDialog
            {
                Title = "Terrain texture (copied into the route's TERRTEX folder)",
                Filter = "Terrain textures (*.ace;*.dds;*.png)|*.ace;*.dds;*.png",
                InitialDirectory = browseFolder != null && Directory.Exists(browseFolder) ? browseFolder : Directory.Exists(terrtex) ? terrtex : route,
            })
            {
                if (Ask(() => dialog.ShowDialog(FindForm())) != DialogResult.OK) return null;
                file = dialog.FileName;
            }
            browseFolder = Path.GetDirectoryName(file);
            var state = TerrainTextures.Check(route, file, out var name, out var problem);
            if (state == TextureState.Bad) { Status(problem); return null; }
            if (state == TextureState.Clash)
            {
                var original = Path.GetFileName(file);
                var answer = Ask(() => MessageBox.Show(FindForm(), "The route already has another texture named " + original + ".\n\nYes: copy the chosen file as " + name + ".\nNo: use the route's own texture.",
                    "ORE", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question));
                if (answer == DialogResult.Cancel) return null;
                if (answer == DialogResult.No)
                {
                    name = Path.GetFileName(TerrainTextures.FileOf(route, original));
                    state = TextureState.Same;
                }
            }
            if (ORE.Formats.RouteAccess.ReadOnly && (state == TextureState.New || state == TextureState.Clash)) { Status(ORE.Formats.RouteAccess.Message); return null; }
            var made = state == TextureState.New || state == TextureState.Clash ? TerrainTextures.Copy(route, file, name) : null;
            if (made != null)
            {
                filling = true;
                try { TextureList.Items.Clear(); TextureList.Items.AddRange(TerrainTextures.Names(route).ToArray<object>()); }
                finally { filling = false; }
            }
            said = made != null ? "Copied into TERRTEX: " + string.Join(", ", made) + "." : name + " is in the route's TERRTEX folder already.";
            return name;
        }

        /// <summary>View > Object thumbnails changed: show or hide the pictures.</summary>
        public void ThumbnailsChanged() { PaintPreview.Refill(); MaterialPreview.Refill(); }

        /// <summary>Picture of a TERRTEX texture with its name, as in the Objects tab (drawn once, then from the cache).</summary>
        sealed class TexturePreview : Panel
        {
            readonly PictureBox Picture = new PictureBox { Width = ShapeThumbnails.Height, Height = ShapeThumbnails.Height, BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom };
            readonly Label Info = new Label { AutoEllipsis = true };
            string Shown;
            string PictureFile;
            bool Complete;
            readonly Control Owner;   // has a window handle also while this group is hidden

            public TexturePreview(Control owner)
            {
                Owner = owner;
                Controls.Add(Picture);
                Controls.Add(Info);
            }

            /// <summary>Picture on top, three lines about it below; returns where the next control goes.</summary>
            public int Arrange(int x, int side)
            {
                var lines = TextRenderer.MeasureText("X", Info.Font).Height * 3 + 2;
                Picture.SetBounds(0, 0, side, side);
                Info.SetBounds(0, side + 3, side, lines);
                SetBounds(x, 0, side, side + 3 + lines);
                return Bottom + 3;
            }

            /// <summary>name = file name in TERRTEX, null = nothing to show.</summary>
            public void ShowTexture(string name)
            {
                if (Complete && string.Equals(name, Shown, StringComparison.OrdinalIgnoreCase)) return;
                Shown = name;
                Refill();
            }

            public void Refill()
            {
                var any = !string.IsNullOrEmpty(Shown);
                Complete = true;
                SetPicture(null);
                // The frame stays, so that the list never jumps.
                if (!any) { Picture.Visible = true; Info.Text = ""; return; }
                var file = PictureFile = TerrainTextures.FileOf(TerrainSession.RoutePath, Shown);
                var picture = file != null && EditorSettings.Current.GetBool("previewThumbnails", true);
                Picture.Visible = picture;
                Info.Text = Shown + (file == null ? "\nnot found in TERRTEX" : "\n" + (new FileInfo(file).Length + 1023) / 1024 + " KB");
                if (!picture) return;
                if (ShapeThumbnails.TryGetTextured(file, out var image)) { SetPicture(new Bitmap(image)); return; }
                if (ShapeThumbnails.TexturedFailed(file)) { Info.Text += "\nno picture: the file could not be read"; return; }
                Info.Text += "\ndrawing picture...";
                Complete = false;
                ShapeThumbnails.RequestTexture(file, () =>
                {
                    try { if (Owner.IsHandleCreated) Owner.BeginInvoke((Action)(() => { if (file == PictureFile) Refill(); })); }
                    catch (InvalidOperationException) { }   // the pane was closed meanwhile
                });
            }

            void SetPicture(Bitmap image)
            {
                // The stored picture is wide, a texture is square: only the middle is shown.
                if (image != null && image.Width > image.Height)
                {
                    var wide = image;
                    image = wide.Clone(new Rectangle((wide.Width - wide.Height) / 2, 0, wide.Height, wide.Height), wide.PixelFormat);
                    wide.Dispose();
                }
                var old = Picture.Image;
                Picture.Image = image;
                old?.Dispose();
            }
        }

        /// <summary>G21: the chosen texture on the whole route, instead of the one under the pointer or of all.</summary>
        void TextureForRoute()
        {
            var texture = TerrainSession.PutTexture;
            if (string.IsNullOrEmpty(texture)) { Status("Choose a texture in the list first."); return; }
            var here = Selection.TerrainTextureHere();
            var editor = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            Func<DialogResult> ask = () => MessageBox.Show(FindForm(), "Put " + texture + " on the whole route?\n\n"
                + (here == null ? "" : "Yes: only on patches that now have " + here + " (the patch last pointed at).\n") + (here == null ? "OK: on every patch, map" : "No: on every patch, map") + " imagery included.\n\nThis is one undo step.",
                "ORE", here == null ? MessageBoxButtons.OKCancel : MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, here == null ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button3);
            var answer = editor != null ? editor.AskModal(ask) : ask();
            if (answer == DialogResult.Cancel) return;
            Action work = () => Selection.TerrainReplaceTexture(answer == DialogResult.Yes ? here : null, texture);
            if (editor != null) editor.RunGuarded(work); else work();
        }

        void Capture()
        {
            if (!TerrainSession.Active) Orts.Viewer3D.Processes.GameStateOreEditor.Current?.ToggleBrush();
            Selection.ArmCapture();
        }

        void AddMaterial()
        {
            var texture = !string.IsNullOrEmpty(TerrainSession.PutTexture) ? TerrainSession.PutTexture : TerrainSession.Picked?.Texture;
            if (string.IsNullOrEmpty(texture)) { Status("Choose a texture on the Patch tab first."); return; }
            UseAsMaterial(texture, "");
        }

        /// <summary>The material with this TERRTEX texture, made when there is none yet, becomes the one to paint.</summary>
        void UseAsMaterial(string texture, string said)
        {
            var m = TerrainSession.Materials.ForTexture(texture, out var added);
            TerrainSession.Material = m.Uid;
            TerrainSession.Eraser = false;
            if (added)
            {
                TerrainSession.MaterialsChanged();
                TerrainSession.Edits++;
            }
            TerrainSession.NotifyChanged();
            Reload();
            Status(said + "Material " + m.Name + (added ? " added; Ctrl+S writes terrainmaterials.dat." : " chosen."));
        }

        /// <summary>Fills every control from TerrainSession.</summary>
        public void Reload()
        {
            filling = true;
            try
            {
                namePresets?.Invoke();
                ModeBox.Checked = TerrainSession.Active;
                var key = EditorKeys.BindingText("BrushToggle");
                ModeBox.Text = TerrainSession.Active ? "BRUSH ON - clicks edit the terrain (" + key + " turns it off)" : "Brush off - press " + key + " or click here to use it";
                ModeBox.BackColor = TerrainSession.Active ? Color.FromArgb(255, 214, 90) : SystemColors.Control;
                Tabs.SelectedIndex = (int)TerrainSession.Tool;
                BrushGoesTo(TerrainSession.Tool);
                var b = TerrainSession.Brush;
                SizeBox.Value = Math.Max(SizeBox.Minimum, Math.Min(SizeBox.Maximum, (decimal)b.Radius));
                IntensityBox.Value = Math.Max(IntensityBox.Minimum, Math.Min(IntensityBox.Maximum, (decimal)b.Intensity));
                FalloffBox.SelectedIndex = (int)b.Falloff;
                PaintBrushBox.SelectedIndex = (int)TerrainSession.PaintBrush;
                PaintShapeBox.SelectedIndex = (int)TerrainSession.PaintShape;
                StrokeBox.SelectedIndex = TerrainSession.PaintLine ? 1 : 0;
                EraserBox.Checked = TerrainSession.Eraser;
                MatchBox.Checked = TerrainSession.PaintMatch;
                TurnBox.Value = Math.Max(TurnBox.Minimum, Math.Min(TurnBox.Maximum, TerrainSession.PaintTurn));
                ScaleBox.Value = Math.Max(ScaleBox.Minimum, Math.Min(ScaleBox.Maximum, TerrainSession.PaintSize));
                ModeCombo.SelectedIndex = (int)b.Mode;
                TargetBox.Value = Math.Max(TargetBox.Minimum, Math.Min(TargetBox.Maximum, (decimal)b.Target));
                Keep8Box.Checked = b.Keep8mHeights;
                LockBox.Checked = TerrainSession.TrackLock;
                var c = TerrainSession.CutFill;
                FormationBox.Value = Math.Max(FormationBox.Minimum, Math.Min(FormationBox.Maximum, (decimal)c.FormationHalfWidth));
                CutBox.SelectedIndex = Math.Max(0, Array.FindIndex(Slopes, x => Math.Abs(float.Parse(x, CultureInfo.InvariantCulture) - c.CutSlope) < 0.01f));
                FillBox.SelectedIndex = Math.Max(0, Array.FindIndex(Slopes, x => Math.Abs(float.Parse(x, CultureInfo.InvariantCulture) - c.FillSlope) < 0.01f));
                ReachBox.Value = Math.Max(ReachBox.Minimum, Math.Min(ReachBox.Maximum, (decimal)c.Reach));
                BallastBox.Value = Math.Max(BallastBox.Minimum, Math.Min(BallastBox.Maximum, (decimal)c.Ballast));
                PickedLabel.Text = !string.IsNullOrEmpty(TerrainSession.PutTexture) ? "Puts: " + TerrainSession.PutTexture
                    : TerrainSession.Picked != null ? "Puts (picked): " + TerrainSession.Picked.Texture : "Alt+click a patch or choose a texture below.";
                if (TextureList.Items.Count == 0 && TerrainSession.RoutePath != null)
                    TextureList.Items.AddRange(TerrainTextures.Names(TerrainSession.RoutePath).ToArray<object>());
                if (string.IsNullOrEmpty(TerrainSession.PutTexture)) TextureList.ClearSelected();
                PaintPreview.ShowTexture(!string.IsNullOrEmpty(TerrainSession.PutTexture) ? TerrainSession.PutTexture : TerrainSession.Picked?.Texture);
                MaterialPreview.ShowTexture(TerrainSession.Material == 0 ? null : TerrainSession.Materials?.Find(TerrainSession.Material)?.Texture);
                MaterialList.Items.Clear();
                MaterialList.Items.Add(new MaterialItem { Uid = 0, Text = "Imagery (id 0)", Tip = "Imagery / patch texture (id 0): brings back what is under the materials" });
                foreach (var m in TerrainSession.Materials?.Materials ?? new List<ORE.Terrain.TerrainMaterial>())
                {
                    // The turned copies Paint along makes would fill the list; one that was picked on the ground is shown.
                    if (MaterialTurn.IsCopy(m) && m.Uid != TerrainSession.Material) continue;
                    MaterialList.Items.Add(new MaterialItem { Uid = m.Uid, Text = m.Name, Tip = m.Name + "  (" + m.Texture + ")" });
                }
                for (var i = 0; i < MaterialList.Items.Count; i++)
                    if (((MaterialItem)MaterialList.Items[i]).Uid == TerrainSession.Material) MaterialList.SelectedIndex = i;
                Status(TerrainSession.Active ? "Brush on: " + TerrainSession.Tool + ". Ctrl+S saves, Ctrl+Z undoes a stroke." : "Clicks select objects. " + EditorKeys.BindingText("CutFillToTrack") + " cuts and fills to the selected track at once.");
            }
            finally { filling = false; }
        }
    }
}
