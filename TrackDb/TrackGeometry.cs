// ORE - Other Route Editor
// File: TrackDb/TrackGeometry.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:30 UTC  Created (P1). Track positions and directions as the track database stores them (tile,
//                         X Y Z in MSTS coordinates with Z north, AX pitch, AY heading, AZ roll), and the maths to
//                         walk along a tsection section, turn round, and place a track piece's paths from its .w
//                         position and rotation. Curves follow the Open Rails Traveller (a curve with Angle > 0
//                         turns right, so AY grows), the same maths as the yellow TDB lines. .w rotations are turned
//                         into directions the way Open Rails places scenery (quaternion A B -C D in XNA space).
//   2026-12-22 18:51 UTC  PitchAlong: an object's pitch on a graded line (Align > To track or road with its grade).

using System;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;

namespace ORE.TrackDb
{
    /// <summary>A place on the track and the direction of travel there, as stored in the TDB.</summary>
    public struct TrackPose
    {
        public int TileX, TileZ;
        /// <summary>Position inside the tile, MSTS coordinates (Z north).</summary>
        public Vector3 P;
        /// <summary>Pitch, heading (0 = north, grows clockwise) and roll, radians.</summary>
        public float AX, AY, AZ;

        public TrackPose(int tileX, int tileZ, Vector3 p, float ax, float ay, float az)
        {
            TileX = tileX; TileZ = tileZ; P = p; AX = ax; AY = ay; AZ = az;
        }

