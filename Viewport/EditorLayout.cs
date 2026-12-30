// ORE - Other Route Editor
// File: Viewport/EditorLayout.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:20 UTC  Created (P2). Lets a tool panel dock INSIDE the 3D window with the 3D view narrowed by its
//                         width (user request). The 3D view is drawn into RenderPanel, a child control: MonoGame draws
//                         into it via PresentationParameters.DeviceWindowHandle and the back buffer follows its size (see
//                         RenderProcess). MonoGame still reports the mouse relative to the whole window, so UserInput
//                         subtracts ViewOffset and ignores presses that start outside the 3D view.
//   2026-12-17 22:49 UTC  MinViewSize (64 px): RenderProcess ignores smaller view sizes seen while laying out (user crash).
//   2026-12-18 00:06 UTC  Rewritten to the user's layout: three regions under the menu, LEFT | CENTRE | RIGHT, inside one
//                         Workspace panel. The centre is always the 3D view and gets whatever is left.
//   2026-12-18 00:33 UTC  The 3D-view-in-a-panel setting is gone (user); keys reach the 3D view unless a text box,
//                         number box or drop-down in a docked panel has the focus.
//   2026-12-18 00:39 UTC  Several panes (user): Object library, Placement, F2 Properties. Each pane docks left or right
//                         or floats on its own (small buttons at the top right of its title strip; also in Settings >
//                         General). Panes on the same side are stacked top to bottom in a fixed order (library,
//                         placement, properties) with a drag bar between them, so the placement window can sit on the
//                         other side from the library and the properties below the placement window. A side with no
//                         pane is 0 wide; the 3D view takes the rest.
//   2026-12-18 01:05 UTC  DockHost.DefaultFloatSize / DefaultFloatPlace (first floating size and place), for the Position pane.
//   2026-12-18 19:14 UTC  A grid (DataGridView) in a pane takes typing too (Properties sections grid).
//   2026-12-25 23:32 UTC  ActivateView: the 3D window becomes the active one, with the keys (start of a spike path).
//   2026-12-27 14:32 UTC  A floating pane opens below the menu and the tool icons, not over them.
//   2026-12-27 17:55 UTC  IsViewAt: the 3D view itself is at a screen point, not a pane over it (status bar).
//   2026-12-27 18:09 UTC  After a choice from a list in a docked pane the keys go back to the 3D view (user: arrow keys changed 2048 to 4096).
//   2026-12-27 18:10 UTC  The same when a button is disabled by its own click (Start): the focus no longer jumps to the next list.
//   2026-12-27 20:12 UTC  LastViewPoint: where the pointer was last over the 3D view, for tools started with a button in a pane.
//   2026-12-30 18:11 UTC  Fixed (user): a second click on a pane's close button reached ORE's own close button below it and closed ORE (WindowClosed, CloseWasForPane).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
//   2026-12-21 23:45 UTC  P6 saved layout: AllHosts and DockHost.SettingKey / Title for LayoutManager (open panes, sides,
//                         sizes kept, Hide all / Show all / Reset, named and per-route layouts).
//   2026-12-22 17:52 UTC  DockHost.VisibleChanged, for the tabbed tool pane (ToolTabs).
//   2026-12-23 19:00 UTC  DockHost.WithKey: pane titles show the key mapped now.

namespace ORE
{
    public static class EditorLayout
    {
        /// <summary>Child control the 3D view is drawn into (the centre region).</summary>
        public static Control RenderPanel { get; private set; }
        public static Form GameForm { get; private set; }
        public static bool Hosting => RenderPanel != null;

        /// <summary>Holds the three regions; fills the window below the menu.</summary>
        static Panel Workspace;
        static Panel LeftRegion, RightRegion;
        static Splitter LeftSplitter, RightSplitter;
        static readonly List<DockHost> Hosts = new List<DockHost>();
        /// <summary>Every pane made so far (P6 layouts).</summary>
        public static IReadOnlyList<DockHost> AllHosts => Hosts;

        static volatile int offsetX, offsetY, viewWidth, viewHeight;
        static volatile bool resizeRequested;
        static volatile bool panelHasFocus;

        /// <summary>Where the 3D view starts inside the window's client area.</summary>
        public static Point ViewOffset => new Point(offsetX, offsetY);
        /// <summary>Size of the 3D view (the back buffer size).</summary>
        public static Size ViewSize => new Size(viewWidth, viewHeight);
        /// <summary>True while a text box, number box or drop-down in a docked pane has the keyboard focus.</summary>
        public static bool KeyboardCaptured => panelHasFocus;

