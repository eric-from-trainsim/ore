// ORE - Other Route Editor
// File: Viewport/TerrainInput.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:48 UTC  Created (P5 terrain, build steps 3-8). Terrain mode in the 3D view (updater thread): the brush
//                         under the pointer for each tool (Height raise / lower (Shift) / raise to limit / set height /
//                         flatten / smooth; Samples select + pane values; Paint patch textures, Alt+click picks; Materials,
//                         Shift paints imagery back, Alt+click picks; Holes: click marks a corner, Shift+click restores,
//                         Enter applies, Esc drops; Water: brush sets patch water, Shift clears, Alt+click sets the tile's
//                         level from the ground), keys 1-6 (tools), [ ] (size), Shift+[ ] (intensity), E leaves terrain
//                         mode. F (also outside terrain mode) plans cut and fill for the selected track pieces and shows it
//                         (red = cut, green = fill, orange = steepened at the reach); F again or Enter applies it, Shift+F
//                         is terrain to track. Drawing: brush ring with its centre height, hole and sample previews, the
//                         cut and fill preview and View > Terrain wireframe (sample grid near the pointer).
//   2026-12-21 17:24 UTC  P7: the height import preview is drawn (posts every 32 m, red up / blue down, tile outlines);
//                         TerrainTileHere is public (Import heights uses it for "tile under the pointer").
//   2026-12-21 17:45 UTC  P8: PrepareTerrainFrame adds View > OSM overlay (OsmOverlay.Prepare) first; TerrainRestoreImagery
//                         puts the tile's imagery back on the patch under the pointer (Terrain pane, Paint).
//   2026-12-21 23:38 UTC  P6: terrain keys from the key map (EditorSelect leaves terrain mode, TerrainTool*, Brush*, TerrainApply / Cancel, CutFillToTrack / TerrainToTrack).
//   2026-12-22 17:48 UTC  Materials strokes use the brush type (Solid / Airbrush; about 16 dabs a second, each a fifth of
//                         the intensity). Paint along: TerrainPaintAlong.cs.
//   2026-12-22 18:48 UTC  Cut and fill messages name the key from the key map (now Y / Alt+Y).
//   2026-12-22 20:04 UTC  Cut and fill also fits the ground to buildings and platforms (G16); drag a rectangle in Samples (G20).
//   2026-12-22 20:47 UTC  Material painting shows at every dab, without rebuilding the tile.
//   2026-12-22 21:19 UTC  Erasing paint that is merged into the texture shows the original texture at once.
//   2026-12-23 17:05 UTC  User: B turns the brush on and off (BrushToggle); the Paint tool is called Patch.
//   2026-12-23 23:09 UTC  User: TerrainRepairDropouts (Tools > Repair terrain drop-outs), this tile or all tiles.
//   2026-12-26 01:05 UTC  User: Y does no preview. Y / Alt+Y and the menu entries shape the ground at once (CutFillSelection); the Preview buttons
//                         in the Terrain pane still show it first.
//   2026-12-26 03:27 UTC  User: water did not show. Turning water on in a tile without a water level gives it one that shows (same undo step), and a
//                         message says when the water lies under the ground.
//   2026-12-27 14:03 UTC  An edit the 3D view can't show is said once, and tried again.
//   2026-12-27 20:12 UTC  TerrainTileHere: with the pointer over a pane the tile where it was last in the 3D view, not the ground behind the button clicked.
//   2026-12-29 03:36 UTC  User: eraser for painted materials (key 7) and a square brush whose sides follow the camera (key 8); the square keeps its heading
//                         during a stroke, Ctrl keeps the stroke on a straight line. Orange-red outline while paint is taken off.
//   2026-12-29 03:49 UTC  Fixed: the brush outline was hidden under tiles with painted materials, because those are drawn later; it is drawn over the ground now.
//   2026-12-29 18:18 UTC  User: line tool for painted materials (key 9, PaintLineTool.cs).
//   2026-12-29 19:47 UTC  Capture of the ground inside the brush (MaterialCaptureTool.cs): key 0, or a click the button waits for (white outline).
//   2026-12-31 21:18 UTC  User: Shift+Y, cut and fill for the track inside the brush. Height strokes show in the next frame, without files in between.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ORE;
using ORE.Terrain;
using Orts.Simulation;
using ORTS.Common;
using OreTile = ORE.Terrain.TerrainTile;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        // Pointer on the ground (world metres, MSTS z north) and its height; valid while over terrain.
        bool TerrainPointerValid;
        double TerrainPointerX, TerrainPointerZ;
        float TerrainPointerY;
        BrushStroke TerrainStroke;
        MstsTerrainStore.Snapshot TerrainToolUndo;
        string TerrainToolDescription;
        double LastDabTicks, LastLiveTicks;
        /// <summary>Tiles fully refreshed for live paint in this stroke.</summary>
        readonly HashSet<(int, int)> LiveMapsMade = new HashSet<(int, int)>();
        /// <summary>Tiles shown without merged paint in this erasing stroke.</summary>
        readonly HashSet<(int, int)> Unmerged = new HashSet<(int, int)>();
        readonly Random PaintRandom = new Random();
        readonly HashSet<(int, int)> StrokeTiles = new HashSet<(int, int)>();
        // Holes: corners marked (true = hide, false = restore) until Enter.
        readonly Dictionary<(int TX, int TZ, int X, int Z), bool> PendingHoles = new Dictionary<(int, int, int, int), bool>();
        // Samples: selected samples.
        public readonly List<TerrainSampleRef> SelectedSamples = new List<TerrainSampleRef>();
        // Cut and fill preview.
        CutFillResult CutFillPlan;
        string CutFillMessage;

        static bool TShift => UserInput.IsKeyDown(Keys.LeftShift) || UserInput.IsKeyDown(Keys.RightShift);
        static bool TAlt => UserInput.IsKeyDown(Keys.LeftAlt) || UserInput.IsKeyDown(Keys.RightAlt);
        static bool TCtrl => UserInput.IsKeyDown(Keys.LeftControl) || UserInput.IsKeyDown(Keys.RightControl);

        void TerrainMessage(string text, bool warning = false) =>
            Viewer.Simulator.Confirmer?.Message(warning ? ConfirmLevel.Warning : ConfirmLevel.Information, text);

        /// <summary>B was pressed; the window turns the brush on or off (GameStateOreEditor.ToggleBrush).</summary>
        public volatile bool BrushToggleRequested;

        /// <summary>Updater thread: the cut and fill keys anywhere, everything else in terrain mode. True = the mouse was used.</summary>
        bool HandleTerrainInput()
        {
            var store = TerrainSession.Store;
            if (store == null) return false;
            TerrainSession.RetryFailed();
            FollowPaintLine();
            FollowCapture();
            TerrainViewer.EditorProblem ??= problem => TerrainMessage("The 3D view can't show the last terrain edit, ORE keeps trying. The edit itself is kept. (" + problem + ")", true);
            HandleCutFillKeys();
            FollowFocus();
            if (ORE.EditorKeys.Pressed("BrushToggle")) BrushToggleRequested = true;
            if (TerrainSession.Wireframe && !TerrainSession.Active) UpdateTerrainPointer();
            if (!TerrainSession.Active)
            {
                EndTerrainStroke();
                return false;
            }
            UpdateTerrainPointer();
            HandleCutFillInBrush();
            if (ORE.EditorKeys.Pressed("EditorSelect"))
            {
                EndTerrainStroke();
                TerrainSession.Active = false;
                TerrainSession.NotifyChanged();
                TerrainMessage("Brush off: clicks select objects again");
                return false;
            }
            var keys = new[] { "TerrainToolHeight", "TerrainToolSamples", "TerrainToolPaint", "TerrainToolMaterials", "TerrainToolHoles", "TerrainToolWater" };
            for (var i = 0; i < keys.Length; i++)
                if (ORE.EditorKeys.Pressed(keys[i]))
                {
                    EndTerrainStroke();
                    TerrainSession.Tool = (TerrainToolKind)i;
                    TerrainSession.NotifyChanged();
                    TerrainMessage("Terrain tool: " + TerrainSession.Tool);
                }
            if (ORE.EditorKeys.Pressed("TerrainEraser"))
            {
                EndTerrainStroke();
                // From another tool the key always brings the eraser.
                TerrainSession.Eraser = TerrainSession.Tool != TerrainToolKind.Materials || !TerrainSession.Eraser;
                TerrainSession.Tool = TerrainToolKind.Materials;
                TerrainSession.NotifyChanged();
                TerrainMessage(TerrainSession.Eraser ? "Eraser on: the brush takes painted materials off" : "Eraser off: the brush paints " + PaintName(TerrainSession.Material));
            }
            if (ORE.EditorKeys.Pressed("PaintBrushShape"))
            {
                EndTerrainStroke();
                TerrainSession.PaintShape = TerrainSession.PaintShape == PaintBrushShape.Square ? PaintBrushShape.Round : PaintBrushShape.Square;
                TerrainSession.Tool = TerrainToolKind.Materials;
                TerrainSession.NotifyChanged();
                TerrainMessage(TerrainSession.PaintShape == PaintBrushShape.Square ? "Square brush: its sides follow the camera. Ctrl keeps a stroke on a straight line" : "Round brush");
            }
            if (ORE.EditorKeys.Pressed("PaintLineToggle"))
            {
                EndTerrainStroke();
                // From another tool the key always brings the line.
                TerrainSession.PaintLine = TerrainSession.Tool != TerrainToolKind.Materials || !TerrainSession.PaintLine;
                TerrainSession.Tool = TerrainToolKind.Materials;
                TerrainSession.NotifyChanged();
                TerrainMessage(TerrainSession.PaintLine ? "Line: click where it starts and where it ends, then adjust the ends" : "Freehand: the brush paints while the button is held");
            }
            var sizeDown = ORE.EditorKeys.Pressed("BrushSmaller"); var sizeUp = ORE.EditorKeys.Pressed("BrushLarger");
            var strDown = ORE.EditorKeys.Pressed("BrushWeaker"); var strUp = ORE.EditorKeys.Pressed("BrushStronger");
            if (sizeDown || sizeUp || strDown || strUp)
            {
                var up = sizeUp || strUp;
                var intensity = strDown || strUp;
                var b = TerrainSession.Brush;
                if (intensity) b.Intensity = Math.Max(0.01f, Math.Min(50f, up ? b.Intensity * 1.25f : b.Intensity / 1.25f));
                else b.Radius = Math.Max(1f, Math.Min(500f, up ? b.Radius * 1.25f : b.Radius / 1.25f));
                TerrainSession.NotifyChanged();
                TerrainMessage(intensity ? string.Format("Brush intensity {0:0.00}", b.Intensity) : string.Format("Brush size {0:0.#} m", b.Radius));
            }
            if (TerrainSession.Tool == TerrainToolKind.Holes)
            {
                if (ORE.EditorKeys.Pressed("TerrainApply")) ApplyPendingHoles();
                if (ORE.EditorKeys.Pressed("TerrainCancel")) { lock (Lock) PendingHoles.Clear(); }
            }

            if (HandleCapture()) return true;
            FollowPaintLine();
            if (PaintLineMode)
            {
                HandlePaintLine();
                return UserInput.IsMouseLeftButtonPressed || UserInput.IsMouseLeftButtonDown;
            }
            var x = UserInput.MouseX; var y = UserInput.MouseY;
            var inside = InsideView(x, y);
            if (UserInput.IsMouseLeftButtonPressed && inside && TerrainPointerValid)
                BeginTerrainStroke();
            UpdateSampleDrag(UserInput.IsMouseLeftButtonDown);
            if (UserInput.IsMouseLeftButtonDown && (TerrainStroke != null || TerrainToolUndo != null))
            {
                ContinueTerrainStroke();
                return true;
            }
            if (!UserInput.IsMouseLeftButtonDown && (TerrainStroke != null || TerrainToolUndo != null))
                EndTerrainStroke();
            // In terrain mode the left button never selects objects.
            return UserInput.IsMouseLeftButtonPressed || UserInput.IsMouseLeftButtonDown;
        }

        /// <summary>Changed ground is drawn first where the user works: at the brush, else at the selection.</summary>
        void FollowFocus()
        {
            if (TerrainSession.Active && TerrainPointerValid) { TerrainViewer.EditorFocus = (TerrainPointerX, TerrainPointerZ); return; }
            EditorObject first;
            lock (Lock) first = Selected.Count > 0 ? Selected[0] : null;
            TerrainViewer.EditorFocus = first == null ? ((double, double)?)null : (first.TileX * 2048.0 + first.XnaMatrix.Translation.X, first.TileZ * 2048.0 - first.XnaMatrix.Translation.Z);
        }

        static string PaintName(uint uid) => uid == 0 ? "imagery (patch texture)" : TerrainSession.Materials?.Find(uid)?.Name ?? uid.ToString();

        static bool Erasing => TShift || TerrainSession.PaintUid == 0;

        /// <summary>Material stroke going on: heading of the square brush (null = round), where it began, the last dab, texels changed.</summary>
        float? StrokeHeading;
        (double X, double Z) StrokeFrom;
        (double X, double Z)? LastDab;
        int StrokeTexels;
        bool StrokeErases;

        /// <summary>Where the material brush is: under the pointer or, with Ctrl held in a stroke of the square brush, on the line through the
        /// stroke's start along the side of the square that it follows most.</summary>
        (double X, double Z) MaterialPoint()
        {
            var at = (X: TerrainPointerX, Z: TerrainPointerZ);
            if (!TCtrl || StrokeHeading == null || TerrainToolUndo == null) return at;
            return OnAxis(StrokeFrom, at, StrokeHeading.Value);
        }

        void UpdateTerrainPointer()
        {
            TerrainPointerValid = false;
            var x = UserInput.MouseX; var y = UserInput.MouseY;
            if (!InsideView(x, y)) return;
            var ground = GroundAtScreen(x, y);
            if (ground == null) return;
            var g = ground.Value;
            TerrainPointerX = g.TileX * 2048.0 + g.Location.X;
            TerrainPointerZ = g.TileZ * 2048.0 + g.Location.Z;
            TerrainPointerY = g.Location.Y;
            TerrainPointerValid = true;
        }

        void BeginTerrainStroke()
        {
            var store = TerrainSession.Store;
            var tool = TerrainSession.Tool;
            StrokeTiles.Clear();
            LiveMapsMade.Clear();
            Unmerged.Clear();
            while (TerrainViewer.EditorPaintMissed.TryDequeue(out _)) { }
            LastDabTicks = 0;
            LastLiveTicks = DateTime.UtcNow.Ticks;
            lock (TerrainSession.Lock)
            {
                switch (tool)
                {
                    case TerrainToolKind.Height:
                        if (TAlt)
                        {
                            TerrainSession.Brush.Target = store.Elevation(TerrainPointerX, TerrainPointerZ) ?? TerrainPointerY;
                            TerrainSession.NotifyChanged();
                            TerrainMessage(string.Format("Set height target {0:0.00} m (picked)", TerrainSession.Brush.Target));
                            return;
                        }
                        var settings = CopyBrush();
                        if (TShift && settings.Mode == BrushMode.Raise) settings.Mode = BrushMode.Lower;
                        settings.Lock = TerrainSession.LockCorridor();
                        TerrainStroke = new BrushStroke(store, settings);
                        TerrainToolDescription = "terrain " + settings.Mode.ToString().ToLowerInvariant();
                        break;
                    case TerrainToolKind.Samples:
                        SampleDrag = (TerrainPointerX, TerrainPointerZ);
                        if (TerrainEdits.NearestSample(store, TerrainPointerX, TerrainPointerZ, out var sample))
                        {
                            lock (Lock)
                            {
                                if (!TShift) SelectedSamples.Clear();
                                var at = SelectedSamples.FindIndex(s => s.Tile == sample.Tile && s.X == sample.X && s.Z == sample.Z);
                                if (at >= 0 && TShift) SelectedSamples.RemoveAt(at); else if (at < 0) SelectedSamples.Add(sample);
                            }
                            TerrainSession.NotifyChanged();
                            TerrainMessage(string.Format("Sample {0} {1} on {2}: {3:0.00} m ({4} selected)", sample.X, sample.Z, sample.Tile.BaseName, sample.Tile.Height(sample.X, sample.Z), SelectedSamples.Count));
                        }
                        return;
                    case TerrainToolKind.Patch:
                        if (TAlt)
                        {
                            if (TerrainEdits.PatchAt(store, TerrainPointerX, TerrainPointerZ, out var pt, out var ppx, out var ppz))
                            {
                                TerrainSession.Picked = TerrainEdits.Pick(pt, ppx, ppz);
                                TerrainSession.PutTexture = null;
                                TerrainSession.NotifyChanged();
                                TerrainMessage("Picked patch texture " + (TerrainSession.Picked.Texture ?? "(none)"));
                            }
                            return;
                        }
                        if (TerrainSession.Picked == null && string.IsNullOrEmpty(TerrainSession.PutTexture))
                        {
                            TerrainMessage("Patch: pick a texture first (Alt+click a patch, or choose one on the Patch tab)", true);
                            return;
                        }
                        TerrainToolUndo = new MstsTerrainStore.Snapshot(store);
                        TerrainToolDescription = "patch texture";
                        break;
                    case TerrainToolKind.Materials:
                        if (TAlt)
                        {
                            TerrainSession.Material = MaterialPaint.MaterialAt(store, TerrainPointerX, TerrainPointerZ);
                            TerrainSession.Eraser = false;
                            TerrainSession.NotifyChanged();
                            TerrainMessage("Picked material " + PaintName(TerrainSession.Material));
                            return;
                        }
                        TerrainToolUndo = new MstsTerrainStore.Snapshot(store);
                        StrokeErases = Erasing;
                        TerrainToolDescription = StrokeErases ? "material erasing" : "material painting";
                        StrokeHeading = TerrainSession.PaintShape == PaintBrushShape.Square ? Viewer.EditorCamera?.HeadingDegrees : null;
                        StrokeFrom = (TerrainPointerX, TerrainPointerZ);
                        LastDab = null;
                        StrokeTexels = 0;
                        break;
                    case TerrainToolKind.Holes:
                        if (TerrainEdits.HoleCorner(store, TerrainPointerX, TerrainPointerZ, out var ht, out var hx, out var hz, out _))
                        {
                            var key = (ht.TileX, ht.TileZ, hx, hz);
                            lock (Lock)
                            {
                                var hide = !TShift && !ht.IsHidden(hx, hz);
                                if (PendingHoles.TryGetValue(key, out var was) && was == hide) PendingHoles.Remove(key);
                                else if (hide == ht.IsHidden(hx, hz)) PendingHoles.Remove(key);
                                else PendingHoles[key] = hide;
                            }
                            TerrainMessage(string.Format("{0} corner(s) marked: Enter (or Apply in the pane) cuts / restores them, Esc drops", PendingHoles.Count));
                        }
                        return;
                    case TerrainToolKind.Water:
                        if (TAlt)
                        {
                            var tx = MstsTerrainStore.TileOf(TerrainPointerX); var tz = MstsTerrainStore.TileOf(TerrainPointerZ);
                            var wt = store.Tile(tx, tz);
                            if (wt == null) return;
                            var undo = new MstsTerrainStore.Snapshot(store);
                            var level = store.Elevation(TerrainPointerX, TerrainPointerZ) ?? TerrainPointerY;
                            TerrainEdits.SetWaterLevels(undo, wt, level, level, level, level);
                            TerrainSession.Done(undo, "water level");
                            WaterMessage(wt, string.Format("Water level of {0} set to {1:0.00} m (Alt+click)", wt.BaseName, level));
                            return;
                        }
                        TerrainToolUndo = new MstsTerrainStore.Snapshot(store);
                        TerrainToolDescription = TShift ? "water off" : "water on";
                        WaterTiles.Clear();
                        break;
                }
            }
            ContinueTerrainStroke();
        }

        BrushSettings CopyBrush()
        {
            var b = TerrainSession.Brush;
            return new BrushSettings { Mode = b.Mode, Falloff = b.Falloff, Radius = b.Radius, Intensity = b.Intensity, Target = b.Target, Keep8mHeights = b.Keep8mHeights };
        }

        void ContinueTerrainStroke()
        {
            if (!TerrainPointerValid) return;
            var now = DateTime.UtcNow.Ticks;
            if (now - LastDabTicks < TimeSpan.TicksPerMillisecond * 60) return;
            LastDabTicks = now;
            var store = TerrainSession.Store;
            var r = TerrainSession.Brush.Radius;
            try
            {
                lock (TerrainSession.Lock)
                {
                    if (TerrainStroke != null)
                    {
                        TerrainEdits.Brush(store, TerrainStroke, TerrainPointerX, TerrainPointerZ);
                    }
                    else if (TerrainToolUndo != null)
                    {
                        switch (TerrainSession.Tool)
                        {
                            case TerrainToolKind.Patch:
                                foreach (var (t, px, pz) in PatchesUnderBrush(store, r))
                                {
                                    if (TerrainSession.Picked != null && string.IsNullOrEmpty(TerrainSession.PutTexture))
                                        TerrainEdits.Put(TerrainToolUndo, t, px, pz, TerrainSession.Picked);
                                    else
                                        TerrainEdits.PutTexture(TerrainToolUndo, t, px, pz, TerrainSession.PutTexture);
                                }
                                break;
                            case TerrainToolKind.Materials:
                                var dab = MaterialPoint();
                                var res = MaterialPaint.Paint(store, TerrainToolUndo, dab.X, dab.Z, r, TShift ? 0u : TerrainSession.PaintUid, TerrainSession.PmapSide, TerrainSession.LockCorridor(),
                                    TerrainSession.PaintBrush, Math.Min(1f, TerrainSession.Brush.Intensity) * 0.2, PaintRandom, StrokeHeading, LastDab);
                                LastDab = dab;
                                StrokeTexels += res.Texels;
                                StrokeErases &= Erasing;
                                // Straight into the 3D view's map texture; the files follow at the end of the stroke.
                                foreach (var region in res.Regions) TerrainViewer.EditorPaint.Enqueue(region);
                                // Erasing where paint is merged into the texture below: show the original textures first.
                                if (Erasing)
                                {
                                    var under = res.Tiles.Where(t => store.Merge.HasMerged(t.Item1, t.Item2) && Unmerged.Add(t)).ToList();
                                    if (under.Count > 0) TerrainSession.Refresh(under, true, true);
                                }
                                if (res.Problems.Count > 0) TerrainMessage(res.Problems[0], true);
                                break;
                            case TerrainToolKind.Water:
                                foreach (var (t, px, pz) in PatchesUnderBrush(store, r))
                                {
                                    TerrainEdits.SetPatchWater(TerrainToolUndo, t, px, pz, !TShift);
                                    if (!TShift) WaterTiles.Add((t.TileX, t.TileZ));
                                }
                                break;
                        }
                    }
                }
                StrokeTiles.Add((MstsTerrainStore.TileOf(TerrainPointerX), MstsTerrainStore.TileOf(TerrainPointerZ)));
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        var tx = MstsTerrainStore.TileOf(TerrainPointerX + dx * r); var tz = MstsTerrainStore.TileOf(TerrainPointerZ + dz * r);
                        if (store.Tile(tx, tz)?.Dirty == true) StrokeTiles.Add((tx, tz));
                    }
                // A tile without painted materials so far needs one full refresh, then it takes the paint directly.
                var first = new List<(int, int)>();
                while (TerrainViewer.EditorPaintMissed.TryDequeue(out var missed)) if (LiveMapsMade.Add(missed)) first.Add(missed);
                if (first.Count > 0) TerrainSession.Refresh(first, true);
                // Heights show in the next frame, the files follow at the end of the stroke.
                if (TerrainStroke != null) foreach (var t in StrokeTiles) TerrainViewer.EditorHeights.Enqueue(t);
                // Patch textures and water: about four times a second (materials: see above, every dab).
                else if (now - LastLiveTicks > TimeSpan.TicksPerMillisecond * 250 && TerrainSession.Tool != TerrainToolKind.Materials)
                {
                    LastLiveTicks = now;
                    TerrainSession.Refresh(StrokeTiles.ToList());
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE terrain tool: {0}", error);
                TerrainMessage("Terrain tool failed: " + error.Message + " (details in F10)", true);
                EndTerrainStroke();
            }
        }

        static IEnumerable<(OreTile Tile, int PX, int PZ)> PatchesUnderBrushAt(MstsTerrainStore store, double cx, double cz, float radius)
        {
            var found = new HashSet<(int, int, int, int)>();
            var step = Math.Max(16.0, radius / 4);
            for (var ox = -radius; ox <= radius; ox += (float)step)
                for (var oz = -radius; oz <= radius; oz += (float)step)
                {
                    if (ox * ox + oz * oz > radius * radius) continue;
                    if (TerrainEdits.PatchAt(store, cx + ox, cz + oz, out var t, out var px, out var pz) && found.Add((t.TileX, t.TileZ, px, pz)))
                        yield return (t, px, pz);
                }
            if (TerrainEdits.PatchAt(store, cx, cz, out var ct, out var cpx, out var cpz) && found.Add((ct.TileX, ct.TileZ, cpx, cpz)))
                yield return (ct, cpx, cpz);
        }

        IEnumerable<(OreTile Tile, int PX, int PZ)> PatchesUnderBrush(MstsTerrainStore store, float radius) =>
            PatchesUnderBrushAt(store, TerrainPointerX, TerrainPointerZ, radius).ToList();

        void EndTerrainStroke()
        {
            var materials = TerrainSession.Tool == TerrainToolKind.Materials;
            if (TerrainStroke != null)
            {
                var stroke = TerrainStroke;
                TerrainStroke = null;
                if (TerrainSession.Done(stroke.Undo, TerrainToolDescription))
                    TerrainMessage(string.Format("{0}: {1} sample changes - Ctrl+S saves", TerrainToolDescription, stroke.Changed));
            }
            if (TerrainToolUndo != null)
            {
                var undo = TerrainToolUndo;
                TerrainToolUndo = null;
                var water = TerrainSession.Tool == TerrainToolKind.Water ? SettleWater(undo) : (Text: null, Warning: false);
                TerrainSession.Done(undo, TerrainToolDescription, materials);
                if (materials && StrokeErases && StrokeTexels == 0)
                    TerrainMessage("Eraser: nothing to take off here. It removes painted materials, not under locked track; textures put on patches are undone with Restore imagery on the Patch tab");
                if (water.Text != null) TerrainMessage(water.Text, water.Warning);
            }
        }

        /// <summary>Tiles in which this stroke turned water on.</summary>
        readonly HashSet<(int X, int Z)> WaterTiles = new HashSet<(int X, int Z)>();

        /// <summary>End of a water stroke: tiles without a level get one; the text says so, or that the water can't be seen.</summary>
        (string Text, bool Warning) SettleWater(MstsTerrainStore.Snapshot undo)
        {
            string text = null, hidden = null;
            var store = TerrainSession.Store;
            lock (TerrainSession.Lock)
                foreach (var (x, z) in WaterTiles)
                {
                    var t = store?.Tile(x, z);
                    if (t == null) continue;
                    var level = TerrainAreas.FirstWaterLevel(store, t);
                    if (level != null)
                    {
                        TerrainEdits.SetWaterLevels(undo, t, level.Value, level.Value, level.Value, level.Value);
                        text = string.Format(CultureInfo.InvariantCulture, "Water on, level of {0}: {1:0.00} m. Alt+click or the pane changes it", t.BaseName, level.Value);
                    }
                    hidden = hidden ?? WaterHidden(t);
                }
            WaterTiles.Clear();
            return hidden != null ? (hidden, true) : (text, false);
        }

        /// <summary>The warning for water that lies under the ground, or null.</summary>
        static string WaterHidden(OreTile t)
        {
            var below = TerrainAreas.WaterBelowGround(t);
            return below == null ? null : string.Format(CultureInfo.InvariantCulture, "The water of {0} can't be seen: it is {1:0.0} m under the ground. Alt+click the shore, or set a higher level (the pane's box is in {2})", t.BaseName, below.Value, ORE.Units.Imperial ? "feet" : "metres");
        }

        /// <summary>The message after a level was set: the levels, or the warning.</summary>
        void WaterMessage(OreTile t, string text)
        {
            var hidden = WaterHidden(t);
            TerrainMessage(hidden ?? text, hidden != null);
        }

        void ApplyPendingHoles()
        {
            var store = TerrainSession.Store;
            List<KeyValuePair<(int TX, int TZ, int X, int Z), bool>> marks;
            lock (Lock) { marks = PendingHoles.ToList(); PendingHoles.Clear(); }
            if (marks.Count == 0) { TerrainMessage("No corners marked (click the terrain with the Holes tool)"); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            lock (TerrainSession.Lock)
                foreach (var m in marks)
                {
                    var t = store.Tile(m.Key.TX, m.Key.TZ);
                    if (t != null) TerrainEdits.SetHole(undo, t, m.Key.X, m.Key.Z, m.Value);
                }
            TerrainSession.Done(undo, "terrain holes");
            TerrainMessage(string.Format("{0} hole corner(s) applied - Ctrl+S saves", marks.Count));
        }

        /// <summary>Pane: Apply (holes or cut and fill).</summary>
        public void TerrainApply()
        {
            if (CutFillPlan != null) { lock (Lock) PendingUiActions.Add(ApplyCutFillPlan); return; }
            lock (Lock) PendingUiActions.Add(ApplyPendingHoles);
        }

        /// <summary>Pane: set or flatten the selected samples.</summary>
        public void TerrainSetSamples(float? height)
        {
            var store = TerrainSession.Store;
            List<TerrainSampleRef> samples;
            lock (Lock) samples = SelectedSamples.ToList();
            if (samples.Count == 0) { TerrainMessage("No samples selected (Samples tool: click, Shift+click adds)", true); return; }
            var target = height ?? samples.Average(s => s.Tile.Height(s.X, s.Z));
            var undo = new MstsTerrainStore.Snapshot(store);
            lock (TerrainSession.Lock)
                foreach (var s in samples) TerrainEdits.SetSample(undo, s.Tile, s.X, s.Z, target);
            TerrainSession.Done(undo, height.HasValue ? "set sample heights" : "flatten samples");
            TerrainMessage(string.Format("{0} sample(s) set to {1:0.00} m", samples.Count, target));
        }

        /// <summary>Pane: an operation on the patch under the (last) pointer position, one undo step.</summary>
        public void TerrainPatchOp(string description, Action<MstsTerrainStore.Snapshot, OreTile, int, int> op)
        {
            var store = TerrainSession.Store;
            if (store == null || !TerrainEdits.PatchAt(store, TerrainPointerX, TerrainPointerZ, out var t, out var px, out var pz))
            { TerrainMessage("Point at a patch in the 3D view first (terrain mode)", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            lock (TerrainSession.Lock) op(undo, t, px, pz);
            TerrainSession.Done(undo, description);
            TerrainMessage(string.Format("{0}: patch {1} {2} of {3}", description, px, pz, t.BaseName));
        }

        /// <summary>Pane: the tile's map imagery back on the patch under the pointer (after classic patch painting).</summary>
        public void TerrainRestoreImagery()
        {
            var store = TerrainSession.Store;
            if (store == null || !TerrainEdits.PatchAt(store, TerrainPointerX, TerrainPointerZ, out var t, out var px, out var pz))
            { TerrainMessage("Point at a patch in the 3D view first (terrain mode)", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            bool ok;
            lock (TerrainSession.Lock) ok = ORE.Imagery.ImageryPatches.Restore(undo, t, px, pz, ORE.Imagery.ImageryTextures.TerrTexFolder(TerrainSession.RoutePath));
            if (!ok) { TerrainMessage(t.BaseName + " has no map imagery (Tools > Map imagery makes it)", true); return; }
            TerrainSession.Done(undo, "restore imagery");
            TerrainMessage(string.Format("Imagery back on patch {0} {1} of {2}", px, pz, t.BaseName));
        }

        /// <summary>Pane / Tools: every hole of the tile under the pointer comes back.</summary>
        public void TerrainRestoreHoles()
        {
            var store = TerrainSession.Store;
            var t = store?.Tile(MstsTerrainStore.TileOf(TerrainPointerX), MstsTerrainStore.TileOf(TerrainPointerZ));
            if (t == null) { TerrainMessage("Point at a terrain tile first", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            int n;
            lock (TerrainSession.Lock) n = TerrainEdits.RestoreAllHoles(undo, t);
            TerrainSession.Done(undo, "restore holes");
            TerrainMessage(string.Format("{0} hidden corner(s) restored on {1}", n, t.BaseName));
        }

        static volatile bool Repairing;

        /// <summary>Tools > Repair terrain drop-outs: the tile under the pointer, or every tile (in the background). One undo step.</summary>
        public void TerrainRepairDropouts(bool every, Action<Action> onWindow)
        {
            var store = TerrainSession.Store;
            if (store == null || Repairing) { TerrainMessage(Repairing ? "The repair is still running" : "The route's terrain is not loaded yet", true); return; }
            var tiles = new List<(int X, int Z)>();
            if (!every) tiles.Add(TerrainTileHere());
            else if (System.IO.Directory.Exists(store.TilesFolder))
                foreach (var file in System.IO.Directory.EnumerateFiles(store.TilesFolder, "*.t"))
                    if (OreTile.TryParseName(System.IO.Path.GetFileNameWithoutExtension(file), out var x, out var z)) tiles.Add((x, z));
            var ballast = TerrainSession.CutFill.Ballast;
            Repairing = true;
            if (every) TerrainMessage("Looking for terrain drop-outs in " + tiles.Count + " tiles...");
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var undo = new MstsTerrainStore.Snapshot(store);
                    var total = new RepairResult(); var changed = 0; var found = 0;
                    var track = TerrainSession.TrackCorridorAll(3.5 + TerrainSession.CutFill.Reach);
                    foreach (var (x, z) in tiles)
                    {
                        lock (TerrainSession.Lock)
                        {
                            var tile = store.Tile(x, z);
                            if (tile == null) continue;
                            found++;
                            var one = TerrainRepair.Tile(store, undo, tile, track, ballast);
                            if (one.Total == 0) continue;
                            changed++; total.Add(one);
                            ORE.OreLog.Write("Terrain repair, " + tile.BaseName + ": " + one);
                        }
                    }
                    onWindow(() =>
                    {
                        if (total.Total > 0) TerrainSession.Done(undo, "repair terrain drop-outs");
                        TerrainMessage(found == 0 ? "Point at a terrain tile first" : total.Total == 0 ? "No drop-outs found in " + found + " tile(s)"
                        : "Repaired in " + changed + " tile(s): " + total + ". Undo takes it back; Ctrl+S saves.", found == 0);
                    });
                }
                catch (Exception error)
                {
                    ORE.OreLog.Write("Terrain repair: " + error);
                    TerrainMessage("Terrain repair stopped: " + error.Message, true);
                }
                finally { Repairing = false; }
            });
        }

        /// <summary>Pane: water level for the tile under the pointer.</summary>
        public void TerrainWaterLevel(float level)
        {
            var store = TerrainSession.Store;
            var t = store?.Tile(MstsTerrainStore.TileOf(TerrainPointerX), MstsTerrainStore.TileOf(TerrainPointerZ));
            if (t == null) { TerrainMessage("Point at a terrain tile first", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            lock (TerrainSession.Lock) TerrainEdits.SetWaterLevels(undo, t, level, level, level, level);
            TerrainSession.Done(undo, "water level");
            WaterMessage(t, string.Format("Water level of {0}: {1:0.00} m", t.BaseName, level));
        }

        /// <summary>Tools > Terrain grid: resample the tile under the pointer (or the camera's tile).</summary>
        public void TerrainResample(float size)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            var (tx, tz) = TerrainTileHere();
            var t = store.Tile(tx, tz);
            if (t == null) { TerrainMessage("No terrain tile here", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            string msg;
            lock (TerrainSession.Lock) msg = TerrainEdits.Resample(store, undo, t, size);
            TerrainSession.Done(undo, "terrain grid " + size + " m");
            TerrainMessage(msg + " Ctrl+S saves.");
        }

        /// <summary>Tools > Create terrain tile: a new tile at the pointer (or camera) where there is none.</summary>
        public void TerrainCreateTile()
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            var (tx, tz) = TerrainTileHere();
            if (store.Tile(tx, tz) != null) { TerrainMessage("This tile already has terrain (" + OreTile.NameOf(tx, tz) + ".t)", true); return; }
            var undo = new MstsTerrainStore.Snapshot(store);
            OreTile t;
            lock (TerrainSession.Lock) t = TerrainEdits.NewTile(store, undo, tx, tz, TerrainSession.NewTileGrid);
            TerrainSession.Done(undo, "new terrain tile");
            TerrainMessage("New terrain tile " + t?.BaseName + " (heights blended from its neighbours, added to TD\\td_idx.dat on save). Ctrl+S saves.");
        }

        /// <summary>The tile under the pointer (or where it was last over the 3D view), else the camera's.</summary>
        public (int, int) TerrainTileHere()
        {
            EditorLayout.FollowPointer();
            var ground = EditorLayout.LastViewPoint is System.Drawing.Point at ? GroundAtScreen(at.X, at.Y) : null;
            if (ground != null) return (MstsTerrainStore.TileOf(ground.Value.TileX * 2048.0 + ground.Value.Location.X), MstsTerrainStore.TileOf(ground.Value.TileZ * 2048.0 + ground.Value.Location.Z));
            var c = Viewer.Camera;
            return (c.TileX, c.TileZ);
        }

        // ------------------------------------------------------------------ cut and fill (Y)

        /// <summary>Updater thread: cut and fill for the track inside the brush.</summary>
        void HandleCutFillInBrush()
        {
            if (!ORE.EditorKeys.Pressed("CutFillInBrush")) return;
            EndTerrainStroke();
            if (!TerrainPointerValid) { TerrainMessage("Cut and fill inside the brush: point at the ground first", true); return; }
            double x = TerrainPointerX, z = TerrainPointerZ;
            var radius = TerrainSession.Brush.Radius;
            lock (Lock) PendingUiActions.Add(() => CutFillInBrush(x, z, radius));
        }

        /// <summary>UI thread: cut and fill with the pane's values along the track inside a circle, at once, one undo step. Selected track (or
        /// buildings) inside it counts alone, else all track of the track database there. The formation stays in the circle, the side slopes go
        /// past it as far as they need, up to the reach.</summary>
        public void CutFillInBrush(double x, double z, float radius)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            lock (Lock) CutFillPlan = null;
            List<EditorObject> objects;
            lock (Lock) objects = Selected.Where(o => !o.Deleted && o.Source != null).ToList();
            var c = CutFillValues(false);
            var corridor = new TrackCorridor(Math.Max(c.Reach, c.FormationHalfWidth) + 1);
            void Add(IList<TrackCorridor.Point> line)
            {
                foreach (var part in TrackCorridor.Inside(line, x, z, radius, c.FormationHalfWidth)) corridor.AddLine(part);
            }
            foreach (var line in CutFillLines(objects, c, out _, false)) Add(line);
            var selected = corridor.Count > 0;
            if (!selected) foreach (var line in TerrainSession.TrackLinesNear(x, z, radius)) Add(line);
            if (corridor.Count == 0) { TerrainMessage(string.Format("Cut and fill inside the brush: no track within {0:0.#} m of the pointer", radius), true); return; }
            CutFillResult plan;
            lock (TerrainSession.Lock) plan = TerrainEdits.PlanCutFill(store, corridor, c);
            if (plan.Changed == 0) { TerrainMessage("Cut and fill inside the brush: the ground fits already"); return; }
            ApplyCutFill(plan, selected ? "Cut and fill inside the brush (selection): " : "Cut and fill inside the brush: ");
        }

        static CutFillSettings CutFillValues(bool formationOnly)
        {
            var settings = TerrainSession.CutFill;
            return new CutFillSettings { FormationHalfWidth = settings.FormationHalfWidth, CutSlope = settings.CutSlope, FillSlope = settings.FillSlope, Reach = settings.Reach, Ballast = settings.Ballast, FormationOnly = formationOnly };
        }

        void HandleCutFillKeys()
        {
            if (ORE.EditorKeys.Pressed("TerrainCancel") && CutFillPlan != null)
            {
                lock (Lock) CutFillPlan = null;
                TerrainMessage("Cut and fill preview dropped");
            }
            if (CutFillPlan != null && ORE.EditorKeys.Pressed("TerrainApply"))
            {
                lock (Lock) PendingUiActions.Add(ApplyCutFillPlan);
                return;
            }
            var cutFill = ORE.EditorKeys.Pressed("CutFillToTrack");
            var toTrack = ORE.EditorKeys.Pressed("TerrainToTrack");
            if (!cutFill && !toTrack) return;
            var formationOnly = toTrack;
            lock (Lock) PendingUiActions.Add(() => CutFillSelection(formationOnly));
        }

        /// <summary>UI thread: Tools > Cut and fill to track / Terrain to track, and their keys (Y / Alt+Y): shapes the ground to the selection at
        /// once, one undo step. A preview from the pane is dropped: the selection counts, not what was shown.</summary>
        public void CutFillSelection(bool formationOnly)
        {
            lock (Lock) CutFillPlan = null;
            PlanCutFillForSelection(formationOnly, false);
            ApplyCutFillPlan();
        }

        /// <summary>UI thread: the Terrain pane's Preview buttons. preview = false only works it out (CutFillSelection).</summary>
        public void PlanCutFillForSelection(bool formationOnly, bool preview = true)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            List<EditorObject> objects;
            lock (Lock) objects = Selected.Where(o => !o.Deleted && o.Source != null).ToList();
            if (objects.Count == 0) { TerrainMessage("Cut and fill: select track, a building or a platform first (" + ORE.EditorKeys.BindingText("CutFillToTrack") + " works on the selection)", true); return; }
            var c = CutFillValues(formationOnly);
            var corridor = new TrackCorridor(Math.Max(c.Reach, c.FormationHalfWidth) + 1);
            float length;
            foreach (var line in CutFillLines(objects, c, out length, true)) corridor.AddLine(line);
            if (corridor.Count == 0) { TerrainMessage("Cut and fill: no centre line or outline found for the selection", true); return; }
            if (length > 500 * Math.Max(1, objects.Count)) TerrainMessage(string.Format("Cut and fill: {0:0} m of track; each piece is limited to 500 m", length), true);
            CutFillResult plan;
            lock (TerrainSession.Lock) plan = TerrainEdits.PlanCutFill(store, corridor, c);
            lock (Lock) { CutFillPlan = plan; CutFillMessage = (formationOnly ? "Terrain to track: " : "Cut and fill: ") + plan; }
            if (preview || plan.Changed == 0) TerrainMessage(CutFillMessage + (plan.Changed > 0 ? " Preview shown: " + ORE.EditorKeys.BindingText("TerrainApply") + " applies, " + ORE.EditorKeys.BindingText("TerrainCancel") + " drops." : ""), plan.Steepened > 0);
            if (plan.Changed == 0) lock (Lock) CutFillPlan = null;
        }

        /// <summary>The lines cut and fill follows for these objects: centre lines of track (length: metres of it), outlines of others.</summary>
        List<List<TrackCorridor.Point>> CutFillLines(List<EditorObject> objects, CutFillSettings c, out float length, bool tell)
        {
            var lines = new List<List<TrackCorridor.Point>>();
            length = 0;
            foreach (var obj in objects)
            {
                if (!TdbSession.IsTrackPiece(obj.Source))
                {
                    // A building or platform (MSTS: Y on any object): the ground comes to the foot of its outline.
                    foreach (var strip in FootprintLines(obj, c.FormationHalfWidth, c.Ballast) ?? new List<List<TrackCorridor.Point>>()) lines.Add(strip);
                    continue;
                }
                var piece = TdbSession.PieceOf(obj);
                if (piece == null) continue;
                var layout = ORE.TrackDb.TrackPieces.Layout(piece, TdbSession.Catalog);
                if (layout.Problem != null) { if (tell) TerrainMessage("Cut and fill: " + layout.Problem, true); continue; }
                // One centre line per path (a junction's legs both get ground).
                foreach (var path in layout.Segments.Where(s => s.Geom != null).GroupBy(s => s.Path))
                {
                    var points = new List<TrackCorridor.Point>();
                    foreach (var seg in path.OrderBy(s => s.IndexInPath))
                    {
                        var pts = TerrainSession.SamplePose(seg.Start, seg.Geom, 2f);
                        if (points.Count > 0) pts.RemoveAt(0);
                        points.AddRange(pts);
                        length += seg.Length;
                    }
                    lines.Add(points);
                }
            }
            return lines;
        }

        void ApplyCutFillPlan()
        {
            CutFillResult plan;
            lock (Lock) { plan = CutFillPlan; CutFillPlan = null; }
            if (plan != null) ApplyCutFill(plan, "Applied: ");
        }

        void ApplyCutFill(CutFillResult plan, string text)
        {
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            lock (TerrainSession.Lock) TerrainEdits.ApplyCutFill(undo, plan);
            TerrainSession.Done(undo, "cut and fill");
            TerrainMessage(text + plan + " Ctrl+S saves.", plan.Steepened > 0);
        }

        // ------------------------------------------------------------------ drawing

        TrackLines.LineMaterial TerrainLineMaterial;

        /// <summary>Render-frame preparation (updater thread): ring, previews, wireframe.</summary>
        void PrepareTerrainFrame(RenderFrame frame)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            OsmOverlay.Prepare(Viewer, frame);
            var hasPlan = CutFillPlan != null;
            var import = TerrainSession.ImportPreview;
            if (!TerrainSession.Active && !hasPlan && !TerrainSession.Wireframe && import == null) return;
            if (TerrainLineMaterial == null) TerrainLineMaterial = new TrackLines.LineMaterial(Viewer, true);
            var camera = Viewer.Camera;
            var ox = camera.TileX * 2048.0; var oz = camera.TileZ * 2048.0;
            var lines = new List<VertexPositionColor>();
            Vector3 V(double wx, float y, double wz) => new Vector3((float)(wx - ox), y, -(float)(wz - oz));
            void Line(double x1, float y1, double z1, double x2, float y2, double z2, Color color)
            {
                lines.Add(new VertexPositionColor(V(x1, y1, z1), color));
                lines.Add(new VertexPositionColor(V(x2, y2, z2), color));
            }
            float G(double wx, double wz) => (store.Elevation(wx, wz) ?? TerrainPointerY) + 0.15f;
            lock (TerrainSession.Lock)
            {
                PreparePaintLine(frame, G, Line);
                // A finished line has its handles, the next click is not a brush.
                if (TerrainSession.Active && TerrainPointerValid && (CaptureArmed || !(PaintLineMode && PaintLineB != null)))
                {
                    var r = TerrainSession.Tool == TerrainToolKind.Samples || TerrainSession.Tool == TerrainToolKind.Holes ? 2f : TerrainSession.Brush.Radius;
                    var painting = TerrainSession.Tool == TerrainToolKind.Materials;
                    var color = CaptureArmed ? Color.White : TerrainSession.Tool == TerrainToolKind.Height && TShift || painting && (Erasing || PaintLineMode && PaintLineA != null && PaintLineErases) ? Color.OrangeRed : Color.Yellow;
                    var at = CaptureArmed ? (X: TerrainPointerX, Z: TerrainPointerZ) : painting && PaintLineMode && PaintLineA != null ? PaintLinePoint(PaintLineA.Value) : painting ? MaterialPoint() : (X: TerrainPointerX, Z: TerrainPointerZ);
                    var square = painting && TerrainSession.PaintShape == PaintBrushShape.Square ? (TerrainToolUndo != null ? StrokeHeading : null) ?? Viewer.EditorCamera?.HeadingDegrees : null;
                    if (square != null)
                    {
                        var turn = square.Value * Math.PI / 180;
                        double sin = Math.Sin(turn), cos = Math.Cos(turn);
                        (double X, double Z) Corner(double u, double v) => (at.X + r * (u * cos + v * sin), at.Z + r * (v * cos - u * sin));
                        var corners = new[] { Corner(-1, -1), Corner(-1, 1), Corner(1, 1), Corner(1, -1) };
                        const int parts = 12;
                        for (var i = 0; i < 4; i++)
                        {
                            var a = corners[i]; var b = corners[(i + 1) % 4];
                            for (var k = 0; k < parts; k++)
                            {
                                double x1 = a.X + (b.X - a.X) * k / parts, z1 = a.Z + (b.Z - a.Z) * k / parts;
                                double x2 = a.X + (b.X - a.X) * (k + 1) / parts, z2 = a.Z + (b.Z - a.Z) * (k + 1) / parts;
                                Line(x1, G(x1, z1), z1, x2, G(x2, z2), z2, color);
                            }
                        }
                    }
                    const int n = 48;
                    for (var i = 0; i < n && square == null; i++)
                    {
                        double a1 = 2 * Math.PI * i / n, a2 = 2 * Math.PI * (i + 1) / n;
                        double x1 = at.X + r * Math.Cos(a1), z1 = at.Z + r * Math.Sin(a1);
                        double x2 = at.X + r * Math.Cos(a2), z2 = at.Z + r * Math.Sin(a2);
                        Line(x1, G(x1, z1), z1, x2, G(x2, z2), z2, color);
                    }
                    var cy = G(TerrainPointerX, TerrainPointerZ);
                    Line(TerrainPointerX, cy, TerrainPointerZ, TerrainPointerX, cy + 3, TerrainPointerZ, color);
                    if (TerrainSession.Tool == TerrainToolKind.Holes)
                        AddHoleOutlines(store, lines, Line);
                    if (TerrainSession.Tool == TerrainToolKind.Patch || TerrainSession.Tool == TerrainToolKind.Water)
                        foreach (var (t, px, pz) in PatchesUnderBrush(store, TerrainSession.Brush.Radius))
                        {
                            var size = OreTile.TileSize / t.PatchCount;
                            var x0 = t.TileX * 2048.0 - 1024 + px * size; var z0 = t.TileZ * 2048.0 + 1024 - pz * size;
                            var pc = TerrainSession.Tool == TerrainToolKind.Water ? Color.DeepSkyBlue : Color.White;
                            for (var k = 0; k < 4; k++)
                            {
                                double ax = x0 + ((k == 1 || k == 2) ? size : 0), az = z0 - ((k >= 2) ? size : 0);
                                double bx = x0 + ((k == 0 || k == 1) ? size : 0), bz = z0 - ((k == 1 || k == 2) ? size : 0);
                                Line(ax, G(ax, az), az, bx, G(bx, bz), bz, pc);
                            }
                        }
                }
                if (TerrainSession.Active && TerrainSession.Tool == TerrainToolKind.Samples)
                {
                    if (SampleDragWide)
                    {
                        // The rectangle being dragged, following the ground.
                        var (fx, fz) = SampleDrag.Value;
                        void Side(double ax, double az, double bx, double bz)
                        {
                            var steps = Math.Max(1, Math.Min(200, (int)((Math.Abs(bx - ax) + Math.Abs(bz - az)) / 8)));
                            for (var k = 0; k < steps; k++)
                            {
                                double x1 = ax + (bx - ax) * k / steps, z1 = az + (bz - az) * k / steps, x2 = ax + (bx - ax) * (k + 1) / steps, z2 = az + (bz - az) * (k + 1) / steps;
                                Line(x1, G(x1, z1) + 0.2f, z1, x2, G(x2, z2) + 0.2f, z2, Color.Yellow);
                            }
                        }
                        Side(fx, fz, TerrainPointerX, fz); Side(TerrainPointerX, fz, TerrainPointerX, TerrainPointerZ);
                        Side(TerrainPointerX, TerrainPointerZ, fx, TerrainPointerZ); Side(fx, TerrainPointerZ, fx, fz);
                    }
                    lock (Lock)
                        foreach (var s in SelectedSamples.Take(8000))
                        {
                            s.Tile.SampleLocal(s.X, s.Z, out var lx, out var lz);
                            double wx = s.Tile.TileX * 2048.0 + lx, wz = s.Tile.TileZ * 2048.0 + lz;
                            var h = s.Tile.Height(s.X, s.Z);
                            Line(wx, h, wz, wx, h + 2, wz, Color.Cyan);
                        }
                }
                if (hasPlan)
                {
                    CutFillResult plan;
                    lock (Lock) plan = CutFillPlan;
                    if (plan != null)
                        foreach (var (s, before, after, steep) in plan.Planned)
                        {
                            var color = steep ? Color.Orange : after < before ? Color.Red : Color.LimeGreen;
                            if (Math.Abs(after - before) < 0.05f) color = Color.Gray;
                            Line(s.WX, before, s.WZ, s.WX, after + 0.05f, s.WZ, color);
                        }
                }
                if (TerrainSession.Wireframe && TerrainPointerValid || TerrainSession.Wireframe && TerrainSession.Active)
                    AddWireframe(store, camera, Line);
                if (import != null) AddImportPreview(import, camera, Line);
            }
            if (lines.Count >= 2)
            {
                var identity = Matrix.Identity;
                frame.AddPrimitive(TerrainLineMaterial, new LinePrimitive(lines.ToArray()), RenderPrimitiveGroup.Overlay, ref identity);
            }
        }

        void AddHoleOutlines(MstsTerrainStore store, List<VertexPositionColor> lines, Action<double, float, double, double, float, double, Color> line)
        {
            // Hidden triangles near the pointer (red), marked corners' triangles (orange = will hide, green = will return).
            void Tri((int X, int Z)[] tri, OreTile t, Color color)
            {
                for (var k = 0; k < 3; k++)
                {
                    var a = tri[k]; var b = tri[(k + 1) % 3];
                    t.SampleLocal(a.X, a.Z, out var ax, out var az); t.SampleLocal(b.X, b.Z, out var bx, out var bz);
                    var ha = store.SampleHeight(t, a.X, a.Z) ?? 0; var hb = store.SampleHeight(t, b.X, b.Z) ?? 0;
                    line(t.TileX * 2048.0 + ax, ha + 0.1f, t.TileZ * 2048.0 + az, t.TileX * 2048.0 + bx, hb + 0.1f, t.TileZ * 2048.0 + bz, color);
                }
            }
            if (TerrainEdits.NearestSample(store, TerrainPointerX, TerrainPointerZ, out var centre))
            {
                var t = centre.Tile;
                var reach = (int)Math.Ceiling(24 / t.SampleSize);
                for (var z = Math.Max(0, centre.Z - reach); z <= Math.Min(t.SampleCount - 1, centre.Z + reach); z++)
                    for (var x = Math.Max(0, centre.X - reach); x <= Math.Min(t.SampleCount - 1, centre.X + reach); x++)
                        if (t.IsHidden(x, z))
                            foreach (var tri in TerrainEdits.TrianglesHiddenBy(x, z)) Tri(tri, t, Color.Red);
                if (TerrainEdits.HoleCorner(store, TerrainPointerX, TerrainPointerZ, out var ht, out var hx, out var hz, out var under))
                    Tri(under, ht, Color.White);
            }
            List<KeyValuePair<(int TX, int TZ, int X, int Z), bool>> marks;
            lock (Lock) marks = PendingHoles.ToList();
            foreach (var m in marks)
            {
                var t = store.Tile(m.Key.TX, m.Key.TZ);
                if (t == null) continue;
                foreach (var tri in TerrainEdits.TrianglesHiddenBy(m.Key.X, m.Key.Z)) Tri(tri, t, m.Value ? Color.Orange : Color.LimeGreen);
            }
        }

        /// <summary>P7 import preview: posts every 32 m from the current to the new height (red up, blue down, grey under
        /// 0.2 m) and the tile outlines, for planned tiles within 3 km of the camera.</summary>
        void AddImportPreview(ORE.Heights.ImportPlan plan, Camera camera, Action<double, float, double, double, float, double, Color> line)
        {
            var cx = camera.TileX * 2048.0 + camera.CameraWorldLocation.Location.X;
            var cz = camera.TileZ * 2048.0 + camera.CameraWorldLocation.Location.Z;
            foreach (var t in plan.Tiles)
            {
                double tx = t.X * 2048.0, tz = t.Z * 2048.0;
                if (Math.Abs(tx - cx) > 3000 || Math.Abs(tz - cz) > 3000) continue;
                var n = t.Count;
                var step = Math.Max(1, (int)Math.Round(32 / t.Size));
                for (var sz = 0; sz < n; sz += step)
                    for (var sx = 0; sx < n; sx += step)
                    {
                        var i = sz * n + sx;
                        var after = t.Result[i];
                        if (float.IsNaN(after)) continue;
                        var before = float.IsNaN(t.Current[i]) ? after : t.Current[i];
                        var d = after - before;
                        var color = Math.Abs(d) < 0.2f ? Color.Gray : d > 0 ? Color.Red : Color.DeepSkyBlue;
                        var wx = tx - 1024 + sx * t.Size;
                        var wz = tz + 1024 - sz * t.Size;
                        line(wx, Math.Min(before, after), wz, wx, Math.Max(before, after) + 0.3f, wz, color);
                    }
                // Outline at the new heights.
                for (var k = 0; k + step < n; k += step)
                    foreach (var (a, b) in new[] { (k, k + step) })
                    {
                        float H(int sx, int sz) { var v = t.Result[sz * n + sx]; return float.IsNaN(v) ? (float.IsNaN(t.Current[sz * n + sx]) ? 0 : t.Current[sz * n + sx]) : v; }
                        line(tx - 1024 + a * t.Size, H(a, 0) + 0.5f, tz + 1024, tx - 1024 + b * t.Size, H(b, 0) + 0.5f, tz + 1024, Color.Yellow);
                        line(tx - 1024, H(0, a) + 0.5f, tz + 1024 - a * t.Size, tx - 1024, H(0, b) + 0.5f, tz + 1024 - b * t.Size, Color.Yellow);
                    }
            }
        }

        void AddWireframe(MstsTerrainStore store, Camera camera, Action<double, float, double, double, float, double, Color> line)
        {
            var cx = TerrainPointerValid ? TerrainPointerX : camera.TileX * 2048.0 + camera.CameraWorldLocation.Location.X;
            var cz = TerrainPointerValid ? TerrainPointerZ : camera.TileZ * 2048.0 + camera.CameraWorldLocation.Location.Z;
            var tile = store.Tile(MstsTerrainStore.TileOf(cx), MstsTerrainStore.TileOf(cz));
            if (tile == null) return;
            var radius = Math.Max(40f, ORE.EditorSettings.Current.GetFloat("terrainWireframeRadius", 120f));
            radius = Math.Min(radius, 40 * tile.SampleSize);   // keep the line count sane on fine grids
            foreach (var s in store.Samples(cx - radius, cz - radius, cx + radius, cz + radius))
            {
                var h = s.Tile.Height(s.X, s.Z) + 0.08f;
                var e = store.SampleHeight(s.Tile, s.X + 1, s.Z);
                var so = store.SampleHeight(s.Tile, s.X, s.Z + 1);
                var size = s.Tile.SampleSize;
                var color = new Color(90, 200, 255);
                if (e.HasValue) line(s.WX, h, s.WZ, s.WX + size, e.Value + 0.08f, s.WZ, color);
                if (so.HasValue) line(s.WX, h, s.WZ, s.WX, so.Value + 0.08f, s.WZ - size, color);
                // The alternating diagonal, as Open Rails splits each cell.
                var diag = (s.X & 1) == (s.Z & 1);
                var d = store.SampleHeight(s.Tile, diag ? s.X + 1 : s.X + 1, diag ? s.Z + 1 : s.Z);
                if (diag) { if (d.HasValue) line(s.WX, h, s.WZ, s.WX + size, d.Value + 0.08f, s.WZ - size, color); }
                else if (e.HasValue && so.HasValue) line(s.WX + size, e.Value + 0.08f, s.WZ, s.WX, so.Value + 0.08f, s.WZ - size, color);
            }
        }
    }
}
