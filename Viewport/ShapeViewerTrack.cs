// ORE - Other Route Editor
// File: Viewport/ShapeViewerTrack.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:10  Created. User: track under the model of the shape viewer, either dynamic track (the route's track profile) or a track
//                         shape chosen in the settings, repeated when the model is longer than one piece of it.
//   2026-12-28 12:40 UTC  User: the top of the rails is 0.3 m above the foot of a track shape; the track is drawn that much lower, for shapes and trains alike.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using BoundingBox = Microsoft.Xna.Framework.BoundingBox;

namespace ORE
{
    /// <summary>The track below the models, along the Z axis with its centre line at X 0.</summary>
    public sealed class ViewedTrack
    {
        /// <summary>From the foot of a track shape to the top of its rails: the track is drawn this much lower, so that a model stands on the
        /// rails at its own height 0.</summary>
        public const float RailHeight = 0.3f;

        public string Name;
        /// <summary>Something the picture does not show, or null.</summary>
        public string Note;
        /// <summary>How far the track reaches to the left and right.</summary>
        public float Left, Right;
        string[] Folders;
        // A track shape: one piece, from Z 0 to -PieceLength after ToStart.
        ViewedShape Piece;
        float PieceLength;
        Matrix ToStart;
        // Dynamic track: made in the length that is needed.
        TrProfile Profile;
        readonly Dictionary<float, ViewedShape> Made = new Dictionary<float, ViewedShape>();

        /// <summary>The track at a place to the side for a model from one Z to another, a little longer than asked for.
        /// A model that was moved along to somewhere else gets more track, the track itself stays.</summary>
        public List<ViewedPiece> Under(float from, float to, float x, float movedFrom, float movedTo)
        {
            float middle = (from + to) / 2, length = Math.Max(0.1f, to - from);
            var list = new List<ViewedPiece>();
            if (Profile != null)
            {
                float start = Math.Min(middle - Math.Max(5, length / 2 + 1), movedFrom - 1), end = Math.Max(middle + Math.Max(5, length / 2 + 1), movedTo + 1);
                length = (float)Math.Ceiling(end - start);
                middle = (start + end) / 2;
                if (!Made.TryGetValue(length, out var shape)) Made[length] = shape = Dynamic(Profile, length);
                list.Add(new ViewedPiece { Shape = shape, World = Matrix.CreateTranslation(x, -RailHeight, middle + length / 2), TextureFolders = Folders });
                return list;
            }
            var count = Math.Min(5000, Math.Max(1, (int)Math.Ceiling((length - 0.01f) / PieceLength)));
            var back = middle + count * PieceLength / 2;
            int More(float distance) => Math.Min(5000, Math.Max(0, (int)Math.Ceiling((distance - 0.01f) / PieceLength)));
            int behind = More(movedTo - back), ahead = More(back - count * PieceLength - movedFrom);
            for (var i = -behind; i < count + ahead; i++)
                list.Add(new ViewedPiece { Shape = Piece, World = ToStart * Matrix.CreateTranslation(x, -RailHeight, back - i * PieceLength), TextureFolders = Folders });
            return list;
        }

        public List<ViewedPiece> Under(float from, float to, float x) => Under(from, to, x, from, to);

        public string PieceText => Profile != null ? null : Units.Length(PieceLength, 2) + " a piece";

        /// <summary>Straight dynamic track with the route's profile.</summary>
        public static ViewedTrack FromProfile(TrProfile profile, string[] textureFolders)
        {
            var track = new ViewedTrack { Name = "dynamic track, " + profile.Name, Profile = profile, Folders = textureFolders };
            var box = track.Under(0, 1, 0)[0].Shape.Level(0).Box;
            track.Left = box.Min.X; track.Right = box.Max.X;
            if (profile.LODs.Cast<LOD>().SelectMany(l => l.LODItems.Cast<LODItem>()).Any(i => i.Templates3D.Count > 0)) track.Note = "The 3D parts of this track profile are not shown";
            return track;
        }