        /// <summary>Smallest 3D view (pixels) the back buffer is resized to; smaller sizes while laying out are ignored.</summary>
        public const int MinViewSize = 64;

        /// <summary>Controls that take typing (keys then stay away from the 3D view).</summary>
        static bool TakesTyping(Control c)
        {
            for (; c != null; c = c.Parent)
                if (c is TextBoxBase || c is ComboBox || c is UpDownBase || c is DataGridView) return true;
            return false;
        }

        sealed class RenderHost : Control
        {
            public RenderHost()
            {
                SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                BackColor = Color.Black;
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void OnPaint(PaintEventArgs e) { }
        }

        /// <summary>Create the regions in the game window (render thread, before the graphics device). Returns the
        /// centre region's window handle.</summary>
        public static IntPtr CreateRenderPanel(Form gameForm)
        {
            GameForm = gameForm;
            Workspace = new Panel { Dock = DockStyle.Fill, Name = "OreWorkspace", Margin = Padding.Empty, Padding = Padding.Empty };
            LeftRegion = new Panel { Dock = DockStyle.Left, Width = 0, Visible = false, Name = "OreLeft" };
            RightRegion = new Panel { Dock = DockStyle.Right, Width = 0, Visible = false, Name = "OreRight" };
            LeftSplitter = new Splitter { Dock = DockStyle.Left, Width = 5, MinSize = 220, MinExtra = MinViewSize * 2, Visible = false, BackColor = SystemColors.ControlDark };
            RightSplitter = new Splitter { Dock = DockStyle.Right, Width = 5, MinSize = 220, MinExtra = MinViewSize * 2, Visible = false, BackColor = SystemColors.ControlDark };
            LeftSplitter.SplitterMoved += (s, e) => { ViewportWindowSettings.WriteInt("LeftRegionWidth", LeftRegion.Width); UpdateGeometry(); };
            RightSplitter.SplitterMoved += (s, e) => { ViewportWindowSettings.WriteInt("RightRegionWidth", RightRegion.Width); UpdateGeometry(); };
            var centre = new RenderHost { Dock = DockStyle.Fill, Name = "OreRenderPanel" };

            // Dock order inside the Workspace (highest index first): right region, left region, splitters, centre last.
            Workspace.Controls.Add(centre);
            Workspace.Controls.Add(LeftSplitter);
            Workspace.Controls.Add(RightSplitter);
            Workspace.Controls.Add(LeftRegion);
            Workspace.Controls.Add(RightRegion);
            Workspace.Controls.SetChildIndex(centre, 0);
            Workspace.Controls.SetChildIndex(LeftSplitter, 1);
            Workspace.Controls.SetChildIndex(RightSplitter, 2);
            Workspace.Controls.SetChildIndex(LeftRegion, 3);
            Workspace.Controls.SetChildIndex(RightRegion, 4);

            gameForm.Controls.Add(Workspace);
            KeepViewLast();
            // Whatever is added later (menu bar), the Workspace must dock last so it fills what is left.
            gameForm.ControlAdded += (s, e) => { if (e.Control != Workspace) KeepViewLast(); };

            Workspace.CreateControl();
            centre.CreateControl();
            centre.SizeChanged += (s, e) => UpdateGeometry();
            centre.LocationChanged += (s, e) => UpdateGeometry();
            Workspace.LocationChanged += (s, e) => UpdateGeometry();
            Workspace.SizeChanged += (s, e) => UpdateGeometry();
            // A click in the 3D view takes the keyboard back from any docked pane.
            centre.MouseDown += (s, e) => TakeFocusBack();
            RenderPanel = centre;
            UpdateGeometry();
            OreLog.Step("Viewport: 3D view in the centre region of the window; tool panes dock left or right of it.");
            return centre.Handle;
        }

        static void UpdateGeometry()
        {
            var panel = RenderPanel;
            if (panel == null || GameForm == null || panel.IsDisposed) return;
            var where = panel.IsHandleCreated && GameForm.IsHandleCreated
                ? GameForm.PointToClient(panel.PointToScreen(Point.Empty))
                : new Point(panel.Left + (Workspace?.Left ?? 0), panel.Top + (Workspace?.Top ?? 0));
            offsetX = where.X;
            offsetY = where.Y;
            viewWidth = Math.Max(1, panel.ClientSize.Width);
            viewHeight = Math.Max(1, panel.ClientSize.Height);
            resizeRequested = true;
        }

