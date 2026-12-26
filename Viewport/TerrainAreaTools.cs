// ORE - Other Route Editor
// File: Viewport/TerrainAreaTools.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:04 UTC  Created (MSTS guide gaps G16, G17, G20, G21): drag a rectangle of samples, smooth / raise them, four corner
//                         levels and sloping water, patch blocks, random turns, one texture for the route, and the outline of
//                         buildings and platforms for cut and fill.
//   2026-12-26 03:27 UTC  A message says when the water of a tile lies under the ground.
//   2026-12-26 03:32 UTC  User: water on or off for the whole tile under the pointer (TerrainTileWater).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE;
using ORE.Terrain;
using ORTS.Common.Input;
using OreTile = ORE.Terrain.TerrainTile;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        const int MaxSamples = 40000;
        /// <summary>Samples tool: where the left button went down (route metres), null when no rectangle is being dragged.</summary>
        (double X, double Z)? SampleDrag;
        /// <summary>The first place of a sloping river.</summary>
        (double X, double Z, float Level)? WaterFrom;
        TerrainAreas.Block PatchBlock;

        bool SampleDragWide => SampleDrag.HasValue && Math.Abs(SampleDrag.Value.X - TerrainPointerX) + Math.Abs(SampleDrag.Value.Z - TerrainPointerZ) > 6;

        /// <summary>Updater thread: the rectangle of the Samples tool ends when the button is let go.</summary>
        void UpdateSampleDrag(bool down)
        {
            if (!SampleDrag.HasValue || down) return;
            var wide = SampleDragWide;
            var from = SampleDrag.Value;
            SampleDrag = null;
            if (!wide || TerrainSession.Tool != TerrainToolKind.Samples) return;
            List<TerrainSampleRef> found;
            lock (TerrainSession.Lock)
                found = TerrainSession.Store.Samples(Math.Min(from.X, TerrainPointerX), Math.Min(from.Z, TerrainPointerZ), Math.Max(from.X, TerrainPointerX), Math.Max(from.Z, TerrainPointerZ)).Take(MaxSamples + 1).ToList();
            if (found.Count > MaxSamples) { TerrainMessage("That rectangle holds more than " + MaxSamples + " samples: draw a smaller one", true); return; }
            lock (Lock)
            {
                var have = new HashSet<(int, int, int, int)>(SelectedSamples.Select(s => (s.Tile.TileX, s.Tile.TileZ, s.X, s.Z)));
                SelectedSamples.AddRange(found.Where(s => have.Add((s.Tile.TileX, s.Tile.TileZ, s.X, s.Z))));
            }
            TerrainSession.NotifyChanged();
            TerrainMessage(SelectedSamples.Count + " samples selected (Terrain pane: set, raise, flatten or smooth them)");
        }

        void SampleEdit(string description, Action<MstsTerrainStore.Snapshot, List<TerrainSampleRef>> edit)
        {
            List<TerrainSampleRef> samples;
            lock (Lock) samples = SelectedSamples.ToList();
            if (samples.Count == 0) { TerrainMessage("No samples selected (Samples tool: click, or drag a rectangle)", true); return; }
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            lock (TerrainSession.Lock) edit(undo, samples);
            TerrainSession.Done(undo, description);
            TerrainMessage(description + ": " + samples.Count + " sample(s)");
        }

        public void TerrainSmoothSamples() => SampleEdit("smooth samples", (undo, samples) => TerrainAreas.Smooth(TerrainSession.Store, undo, samples));

        public void TerrainRaiseSamples(float by) => SampleEdit(by < 0 ? "lower samples" : "raise samples", (undo, samples) =>
        {
            foreach (var s in samples) TerrainEdits.SetSample(undo, s.Tile, s.X, s.Z, s.Tile.Height(s.X, s.Z) + by);
        });

        // ------------------------------------------------------------------ water

        OreTile TileUnderPointer()
        {
            var t = TerrainSession.Store?.Tile(MstsTerrainStore.TileOf(TerrainPointerX), MstsTerrainStore.TileOf(TerrainPointerZ));
            if (t == null) TerrainMessage("Point at a terrain tile first", true);
            return t;
        }

        /// <summary>Pane: water on or off for every patch of the tile under the pointer, one undo step. A tile without a level gets one that shows.</summary>
        public void TerrainTileWater(bool on)
        {
            var t = TileUnderPointer();
            if (t == null) return;
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            int changed;
            lock (TerrainSession.Lock) changed = TerrainEdits.SetTileWater(undo, t, on);
            WaterTiles.Clear();
            if (on) WaterTiles.Add((t.TileX, t.TileZ));
            var settled = SettleWater(undo);
            TerrainSession.Done(undo, on ? "water on, whole tile" : "water off, whole tile");
            TerrainMessage(settled.Text ?? string.Format("Water {0} for the whole tile {1} ({2} patches changed)", on ? "on" : "off", t.BaseName, changed), settled.Warning);
        }

        /// <summary>South-west, south-east, north-east and north-west level of the tile under the pointer, or null.</summary>
        public float[] TerrainWaterCorners() => TileUnderPointer()?.WaterLevels();

        public void TerrainSetWaterCorners(float sw, float se, float ne, float nw)
        {
            var t = TileUnderPointer();
            if (t == null) return;
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            lock (TerrainSession.Lock) TerrainEdits.SetWaterLevels(undo, t, sw, se, ne, nw);
            TerrainSession.Done(undo, "water corner levels");
            WaterMessage(t, string.Format("Water of {0}: SW {1:0.00}, SE {2:0.00}, NE {3:0.00}, NW {4:0.00} m", t.BaseName, sw, se, ne, nw));
        }

        /// <summary>Sloping river: the first call keeps the pointer's place and level, the second slopes the water from there to here.</summary>
        public void TerrainSlopeWater(float level, bool end)
        {
            if (TileUnderPointer() == null) return;
            if (!end)
            {
                WaterFrom = (TerrainPointerX, TerrainPointerZ, level);
                TerrainMessage(string.Format("River starts here at {0:0.00} m. Point at its other end, type the level there and press Slope to here", level));
                return;
            }
            if (WaterFrom == null) { TerrainMessage("Slope water: set the start first (Slope from here)", true); return; }
            var from = WaterFrom.Value;
            var undo = new MstsTerrainStore.Snapshot(TerrainSession.Store);
            List<OreTile> tiles;
            lock (TerrainSession.Lock) tiles = TerrainAreas.SlopeWater(TerrainSession.Store, undo, (from.X, from.Z), from.Level, (TerrainPointerX, TerrainPointerZ), level);
            if (tiles.Count == 0) { TerrainMessage("Slope water: no tile between the two places has water (turn it on with the brush first)", true); return; }
            TerrainSession.Done(undo, "slope water");
            WaterFrom = null;
            TerrainMessage(string.Format("Water slopes from {0:0.00} to {1:0.00} m over {2} tile(s)", from.Level, level, tiles.Count));
        }

        // ------------------------------------------------------------------ patch blocks

        public void TerrainCopyBlock(int size)
        {
            if (TerrainSession.Store == null || !TerrainEdits.PatchAt(TerrainSession.Store, TerrainPointerX, TerrainPointerZ, out var t, out var px, out var pz))
            { TerrainMessage("Point at a patch in the 3D view first (terrain mode)", true); return; }
            lock (TerrainSession.Lock) PatchBlock = TerrainAreas.Copy(TerrainSession.Store, t, px, pz, size);
            TerrainMessage("Copied " + PatchBlock.Count + " patches (the patch pointed at is the north-west one). Point at the new north-west patch and press Paste block");
        }

        public void TerrainPasteBlock()
        {
            if (PatchBlock == null) { TerrainMessage("Copy a block first", true); return; }
            var n = 0;
            TerrainPatchOp("paste patch block", (undo, t, px, pz) => n = TerrainAreas.Paste(TerrainSession.Store, undo, t, px, pz, PatchBlock));
            if (n > 0) TerrainMessage("Pasted " + n + " patches (textures only; heights, water and holes stay)");
        }

        public void TerrainRandomize(bool wholeTile)
        {
            var n = 0;
            TerrainPatchOp("random turns", (undo, t, px, pz) => n = TerrainAreas.Randomize(undo, wholeTile
                ? Enumerable.Range(0, t.PatchCount * t.PatchCount).Select(i => (t, i % t.PatchCount, i / t.PatchCount))
                : PatchesUnderBrush(TerrainSession.Store, TerrainSession.Brush.Radius), PaintRandom));
            if (n > 0) TerrainMessage(n + " patch(es) turned at random");
        }

        /// <summary>The texture of the patch under the pointer, or null.</summary>
        public string TerrainTextureHere() => TerrainSession.Store != null && TerrainEdits.PatchAt(TerrainSession.Store, TerrainPointerX, TerrainPointerZ, out var t, out var px, out var pz)
            ? TerrainEdits.Pick(t, px, pz).Texture : null;

        /// <summary>One texture instead of old (null = any) on every tile of the route; one undo step.</summary>
        public void TerrainReplaceTexture(string old, string texture)
        {
            var store = TerrainSession.Store;
            var tiles = TerrainAreas.RouteTiles(TerrainSession.RoutePath, store.TilesFolder);
            var undo = new MstsTerrainStore.Snapshot(store);
            int n;
            lock (TerrainSession.Lock) n = TerrainAreas.ReplaceTexture(store, undo, tiles, old, texture);
            if (n == 0) { TerrainMessage("No patch of the route uses " + (old ?? "another texture"), true); return; }
            TerrainSession.Done(undo, "texture for the route");
            TerrainMessage(texture + " put on " + n + " patches of " + undo.Tiles.Count() + " tiles. Ctrl+Z undoes it, Ctrl+S saves");
        }

        // ------------------------------------------------------------------ buildings and platforms (cut and fill)

        /// <summary>The strips cut and fill needs to lay the ground at the foot of an object: its box, or a platform's line.</summary>
        List<List<TrackCorridor.Point>> FootprintLines(EditorObject obj, float halfWidth, float ballast)
        {
            if (obj?.Source == null || obj.IsSound || obj.Source is Orts.Formats.Msts.ForestObj || obj.Source is Orts.Formats.Msts.PlatformObj || obj.Source is Orts.Formats.Msts.SidingObj) return null;
            EnsureBox(obj);
            if (!obj.BoxReady) return null;
            Vector3 min = obj.Box.Min, max = obj.Box.Max;
            // The object's own zero is its ground level (a shape may reach below it: foundations); shapes that start higher are fitted to their lowest point.
            var y = Math.Max(0, min.Y);
            (double X, double Z, float Y) World(float x, float z)
            {
                var p = Vector3.Transform(new Vector3(x, y, z), obj.XnaMatrix);
                return (obj.TileX * 2048.0 + p.X, obj.TileZ * 2048.0 - p.Z, p.Y);
            }
            var o = World(min.X, min.Z); var ex = World(max.X, min.Z); var ez = World(min.X, max.Z);
            return TerrainAreas.Footprint(o, (ex.X - o.X, ex.Z - o.Z, ex.Y - o.Y), (ez.X - o.X, ez.Z - o.Z, ez.Y - o.Y), halfWidth, ballast);
        }
    }
}
