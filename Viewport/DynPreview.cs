// ORE - Other Route Editor
// File: Viewport/DynPreview.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 23:10 UTC  Created. User: while dynamic track values are changed in Properties (F2), the new shape shows at
//                         once without Apply; Apply makes the change (one undo step). The preview is a lime band as wide as the
//                         gauge (0.3 to 0.4 m above the track line, like the spike path ribbon) with its centre line, drawn
//                         from the dynamic track's own place; it goes when the object is no longer selected, after Apply or
//                         when the values match the saved ones again.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>Preview of typed dynamic track sections: the object and the sampled centre line (under Lock).</summary>
        EditorObject DynPreviewObject;
        List<TrackPose> DynPreviewLine;

        static readonly Color DynPreviewColor = Color.LimeGreen;

        /// <summary>UI thread: show these sections for a dynamic track (null sections = no preview). Returns a problem or null.</summary>
        public string SetDynPreview(EditorObject obj, List<DynSection> sections)
        {
            if (obj == null || sections == null || sections.Count == 0 || !(obj.Source is DyntrackObj dyn))
            {
                ClearDynPreview();
                return null;
            }
            var catalog = TdbSession.Catalog;
            if (catalog == null) return "track database still loading";
            var piece = DynamicTrackBlocks.Piece(sections, null, 0, dyn.IsRoad);
            piece.Key = new PieceKey(obj.TileX, obj.TileZ, -1);
            piece.Position = new Vector3(dyn.Position.X, dyn.Position.Y, dyn.Position.Z);
            piece.Rotation = TrackSnap.MstsRotation(HeadingPitchRoll(obj));
            var layout = TrackPieces.Layout(piece, catalog);
            if (layout.Problem != null)
            {
                ClearDynPreview();
                return layout.Problem;
            }
            var line = new List<TrackPose>();
            foreach (var s in layout.Segments)
            {
                var length = s.Length;
                var steps = Math.Max(1, (int)Math.Ceiling(length));
                if (line.Count == 0) line.Add(s.Start);
                for (var i = 1; i <= steps; i++)
                    line.Add(i == steps ? s.End : TrackGeometry.Advance(s.Start, s.Geom, length * i / steps));
            }
            lock (Lock)
            {
                DynPreviewObject = obj;
                DynPreviewLine = line.Count >= 2 ? line : null;
            }
            return null;
        }

        public void ClearDynPreview()
        {
            lock (Lock)
            {
                DynPreviewObject = null;
                DynPreviewLine = null;
            }
        }

        /// <summary>Under Lock (PrepareFrame).</summary>
        void PrepareDynPreview(RenderFrame frame)
        {
            if (DynPreviewLine == null || DynPreviewObject == null) return;
            if (DynPreviewObject.Deleted || !Selected.Contains(DynPreviewObject))
            {
                DynPreviewObject = null;
                DynPreviewLine = null;
                return;
            }
            var band = new List<VertexPositionColor>();
            AddBand(band, DynPreviewLine, SpikeGauge(), DynPreviewColor);
            var lines = new List<VertexPositionColor>();
            var lift = new Vector3(0, 0.42f, 0);
            for (var i = 1; i < DynPreviewLine.Count; i++)
            {
                lines.Add(new VertexPositionColor(CameraRelative(DynPreviewLine[i - 1]) + lift, Color.White));
                lines.Add(new VertexPositionColor(CameraRelative(DynPreviewLine[i]) + lift, Color.White));
            }
            var identity = Matrix.Identity;
            if (band.Count >= 3)
                frame.AddPrimitive(BoxMaterial, new TrianglePrimitive(band.ToArray()), RenderPrimitiveGroup.World, ref identity);
            if (lines.Count >= 2)
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(lines.ToArray()), RenderPrimitiveGroup.World, ref identity);
        }
    }
}
