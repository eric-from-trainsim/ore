// ORE - Other Route Editor
// File: Viewport/ToolIconBar.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 14:30 UTC  Created. User: a bar at the top shows what the pointer is attached to (brush, select, place), icons of 30 pixels
//                         instead of text; a click on an icon changes to that tool. Open, Save, Undo, Redo and a gear for Settings.
//   2026-12-27 14:37 UTC  User: greyscale icons, no colors. The tool in use is light on dark, what can't be used now is faint.
//   2026-12-29 18:18 UTC  User: an icon for the paint line tool, beside the material brush.
//
// PointerTools.Now follows the order in which the 3D view gives the mouse to the tools (ObjectSelection.HandlePlaceInput).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>What a left click in the 3D view does.</summary>
    public enum PointerTool { Select, Place, AutoPlace, Rotate, Height, Samples, Patch, Materials, Holes, Water, PaintLine, Spike, Consist }

    /// <summary>The icons that do something at once.</summary>
    public enum BarCommand { Open, Save, Undo, Redo, Settings }

    public static class PointerTools
    {
        /// <summary>The tool that gets the clicks now.</summary>
        public static PointerTool Now
        {
            get
            {
                if (ConsistTool.PlaceArmed) return PointerTool.Consist;
                if (TerrainSession.Active && TerrainSession.Store != null) return TerrainSession.Tool == TerrainToolKind.Materials && TerrainSession.PaintLine ? PointerTool.PaintLine : Brush(TerrainSession.Tool);
                if (SpikeTool.Running && !SpikeTool.Paused) return PointerTool.Spike;
                switch (PlaceTool.Mode)
                {
                    case ToolMode.Place: return PointerTool.Place;
                    case ToolMode.AutoPlace: return PointerTool.AutoPlace;
                    case ToolMode.RotateDrag: return PointerTool.Rotate;
                    default: return PointerTool.Select;
                }
            }
        }

        public static PointerTool Brush(TerrainToolKind tool) => PointerTool.Height + (int)tool;
        /// <summary>The terrain tool of a brush icon, or null.</summary>
        public static TerrainToolKind? Terrain(PointerTool tool) => tool >= PointerTool.Height && tool <= PointerTool.Water ? (TerrainToolKind)(tool - PointerTool.Height) : (TerrainToolKind?)null;

        /// <summary>The tip of an icon, with the key mapped now.</summary>
        public static string Tip(PointerTool tool)
        {
            var brush = tool >= PointerTool.Height && tool <= PointerTool.PaintLine ? "\nBrush on / off" + EditorKeys.Hint("BrushToggle") : "";
            switch (tool)
            {
                case PointerTool.Select: return "Select and move objects" + EditorKeys.Hint("EditorSelect");
                case PointerTool.Place: return "Place the entry chosen on the Objects tab, once" + EditorKeys.Hint("EditorPlace") + "\nKeep placing" + EditorKeys.Hint("PlaceRepeat");
                case PointerTool.AutoPlace: return "Auto-place the chosen entry along a track or road";
                case PointerTool.Rotate: return "Drag left or right to turn the selection" + EditorKeys.Hint("RotateDragToggle");
                case PointerTool.Height: return "Terrain brush: height" + EditorKeys.Hint("TerrainToolHeight") + brush;
                case PointerTool.Samples: return "Terrain: drag single height samples" + EditorKeys.Hint("TerrainToolSamples") + brush;
                case PointerTool.Patch: return "Terrain: put a texture on a patch" + EditorKeys.Hint("TerrainToolPaint") + brush;
                case PointerTool.Materials: return "Terrain brush: paint a material" + EditorKeys.Hint("TerrainToolMaterials") + brush;
                case PointerTool.PaintLine: return "Terrain: paint a line between two clicks" + EditorKeys.Hint("PaintLineToggle") + brush;
                case PointerTool.Holes: return "Terrain: holes" + EditorKeys.Hint("TerrainToolHoles") + brush;
                case PointerTool.Water: return "Terrain: water" + EditorKeys.Hint("TerrainToolWater") + brush;
                case PointerTool.Spike: return "Spike path: click spikes for track, road or a row of objects";
                default: return "Consist on track: click a track to place it";
            }
        }
    }

    /// <summary>The icon bar under the menu; the lit icon is the tool in use. All calls on the UI (render) thread.</summary>
    public sealed class ToolIconBar : IDisposable
    {
        /// <summary>Height of the bar at normal screen scaling, for panes that open beside it.</summary>
        public const int HeightAt96 = 38;

        readonly ToolStrip Strip;
        readonly Dictionary<PointerTool, ToolStripButton> Buttons = new Dictionary<PointerTool, ToolStripButton>();
        readonly Dictionary<BarCommand, ToolStripButton> Commands = new Dictionary<BarCommand, ToolStripButton>();
        readonly Func<int> UnsavedCount;
        PointerTool? Lit;
        long NextLook;

        public ToolIconBar(Form gameForm, Action<PointerTool> choose, Action<BarCommand> run, Func<int> unsavedCount)
        {
            UnsavedCount = unsavedCount;
            var side = (int)Math.Round(30 * gameForm.DeviceDpi / 96.0);
            // A tool strip never takes the keyboard focus, so the 3D view keeps its keys.
            Strip = new ToolStrip
            {
                Name = "OreToolIcons", Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, ImageScalingSize = new Size(side, side), ShowItemToolTips = true,
                Padding = new Padding(4, 1, 4, 1), Renderer = new Look(),
            };
            void Command(BarCommand command, bool right = false)
            {
                var button = new ToolStripButton(ToolIcons.Draw(command, side)) { Name = command.ToString(), DisplayStyle = ToolStripItemDisplayStyle.Image, AccessibleName = command.ToString(), Margin = new Padding(1), Alignment = right ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left };
                button.Click += (s, e) => { run(command); NextLook = 0; };
                Commands.Add(command, button);
                Strip.Items.Add(button);
            }
            Command(BarCommand.Open); Command(BarCommand.Save);
            Strip.Items.Add(new ToolStripSeparator());
            Command(BarCommand.Undo); Command(BarCommand.Redo);
            Strip.Items.Add(new ToolStripSeparator());
            foreach (var tool in Order)
            {
                if (tool == PointerTool.Height || tool == PointerTool.Spike) Strip.Items.Add(new ToolStripSeparator());
                var button = new ToolStripButton(ToolIcons.Draw(tool, side)) { Name = tool.ToString(), DisplayStyle = ToolStripItemDisplayStyle.Image, AccessibleName = tool.ToString(), Margin = new Padding(1) };
                button.Click += (s, e) => { choose(tool); Update(); EditorLayout.TakeFocusBack(); };
                Buttons.Add(tool, button);
                Strip.Items.Add(button);
            }
            Command(BarCommand.Settings, true);
            EditorKeys.Follow(Strip, () =>
            {
                foreach (var b in Buttons) b.Value.ToolTipText = PointerTools.Tip(b.Key);
                Commands[BarCommand.Open].ToolTipText = "Open another route (back to the launcher)";
                Commands[BarCommand.Settings].ToolTipText = "Settings";
                NextLook = 0;
            });
            gameForm.Controls.Add(Strip);
            // Docking goes from the last control to the first: before the menu bar in the list is under it on the screen.
            gameForm.Controls.SetChildIndex(Strip, 0);
            EditorLayout.KeepViewLast();
            Update();
        }

        /// <summary>The tools from left to right: the line beside the material brush.</summary>
        static readonly PointerTool[] Order =
        {
            PointerTool.Select, PointerTool.Place, PointerTool.AutoPlace, PointerTool.Rotate, PointerTool.Height, PointerTool.Samples, PointerTool.Patch, PointerTool.Materials, PointerTool.PaintLine,
            PointerTool.Holes, PointerTool.Water, PointerTool.Spike, PointerTool.Consist,
        };

        public bool Visible { get => Strip.Visible; set => Strip.Visible = value; }

        /// <summary>Every frame: light the icon of the tool in use.</summary>
        public void Update()
        {
            if (Strip.IsDisposed) return;
            if (Environment.TickCount64 >= NextLook) LookAtCommands();
            var now = PointerTools.Now;
            if (now == Lit) return;
            if (Lit.HasValue) Buttons[Lit.Value].Checked = false;
            Buttons[now].Checked = true;
            Lit = now;
        }

        /// <summary>Grey what there is nothing to do for; the tips say what Undo and Redo would do.</summary>
        void LookAtCommands()
        {
            NextLook = Environment.TickCount64 + 300;
            void Set(BarCommand command, bool on, string tip)
            {
                var button = Commands[command];
                if (button.Enabled != on) button.Enabled = on;
                if (button.ToolTipText != tip) button.ToolTipText = tip;
            }
            var unsaved = UnsavedCount();
            Set(BarCommand.Save, unsaved > 0, "Save" + EditorKeys.Hint("EditSave") + (unsaved > 0 ? ": " + unsaved + (unsaved == 1 ? " unsaved change" : " unsaved changes") : ": nothing to save"));
            Set(BarCommand.Undo, Orts.Viewer3D.EditHistory.CanUndo, ("Undo " + Orts.Viewer3D.EditHistory.UndoDescription).TrimEnd() + EditorKeys.Hint("EditUndo"));
            Set(BarCommand.Redo, Orts.Viewer3D.EditHistory.CanRedo, ("Redo " + Orts.Viewer3D.EditHistory.RedoDescription).TrimEnd() + EditorKeys.Hint("EditRedo"));
        }

        public void Dispose() => Strip.Dispose();

        /// <summary>No colors: the tool in use is light on dark, the icon under the pointer has a grey frame, a disabled one is faint.</summary>
        sealed class Look : ToolStripSystemRenderer
        {
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var button = (ToolStripButton)e.Item;
                if (!button.Checked && !button.Selected) return;
                var area = new Rectangle(0, 0, button.Width - 1, button.Height - 1);
                using (var fill = new SolidBrush(button.Checked ? Color.FromArgb(64, 64, 64) : Color.FromArgb(218, 218, 218))) e.Graphics.FillRectangle(fill, area);
                using (var edge = new Pen(button.Checked ? Color.FromArgb(24, 24, 24) : Color.FromArgb(150, 150, 150))) e.Graphics.DrawRectangle(edge, area);
            }

            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
            {
                var lit = e.Item is ToolStripButton button && button.Checked;
                using (var how = new ImageAttributes())
                {
                    // Lit: black and white change places. Disabled: a quarter as strong.
                    float s = lit ? -1 : 1, add = lit ? 1 : 0;
                    how.SetColorMatrix(new ColorMatrix(new[]
                    {
                        new[] { s, 0, 0, 0, 0 }, new[] { 0, s, 0, 0, 0 }, new[] { 0, 0, s, 0, 0 }, new[] { 0, 0, 0, e.Item.Enabled ? 1f : 0.25f, 0 }, new[] { add, add, add, 0, 1 },
                    }));
                    e.Graphics.DrawImage(e.Image, e.ImageRectangle, 0, 0, e.Image.Width, e.Image.Height, GraphicsUnit.Pixel, how);
                }
            }
        }
    }

    /// <summary>The icons, drawn here so that they are sharp at any screen scaling.</summary>
    public static class ToolIcons
    {
        static readonly Color Ink = Grey(40), Grass = Grey(165), Earth = Grey(110), Sky = Grey(95), Paint = Grey(75);
        static Color Grey(int level) => Color.FromArgb(level, level, level);

        public static Bitmap Draw(PointerTool tool, int side) => Draw((Enum)tool, side);
        public static Bitmap Draw(BarCommand command, int side) => Draw((Enum)command, side);

        static Bitmap Draw(Enum icon, int side)
        {
            var bitmap = new Bitmap(side, side);
            using (var g = Graphics.FromImage(bitmap))
            using (var ink = new Pen(Ink, 1.6f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(side / 30f, side / 30f);
                void Fill(Color color, params float[] xy) { using (var b = new SolidBrush(color)) g.FillPolygon(b, Points(xy)); }
                void Shape(Color color, params float[] xy) { Fill(color, xy); g.DrawPolygon(ink, Points(xy)); }
                void Line(Color color, float width, params float[] xy) { using (var p = new Pen(color, width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(p, Points(xy)); }
                void Disc(Color color, float x, float y, float r, bool edge = false) { using (var b = new SolidBrush(color)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r); if (edge) g.DrawEllipse(ink, x - r, y - r, 2 * r, 2 * r); }
                void Box(float x, float y, float s)
                {
                    Shape(Grey(232), x, y - s, x + s, y - s / 2, x, y, x - s, y - s / 2);
                    Shape(Grey(178), x - s, y - s / 2, x, y, x, y + s, x - s, y + s / 2);
                    Shape(Grey(118), x + s, y - s / 2, x, y, x, y + s, x + s, y + s / 2);
                }
                void Turn(bool back)
                {
                    // Undo: an arrow that turns back to the left; Redo is its mirror image.
                    float X(float x) => back ? x : 30 - x;
                    using (var p = new Pen(Sky, 3.6f) { EndCap = LineCap.Round }) g.DrawBezier(p, X(9), 11, X(20), 8, X(27), 14, X(21), 24.5f);
                    Fill(Sky, X(11.5f), 3.5f, X(11.5f), 18.5f, X(2.5f), 11);
                }
                switch (icon)
                {
                    case BarCommand.Open:
                        Shape(Grey(150), 3, 24, 3, 6.5f, 11, 6.5f, 13.5f, 9.5f, 24, 9.5f, 24, 24);
                        Shape(Grey(225), 3, 24, 8, 13.5f, 28, 13.5f, 24, 24);
                        break;
                    case BarCommand.Save:
                        Shape(Sky, 4, 4, 22.5f, 4, 26, 7.5f, 26, 26, 4, 26);
                        Fill(Color.White, 9, 4.8f, 20, 4.8f, 20, 11.5f, 9, 11.5f); Fill(Ink, 16, 6, 18.4f, 6, 18.4f, 10.2f, 16, 10.2f);
                        Fill(Color.White, 8, 16, 22, 16, 22, 25.2f, 8, 25.2f); Line(Color.Gray, 1.2f, 10, 19, 20, 19); Line(Color.Gray, 1.2f, 10, 22, 20, 22);
                        break;
                    case BarCommand.Undo: Turn(true); break;
                    case BarCommand.Redo: Turn(false); break;
                    case BarCommand.Settings:
                    {
                        var teeth = new List<float>();
                        for (var i = 0; i < 8; i++)
                            foreach (var (turn, far) in new[] { (-0.27, 8.8), (-0.18, 12.6), (0.18, 12.6), (0.27, 8.8) })
                            {
                                var angle = i * Math.PI / 4 + turn;
                                teeth.Add((float)(15 + far * Math.Cos(angle))); teeth.Add((float)(15 + far * Math.Sin(angle)));
                            }
                        Shape(Grey(150), teeth.ToArray());
                        Disc(Color.White, 15, 15, 4, true);
                        break;
                    }
                    case PointerTool.Select:
                        Shape(Color.White, 8, 3, 8, 23, 13, 18.5f, 16.5f, 26, 20, 24.5f, 16.7f, 17, 23, 16.5f);
                        break;
                    case PointerTool.Place:
                        Box(12.5f, 16.5f, 9.5f);
                        Disc(Ink, 23, 7.5f, 6);
                        Line(Color.White, 2.2f, 19.8f, 7.5f, 26.2f, 7.5f); Line(Color.White, 2.2f, 23, 4.3f, 23, 10.7f);
                        break;
                    case PointerTool.AutoPlace:
                        Line(Ink, 2, 2.5f, 27, 27.5f, 14);
                        Box(6.5f, 17.5f, 4.2f); Box(15, 13, 4.2f); Box(23.5f, 8.5f, 4.2f);
                        break;
                    case PointerTool.Rotate:
                        using (var p = new Pen(Sky, 3.4f)) g.DrawArc(p, 5.5f, 5.5f, 19, 19, -30, 285);
                        Fill(Sky, 17, 1.5f, 17, 13, 9.5f, 7.2f);
                        // The arc opens at the arrow's tail.
                        Disc(Ink, 15, 15, 2.2f);
                        break;
                    case PointerTool.Height:
                        Shape(Grass, 2, 26, 8, 19, 13, 14.5f, 17, 14.5f, 22, 19, 28, 26);
                        Line(Ink, 2.4f, 15, 12, 15, 4.5f); Line(Ink, 2.4f, 11.5f, 7, 15, 3.2f, 18.5f, 7);
                        break;
                    case PointerTool.Samples:
                        Line(Grass, 1.8f, 3, 24, 10, 21, 15, 8, 20, 21, 27, 24);
                        foreach (var (x, y) in new[] { (3.5f, 24f), (10f, 21f), (20f, 21f), (26.5f, 24f) }) Disc(Color.White, x, y, 2.3f, true);
                        Disc(Paint, 15, 8, 3.6f, true);
                        break;
                    case PointerTool.Patch:
                        Fill(Grass, 4, 4, 15, 4, 15, 15, 4, 15); Fill(Earth, 15, 4, 26, 4, 26, 15, 15, 15);
                        Fill(Grey(225), 4, 15, 15, 15, 15, 26, 4, 26); Fill(Grey(135), 15, 15, 26, 15, 26, 26, 15, 26);
                        g.DrawRectangle(ink, 4, 4, 22, 22); g.DrawLine(ink, 15, 4, 15, 26); g.DrawLine(ink, 4, 15, 26, 15);
                        break;
                    case PointerTool.Materials:
                        Line(Paint, 5, 4.5f, 25, 14, 25);
                        Shape(Grey(215), 27, 3, 28, 5.5f, 18.5f, 16.5f, 15.5f, 13.7f, 25, 2.8f);
                        Shape(Grey(180), 15.5f, 13.7f, 18.5f, 16.5f, 16.5f, 19, 13, 16);
                        Shape(Paint, 13, 16, 16.5f, 19, 14.5f, 23, 8, 24, 9, 18.5f);
                        break;
                    case PointerTool.PaintLine:
                        Line(Grass, 7, 6, 23, 24, 7);
                        Line(Ink, 1.8f, 6, 23, 24, 7);
                        Disc(Color.White, 6, 23, 3.6f, true); Disc(Color.White, 24, 7, 3.6f, true);
                        break;
                    case PointerTool.Holes:
                        Shape(Grass, 15, 5, 28, 14, 15, 25, 2, 14);
                        using (var b = new SolidBrush(Ink)) g.FillEllipse(b, 8.5f, 10, 13, 8.5f);
                        using (var b = new SolidBrush(Earth)) g.FillPie(b, 8.5f, 10, 13, 8.5f, 180, 180);
                        using (var b = new SolidBrush(Ink)) g.FillEllipse(b, 9.5f, 12, 11, 6.4f);
                        break;
                    case PointerTool.Water:
                        using (var path = new GraphicsPath())
                        using (var b = new SolidBrush(Sky))
                        {
                            path.AddBezier(15, 2.5f, 17, 8, 22, 11, 22, 16); path.AddBezier(22, 16, 22, 25, 8, 25, 8, 16); path.AddBezier(8, 16, 8, 11, 13, 8, 15, 2.5f);
                            g.FillPath(b, path); g.DrawPath(ink, path);
                        }
                        using (var p = new Pen(Sky, 2.4f)) g.DrawCurve(p, Points(2, 27, 6, 25.5f, 10.5f, 27.5f, 15, 25.8f, 19.5f, 27.5f, 24, 25.5f, 28, 27));
                        break;
                    case PointerTool.Spike:
                        using (var p = new Pen(Grey(120), 3)) g.DrawCurve(p, Points(4, 25, 10.5f, 18.5f, 19.5f, 17.5f, 26, 9));
                        foreach (var (x, y) in new[] { (4.5f, 25f), (15f, 18f), (25.5f, 10f) })
                        {
                            Line(Ink, 1.8f, x, y, x, y - 8);
                            Disc(Color.White, x, y - 8, 2.6f, true);
                        }
                        break;
                    default:
                        Line(Ink, 1.8f, 1.5f, 25.5f, 28.5f, 25.5f);
                        Shape(Sky, 3, 20, 3, 9, 10.5f, 9, 10.5f, 13, 25, 13, 27, 15.5f, 27, 20);
                        Fill(Color.White, 4.8f, 10.8f, 8.8f, 10.8f, 8.8f, 14.5f, 4.8f, 14.5f);
                        foreach (var x in new[] { 6.5f, 12f, 18.5f, 24f }) Disc(Ink, x, 22, 2.6f);
                        break;
                }
            }
            return bitmap;
        }

        static PointF[] Points(params float[] xy)
        {
            var points = new PointF[xy.Length / 2];
            for (var i = 0; i < points.Length; i++) points[i] = new PointF(xy[2 * i], xy[2 * i + 1]);
            return points;
        }
    }
}