        /// <summary>A track shape. Its length and start come from tsection.dat, else from the size of the shape.</summary>
        public static ViewedTrack FromShape(ViewedShape shape, string[] textureFolders, TrackSectionsFile sections)
        {
            var name = Path.GetFileName(shape.File);
            var box = shape.Level(0).Box;
            var track = new ViewedTrack { Name = name, Piece = shape, Folders = textureFolders, PieceLength = Math.Max(0.5f, box.Max.Z - box.Min.Z), ToStart = Matrix.CreateTranslation(0, 0, -box.Max.Z) };
            var known = sections?.TrackShapes?.Values.FirstOrDefault(s => name.Equals(s.FileName, StringComparison.OrdinalIgnoreCase));
            var found = false;
            foreach (var path in known?.SectionIdxs ?? new SectionIdx[0])
            {
                var parts = (path?.TrackSections ?? new uint[0]).Select(i => SectionGeom.From(sections.TrackSections.TryGetValue(i, out var s) ? s : null)).ToList();
                if (parts.Count == 0 || parts.Any(g => g == null || g.IsCurve) || parts.Sum(g => g.Length) < 0.1f) continue;
                var start = TrackGeometry.PathStart(0, 0, Vector3.Zero, Quaternion.Identity, new Vector3((float)path.X, (float)path.Y, (float)path.Z), (float)path.A);
                track.PieceLength = parts.Sum(g => g.Length);
                // This track of the shape lies under the model, begins at 0 and runs forward.
                track.ToStart = Matrix.CreateTranslation(-start.P.X, -start.P.Y, start.P.Z) * Matrix.CreateRotationY(start.AY);
                found = true;
                break;
            }
            if (!found) track.Note = known == null ? name + " is not in tsection.dat: repeated by the size of the shape" : name + " has no straight track: choose a straight one";
            var corners = box.GetCorners().Select(c => Vector3.Transform(c, track.ToStart)).ToList();
            track.Left = corners.Min(c => c.X); track.Right = corners.Max(c => c.X);
            return track;
        }

        static ViewedShape Dynamic(TrProfile profile, float length)
        {
            var level = new ViewedLevel();
            var all = new List<VertexPositionColorTexture>();
            // Each level of a profile adds parts to those seen from farther away, or replaces them: then the nearest one is taken.
            var lods = profile.LODs.Cast<LOD>().ToList();
            if (profile.LODMethod == TrProfile.LODMethods.CompleteReplacement) lods = lods.OrderBy(l => l.CutoffRadius).Take(1).ToList();
            foreach (var item in lods.SelectMany(l => l.LODItems.Cast<LODItem>()).OrderBy(i => (i.ShaderName ?? "").StartsWith("BlendATex", StringComparison.OrdinalIgnoreCase)))
            {
                var part = new ViewedPart { Texture = item.TexName ?? "", First = all.Count, Cut = item.AlphaTestMode == 1 };
                part.Add = (item.ShaderName ?? "").StartsWith("AddATex", StringComparison.OrdinalIgnoreCase);
                part.Blend = part.Add || (item.ShaderName ?? "").StartsWith("BlendATex", StringComparison.OrdinalIgnoreCase);
                part.Address = (item.TexAddrModeName ?? "").ToLowerInvariant() switch { "mirror" => 2, "clamp" => 3, "border" => 4, _ => 1 };
                foreach (Polyline line in item.Polylines)
                    for (var i = 1; i < line.Vertices.Count; i++)
                    {
                        Vertex a = (Vertex)line.Vertices[i - 1], b = (Vertex)line.Vertices[i];
                        VertexPositionColorTexture At(Vertex v, float along) => new VertexPositionColorTexture(new Vector3(v.Position.X, v.Position.Y, -along), ShapeViewerLoader.Light(v.Normal, false), v.TexCoord + line.DeltaTexCoord * along);
                        VertexPositionColorTexture a0 = At(a, 0), b0 = At(b, 0), a1 = At(a, length), b1 = At(b, length);
                        // Clockwise as seen from the side the normal points to.
                        var face = Vector3.Cross(b0.Position - a0.Position, a1.Position - a0.Position);
                        if (Vector3.Dot(face, a.Normal + b.Normal) > 0) all.AddRange(new[] { a0, a1, b0, b0, a1, b1 });
                        else all.AddRange(new[] { a0, b0, a1, a1, b0, b1 });
                    }
                part.Count = all.Count - part.First;
                if (part.Count > 0) level.Parts.Add(part);
            }
            level.Vertices = all.ToArray();
            if (all.Count > 0) level.Box = BoundingBox.CreateFromPoints(all.Select(v => v.Position));
            var shape = new ViewedShape { File = "dynamic track " + length };
            shape.Levels.Add(level);
            shape.Textures = level.Parts.Select(p => p.Texture).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return shape;
        }
    }
}
