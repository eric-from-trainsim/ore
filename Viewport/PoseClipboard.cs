// ORE - Other Route Editor
// File: Viewport/PoseClipboard.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 02:45 UTC  Created (user). Right-click Copy Position / Copy Rotation / Copy Position+Rotation keep the focused
//                         object's place (tile + x y z) and / or heading, pitch, roll; Paste Position/Rotation puts
//                         whatever was copied onto every selected object that can move (not track pieces in the TDB,
//                         not sound sources). A pasted position must fall inside the object's own tile (objects do
//                         not move between tiles yet). The copied values also go to the Windows clipboard as text.
//   2026-12-24 21:49 UTC  A pasted position in another tile takes the object there (TileMove.cs).
//                         Each object is one ApplyEdit (undoable, saved by Ctrl+S).
//   2026-12-31 04:47 UTC  PastePose for given objects (F2 > Paste Pos/Rot: the shown one).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        public struct CopiedPose
        {
            public bool HasPosition, HasRotation;
            public int TileX, TileZ;
            /// <summary>Position inside the tile, MSTS coordinates (as the .w Position block).</summary>
            public Vector3 Position;
            /// <summary>Heading (compass degrees), pitch, roll (degrees).</summary>
            public Vector3 Rotation;
        }

        public static CopiedPose PoseClip;

        /// <summary>Copy the focused object's position and / or rotation. Returns the text put on the clipboard, or null.</summary>
        public string CopyPose(EditorObject obj, bool position, bool rotation)
        {
            if (obj?.Source?.Position == null) return null;
            var w = obj.Source;
            var clip = new CopiedPose
            {
                HasPosition = position,
                HasRotation = rotation,
                TileX = obj.TileX,
                TileZ = obj.TileZ,
                Position = new Vector3(w.Position.X, w.Position.Y, w.Position.Z),
                Rotation = HeadingPitchRoll(obj),
            };
            PoseClip = clip;
            var inv = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            if (position)
                parts.Add(string.Format(inv, "tile {0} {1}  x {2:F3} y {3:F3} z {4:F3}", clip.TileX, clip.TileZ, clip.Position.X, clip.Position.Y, clip.Position.Z));
            if (rotation)
                parts.Add(string.Format(inv, "heading {0:F2} pitch {1:F2} roll {2:F2}", clip.Rotation.X, clip.Rotation.Y, clip.Rotation.Z));
            return string.Join("  ", parts);
        }

        /// <summary>Paste the copied position / rotation onto the selected objects, or the given ones (UI thread). Returns (changed, skipped).</summary>
        public (int Changed, int Skipped) PastePose(IEnumerable<EditorObject> onto = null)
        {
            var clip = PoseClip;
            if (!clip.HasPosition && !clip.HasRotation) return (0, 0);
            List<EditorObject> targets;
            lock (Lock)
                targets = (onto ?? Selected).ToList();
            int changed = 0, skipped = 0;
            foreach (var obj in targets)
            {
                if (!Movable(obj) || obj.IsSound || obj.Source?.Position == null) { skipped++; continue; }
                var w = obj.Source;
                var position = new Vector3(w.Position.X, w.Position.Y, w.Position.Z);
                if (clip.HasPosition)
                {
                    // The copied place in this object's tile coordinates.
                    var p = clip.Position + new Vector3((clip.TileX - obj.TileX) * 2048f, 0, (clip.TileZ - obj.TileZ) * 2048f);
                    if (TileBorder.Outside(p.X, p.Z) && StaysInTile(obj) != null) { skipped++; continue; }
                    position = p;
                }
                ApplyEdit(obj, w.FileName, position, clip.HasRotation ? clip.Rotation : (Vector3?)null, w.StaticFlags);
                changed++;
            }
            return (changed, skipped);
        }
    }
}