        /// <summary>Keep the Workspace first in the window's control order so it is laid out last and fills what the
        /// menu leaves.</summary>
        public static void KeepViewLast()
        {
            if (Workspace == null || GameForm == null) return;
            if (GameForm.Controls.GetChildIndex(Workspace, false) != 0)
                GameForm.Controls.SetChildIndex(Workspace, 0);
            GameForm.PerformLayout();
            UpdateGeometry();
        }

        /// <summary>True once after the 3D view changed size (RenderProcess resets the back buffer).</summary>
        public static bool TakeResizeRequest()
        {
            if (!resizeRequested) return false;
            resizeRequested = false;
            return true;
        }

        /// <summary>Ask for a back buffer reset now (after the device is created).</summary>
        public static void RequestResize() => resizeRequested = true;

        /// <summary>A screen point in 3D view coordinates.</summary>
        public static Point ViewPointFromScreen(Point screen)
        {
            if (RenderPanel != null && !RenderPanel.IsDisposed)
                return RenderPanel.PointToClient(screen);
            return GameForm != null ? GameForm.PointToClient(screen) : screen;
        }

        /// <summary>False when a floating pane or another window covers the 3D view at this screen point.</summary>
        public static bool IsViewAt(Point screen)
        {
            var window = WindowFromPoint(screen);
            return window != IntPtr.Zero && (RenderPanel != null && !RenderPanel.IsDisposed ? window == RenderPanel.Handle : GameForm != null && window == GameForm.Handle);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(Point point);

        /// <summary>The last place of the pointer over the 3D view, in its coordinates; null before the first one.</summary>
        public static Point? LastViewPoint { get; private set; }

        /// <summary>Every frame.</summary>
        public static void FollowPointer()
        {
            var screen = Control.MousePosition;
            var at = ViewPointFromScreen(screen);
            if (LastViewPoint == at || !InView(at.X, at.Y) || at.Y < Orts.Viewer3D.ObjectSelection.TopMarginPixels || !IsViewAt(screen)) return;
            LastViewPoint = at;
        }

        /// <summary>Is a point in 3D view coordinates inside the view?</summary>
        public static bool InView(int x, int y) => x >= 0 && y >= 0 && x < viewWidth && y < viewHeight;

        /// <summary>UI thread: make the 3D window the active one again, e.g. after a floating pane opened or its button was used.</summary>
        public static void ActivateView()
        {
            if (GameForm == null) return;
            try { GameForm.Activate(); }
            catch { }
            TakeFocusBack();
        }

        const int ExtraClickMs = 1500;
        static int paneClosed = Environment.TickCount - 60000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetMessageTime();

        /// <summary>A pane, tool window or question over the 3D window has just gone.</summary>
        public static void WindowClosed() => paneClosed = Environment.TickCount;

        /// <summary>The close the 3D window is asked for now was meant for a window that lay over it: a second click on its close button,
        /// or a second Alt+F4. The time of the click counts, also when it is only looked at later.</summary>
        public static bool CloseWasForPane => unchecked(GetMessageTime() - paneClosed) < ExtraClickMs;

        public static void TakeFocusBack()
        {
            if (GameForm == null) return;
            try
            {
                GameForm.ActiveControl = null;
                GameForm.Focus();
            }
            catch { }
            panelHasFocus = false;
        }

        // ------------------------------------------------------------------ docking

        public enum DockSide { Right, Left, Floating }

        public static DockSide ParseSide(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "left": return DockSide.Left;
                case "floating": case "float": return DockSide.Floating;
                default: return DockSide.Right;
            }
        }

        /// <summary>Lay out both side regions from the panes docked there (UI thread).</summary>
        static void Arrange()
        {
            if (Workspace == null) return;
            Workspace.SuspendLayout();
            ArrangeRegion(DockSide.Left, LeftRegion, LeftSplitter, "LeftRegionWidth");
            ArrangeRegion(DockSide.Right, RightRegion, RightSplitter, "RightRegionWidth");
            Workspace.ResumeLayout(true);
            UpdateGeometry();
        }

