// ORE - Other Route Editor
// File: Orts/Viewer3D/Processes/RenderProcess.cs
// Copied from Open Rails unstable source (commit 8ba3dde, 2026-12-14), Source/RunActivity. GPL-3.0-or-later.
//
// Change history:
//   2026-12-15 18:30 UTC  Copied unmodified from the Open Rails unstable source.
//   2026-12-15 19:52 UTC  Editor mode: always a window (never full screen), resizable, with the size saved by ORE;
//                         the back buffer follows the window size after a resize or maximize.
//   2026-12-15 21:01 UTC  Editor mode: ORE setting viewportWindowSize (e.g. 1600x900) gives a fixed-size window instead.
//   2026-12-15 21:12 UTC  Editor mode: the wanted size (GameWindowSize, preferred back buffer) follows every window resize at
//                         once, so a later device reset no longer snaps the window back to its old size; size choice logged.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 06:34 UTC  Viewer property returns Program.Viewer in editor mode, so the sound thread runs (it
//                         returned null for the editor state, and SoundProcess skipped every update: no sound).
//   2026-12-16 20:49 UTC  EditorWatchdogToken: lets ORE give this thread extra time while a modal question is open.
//   2026-12-17 03:37 UTC  Editor window title "Other Route Editor" instead of "Open Rails" (user).
//   2026-12-17 22:26 UTC  Editor: the 3D view is drawn into ORE.EditorLayout.RenderPanel (DeviceWindowHandle) so tool
//                         panels can dock inside the window; the back buffer follows the panel size through
//                         GraphicsDevice.Reset (not ApplyChanges, which would shrink the window to the panel size).
//   2026-12-17 22:49 UTC  FIX (user crash): view sizes under 64 px while the window lays out are not applied (bloom
//                         buffers are 1/8 of the size; 0 wide crashed RenderFrame.ScreenChanged).
//   2026-12-18 00:07 UTC  FIX (user: 3D view empty with the panel docked): GraphicsDevice.Reset makes MonoGame resize the
//                         WINDOW to the new back buffer size (GraphicsDeviceManager.OnPresentationChanged ->
//                         WinFormsGameWindow.ChangeClientSize), so each reset to the view size shrank the window and the
//                         view again, down to nothing. In panel mode that handler is unhooked once (DetachWindowResize).

// COPYRIGHT 2009, 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Processes;
using ORTS.Common;
using System;
using System.Diagnostics;
using System.Windows.Forms;
using static ORTS.Settings.UserSettings;

namespace Orts.Viewer3D.Processes
{
    [CallOnThread("Render")]
    public class RenderProcess
    {
        public const int ShadowMapCountMaximum = 4;

        public Point DisplaySize { get; private set; }
        public GraphicsDevice GraphicsDevice { get { return Game.GraphicsDevice; } }
        public bool IsActive { get { return Game.IsActive; } }
        // ORE: the editor's game state is not a GameStateViewer3D; its viewer is Program.Viewer (the sound thread needs it).
        public Viewer Viewer { get { return Game.State is GameStateViewer3D ? (Game.State as GameStateViewer3D).Viewer : Program.EditorMode ? Program.Viewer : null; } }

        public Profiler Profiler { get; private set; }

        readonly Game Game;
        readonly Form GameForm;
        Point GameWindowSize; // ORE: not readonly, follows the window size in editor mode
        readonly WatchdogToken WatchdogToken;
        /// <summary>ORE: this thread's watchdog token (see GameStateOreEditor.AskModal).</summary>
        public WatchdogToken EditorWatchdogToken => WatchdogToken;

        public GraphicsDeviceManager GraphicsDeviceManager { get; private set; }

        RenderFrame CurrentFrame;   // a frame contains a list of primitives to draw at a specified time
        RenderFrame NextFrame;      // we prepare the next frame in the background while the current one is rendering,

