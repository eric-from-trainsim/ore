// ORE - Other Route Editor
// File: Viewport/ShapeView.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 04:41 UTC  Created. User: a 3D view of shapes and trains apart from the route: orbit, zoom, and a focal point that can be
//                         moved. It has its own graphics device on its own panel and draws only when something changed, so the
//                         route's 3D view is not slowed down.
//   2026-12-28 06:10 UTC  User: track under the models, and an offset for each of them (ShownFile). Side by side only gives the first offsets.
//   2026-12-28 06:28 UTC  User: parts and textures can be switched off (ShownFile.Switches); a box round the part chosen in the list; Fit takes what is left.
//   2026-12-28 06:31 UTC  User: animations (ShownFile.Motions), a clock that moves them.
//   2026-12-28 06:36 UTC  Missing and unreadable textures of each file, for the log.
//   2026-12-28 12:40 UTC  User: track 0.3 m lower (the grid lies at its foot); overhead wire; several files start in one place.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using BoundingBox = Microsoft.Xna.Framework.BoundingBox;
using MathHelper = Microsoft.Xna.Framework.MathHelper;
using Matrix = Microsoft.Xna.Framework.Matrix;
using Ray = Microsoft.Xna.Framework.Ray;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace ORE
{
    /// <summary>One file at its place in the view.</summary>
    public sealed class ShownFile
    {
        public ViewedFile File;
        /// <summary>To the right, up and forward, in metres from the middle of the view.</summary>
        public float Side, Up, Along;
        /// <summary>Side as it was arranged: the track stays there when the model is moved.</summary>
        internal float Home;
        internal Matrix Place = Matrix.Identity;
        readonly Dictionary<ViewedShape, ShapeSwitches> Switched = new Dictionary<ViewedShape, ShapeSwitches>();
        /// <summary>What is switched off in one of its shapes. The same shape twice in a train is switched together.</summary>
        List<ShownMotion> motions;
        /// <summary>Its animations.</summary>
        public List<ShownMotion> Motions => motions ??= ShownMotion.Of(File);
        public ShapeSwitches Switches(ViewedShape shape) => Switched.TryGetValue(shape, out var s) ? s : Switched[shape] = new ShapeSwitches();
    }


    /// <summary>A floating label projected from a 3D point inside ShapeView (ORTS F6/F7 style).</summary>
    public sealed class ViewLabel
    {
        public Vector3 Position;
        public string Text = "";
    }



    /// <summary>Draws the files of the shape viewer. UI thread only.</summary>
    public sealed class ShapeView : Control
    {
        readonly List<ShownFile> Files = new List<ShownFile>();
        ViewedTrack track;
        readonly List<ViewedPiece> TrackPieces = new List<ViewedPiece>();
        readonly Dictionary<ViewedLevel, VertexBuffer> Buffers = new Dictionary<ViewedLevel, VertexBuffer>();
        readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Where the texture of a shape in a folder is; "" = missing. Emptied when the texture version changes.</summary>
        readonly Dictionary<string, string> Found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> Waiting = new Queue<string>();
        readonly Timer Loader = new Timer { Interval = 15 };
        readonly int Samples;
        GraphicsDevice Device;
        AlphaTestEffect Effect;
        BasicEffect Lines;
        Texture2D White;
        string DeviceError;
        string version = "";
        int level;
        bool sideBySide, showGrid = true, bothSides, wireframe;
        float brightness = 1, shade = 0.45f;



        // Camera: round Centre at Distance; yaw 0 looks at the front of a vehicle.
        Vector3 Centre;
        float Yaw = 0.6f, Pitch = 0.3f, Distance = 20;
        Point Last;
        MouseButtons Dragging;
        long MarkerUntil;

        /// <summary>The picture was changed by the mouse or the keys, or a texture came in.</summary>
        public event Action Changed;

        /// <summary>When true, left-drag pans horizontally instead of orbiting in 3D.</summary>
        public bool LockRotation { get; set; }

        SamplerState Repeat, Mirror, Clamp;
        static SamplerState Sampler(TextureAddressMode mode) => new SamplerState { AddressU = mode, AddressV = mode, AddressW = mode, Filter = TextureFilter.Anisotropic, MaxAnisotropy = 8 };

        /// <summary>samples = anti-aliasing samples (0, 2, 4, 8).</summary>
        public ShapeView(int samples)
        {
            Samples = samples;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable | ControlStyles.StandardDoubleClick, true);
            TabStop = true;
            Loader.Tick += (s, e) => LoadTextures();
            Animator.Tick += (s, e) => Step();
        }

        #region What is shown
        readonly System.Windows.Forms.Timer Animator = new System.Windows.Forms.Timer { Interval = 15 };
        readonly Stopwatch Clock = Stopwatch.StartNew();
        TimeSpan Before;

        /// <summary>An animation was switched on, off or to a loop.</summary>
        public void Animate() { if (!Animator.Enabled) { Before = Clock.Elapsed; Animator.Start(); } }

        void Step()
        {
            // After a stop of the program the animation goes on, it does not catch up.
            var now = Clock.Elapsed; var seconds = (float)Math.Min(0.25, (now - Before).TotalSeconds); Before = now;
            var going = false;
            foreach (var f in Files)
            {
                var moved = false;
                foreach (var m in f.Motions) { moved |= m.Step(seconds); going |= !m.Still; }
                if (moved) foreach (var shape in f.File.Pieces.Select(p => p.Shape).Distinct()) f.Switches(shape).Pose(shape, f.Motions);
                if (moved) Invalidate();
            }
            if (!going) Animator.Stop();
        }

        public void Show(List<ShownFile> files, bool fit)
        {
            Files.Clear();
            Files.AddRange(files);
            Settle();
            FindTextures();
            if (fit) Fit(); else Invalidate();
        }

        /// <summary>The track under the models, or null.</summary>
        public ViewedTrack Track { get => track; set { track = value; Settle(); FindTextures(); Fit(); } }
        public int TrackCount => TrackPieces.Count;

        /// <summary>Puts files next to each other, each one right of all before it, or all at the middle. from = the first one to be placed.</summary>
        public void Arrange(List<ShownFile> files, int from = 0)
        {
            if (!sideBySide) { foreach (var f in files.Skip(from)) f.Side = f.Home = 0; return; }
            (float Left, float Right) Room(ShownFile f)
            {
                var box = f.File.Box(0);
                return track == null ? (box.Min.X, box.Max.X) : (Math.Min(box.Min.X, track.Left), Math.Max(box.Max.X, track.Right));
            }
            for (var i = from; i < files.Count; i++)
            {
                if (i == 0) { files[i].Side = files[i].Home = 0; continue; }
                var (left, right) = Room(files[i]);
                files[i].Side = files[i].Home = files.Take(i).Max(f => Math.Max(f.Side, f.Home) + Room(f).Right) + Math.Max(1f, (right - left) * 0.15f) - left;
            }
        }

        /// <summary>An offset was changed: the same view, the models and the track at their new places.</summary>
        public void Moved() { Settle(); Invalidate(); }

        void Settle()
        {
            foreach (var f in Files) f.Place = Matrix.CreateTranslation(f.Side, f.Up, -f.Along);
            TrackPieces.Clear();
            Wires.Clear();
            var shown = Files.Where(f => f.File.Pieces.Count > 0).ToList();
            // Side by side: every model has its own track and wire. In one place: one for all of them.
            foreach (var row in shown.GroupBy(f => sideBySide ? f : shown[0]))
            {
                float from = row.Min(f => f.File.Box(0).Min.Z), to = row.Max(f => f.File.Box(0).Max.Z), movedFrom = row.Min(f => f.File.Box(0).Min.Z - f.Along), movedTo = row.Max(f => f.File.Box(0).Max.Z - f.Along);
                if (track != null) TrackPieces.AddRange(track.Under(from, to, row.Key.Home, movedFrom, movedTo));
                Wires.Add((row.Key.Home, Math.Min(from, movedFrom) - 2, Math.Max(to, movedTo) + 2));
            }
            // Buffers of what is no longer shown.
            var levels = new HashSet<ViewedLevel>(AllPieces.SelectMany(p => p.Piece.Shape.Levels));
            foreach (var gone in Buffers.Keys.Where(k => !levels.Contains(k)).ToList()) { Buffers[gone].Dispose(); Buffers.Remove(gone); }
        }

        // The overhead wire of each row: X, and from Z to Z.
        readonly List<(float X, float From, float To)> Wires = new List<(float, float, float)>();
        bool showWire;
        float wireHeight = 6;
        public bool ShowWire { get => showWire; set { if (showWire == value) return; showWire = value; Fit(); } }
        /// <summary>Above the foot of the track, as OverheadWireHeight in the .trk file.</summary>
        public float WireHeight { get => wireHeight; set { if (wireHeight == value) return; wireHeight = value; Invalidate(); } }
        /// <summary>The wire as the viewer draws it: height 0 of the models is the top of the rails.</summary>
        public float WireY => wireHeight - ViewedTrack.RailHeight;

        /// <summary>A wire 2 cm thick, as thick as the one of Open Rails; from far away a line.</summary>
        void DrawWire(Matrix view, Matrix projection)
        {
            var color = shade > 0.3f ? new XnaColor(0.06f, 0.06f, 0.06f) : new XnaColor(0.75f, 0.75f, 0.75f);
            var lines = new List<VertexPositionColor>();
            foreach (var w in Wires)
                foreach (var (x, y) in new[] { (-0.01f, 0f), (0.01f, 0f), (-0.01f, 0.02f), (0.01f, 0.02f) })
                    foreach (var z in new[] { w.From, w.To }) lines.Add(new VertexPositionColor(new Vector3(w.X + x, WireY + y, z), color));
            DrawLines(lines, view, projection, DepthStencilState.Default);
        }

        IEnumerable<(ViewedPiece Piece, Matrix World, ViewedLevel Shape, ShapeSwitches Off)> AllPieces =>
            Files.SelectMany(f => f.File.Pieces.Select(p => (p, p.World * f.Place, p.Shape.Level(level), f.Switches(p.Shape)))).Concat(TrackPieces.Select(p => (p, p.World, p.Shape.Level(0), AllOn)));
        static readonly ShapeSwitches AllOn = new ShapeSwitches();

        bool hideFaces;
        /// <summary>Faces whose texture is switched off are left out; else they are drawn plain.</summary>
        public bool HideFaces { get => hideFaces; set { hideFaces = value; Invalidate(); } }
        bool Visible_(ViewedPart part, ShapeSwitches off) => !off.Any || off.PartOn(part.Node) && (!hideFaces || off.TextureOn(part.Node, part.Texture));

        // The entry chosen in the list of parts: a box round it.
        ShownFile MarkedFile;
        ViewedShape MarkedShape;
        Func<ViewedPart, bool> Marked;
        public void Mark(ShownFile file, ViewedShape shape, Func<ViewedPart, bool> parts) { MarkedFile = file; MarkedShape = shape; Marked = parts; Invalidate(); }

        void DrawMarked(Matrix view, Matrix projection)
        {
            if (Marked == null || !Files.Contains(MarkedFile)) return;
            var parts = MarkedShape.Level(level).Parts.Where(Marked).ToList();
            if (parts.Count == 0) return;
            var off = MarkedFile.Switches(MarkedShape);
            var box = BoundingBox.CreateFromPoints(parts.SelectMany(p => { var at = off.At(p.Node); return p.Box.GetCorners().Select(x => Vector3.Transform(x, at)); }));
            var c = box.GetCorners();
            var color = shade > 0.6f ? XnaColor.Black : XnaColor.White;
            var lines = new List<VertexPositionColor>();
            foreach (var piece in MarkedFile.File.Pieces.Where(p => p.Shape == MarkedShape))
            {
                var at = c.Select(x => new VertexPositionColor(Vector3.Transform(x, piece.World * MarkedFile.Place), color)).ToArray();
                for (var i = 0; i < 4; i++) lines.AddRange(new[] { at[i], at[(i + 1) % 4], at[i + 4], at[(i + 1) % 4 + 4], at[i], at[i + 4] });
            }
            DrawLines(lines, view, projection, DepthStencilState.None);
        }

        /// <summary>The texture file that is in use for a name in a shape; null = missing.</summary>
        public string FileOf(ViewedPiece piece, string texture) => Found.TryGetValue(Key(piece, texture), out var file) && file.Length > 0 ? file : null;

        void FindTextures()
        {
            Found.Clear();
            Waiting.Clear();
            foreach (var piece in AllPieces.Select(p => p.Piece))
                foreach (var name in piece.Shape.Textures)
                {
                    var key = Key(piece, name);
                    if (Found.ContainsKey(key)) continue;
                    var file = ShapeViewerLoader.TextureFile(piece.TextureFolders, name, version) ?? "";
                    Found[key] = file;
                    if (file.Length > 0 && !Textures.ContainsKey(file) && !Waiting.Contains(file)) Waiting.Enqueue(file);
                }
            if (Effect != null && !Effect.IsDisposed) Effect.Texture = White;
            if (Device != null && !Device.IsDisposed) Device.Textures[0] = null;
            var used = new HashSet<string>(Found.Values, StringComparer.OrdinalIgnoreCase);
            foreach (var gone in Textures.Keys.Where(k => !used.Contains(k)).ToList()) { Textures[gone]?.Dispose(); Textures.Remove(gone); }
            if (Waiting.Count > 0)
            {
                LoadTextures();
                if (Waiting.Count > 0) Loader.Start();
            }
            Changed?.Invoke();
        }

        static string Key(ViewedPiece piece, string texture) => piece.TextureFolders[0] + "|" + texture;

        /// <summary>Textures the shapes name but that are not there.</summary>
        public List<string> MissingTextures => AllPieces.Select(p => p.Piece).SelectMany(p => p.Shape.Textures.Where(t => Found.TryGetValue(Key(p, t), out var f) && f.Length == 0)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        /// <summary>The same for one file, with the shape that names each texture.</summary>
        public List<string> TextureProblems(ShownFile file)
        {
            var lines = new List<string>();
            foreach (var piece in file.File.Pieces.GroupBy(p => (p.Shape, p.TextureFolders[0])).Select(g => g.First()))
                foreach (var t in piece.Shape.Textures)
                {
                    if (!Found.TryGetValue(Key(piece, t), out var at)) continue;
                    var shape = Path.GetFileName(piece.Shape.File);
                    if (at.Length == 0) lines.Add("Error: " + shape + ": texture " + t + " is missing (looked in " + string.Join("; ", piece.TextureFolders) + ")");
                    else if (Textures.TryGetValue(at, out var read) && read == null) lines.Add("Error: " + shape + ": texture " + at + " can't be read" + (Unread.TryGetValue(at, out var why) ? ": " + why : ""));
                }
            return lines;
        }
        readonly Dictionary<string, string> Unread = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal const string LogMark = "ORE shape viewer: ";

        public List<string> UnreadTextures => Textures.Where(t => t.Value == null).Select(t => Path.GetFileName(t.Key)).ToList();
        public int TextureCount => Found.Values.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        public int TexturesWaiting => Waiting.Count;

        public string TextureVersion { get => version; set { if (version == value) return; version = value; FindTextures(); Invalidate(); } }
        public int Level { get => level; set { level = Math.Max(0, value); Invalidate(); } }
        public bool SideBySide { get => sideBySide; set { if (sideBySide == value) return; sideBySide = value; } }
        public bool ShowGrid { get => showGrid; set { showGrid = value; Invalidate(); } }
        public bool BothSides { get => bothSides; set { bothSides = value; Invalidate(); } }
        public bool Wireframe { get => wireframe; set { wireframe = value; Invalidate(); } }
        /// <summary>Light on the model, 1 = normal.</summary>
        public float Brightness { get => brightness; set { brightness = value; Invalidate(); } }
        /// <summary>Grey of the background, 0 to 1.</summary>
        public float Shade { get => shade; set { shade = value; Invalidate(); } }

        /// <summary>Uses flat orthographic projection (no perspective/fisheye distortion).</summary>
        public bool Orthographic { get; set; }
        #endregion

        #region Camera
        BoundingBox Box
        {
            get
            {
                var points = Files.Where(f => f.File.Pieces.Count > 0).SelectMany(f => f.File.Box(level).GetCorners().Select(c => Vector3.Transform(c, f.Place))).ToList();
                return points.Count == 0 ? new BoundingBox(-Vector3.One, Vector3.One) : BoundingBox.CreateFromPoints(points);
            }
        }

        Vector3 Direction => new Vector3((float)(Math.Sin(Yaw) * Math.Cos(Pitch)), (float)Math.Sin(Pitch), (float)(-Math.Cos(Yaw) * Math.Cos(Pitch)));
        Vector3 Eye => Centre + Direction * Distance;
        Vector3 Right_ => new Vector3((float)-Math.Cos(Yaw), 0, (float)-Math.Sin(Yaw));
        Vector3 Up_ => Vector3.Cross(Right_, -Direction);
        float Aspect => Math.Max(1, Width) / (float)Math.Max(1, Height);
        const float FieldOfView = MathHelper.PiOver4;

        Matrix View => Matrix.CreateLookAt(Eye, Centre, Up_);
        Matrix Projection
        {
            get
            {
                var box = Box;
                var far = Vector3.Distance(Eye, (box.Min + box.Max) / 2) + (box.Max - box.Min).Length() + 50;
                if (Orthographic)
                {
                    float orthoHeight = Math.Max(1f, 2f * Distance * (float)Math.Tan(FieldOfView / 2f));
                    float orthoWidth = orthoHeight * Aspect;
                    return Matrix.CreateOrthographic(orthoWidth, orthoHeight, -500f, far);
                }
                return Matrix.CreatePerspectiveFieldOfView(FieldOfView, Aspect, Math.Max(0.01f, Math.Min(Distance * 0.02f, 0.5f)), far);
            }
        }

        /// <summary>The whole model in view, from the same side; the focal point goes to its middle.</summary>
        public void Fit()
        {
            // Only what is not switched off, so that a single part fills the view too.
            var seen = AllPieces.Take(Files.Sum(f => f.File.Pieces.Count)).SelectMany(p => p.Shape.Parts.Where(x => Visible_(x, p.Off)).SelectMany(x => { var at = p.Off.At(x.Node) * p.World; return x.Box.GetCorners().Select(c => Vector3.Transform(c, at)); })).ToList();
            var box = seen.Count == 0 ? Box : BoundingBox.CreateFromPoints(seen);
            if (showWire && Files.Count > 0) box = new BoundingBox(box.Min, new Vector3(box.Max.X, Math.Max(box.Max.Y, WireY + 0.1f), box.Max.Z));
            Centre = (box.Min + box.Max) / 2;
            // Each corner has to be inside the picture, in both directions.
            var tanY = (float)Math.Tan(FieldOfView / 2) * 0.92f;
            var tanX = tanY * Aspect;
            var need = 0.2f;
            foreach (var corner in box.GetCorners())
            {
                var v = corner - Centre;
                var towards = Vector3.Dot(v, Direction);
                need = Math.Max(need, towards + Math.Max(Math.Abs(Vector3.Dot(v, Right_)) / tanX, Math.Abs(Vector3.Dot(v, Up_)) / tanY));
            }
            Distance = need;
            Invalidate();
        }

        public void LookFrom(float yaw, float pitch) { Yaw = yaw; Pitch = pitch; Fit(); }

        /// <summary>Captures the current camera state so edits can preserve zoom and scroll.</summary>
        public (float Yaw, float Pitch, Vector3 Centre, float Distance) CaptureCamera() =>
            (Yaw, Pitch, Centre, Distance);

        /// <summary>Restores a previously captured camera state.</summary>
        public void RestoreCamera((float Yaw, float Pitch, Vector3 Centre, float Distance) state)
        {
            Yaw = state.Yaw;
            Pitch = state.Pitch;
            Centre = state.Centre;
            Distance = MathHelper.Clamp(state.Distance, 0.05f, 20000f);
            Invalidate();
        }

        /// <summary>Sets orbit angle, focal point, and distance directly without fitting the whole scene.</summary>
        public void LookAt(float yaw, float pitch, Vector3 centre, float distance)
        {
            Yaw = yaw;
            Pitch = pitch;
            Centre = centre;
            Distance = MathHelper.Clamp(distance, 0.05f, 20000f);
            Invalidate();
        }

        void Orbit(float yaw, float pitch)
        {
            Yaw = MathHelper.WrapAngle(Yaw + yaw);
            Pitch = MathHelper.Clamp(Pitch + pitch, -MathHelper.PiOver2, MathHelper.PiOver2);
            Invalidate();
        }

        void Zoom(float steps)
        {
            Distance = MathHelper.Clamp(Distance * (float)Math.Pow(0.88, steps), 0.05f, 20000);
            Invalidate();
        }

        /// <summary>Moves the focal point across the picture, by pixels.</summary>
        void MoveFocus(float right, float up)
        {
            var perPixel = 2 * Distance * (float)Math.Tan(FieldOfView / 2) / Math.Max(1, Height);
            Centre += (Right_ * right + Up_ * up) * perPixel;
            Marker();
        }

        void Marker() { MarkerUntil = Environment.TickCount64 + 1500; Invalidate(); Loader.Start(); }

        /// <summary>The focal point goes to the place on the model under the pointer.</summary>
        bool FocusAt(Point at)
        {
            var view = new Viewport(0, 0, Math.Max(1, Width), Math.Max(1, Height));
            var near = view.Unproject(new Vector3(at.X, at.Y, 0), Projection, View, Matrix.Identity);
            var far = view.Unproject(new Vector3(at.X, at.Y, 1), Projection, View, Matrix.Identity);
            var best = float.MaxValue;
            foreach (var (p, world, shape, off) in AllPieces)
            {
                Ray Seen(Matrix place)
                {
                    var back = Matrix.Invert(place);
                    var from = Vector3.Transform(near, back);
                    return new Ray(from, Vector3.Normalize(Vector3.Transform(far, back) - from));
                }
                var ray = Seen(world);
                if (!off.Moves && ray.Intersects(shape.Box) == null) continue;
                var v = shape.Vertices;
                foreach (var part in shape.Parts.Where(x => Visible_(x, off)))
                {
                    if (off.Moves) ray = Seen(off.At(part.Node) * world);
                    if (ray.Intersects(part.Box) == null) continue;
                    for (var i = part.First; i + 2 < part.First + part.Count; i += 3)
                    {
                        // Moeller-Trumbore; the pieces are never scaled, so the length along the ray is the same in all of them.
                        Vector3 a = v[i].Position, e1 = v[i + 1].Position - a, e2 = v[i + 2].Position - a, h = Vector3.Cross(ray.Direction, e2);
                        var d = Vector3.Dot(e1, h);
                        if (Math.Abs(d) < 1e-9f) continue;
                        var s = ray.Position - a;
                        var u = Vector3.Dot(s, h) / d;
                        if (u < 0 || u > 1) continue;
                        var q = Vector3.Cross(s, e1);
                        var w = Vector3.Dot(ray.Direction, q) / d;
                        if (w < 0 || u + w > 1) continue;
                        var t = Vector3.Dot(e2, q) / d;
                        if (t > 0 && t < best) best = t;
                    }
                }
            }
            if (best == float.MaxValue) return false;
            var eye = Eye;
            Centre = near + Vector3.Normalize(far - near) * best;
            Distance = Math.Max(0.05f, Vector3.Distance(eye, Centre));
            Marker();
            return true;
        }
        #endregion

        #region Mouse and keys
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            Last = e.Location;
            Dragging = e.Button;
            Capture = true;
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { Dragging = MouseButtons.None; base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) Dragging = MouseButtons.None; base.OnMouseCaptureChanged(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Dragging == MouseButtons.None) return;
            float dx = e.X - Last.X, dy = e.Y - Last.Y;
            if (dx == 0 && dy == 0) return;
            Last = e.Location;
            if (Dragging == MouseButtons.Left && ModifierKeys != Keys.Shift && !LockRotation) Orbit(dx * 0.008f, dy * 0.008f);
            else if (LockRotation) MoveFocus(-dx, 0);
            else MoveFocus(-dx, dy);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Zoom(e.Delta / 120f * (ModifierKeys == Keys.Shift ? 3 : ModifierKeys == Keys.Control ? 0.25f : 1));
            if (e is HandledMouseEventArgs h) h.Handled = true;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) FocusAt(e.Location);
            base.OnMouseDoubleClick(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var x = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0;
            var y = e.KeyCode == Keys.Up ? 1 : e.KeyCode == Keys.Down ? -1 : 0;
            e.Handled = true;
            if (x != 0 || y != 0)
            {
                if (LockRotation) MoveFocus(x * 20, 0);
                else if (e.Shift) MoveFocus(x * 20, y * 20);
                else Orbit(-x * 0.08f, y * 0.08f);
            }
            else if (e.KeyCode == Keys.PageUp || e.KeyCode == Keys.Add || e.KeyCode == Keys.Oemplus) Zoom(1);
            else if (e.KeyCode == Keys.PageDown || e.KeyCode == Keys.Subtract || e.KeyCode == Keys.OemMinus) Zoom(-1);
            else if (e.KeyCode == Keys.F || e.KeyCode == Keys.Home) Fit();
            else e.Handled = false;
            base.OnKeyDown(e);
        }
            /// <summary>Moves the camera focal point along Z without changing orbit or zoom.</summary>
            public void FocusAlongZ(float z)
            {
                Centre = new Vector3(Centre.X, Centre.Y, z);
                Invalidate();
            }
        
        #endregion

        #region Drawing
        bool Ready()
        {
            if (Device != null && !Device.IsDisposed) return true;
            if (DeviceError != null || !IsHandleCreated) return false;
            try
            {
                var adapter = GraphicsAdapter.DefaultAdapter;
                Device = new GraphicsDevice(adapter, adapter.IsProfileSupported(GraphicsProfile.HiDef) ? GraphicsProfile.HiDef : GraphicsProfile.Reach, new PresentationParameters
                {
                    DeviceWindowHandle = Handle,
                    BackBufferWidth = Math.Max(1, Width),
                    BackBufferHeight = Math.Max(1, Height),
                    IsFullScreen = false,
                    BackBufferFormat = SurfaceFormat.Color,
                    DepthStencilFormat = DepthFormat.Depth24Stencil8,
                    MultiSampleCount = Samples,
                    PresentationInterval = PresentInterval.Immediate,
                });
                Effect = new AlphaTestEffect(Device) { VertexColorEnabled = true };
                Lines = new BasicEffect(Device) { VertexColorEnabled = true };
                White = new Texture2D(Device, 1, 1);
                White.SetData(new[] { XnaColor.White });
                Repeat = Sampler(TextureAddressMode.Wrap);
                Mirror = Sampler(TextureAddressMode.Mirror);
                Clamp = Sampler(TextureAddressMode.Clamp);
                Sprites = new SpriteBatch(Device);
                return true;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE shape viewer: no 3D picture: {0}", error);
                DeviceError = "The 3D picture could not be started: " + error.Message;
                Release();
                return false;
            }
        }

        void Release()
        {
            foreach (var b in Buffers.Values) b.Dispose();
            Buffers.Clear();
            foreach (var t in Textures.Values) t?.Dispose();
            Textures.Clear();
            ClearLabelTextures();
            Sprites?.Dispose();
            Sprites = null;
            Repeat?.Dispose(); Mirror?.Dispose(); Clamp?.Dispose();
            Repeat = Mirror = Clamp = null;
            Effect?.Dispose(); Lines?.Dispose(); White?.Dispose(); Device?.Dispose();
            Effect = null; Lines = null; White = null; Device = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Loader.Dispose(); Animator.Dispose(); Release(); }
            base.Dispose(disposing);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }

        /// <summary>A few textures at a time, so the windows keep working.</summary>
        void LoadTextures()
        {
            var clock = Stopwatch.StartNew();
            var before = Waiting.Count;
            while (Waiting.Count > 0 && clock.ElapsedMilliseconds < 12 && Ready())
            {
                var file = Waiting.Dequeue();
                if (Textures.ContainsKey(file)) continue;
                Texture2D texture = null;
                try
                {
                    if (file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) DDSLib.DDSFromFile(file, Device, true, out texture, false);
                    else texture = AceFile.Texture2DFromFile(Device, file);
                }
                catch (Exception error) { Unread[file] = error.Message; Trace.TraceWarning(LogMark + "texture {0} not read: {1}", file, error.Message); }
                Textures[file] = texture;
            }
            var marking = MarkerUntil > 0;
            if (marking && Environment.TickCount64 > MarkerUntil) { MarkerUntil = 0; Invalidate(); }
            if ((Waiting.Count == 0 || !Ready()) && MarkerUntil == 0) Loader.Stop();
            if (before != Waiting.Count) { Invalidate(); if (Waiting.Count == 0) Changed?.Invoke(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 1 || Height < 1) return;
            if (!Ready())
            {
                e.Graphics.Clear(SystemColors.ControlDark);
                TextRenderer.DrawText(e.Graphics, DeviceError ?? "", Font, ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            try
            {
                var pp = Device.PresentationParameters;
                if (pp.BackBufferWidth != Width || pp.BackBufferHeight != Height)
                {
                    pp.BackBufferWidth = Width; pp.BackBufferHeight = Height;
                    Device.Reset(pp);
                }
                Draw();
                Device.Present();
            }
            catch (Exception error)
            {
                // A graphics driver that was restarted: begin again with the next picture, once.
                Trace.TraceWarning("ORE shape viewer: {0}", error);
                var again = Buffers.Count > 0;
                Release();
                if (again) { FindTextures(); Invalidate(); } else DeviceError = "The 3D picture could not be drawn: " + error.Message;
            }
        }

        void Draw()
        {
            Device.Viewport = new Viewport(0, 0, Width, Height);
            var grey = new XnaColor(shade, shade, shade);
            Device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, grey, 1, 0);
            Matrix view = View, projection = Projection;
            Effect.View = view; Effect.Projection = projection;
            Effect.DiffuseColor = new Vector3(brightness);
            using (var raster = new RasterizerState { CullMode = bothSides || wireframe ? CullMode.None : CullMode.CullCounterClockwiseFace, FillMode = wireframe ? FillMode.WireFrame : FillMode.Solid, MultiSampleAntiAlias = Samples > 0 })
            {
                Device.RasterizerState = raster;
                Device.DepthStencilState = DepthStencilState.Default;
                Device.BlendState = BlendState.Opaque;
                DrawParts(false);
                if (showGrid) DrawGrid(view, projection);
                if (showWire) DrawWire(view, projection);
                Device.RasterizerState = raster;
                // See-through parts last, the farthest shape first.
                DrawParts(true);
                Device.DepthStencilState = DepthStencilState.Default;
                Device.BlendState = BlendState.Opaque;
            }
            DrawMarked(view, projection);
            if (MarkerUntil > 0) DrawMarker(view, projection);
            if (Labels.Count > 0) DrawLabels(view, projection);

            Device.RasterizerState = RasterizerState.CullCounterClockwise;


        }

        /// <summary>Draws the solid parts, or the see-through edges of the blended ones.</summary>
        void DrawParts(bool clear)
        {
            var eye = Eye;
            var pieces = AllPieces;
            if (clear) pieces = pieces.OrderByDescending(p => Vector3.DistanceSquared(eye, Vector3.Transform((p.Shape.Box.Min + p.Shape.Box.Max) / 2, p.World)));
            var night = version.Equals("Night", StringComparison.OrdinalIgnoreCase);
            foreach (var (piece, world, shape, off) in pieces)
            {
                if (clear && !shape.Parts.Any(p => p.Blend)) continue;
                if (!Buffers.TryGetValue(shape, out var buffer))
                {
                    Buffers[shape] = buffer = new VertexBuffer(Device, VertexPositionColorTexture.VertexDeclaration, shape.Vertices.Length, BufferUsage.WriteOnly);
                    buffer.SetData(shape.Vertices);
                }
                Device.SetVertexBuffer(buffer);
                Effect.World = world;
                for (var at = 0; at < shape.Parts.Count; at++)
                {
                    var part = shape.Parts[at];
                    if (clear && !part.Blend || !clear && part.Add || part.Night && !night || !Visible_(part, off)) continue;
                    // Named parts of the same look in one go: a long train has thousands of them.
                    var textured = off.TextureOn(part.Node, part.Texture);
                    var count = part.Count;
                    var place = off.At(part.Node);
                    if (off.Moves) Effect.World = place * world;
                    while (at + 1 < shape.Parts.Count && shape.Parts[at + 1] is ViewedPart next && next.Look == part.Look && next.Look.Length > 0 && next.First == part.First + count
                        && Visible_(next, off) && off.TextureOn(next.Node, next.Texture) == textured && (!off.Moves || off.At(next.Node) == place)) { count += next.Count; at++; }
                    Texture2D texture = null;
                    if (textured && part.Texture.Length > 0 && Found.TryGetValue(Key(piece, part.Texture), out var file)) Textures.TryGetValue(file, out texture);
                    Effect.Texture = texture ?? White;
                    // As Open Rails: the solid middle of a blended part first, then its see-through edges.
                    Effect.AlphaFunction = clear ? CompareFunction.Greater : part.Blend || part.Cut ? CompareFunction.GreaterEqual : CompareFunction.Always;
                    Effect.ReferenceAlpha = clear ? 10 : part.Blend ? 250 : 200;
                    if (clear) { Device.BlendState = part.Add ? BlendState.Additive : BlendState.NonPremultiplied; Device.DepthStencilState = DepthStencilState.DepthRead; }
                    Device.SamplerStates[0] = part.Address == 2 ? Mirror : part.Address >= 3 ? Clamp : Repeat;
                    foreach (var pass in Effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        Device.DrawPrimitives(PrimitiveType.TriangleList, part.First, count / 3);
                    }
                }
            }
        }

        void DrawLines(List<VertexPositionColor> lines, Matrix view, Matrix projection, DepthStencilState depth)
        {
            if (lines.Count < 2) return;
            Device.DepthStencilState = depth;
            Device.RasterizerState = RasterizerState.CullNone;
            Lines.World = Matrix.Identity; Lines.View = view; Lines.Projection = projection;
            foreach (var pass in Lines.CurrentTechnique.Passes)
            {
                pass.Apply();
                Device.DrawUserPrimitives(PrimitiveType.LineList, lines.ToArray(), 0, lines.Count / 2);
            }
            Device.DepthStencilState = DepthStencilState.Default;
        }

        /// <summary>A line every metre (or every yard) at height 0 or at the foot of the track, every tenth one stronger; larger squares for a long train.</summary>
        void DrawGrid(Matrix view, Matrix projection)
        {
            var box = Box;
            var reach = Math.Max(box.Max.X - box.Min.X, box.Max.Z - box.Min.Z);
            var step = Units.Imperial ? 0.9144f : 1f;
            while (reach / step > 120) step *= 10;
            var margin = Math.Max(step * 3, reach * 0.1f);
            int x0 = (int)Math.Floor((box.Min.X - margin) / step), x1 = (int)Math.Ceiling((box.Max.X + margin) / step), z0 = (int)Math.Floor((box.Min.Z - margin) / step), z1 = (int)Math.Ceiling((box.Max.Z + margin) / step);
            var y = track == null ? 0 : -ViewedTrack.RailHeight;
            var lines = new List<VertexPositionColor>();
            XnaColor Grey(int i) { var g = shade > 0.5f ? shade - (i % 10 == 0 ? 0.25f : 0.09f) : shade + (i % 10 == 0 ? 0.25f : 0.09f); return new XnaColor(g, g, g); }
            void Line(float ax, float az, float bx, float bz, XnaColor c) { lines.Add(new VertexPositionColor(new Vector3(ax, y, az), c)); lines.Add(new VertexPositionColor(new Vector3(bx, y, bz), c)); }
            for (var x = x0; x <= x1; x++) Line(x * step, z0 * step, x * step, z1 * step, Grey(x));
            for (var z = z0; z <= z1; z++) Line(x0 * step, z * step, x1 * step, z * step, Grey(z));
            DrawLines(lines, view, projection, DepthStencilState.Default);
        }

        /// <summary>The focal point as a small cross, in front of everything, while it moves.</summary>
        void DrawMarker(Matrix view, Matrix projection)
        {
            var size = Distance * 0.03f;
            var lines = new List<VertexPositionColor>();
            foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
                foreach (var (end, colour) in new[] { (axis, XnaColor.White), (-axis, XnaColor.Black) })
                {
                    lines.Add(new VertexPositionColor(Centre, colour));
                    lines.Add(new VertexPositionColor(Centre + end * size, colour));
                }
            DrawLines(lines, view, projection, DepthStencilState.None);
        }
        #endregion

        readonly List<ViewLabel> Labels = new List<ViewLabel>();
        readonly Dictionary<string, Texture2D> LabelTextures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        SpriteBatch Sprites;
        bool showLabels = true;
        public bool ShowLabels { get => showLabels; set { if (showLabels == value) return; showLabels = value; Invalidate(); } }

        public void SetLabels(IEnumerable<ViewLabel> labels)
        {
            Labels.Clear();
            if (labels != null) Labels.AddRange(labels);
            ClearLabelTextures();
            Invalidate();
        }

        void ClearLabelTextures()
        {
            foreach (var t in LabelTextures.Values) t?.Dispose();
            LabelTextures.Clear();
        }

        void DrawLabels(Matrix view, Matrix projection)
        {
            if (Sprites == null || Device == null || Device.IsDisposed) return;
            var vp = Device.Viewport;

            Sprites.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            foreach (var label in Labels)
            {
                if (string.IsNullOrEmpty(label.Text)) continue;
                var screen = vp.Project(label.Position, projection, view, Matrix.Identity);
                if (screen.Z < 0f || screen.Z > 1f) continue;

                var tex = GetLabelTexture(label.Text);
                if (tex == null) continue;

                float x = (float)Math.Round(screen.X - tex.Width / 2f);
                float y = (float)Math.Round(screen.Y - tex.Height);
                if (x + tex.Width < 0 || x > Width || y + tex.Height < 0 || y > Height) continue;

                Sprites.Draw(tex, new Vector2(x, y), XnaColor.White);
            }
            Sprites.End();

            Device.DepthStencilState = DepthStencilState.Default;
            Device.BlendState = BlendState.Opaque;
        }

        Texture2D GetLabelTexture(string text)
        {
            if (LabelTextures.TryGetValue(text, out var existing) && !existing.IsDisposed)
                return existing;

            using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            Size measured;
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
            {
                var sz = g.MeasureString(text, font);
                measured = new Size((int)Math.Ceiling(sz.Width) + 10, (int)Math.Ceiling(sz.Height) + 4);
            }

            using var bmp = new Bitmap(measured.Width, measured.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(205, 32, 32, 32));
                using var border = new Pen(Color.FromArgb(230, 180, 180, 180));
                g.DrawRectangle(border, 0, 0, bmp.Width - 1, bmp.Height - 1);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, bmp.Width, bmp.Height), fmt);
            }

            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var bytes = new byte[Math.Abs(data.Stride) * bmp.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            bmp.UnlockBits(data);

            // GDI+ Format32bppArgb is BGRA in memory; swap R/B for MonoGame SurfaceFormat.Color (RGBA).
            for (int i = 0; i < bytes.Length; i += 4)
            {
                byte b = bytes[i];
                bytes[i] = bytes[i + 2];
                bytes[i + 2] = b;
            }

            var tex = new Texture2D(Device, bmp.Width, bmp.Height, false, SurfaceFormat.Color);
            tex.SetData(bytes);
            LabelTextures[text] = tex;
            return tex;
        }

        /// <summary>Returns the world Z coordinate on the X=0 plane under the pointer, or null.</summary>
        public float? WorldZAt(Point at)
        {
            if (Width < 1 || Height < 1) return null;
            var vp = new Viewport(0, 0, Width, Height);
            var near = vp.Unproject(new Vector3(at.X, at.Y, 0f), Projection, View, Matrix.Identity);
            var far = vp.Unproject(new Vector3(at.X, at.Y, 1f), Projection, View, Matrix.Identity);
            var dir = far - near;
            if (Math.Abs(dir.X) < 1e-6f) return null;
            float t = -near.X / dir.X;
            if (t < 0f) return null;
            return near.Z + dir.Z * t;
        }
    }
}
