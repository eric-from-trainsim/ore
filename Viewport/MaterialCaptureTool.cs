// ORE - Other Route Editor
// File: Viewport/MaterialCaptureTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 19:47 UTC  Created. User: capture what is inside the brush radius as a material for painting, and "Pick for painting" on the right-click
//                         Paint menu. The button on Terrain > Materials waits for a click in the 3D view, key 0 takes the ground under the pointer, the
//                         menu the right-clicked ground. The texture is made in the background (Terrain/MaterialCapture.cs).

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using ORE;
using ORE.Terrain;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>The next click in the 3D view captures the ground inside the brush.</summary>
        public static volatile bool CaptureArmed;
        volatile bool Capturing;
        /// <summary>A finished capture (CaptureResult), taken over by the updater thread.</summary>
        volatile CaptureResult Captured;

        /// <summary>Terrain > Materials, Capture ground: wait for the click, or stop waiting.</summary>
        public void ArmCapture()
        {
            CaptureArmed = !CaptureArmed;
            TerrainMessage(CaptureArmed ? "Click the ground to capture what is inside the brush. " + EditorKeys.BindingText("TerrainCancel") + " cancels" : "Capture cancelled");
        }

        /// <summary>Right-click > Here > Paint > Pick for painting.</summary>
        public void CaptureAtContext()
        {
            var ground = ContextGround;
            if (ground != null) CaptureGround(ground.Value.TileX * 2048.0 + ground.Value.Location.X, ground.Value.TileZ * 2048.0 + ground.Value.Location.Z);
        }

        /// <summary>Updater thread, brush on: key 0 and the click that was waited for. True = the mouse was used.</summary>
        bool HandleCapture()
        {
            if (EditorKeys.Pressed("PaintCapture"))
            {
                CaptureArmed = false;
                if (TerrainPointerValid) CaptureGround(TerrainPointerX, TerrainPointerZ);
                else TerrainMessage("No ground under the pointer", true);
            }
            if (!CaptureArmed) return false;
            if (TerrainSession.Tool != TerrainToolKind.Materials) { CaptureArmed = false; return false; }
            if (EditorKeys.Pressed("TerrainCancel")) { CaptureArmed = false; TerrainMessage("Capture cancelled"); return false; }
            if (!UserInput.IsMouseLeftButtonPressed || !InsideView(UserInput.MouseX, UserInput.MouseY) || !TerrainPointerValid) return false;
            CaptureArmed = false;
            CaptureGround(TerrainPointerX, TerrainPointerZ);
            return true;
        }

        /// <summary>Makes a material of the ground inside the brush round this place.</summary>
        void CaptureGround(double x, double z)
        {
            var store = TerrainSession.Store;
            if (store == null) return;
            if (Capturing) { TerrainMessage("The last capture is still being made"); return; }
            if (ORE.Formats.RouteAccess.ReadOnly) { TerrainMessage(ORE.Formats.RouteAccess.Message, true); return; }
            double? heading = TerrainSession.PaintShape == PaintBrushShape.Square ? Viewer.EditorCamera?.HeadingDegrees : null;
            TerrainPaintMerge.CapturePlan plan;
            string[] names;
            lock (TerrainSession.Lock)
            {
                plan = TerrainPaintMerge.PlanCapture(store, TerrainSession.Materials, x, z, TerrainSession.Brush.Radius, heading);
                names = TerrainSession.Materials.Materials.SelectMany(m => new[] { m.Name, System.IO.Path.GetFileNameWithoutExtension(m.Texture) }).ToArray();
            }
            if (plan == null) { TerrainMessage("No terrain tile here", true); return; }
            Capturing = true;
            var route = TerrainSession.RoutePath;
            var ace = string.Equals(EditorSettings.Current.GetString("imageryFormat", "dds"), "ace", StringComparison.OrdinalIgnoreCase);
            TerrainMessage("Capturing the ground inside the brush...");
            Task.Run(() =>
            {
                var watch = Stopwatch.StartNew();
                CaptureResult result;
                try
                {
                    result = new TerrainPaintMerge(route) { Ace = ace }.Capture(plan, name => !names.Contains(System.IO.Path.GetFileNameWithoutExtension(name), StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception e)
                {
                    Trace.TraceWarning("ORE capture: {0}", e);
                    result = new CaptureResult { Problem = e.Message };
                }
                if (DebugLog.On) DebugLog.Write("capture", string.Format("{0} at {1:0} {2:0}, radius {3:0.#} m, {4} source pixels, {5} ms, {6}", result.Texture ?? "no texture", x, z, plan.Radius, result.SourcePixels, watch.ElapsedMilliseconds, result.Problem ?? "ok"));
                Captured = result;
            });
        }

        /// <summary>Updater thread: a finished capture becomes the material that is painted.</summary>
        void FollowCapture()
        {
            if (CaptureArmed && !TerrainSession.Active) CaptureArmed = false;
            var result = Captured;
            if (result == null) return;
            Captured = null;
            Capturing = false;
            if (result.Problem != null) { TerrainMessage("Nothing captured: " + result.Problem, true); return; }
            string text;
            lock (TerrainSession.Lock)
            {
                if (result.Existing != 0)
                {
                    TerrainSession.Material = result.Existing;
                    text = "This ground is painted with " + PaintName(result.Existing) + " all over: that material is chosen";
                }
                else
                {
                    var name = System.IO.Path.GetFileNameWithoutExtension(result.Texture);
                    TerrainSession.Material = TerrainSession.Materials.Add(name, result.Texture, result.DetailTexture, result.DetailScale).Uid;
                    TerrainSession.MaterialsChanged();
                    TerrainSession.Edits++;
                    text = "Captured as material " + name + ", ready to paint";
                    if (result.SourcePixels < 12) text += ". The picture has only " + Math.Max(1, result.SourcePixels) + " pixels across the brush: a larger brush gives a sharper material";
                }
            }
            TerrainSession.Eraser = false;
            TerrainSession.NotifyChanged();
            TerrainMessage(text);
        }
    }
}