        static void ArrangeRegion(DockSide side, Panel region, Splitter regionSplitter, string widthKey)
        {
            var panes = Hosts.Where(h => h.Visible && h.Side == side).OrderBy(h => h.Order).ToList();
            region.SuspendLayout();
            foreach (var control in region.Controls.Cast<Control>().ToList())
            {
                region.Controls.Remove(control);
                if (control is Splitter) control.Dispose();
            }
            if (panes.Count == 0)
            {
                if (region.Width > 0) ViewportWindowSettings.WriteInt(widthKey, region.Width);
                region.Width = 0;
                region.Visible = false;
                regionSplitter.Visible = false;
                region.ResumeLayout(true);
                return;
            }
            if (!region.Visible || region.Width == 0)
            {
                var room = Workspace.ClientSize.Width;
                var width = ViewportWindowSettings.ReadInt(widthKey) ?? 340;
                region.Width = Math.Max(220, Math.Min(width, Math.Max(240, room / 3)));
            }
            region.Visible = true;
            regionSplitter.Visible = true;

            // Highest index docks first: add the bottom pane (fills what is left) first, the top pane last.
            var available = Math.Max(240, Workspace.ClientSize.Height);
            for (var i = panes.Count - 1; i >= 0; i--)
            {
                var pane = panes[i];
                var frame = pane.Frame;
                if (i == panes.Count - 1)
                {
                    frame.Dock = DockStyle.Fill;
                    region.Controls.Add(frame);
                }
                else
                {
                    frame.Dock = DockStyle.Top;
                    var saved = ViewportWindowSettings.ReadInt(pane.Key + "Height");
                    var most = Math.Max(120, available - 120 * (panes.Count - 1 - i));
                    frame.Height = Math.Max(120, Math.Min(saved ?? available / panes.Count, most));
                    var bar = new Splitter { Dock = DockStyle.Top, Height = 5, MinSize = 120, MinExtra = 120, BackColor = SystemColors.ControlDark };
                    var above = pane;
                    bar.SplitterMoved += (s, e) => ViewportWindowSettings.WriteInt(above.Key + "Height", above.Frame.Height);
                    region.Controls.Add(bar);
                    region.Controls.Add(frame);
                }
            }
            region.ResumeLayout(true);
        }

        /// <summary>
        /// One tool pane (Object library, Placement, F2 Properties ...): docked in the left or right region inside the
        /// game window, stacked with the other panes on that side, or floating in its own window. It has a title strip
        /// with dock-left, dock-right, float and close buttons. Its place is kept in the setting named by settingKey.
        /// </summary>
        public sealed class DockHost
        {
            Control content;
            readonly Label titleLabel;
            readonly Panel body;
            readonly Button leftButton, rightButton, floatButton;
            readonly ToolTip tips = new ToolTip();
            Form floating;
            readonly string settingKey;
            /// <summary>Settings key holding the pane's side.</summary>
            public string SettingKey => settingKey;
            public string Title => titleLabel.Text;

            /// <summary>The title with the key that opens the pane, as mapped now.</summary>
            public DockHost WithKey(string title, string command)
            {
                ORE.EditorKeys.Follow(titleLabel, () => { titleLabel.Text = title + ORE.EditorKeys.Hint(command); if (floating != null) floating.Text = titleLabel.Text; });
                return this;
            }

            public string Key { get; }
            /// <summary>Stacking order on a side (smaller = higher up).</summary>
            public int Order { get; }
            public DockSide Side { get; private set; } = DockSide.Floating;
            public bool Visible { get; private set; }
            public Control Content => content;
            /// <summary>Title strip + contents; what goes into a region or a floating window.</summary>
            internal Panel Frame { get; }
            public event Action SideChanged;
            /// <summary>Size of the floating window the first time (later the remembered size).</summary>
            public Size DefaultFloatSize { get; set; } = new Size(360, 560);
            /// <summary>Where the floating window goes the first time, or null for near the top right of the 3D window.</summary>
            public Func<Point> DefaultFloatPlace { get; set; }
            /// <summary>The pane was closed by its close button or its floating window's close box.</summary>
            public event Action Closed;
            /// <summary>The pane was shown or hidden, by whatever way (menu, layout, close button).</summary>
            public event Action<bool> VisibleChanged;