        public bool IsMouseVisible { get; set; }  // handles cross thread issues by signalling RenderProcess of a change
        public Cursor ActualCursor = Cursors.Default;

        // Diagnostic information
        public SmoothedData FrameRate { get; private set; }
        public SmoothedDataWithPercentiles FrameTime { get; private set; }
        public int[] PrimitiveCount { get; private set; }
        public int[] PrimitivePerFrame { get; private set; }
        public int[] ShadowPrimitiveCount { get; private set; }
        public int[] ShadowPrimitivePerFrame { get; private set; }
        public int LightSourcesCount { get; private set; }

        // Dynamic shadow map setup.
        public static int ShadowMapCount = -1; // number of shadow maps
        public static int[] ShadowMapDistance; // distance of shadow map center from camera
        public static int[] ShadowMapDiameter; // diameter of shadow map
        public static float[] ShadowMapLimit; // diameter of shadow map far edge from camera
        public bool isFullScreen { get; set; }

        public const int MAX_MORPH_BUFFERS = 8;
        public const bool CLEARCOAT = true;

        internal RenderProcess(Game game)
        {
            Game = game;
            GameForm = (Form)Control.FromHandle(Game.Window.Handle);

            WatchdogToken = new WatchdogToken(System.Threading.Thread.CurrentThread);

            Profiler = new Profiler("Render");
            Profiler.SetThread();
            Game.SetThreadLanguage();

            Game.Window.Title = Program.EditorMode ? ORE.BuildInfo.Title("Other Route Editor") : "Open Rails";
            GraphicsDeviceManager = new GraphicsDeviceManager(game);

            var windowSizeParts = Game.Settings.WindowSize.Split(new[] { 'x' }, 2);
            GameWindowSize = new Point(Convert.ToInt32(windowSizeParts[0]), Convert.ToInt32(windowSizeParts[1]));

            FrameRate = new SmoothedData();
            FrameTime = new SmoothedDataWithPercentiles();
            PrimitiveCount = new int[(int)RenderPrimitiveSequence.Sentinel];
            PrimitivePerFrame = new int[(int)RenderPrimitiveSequence.Sentinel];

            // Run the game initially at 10FPS fixed-time-step. Do not change this! It affects the loading performance.
            Game.IsFixedTimeStep = true;
            Game.TargetElapsedTime = TimeSpan.FromMilliseconds(100);
            Game.InactiveSleepTime = TimeSpan.FromMilliseconds(100);

            // Set up the rest of the graphics according to the settings.
            GraphicsDeviceManager.SynchronizeWithVerticalRetrace = Game.Settings.VerticalSync;
            GraphicsDeviceManager.PreferredBackBufferFormat = SurfaceFormat.Color;
            GraphicsDeviceManager.PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
            GraphicsDeviceManager.IsFullScreen = Game.Settings.FullScreen;
            if (Program.EditorMode)
            {
                // ORE: a normal resizable window with the size it had last time (Open Rails settings are not changed).
                GraphicsDeviceManager.IsFullScreen = false;
                var fixedSize = ORE.ViewportWindowSettings.FixedClientSize;
                var savedSize = ORE.ViewportWindowSettings.ClientSize;
                if (fixedSize.HasValue)
                    GameWindowSize = new Point(fixedSize.Value.Width, fixedSize.Value.Height);
                else if (savedSize.HasValue)
                    GameWindowSize = new Point(savedSize.Value.Width, savedSize.Value.Height);
                Game.Window.AllowUserResizing = !fixedSize.HasValue;
                GraphicsDeviceManager.PreferredBackBufferWidth = GameWindowSize.X;
                GraphicsDeviceManager.PreferredBackBufferHeight = GameWindowSize.Y;
                ORE.OreLog.Step(string.Format("Viewport: window {0}x{1} ({2})", GameWindowSize.X, GameWindowSize.Y,
                    fixedSize.HasValue ? "fixed, Settings > General > 3D window size" : savedSize.HasValue ? "resizable, last size" : "resizable, Open Rails window size"));
                if (!fixedSize.HasValue)
                    GameForm.Resize += (s, e) => KeepWindowSize();
                EditorRenderHandle = ORE.EditorLayout.CreateRenderPanel(GameForm);
            }
            GraphicsDeviceManager.PreferMultiSampling = (AntiAliasingMethod)Game.Settings.AntiAliasing != AntiAliasingMethod.None;
            GraphicsDeviceManager.HardwareModeSwitch = false; // for fast full-screen Alt-Tab switching
            GraphicsDeviceManager.PreparingDeviceSettings += new EventHandler<PreparingDeviceSettingsEventArgs>(GDM_PreparingDeviceSettings);

            UserInput.Initialize(game);
        }