        public override string ToString() => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0} {1} ({2:F2} {3:F2} {4:F2}) hdg {5:F1}", TileX, TileZ, P.X, P.Y, P.Z, MathHelper.ToDegrees(TrackGeometry.WrapPositive(AY)));
    }

    /// <summary>Shape of one track section: straight (Length) or curve (Radius and Angle, degrees, positive = right).</summary>
    public sealed class SectionGeom
    {
        public uint Index;
        public float Radius;
        public float AngleDegrees;
        public float StraightLength;
        public bool IsCurve => Radius > 0 && AngleDegrees != 0;
        public float Length => IsCurve ? Math.Abs(MathHelper.ToRadians(AngleDegrees)) * Radius : StraightLength;

        public static SectionGeom From(TrackSection section)
        {
            if (section == null) return null;
            var g = new SectionGeom { Index = section.SectionIndex };
            if (section.SectionCurve != null && section.SectionCurve.Radius > 0)
            {
                g.Radius = section.SectionCurve.Radius;
                g.AngleDegrees = section.SectionCurve.Angle;
            }
            else
                g.StraightLength = section.SectionSize?.Length ?? 0;
            return g;
        }

        public override string ToString() => IsCurve ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}: curve R {1} {2} deg", Index, Radius, AngleDegrees)
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}: straight {1} m", Index, StraightLength);
    }

    public static class TrackGeometry
    {
        public const float TileSize = 2048f;
        const float TwoPi = (float)(2 * Math.PI);

        /// <summary>Move the position into its own tile (x and z between -1024 and 1024).</summary>
        public static TrackPose Normalize(TrackPose pose)
        {
            while (pose.P.X >= TileSize / 2) { pose.P.X -= TileSize; pose.TileX++; }
            while (pose.P.X < -TileSize / 2) { pose.P.X += TileSize; pose.TileX--; }
            while (pose.P.Z >= TileSize / 2) { pose.P.Z -= TileSize; pose.TileZ++; }
            while (pose.P.Z < -TileSize / 2) { pose.P.Z += TileSize; pose.TileZ--; }
            return pose;
        }

        /// <summary>Vector from a to b in metres (MSTS coordinates).</summary>
        public static Vector3 Delta(in TrackPose a, in TrackPose b) =>
            new Vector3((b.TileX - a.TileX) * TileSize + b.P.X - a.P.X, b.P.Y - a.P.Y, (b.TileZ - a.TileZ) * TileSize + b.P.Z - a.P.Z);

        public static float Distance(in TrackPose a, in TrackPose b) => Delta(a, b).Length();

        public static Vector3 Delta(int tileXa, int tileZa, Vector3 a, int tileXb, int tileZb, Vector3 b) =>
            new Vector3((tileXb - tileXa) * TileSize + b.X - a.X, b.Y - a.Y, (tileZb - tileZa) * TileSize + b.Z - a.Z);

        public static Matrix Orientation(in TrackPose pose) => Matrix.CreateFromYawPitchRoll(pose.AY, pose.AX, pose.AZ);

        /// <summary>Unit direction of travel (MSTS coordinates).</summary>
        public static Vector3 Forward(in TrackPose pose) => Vector3.Transform(Vector3.UnitZ, Orientation(pose));

        /// <summary>Pitch and heading of a direction (MSTS coordinates), the inverse of Forward.</summary>
        public static void FromForward(Vector3 forward, out float ax, out float ay)
        {
            forward.Normalize();
            ay = (float)Math.Atan2(forward.X, forward.Z);
            ax = -(float)Math.Asin(MathHelper.Clamp(forward.Y, -1, 1));
        }

        public static float WrapPositive(float angle)
        {
            angle %= TwoPi;
            if (angle < 0) angle += TwoPi;
            return angle;
        }

        /// <summary>Smallest difference between two headings, -pi..pi.</summary>
        public static float HeadingDifference(float a, float b) => MathHelper.WrapAngle(a - b);

        /// <summary>Pitch (degrees, front up = positive, as in F2) of an object standing along the line: facing the line's
        /// direction, or against it.</summary>
        public static float PitchAlong(in TrackPose pose, bool against)
        {
            var up = Vector3.Transform(Vector3.UnitZ, Orientation(pose)).Y;
            var pitch = MathHelper.ToDegrees((float)Math.Asin(MathHelper.Clamp(up, -1, 1)));
            return against ? -pitch : pitch;
        }

        /// <summary>Same place, facing the other way.</summary>
        public static TrackPose Reverse(TrackPose pose)
        {
            pose.AY = pose.AY + MathHelper.Pi;
            if (pose.AY > TwoPi) pose.AY -= TwoPi;
            pose.AX = -pose.AX;
            pose.AZ = -pose.AZ;
            return pose;
        }

        /// <summary>Length of a section in metres (0 when unknown).</summary>
        public static float Length(SectionGeom section) => section?.Length ?? 0;

        /// <summary>Turn of a section in radians, positive to the right (0 for straight).</summary>
        public static float Turn(SectionGeom section) => section == null ? 0 : MathHelper.ToRadians(section.AngleDegrees);

        /// <summary>The place a distance along a section that starts at start (the whole section when distance &lt; 0).</summary>
        public static TrackPose Advance(in TrackPose start, SectionGeom section, float distance = -1)
        {
            var length = Length(section);
            if (distance < 0 || distance > length) distance = length;
            var orientation = Orientation(start);
            var result = start;
            if (section != null && section.IsCurve)
            {
                var sign = Math.Sign(section.AngleDegrees);
                var along = distance / section.Radius;
                var startToCentre = Vector3.Right * section.Radius * sign;
                var displacement = Matrix.Identity;
                displacement.Translation = -startToCentre;
                displacement *= Matrix.CreateRotationY(along * sign);
                displacement.Translation += startToCentre;
                displacement *= orientation;
                result.P = start.P + displacement.Translation;
                FromForward(Vector3.Transform(Vector3.UnitZ, Matrix.CreateRotationY(along * sign) * orientation), out result.AX, out result.AY);
                result.AZ = start.AZ;
            }
            else
            {
                result.P = start.P + Vector3.Transform(new Vector3(0, 0, distance), orientation);
            }
            return Normalize(result);
        }

        /// <summary>Rotate an MSTS vector by a .w QDirection, as Open Rails places scenery.</summary>
        public static Vector3 RotateMsts(Vector3 v, Quaternion qDirection)
        {
            var q = new Quaternion(qDirection.X, qDirection.Y, -qDirection.Z, qDirection.W);
            var r = Vector3.Transform(new Vector3(v.X, v.Y, -v.Z), q);
            return new Vector3(r.X, r.Y, -r.Z);
        }

        /// <summary>Start of one tsection path of a piece placed at position/qDirection on a tile.</summary>
        public static TrackPose PathStart(int tileX, int tileZ, Vector3 position, Quaternion qDirection, Vector3 pathOffset, float pathAngleDegrees)
        {
            var p = position + RotateMsts(pathOffset, qDirection);
            var a = MathHelper.ToRadians(pathAngleDegrees);
            var forward = RotateMsts(new Vector3((float)Math.Sin(a), 0, (float)Math.Cos(a)), qDirection);
            FromForward(forward, out var ax, out var ay);
            return Normalize(new TrackPose(tileX, tileZ, p, ax, ay, 0));
        }

        /// <summary>Nearest point on a section to a place: distance along the section and the distance off it.</summary>
        public static void Project(in TrackPose start, SectionGeom section, in TrackPose place, out float along, out float off)
        {
            var length = Length(section);
            along = 0;
            off = float.MaxValue;
            if (length <= 0) return;
            // Walk in steps no longer than 1 m, then refine around the best step.
            var steps = Math.Max(1, (int)Math.Ceiling(length));
            var best = 0f;
            var bestD = float.MaxValue;
            for (var i = 0; i <= steps; i++)
            {
                var s = length * i / steps;
                var d = Distance(Advance(start, section, s), place);
                if (d < bestD) { bestD = d; best = s; }
            }
            var lo = Math.Max(0, best - length / steps);
            var hi = Math.Min(length, best + length / steps);
            for (var k = 0; k < 30; k++)
            {
                var m1 = lo + (hi - lo) / 3;
                var m2 = hi - (hi - lo) / 3;
                if (Distance(Advance(start, section, m1), place) < Distance(Advance(start, section, m2), place)) hi = m2; else lo = m1;
            }
            along = (lo + hi) / 2;
            off = Distance(Advance(start, section, along), place);
        }
    }
}