            /// <summary>key: name prefix for the remembered sizes; settingKey: Settings key holding its side.</summary>
            public DockHost(Control content, string title, string key, int order, string settingKey)
            {
                Key = key;
                Order = order;
                this.settingKey = settingKey;
                Frame = new Panel { Name = "OrePane" + key, Padding = Padding.Empty, Margin = Padding.Empty };
                var strip = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = SystemColors.ControlLight };
                titleLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = Padding.Empty, Margin = Padding.Empty };
                leftButton = StripButton("\u25E7", "Dock on the left", () => MoveTo(DockSide.Left));
                rightButton = StripButton("\u25E8", "Dock on the right", () => MoveTo(DockSide.Right));
                floatButton = StripButton("\u2750", "Float in its own window", () => MoveTo(DockSide.Floating));
                var closeButton = StripButton("\u2715", "Close (the View menu or its key opens it again)", () => { Hide(); Closed?.Invoke(); });
                buttons.Controls.AddRange(new Control[] { leftButton, rightButton, floatButton, closeButton });
                strip.Controls.Add(titleLabel);
                strip.Controls.Add(buttons);
                body = new Panel { Dock = DockStyle.Fill, Padding = Padding.Empty };
                Frame.Controls.Add(body);
                Frame.Controls.Add(strip);
                // Keys go to the 3D view unless something that takes typing has the focus.
                Frame.Leave += (s, e) => panelHasFocus = false;
                HookFocus(Frame);
                Attach(content, title);
                Hosts.Add(this);
            }

            Button StripButton(string glyph, string tip, Action click)
            {
                var b = new Button { Text = glyph, Width = 24, Height = 22, FlatStyle = FlatStyle.Flat, Margin = new Padding(1), Padding = Padding.Empty, Font = new Font("Segoe UI Symbol", 8.5f), TabStop = false };
                b.FlatAppearance.BorderSize = 0;
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                return b;
            }

            Control lastLeft;       // the control that lost the focus last, and when
            long lastLeftAt;

            void HookFocus(Control root)
            {
                // Windows Forms gives the focus to the next control when the one that has it is disabled (Start on the Map tab:
                // the texture size list, which the arrow keys then changed). The 3D view gets it instead.
                root.LostFocus += (s, e) => { lastLeft = root; lastLeftAt = Environment.TickCount64; };
                root.EnabledChanged += (s, e) =>
                {
                    if (root.Enabled || Side == DockSide.Floating || lastLeft == null || !Frame.IsHandleCreated) return;
                    if ((lastLeft == root || root.Contains(lastLeft)) && Environment.TickCount64 - lastLeftAt < 100)
                        Frame.BeginInvoke(new Action(() => { if (Frame.ContainsFocus) TakeFocusBack(); }));
                };
                root.GotFocus += (s, e) => { if (Side != DockSide.Floating) panelHasFocus = TakesTyping((Control)s); };
                // A choice from a list is finished when it closes: the next arrow key moves the camera, not the list.
                if (root is ComboBox list && !(root.Parent is DataGridView))
                    list.DropDownClosed += (s, e) =>
                    {
                        if (Side != DockSide.Floating && list.DropDownStyle == ComboBoxStyle.DropDownList && list.IsHandleCreated)
                            list.BeginInvoke(new Action(() => { if (list.Focused && !list.DroppedDown) TakeFocusBack(); }));
                    };
                root.ControlAdded += (s, e) => HookFocus(e.Control);
                foreach (Control child in root.Controls)
                    HookFocus(child);
            }

            void Attach(Control newContent, string newTitle)
            {
                content = newContent;
                titleLabel.Text = newTitle;
                content.Dock = DockStyle.Fill;
                body.Controls.Add(content);
                if (floating != null) floating.Text = newTitle;
            }

            /// <summary>Show another tool's contents in the same pane (UI thread).</summary>
            public void SetContent(Control newContent, string newTitle)
            {
                if (newContent == content) return;
                if (content != null) body.Controls.Remove(content);
                Attach(newContent, newTitle);
            }

            /// <summary>The side kept in Settings (or right).</summary>
            public DockSide SavedSide => ParseSide(EditorSettings.Current.GetString(settingKey, "right"));

            /// <summary>Dock or float the pane and keep the choice in Settings.</summary>
            public void MoveTo(DockSide side)
            {
                EditorSettings.Current.TrySetText(settingKey, side.ToString().ToLowerInvariant(), out _);
                try { EditorSettings.Current.Save(); } catch (Exception ex) { OreLog.Write("Pane position not saved: " + ex.Message); }
                Show(side);
            }

            /// <summary>Show at a side (UI thread).</summary>
            public void Show(DockSide wanted)
            {
                if (GameForm == null) return;
                if (wanted != DockSide.Floating && !Hosting) wanted = DockSide.Floating;
                if (Visible && wanted == Side) return;
                var opened = !Visible;
                Side = wanted;
                Visible = true;
                if (wanted == DockSide.Floating)
                {
                    Arrange();          // takes the frame out of its region
                    ShowFloating();
                }
                else
                {
                    CloseFloating();
                    Arrange();
                }
                ShowButtons();
                SideChanged?.Invoke();
                if (opened) VisibleChanged?.Invoke(true);
            }