        void GDM_PreparingDeviceSettings(object sender, PreparingDeviceSettingsEventArgs e)
        {
            // This enables NVIDIA PerfHud to be run on Open Rails.
            foreach (var adapter in GraphicsAdapter.Adapters)
            {
                if (adapter.Description.Contains("PerfHUD"))
                {
                    e.GraphicsDeviceInformation.Adapter = adapter;
                    GraphicsAdapter.UseReferenceDevice = true;
                    break;
                }
            }

            e.GraphicsDeviceInformation.GraphicsProfile = e.GraphicsDeviceInformation.Adapter.IsProfileSupported(GraphicsProfile.HiDef) ? GraphicsProfile.HiDef : GraphicsProfile.Reach;

            var pp = e.GraphicsDeviceInformation.PresentationParameters;
            switch ((AntiAliasingMethod)Game.Settings.AntiAliasing)
            {
                case AntiAliasingMethod.None:
                default:
                    break;
                case AntiAliasingMethod.MSAA2x:
                    pp.MultiSampleCount = 2;
                    break;
                case AntiAliasingMethod.MSAA4x:
                    pp.MultiSampleCount = 4;
                    break;
                case AntiAliasingMethod.MSAA8x:
                    pp.MultiSampleCount = 8;
                    break;
                case AntiAliasingMethod.MSAA16x:
                    pp.MultiSampleCount = 16;
                    break;
                case AntiAliasingMethod.MSAA32x:
                    pp.MultiSampleCount = 32;
                    break;
            }

            if (EditorRenderHandle != IntPtr.Zero)
            {
                // ORE: draw into the 3D view panel; the back buffer size is set from the panel in Update().
                pp.DeviceWindowHandle = EditorRenderHandle;
                ORE.EditorLayout.RequestResize();
            }

            isFullScreen = pp.IsFullScreen;
            if (pp.IsFullScreen)
            {
                var screen = Screen.FromControl(GameForm);
                pp.BackBufferWidth = screen.Bounds.Width;
                pp.BackBufferHeight = screen.Bounds.Height;
            }
            else
            {
                pp.BackBufferWidth = GameWindowSize.X;
                pp.BackBufferHeight = GameWindowSize.Y;
            }
        }

