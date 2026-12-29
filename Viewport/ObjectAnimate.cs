// ORE - Other Route Editor
// File: Viewport/ObjectAnimate.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 01:07 UTC  Created. Right-click "Animate" (user): for static objects whose shape has animations, toggles the
//                         .w StaticFlags Animate bit (0x00080000, as the MSTS route editor does). Open Rails
//                         draws such an object with AnimatedShape (the animation loops) instead of StaticShape. The
//                         change goes through ApplyEdit, so it is undoable, redraws the tile and is saved by Ctrl+S.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 12:36 UTC  No warning in the log for .gltf / .glb shapes, which are not read as .s files.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>Shape path -> the shape has animations (read once per shape).</summary>
        static readonly ConcurrentDictionary<string, bool> AnimatedShapes = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True when the shape file has an animations block with at least one animation.</summary>
        public static bool ShapeHasAnimations(string shapePath)
        {
            if (string.IsNullOrEmpty(shapePath) || !File.Exists(shapePath) || GltfTriangles.Is(shapePath))
                return false;
            return AnimatedShapes.GetOrAdd(shapePath, path =>
            {
                try
                {
                    var shape = new ShapeFile(path, true).shape;
                    return shape.animations != null && shape.animations.Count > 0;
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE animate: could not read {0}: {1}", path, error.Message);
                    return false;
                }
            });
        }

        /// <summary>Static objects (not track pieces) whose shape is animated.</summary>
        public static bool CanAnimate(EditorObject obj)
        {
            return obj?.Source != null && !obj.Deleted && obj.Source.GetType() == typeof(StaticObj) && obj.Source.Position != null
                && ShapeHasAnimations(obj.ShapePath);
        }

        public static bool IsAnimated(EditorObject obj) => obj?.Source != null && (obj.Source.StaticFlags & (uint)StaticFlag.Animate) != 0;

        /// <summary>Selected objects that can be animated (UI thread).</summary>
        public List<EditorObject> AnimatableSelection()
        {
            List<EditorObject> selected;
            lock (Lock)
                selected = Selected.ToList();
            return selected.Where(CanAnimate).ToList();
        }

        /// <summary>Set or clear the Animate flag on the given objects (UI thread). Returns how many changed.</summary>
        public int SetAnimate(IEnumerable<EditorObject> objects, bool on)
        {
            var changed = 0;
            foreach (var obj in objects)
            {
                var w = obj.Source;
                var flags = on ? w.StaticFlags | (uint)StaticFlag.Animate : w.StaticFlags & ~(uint)StaticFlag.Animate;
                if (flags == w.StaticFlags)
                    continue;
                ApplyEdit(obj, w.FileName, new Vector3(w.Position.X, w.Position.Y, w.Position.Z), null, flags);
                changed++;
            }
            return changed;
        }
    }
}