            /// <summary>Show where Settings says.</summary>
            public void ShowSaved() => Show(SavedSide);

            public void Hide()
            {
                if (!Visible) return;
                Visible = false;
                CloseFloating();
                WindowClosed();
                Arrange();
                TakeFocusBack();
                VisibleChanged?.Invoke(false);
            }

            public void Toggle()
            {
                if (Visible) Hide(); else ShowSaved();
            }

            void ShowButtons()
            {
                foreach (var (button, s) in new[] { (leftButton, DockSide.Left), (rightButton, DockSide.Right), (floatButton, DockSide.Floating) })
                {
                    var current = s == Side;
                    button.BackColor = current ? SystemColors.Highlight : SystemColors.ControlLight;
                    button.ForeColor = current ? SystemColors.HighlightText : SystemColors.ControlText;
                }
            }

            /// <summary>A place on the menu or the icon bar moves down to the 3D view (the bar may not be there yet when the route opens).</summary>
            static Point BelowBars(Point place, int width)
            {
                var top = GameForm.PointToScreen(Point.Empty);
                var height = 26 + (EditorSettings.Current.GetBool("showToolIcons", true) ? ToolIconBar.HeightAt96 : 0);
                var bars = new Rectangle(top, new Size(GameForm.ClientSize.Width, height * GameForm.DeviceDpi / 96));
                return bars.IntersectsWith(new Rectangle(place, new Size(Math.Max(100, width), 30))) ? new Point(place.X, bars.Bottom + 2) : place;
            }

            void ShowFloating()
            {
                if (floating != null) return;
                floating = new Form
                {
                    Text = titleLabel.Text,
                    FormBorderStyle = FormBorderStyle.SizableToolWindow,
                    ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual,
                    KeyPreview = true,
                };
                var w = ViewportWindowSettings.ReadInt(Key + "FloatWidth") ?? DefaultFloatSize.Width;
                var h = ViewportWindowSettings.ReadInt(Key + "FloatHeight") ?? DefaultFloatSize.Height;
                var x = ViewportWindowSettings.ReadInt(Key + "FloatLeft");
                var y = ViewportWindowSettings.ReadInt(Key + "FloatTop");
                var place = x.HasValue && y.HasValue ? new Point(x.Value, y.Value)
                    : DefaultFloatPlace != null ? DefaultFloatPlace()
                    : new Point(GameForm.Right - w - 20 - 30 * Order, GameForm.Top + 60 + 30 * Order);
                var onScreen = false;
                foreach (var screen in Screen.AllScreens)
                    if (screen.WorkingArea.IntersectsWith(new Rectangle(place, new Size(Math.Max(100, w), 30)))) onScreen = true;
                if (!onScreen) place = new Point(GameForm.Left + 40, GameForm.Top + 60);
                place = BelowBars(place, w);
                floating.Bounds = new Rectangle(place, new Size(Math.Max(Math.Min(240, DefaultFloatSize.Width), w), Math.Max(Math.Min(200, DefaultFloatSize.Height), h)));
                Frame.Dock = DockStyle.Fill;
                floating.Controls.Add(Frame);
                floating.FormClosing += (s, e) =>
                {
                    if (e.CloseReason == CloseReason.UserClosing)
                    {
                        e.Cancel = true;
                        Hide();
                        Closed?.Invoke();
                    }
                };
                floating.ResizeEnd += (s, e) => SaveFloating();
                floating.Show(GameForm);
            }

            void SaveFloating()
            {
                if (floating == null || floating.WindowState != FormWindowState.Normal) return;
                ViewportWindowSettings.WriteInt(Key + "FloatLeft", floating.Left);
                ViewportWindowSettings.WriteInt(Key + "FloatTop", floating.Top);
                ViewportWindowSettings.WriteInt(Key + "FloatWidth", floating.Width);
                ViewportWindowSettings.WriteInt(Key + "FloatHeight", floating.Height);
            }

            void CloseFloating()
            {
                if (floating == null) return;
                SaveFloating();
                var f = floating;
                floating = null;
                f.Controls.Remove(Frame);
                f.Hide();
                f.Dispose();
                panelHasFocus = false;
            }
        }
    }
}