        internal void Start()
        {
            Game.WatchdogProcess.Register(WatchdogToken);

            DisplaySize = new Point(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

            // Validate that the DirectX feature level is one we understand
            if (!Enum.IsDefined(typeof(DirectXFeature), "Level" + Game.Settings.DirectXFeatureLevel))
                Game.Settings.DirectXFeatureLevel = "";

            if (Game.Settings.DirectXFeatureLevel == "")
            {
                // Choose default feature level based on profile
                if (GraphicsDevice.GraphicsProfile == GraphicsProfile.HiDef)
                    Game.Settings.DirectXFeatureLevel = "10_0";
                else
                    Game.Settings.DirectXFeatureLevel = "9_1";
            }

            if (Game.Settings.ShadowMapDistance == 0)
                Game.Settings.ShadowMapDistance = Game.Settings.ViewingDistance / 2;

            ShadowMapCount = Game.Settings.ShadowMapCount;
            if (!Game.Settings.DynamicShadows)
                ShadowMapCount = 0;
            else if ((ShadowMapCount > 1) && !Game.Settings.IsDirectXFeatureLevelIncluded(DirectXFeature.Level9_3))
                ShadowMapCount = 1;
            else if (ShadowMapCount < 0)
                ShadowMapCount = 0;
            else if (ShadowMapCount > ShadowMapCountMaximum)
                ShadowMapCount = ShadowMapCountMaximum;
            if (ShadowMapCount < 1)
                Game.Settings.DynamicShadows = false;

            ShadowMapDistance = new int[ShadowMapCount];
            ShadowMapDiameter = new int[ShadowMapCount];
            ShadowMapLimit = new float[ShadowMapCount];

            ShadowPrimitiveCount = new int[ShadowMapCount];
            ShadowPrimitivePerFrame = new int[ShadowMapCount];

            InitializeShadowMapLocations();

            CurrentFrame = new RenderFrame(Game);
            NextFrame = new RenderFrame(Game);
        }

        void InitializeShadowMapLocations()
        {
            var ratio = (float)DisplaySize.X / DisplaySize.Y;
            var fov = MathHelper.ToRadians(Game.Settings.ViewingFOV);
            var n = (float)0.5;
            var f = (float)Game.Settings.ShadowMapDistance;
            if (f == 0)
                f = Game.Settings.ViewingDistance / 2;

            var m = (float)ShadowMapCount;
            var LastC = n;
            for (var shadowMapIndex = 0; shadowMapIndex < ShadowMapCount; shadowMapIndex++)
            {
                //     Clog  = split distance i using logarithmic splitting
                //         i
                // Cuniform  = split distance i using uniform splitting
                //         i
                //         n = near view plane
                //         f = far view plane
                //         m = number of splits
                //
                //                   i/m
                //     Clog  = n(f/n)
                //         i
                // Cuniform  = n+(f-n)i/m
                //         i

                // Calculate the two Cs and average them to get a good balance.
                var i = (float)(shadowMapIndex + 1);
                var Clog = n * (float)Math.Pow(f / n, i / m);
                var Cuniform = n + (f - n) * i / m;
                var C = (3 * Clog + Cuniform) / 4;

                // This shadow map goes from LastC to C; calculate the correct center and diameter for the sphere from the view frustum.
                var height1 = (float)Math.Tan(fov / 2) * LastC;
                var height2 = (float)Math.Tan(fov / 2) * C;
                var width1 = height1 * ratio;
                var width2 = height2 * ratio;
                var corner1 = new Vector3(height1, width1, LastC);
                var corner2 = new Vector3(height2, width2, C);
                var cornerCenter = (corner1 + corner2) / 2;
                var length = cornerCenter.Length();
                cornerCenter.Normalize();
                var center = length / Vector3.Dot(cornerCenter, Vector3.UnitZ);
                var diameter = 2 * (float)Math.Sqrt(height2 * height2 + width2 * width2 + (C - center) * (C - center));

                ShadowMapDistance[shadowMapIndex] = (int)center;
                ShadowMapDiameter[shadowMapIndex] = (int)diameter;
                ShadowMapLimit[shadowMapIndex] = C;
                LastC = C;
            }
        }

        internal void Update(GameTime gameTime)
        {
            if (IsMouseVisible != Game.IsMouseVisible)
                Game.IsMouseVisible = IsMouseVisible;

            // Restrict `ActualCursor` to the main window so that it won't affect other popup
            // windows, such as the Dispatch window. This prevents cursor flickering.
            if (GameForm.Focused == true)
            {
                GameForm.Cursor = ActualCursor;
            }

            if (EditorRenderHandle != IntPtr.Zero)
            {
                // ORE: back buffer = 3D view panel size. GraphicsDevice.Reset keeps the window as it is.
                if (ORE.EditorLayout.TakeResizeRequest() | EditorResizeRequested)
                {
                    EditorResizeRequested = false;
                    var view = ORE.EditorLayout.ViewSize;
                    var current = GraphicsDevice.PresentationParameters;
                    // A panel only a few pixels big while the window lays out is skipped: Open Rails' bloom buffers are 1/8 of
                    // the size and crash at 0 (user report, docked Object Placement panel).
                    DetachWindowResize();
                    if (view.Width >= ORE.EditorLayout.MinViewSize && view.Height >= ORE.EditorLayout.MinViewSize && (view.Width != current.BackBufferWidth || view.Height != current.BackBufferHeight))
                    {
                        var pp = current.Clone();
                        pp.DeviceWindowHandle = EditorRenderHandle;
                        pp.BackBufferWidth = view.Width;
                        pp.BackBufferHeight = view.Height;
                        GraphicsDevice.Reset(pp);
                        GraphicsDevice.Viewport = new Viewport(0, 0, view.Width, view.Height);
                        if (Viewer != null)
                            Viewer.DefaultViewport = GraphicsDevice.Viewport;
                    }
                }
            }
            else if (EditorResizeRequested)
            {
                // ORE: window resized or maximized: make the back buffer match the new drawing area.
                EditorResizeRequested = false;
                var client = GameForm.ClientSize;
                if (!isFullScreen && client.Width > 0 && client.Height > 0
                    && (client.Width != GraphicsDevice.PresentationParameters.BackBufferWidth || client.Height != GraphicsDevice.PresentationParameters.BackBufferHeight))
                {
                    GameWindowSize = new Point(client.Width, client.Height);
                    GraphicsDeviceManager.PreferredBackBufferWidth = client.Width;
                    GraphicsDeviceManager.PreferredBackBufferHeight = client.Height;
                    GraphicsDeviceManager.ApplyChanges();
                    Viewer.DefaultViewport = GraphicsDevice.Viewport;
                }
            }

            if (ToggleFullScreenRequested)
            {
                GraphicsDeviceManager.ToggleFullScreen();
                ToggleFullScreenRequested = false;
                Viewer.DefaultViewport = GraphicsDevice.Viewport;
            }

            if (gameTime.TotalGameTime.TotalSeconds > 0.001)
            {
                Game.UpdaterProcess.WaitTillFinished();

                // Must be done in XNA Game thread.
                UserInput.Update(Game);

                // Swap frames and start the next update (non-threaded updater does the whole update).
                SwapFrames(ref CurrentFrame, ref NextFrame);
                Game.UpdaterProcess.StartUpdate(NextFrame, gameTime.TotalGameTime.TotalSeconds);
            }
        }

        internal void BeginDraw()
        {
            if (Game.State == null)
                return;

            Profiler.Start();
            WatchdogToken.Ping();

            // Sort-of hack to allow the NVIDIA PerfHud to display correctly.
            GraphicsDevice.DepthStencilState = DepthStencilState.Default;

            CurrentFrame.IsScreenChanged = (DisplaySize.X != GraphicsDevice.Viewport.Width) || (DisplaySize.Y != GraphicsDevice.Viewport.Height);
            if (CurrentFrame.IsScreenChanged)
            {
                DisplaySize = new Point(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
                InitializeShadowMapLocations();
            }

            Game.State.BeginRender(CurrentFrame);
        }

        [ThreadName("Render")]
        internal void Draw()
        {
            if (Debugger.IsAttached)
            {
                CurrentFrame.Draw(Game.GraphicsDevice);
            }
            else
            {
                try
                {
                    CurrentFrame.Draw(Game.GraphicsDevice);
                }
                catch (Exception error)
                {
                    Game.ProcessReportError(error);
                }
            }
        }

        internal void EndDraw()
        {
            if (Game.State == null)
                return;

            Game.State.EndRender(CurrentFrame);

            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                PrimitivePerFrame[i] = PrimitiveCount[i];
                PrimitiveCount[i] = 0;
            }
            for (var shadowMapIndex = 0; shadowMapIndex < ShadowMapCount; shadowMapIndex++)
            {
                ShadowPrimitivePerFrame[shadowMapIndex] = ShadowPrimitiveCount[shadowMapIndex];
                ShadowPrimitiveCount[shadowMapIndex] = 0;
            }
            LightSourcesCount = CurrentFrame.NumLights;

            // Sort-of hack to allow the NVIDIA PerfHud to display correctly.
            GraphicsDevice.DepthStencilState = DepthStencilState.None;

            Profiler.Stop();
        }

        internal void Stop()
        {
            Game.WatchdogProcess.Unregister(WatchdogToken);

            // these run in the Renderer thread, and thus cannot be disposed in GameStateViewer3D
            if (Program.MapForm != null)
                Program.MapForm.Dispose();
            if (Program.SoundDebugForm != null)
                Program.SoundDebugForm.Dispose();
        }

        static void SwapFrames(ref RenderFrame frame1, ref RenderFrame frame2)
        {
            RenderFrame temp = frame1;
            frame1 = frame2;
            frame2 = temp;
        }

        bool ToggleFullScreenRequested;

        /// <summary>ORE: set (UI thread) when the editor window was resized; handled in Update().</summary>
        internal bool EditorResizeRequested;

        /// <summary>ORE: window handle of the 3D view panel, or zero when drawing into the whole window.</summary>
        IntPtr EditorRenderHandle;
        bool WindowResizeDetached;

        /// <summary>
        /// ORE panel mode: MonoGame resizes the game window to the back buffer after every GraphicsDevice.Reset (its
        /// GraphicsDeviceManager listens to the device's internal PresentationChanged event). The back buffer here is
        /// the 3D view panel, smaller than the window, so that handler is removed (the editor never goes full screen).
        /// </summary>
        void DetachWindowResize()
        {
            if (WindowResizeDetached || GraphicsDevice == null)
                return;
            WindowResizeDetached = true;
            try
            {
                var field = typeof(GraphicsDevice).GetField("PresentationChanged",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (field == null)
                {
                    Trace.TraceWarning("ORE: MonoGame's PresentationChanged event not found; the window may shrink with the 3D view.");
                    return;
                }
                field.SetValue(GraphicsDevice, null);
                ORE.OreLog.Step("Viewport: MonoGame window resize on device reset turned off (3D view in a panel).");
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE: could not stop MonoGame resizing the window: {0}", error.Message);
            }
        }

        /// <summary>
        /// ORE: make the window's new drawing-area size the wanted size straight away. MonoGame and the device-settings
        /// handler above size the window from these values whenever the device is reset, so leaving the old values
        /// would snap the window back.
        /// </summary>
        void KeepWindowSize()
        {
            if (GameForm.WindowState == FormWindowState.Minimized)
                return;
            var client = GameForm.ClientSize;
            if (client.Width < 1 || client.Height < 1)
                return;
            GameWindowSize = new Point(client.Width, client.Height);
            GraphicsDeviceManager.PreferredBackBufferWidth = client.Width;
            GraphicsDeviceManager.PreferredBackBufferHeight = client.Height;
            EditorResizeRequested = true;
        }
        [CallOnThread("Updater")]
        public void ToggleFullScreen()
        {
            ToggleFullScreenRequested = true;
        }

        [CallOnThread("Render")]
        [CallOnThread("Updater")]
        public void ComputeFPS(float elapsedRealTime)
        {
            if (elapsedRealTime < 0.001)
                return;

            FrameRate.Update(elapsedRealTime, 1f / elapsedRealTime);
            FrameTime.Update(elapsedRealTime, elapsedRealTime);
        }
    }
}
