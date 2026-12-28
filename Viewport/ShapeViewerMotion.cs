// ORE - Other Route Editor
// File: Viewport/ShapeViewerMotion.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:31  Created. User: every animation of a shape off, on or looped, with its own speed.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using ORTS.Common.Input;

namespace ORE
{
    /// <summary>Parts Open Rails finds by their names and moves with a key.</summary>
    public sealed class KeyedMotion
    {
        /// <summary>null = no key of its own (wheels turn while the train runs).</summary>
        public UserCommand? Command;
        public string Label;
        /// <summary>It runs as long as it is on: wipers, not doors.</summary>
        public bool Runs;
        /// <summary>How the names of the parts begin.</summary>
        public string[] Names;

        static KeyedMotion Of(UserCommand? command, string label, bool runs, params string[] names) => new KeyedMotion { Command = command, Label = label, Runs = runs, Names = names };

        public static readonly KeyedMotion Wheels = Of(null, "Wheels", true, "WHEELS");
        public static readonly KeyedMotion[] All =
        {
            Wheels,
            Of(UserCommand.ControlPantograph1, "Pantograph 1", false, "PANTOGRAPH...1"), Of(UserCommand.ControlPantograph2, "Pantograph 2", false, "PANTOGRAPH...2"),
            Of(UserCommand.ControlPantograph3, "Pantograph 3", false, "PANTOGRAPH...3"), Of(UserCommand.ControlPantograph4, "Pantograph 4", false, "PANTOGRAPH...4"),
            Of(UserCommand.ControlDoorLeft, "Doors left", false, "DOOR_D", "DOOR_E", "DOOR_F"), Of(UserCommand.ControlDoorRight, "Doors right", false, "DOOR_A", "DOOR_B", "DOOR_C"),
            Of(UserCommand.ControlWindowLeft, "Windows left", false, "LEFTWINDOW"), Of(UserCommand.ControlWindowRight, "Windows right", false, "RIGHTWINDOW"),
            Of(UserCommand.ControlMirror, "Mirrors", false, "MIRROR"), Of(UserCommand.ControlWiper, "Wipers", true, "WIPER"), Of(UserCommand.ControlBell, "Bell", true, "ORTSBELL"),
            Of(UserCommand.ControlGenericItem1, "Item 1", false, "ORTSITEM1TWOSTATE"), Of(UserCommand.ControlGenericItem1, "Item 1, running", true, "ORTSITEM1CONTINUOUS"),
            Of(UserCommand.ControlGenericItem2, "Item 2", false, "ORTSITEM2TWOSTATE"), Of(UserCommand.ControlGenericItem2, "Item 2, running", true, "ORTSITEM2CONTINUOUS"),
            Of(UserCommand.ControlDiscreteUnload, "Unload", false, "UNLOADINGPARTS"), Of(UserCommand.ControlHandbrakeFull, "Hand brake", false, "ORTSHANDBRAKE"),
            Of(UserCommand.ControlTrainBrakeIncrease, "Brakes", false, "ORTSBRAKECYLINDER", "ORTSBRAKERIGGING"),
        };

        /// <summary>The one a part belongs to by its name (upper case), or null.</summary>
        public static KeyedMotion Find(string name)
        {
            if (name.StartsWith("PANTO"))
            {
                var number = name.Contains("1") ? 1 : name.Contains("2") ? 2 : name.Contains("3") ? 3 : name.Contains("4") ? 4 : 1;
                return All.First(k => k.Label == "Pantograph " + number);
            }
            return All.Skip(1).FirstOrDefault(k => k.Names.Any(n => name.StartsWith(n)));
        }
    }

    /// <summary>Named parts of one shape that move together: a pantograph, the doors of one side, a single gate.</summary>
    public sealed class ViewedClip
    {
        public string Name;
        /// <summary>Its key in Open Rails, or null for a part that has a name of its own.</summary>
        public KeyedMotion Key;
        /// <summary>The last frame, and frames a second as the file says.</summary>
        public float Last, Rate;
        /// <summary>The end is another position than the start (a door): a loop goes there and back.</summary>
        public bool Back;
        /// <summary>It has a position at rest and another one: a door, a gate, but not a wheel.</summary>
        public bool Settles;
        /// <summary>The frame of that other position. Many gates go there and back again within their frames.</summary>
        public float Far;
        /// <summary>The parts with their keys; without keys = wheels, one turn in all frames.</summary>
        public readonly List<(int Node, List<controller> Keys)> Moves = new List<(int, List<controller>)>();

        /// <summary>The animations of a shape. rest = its matrices as they stand in the file.</summary>
        public static List<ViewedClip> Read(shape shape, (string Name, int Parent)[] nodes, Matrix[] rest)
        {
            var animation = shape.animations?.FirstOrDefault();
            var names = nodes.Select(n => n.Name.ToUpperInvariant()).ToArray();
            var vehicle = names.Any(n => n.StartsWith("WHEELS") || n.StartsWith("BOGIE"));
            float rate = animation != null && animation.FrameRate > 0 ? animation.FrameRate : 30;
            var clips = new List<ViewedClip>();
            var spun = false;
            for (var i = 0; i < nodes.Length; i++)
            {
                var keys = animation?.anim_nodes != null && i < animation.anim_nodes.Count ? animation.anim_nodes[i].controllers?.Where(Moving).ToList() : null;
                var animated = keys?.Count > 0;
                var wheel = names[i].StartsWith("WHEELS") && names[i].Length >= 7 && names[i].Length <= 9;
                // Open Rails turns the wheels of bogies, and those without keys, by the way the train runs. High up they are fans.
                var spin = wheel && (!animated && World(nodes, rest, i).M42 < 3 || names[i].Length > 7 && nodes[i].Parent >= 0 && names[nodes[i].Parent].StartsWith("BOGIE"));
                if (!animated && !spin) continue;
                spun |= spin;
                var key = Group(names, nodes, i, vehicle);
                var name = key?.Label ?? nodes[i].Name;
                var clip = clips.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (clip == null) clips.Add(clip = new ViewedClip { Name = name, Key = key, Rate = rate });
                clip.Moves.Add((i, spin ? null : keys));
                if (!spin) clip.Last = Math.Max(clip.Last, keys.Max(k => k[k.Count - 1].Frame));
            }
            foreach (var clip in clips)
            {
                // Only turning wheels: a turn a second.
                if (clip.Last <= 0) { clip.Last = clip.Far = clip.Rate; continue; }
                clip.Settles = clip.Moves.All(m => m.Keys != null && m.Keys.All(k => !Turns(k)));
                clip.Far = clip.Last;
                if (!clip.Settles) continue;
                clip.Back = clip.Moves.Any(m => m.Keys.Any(k => !Same(k[0], k[k.Count - 1])));
                if (!clip.Back) clip.Far = clip.Moves.SelectMany(m => m.Keys).SelectMany(k => k.Select(p => (p.Frame, Away: Apart(k[0], p)))).OrderByDescending(p => p.Away).ThenBy(p => p.Frame).First().Frame;
                // Gates and doors often have two frames only; Open Rails gives them its own time, here it is three seconds one way.
                if (clip.Far / clip.Rate < 1) clip.Rate = clip.Far / 3;
            }
            return clips;
        }

        /// <summary>What Open Rails moves together: by the part's own name, or one it hangs on; null = by itself.</summary>
        static KeyedMotion Group(string[] names, (string Name, int Parent)[] nodes, int at, bool vehicle)
        {
            for (int i = at, steps = 0; i >= 0 && steps < 256; i = nodes[i].Parent, steps++)
                if (KeyedMotion.Find(names[i]) is KeyedMotion key) return key;
            // Rods and the like go with the wheels.
            return vehicle && !names[at].Contains("FAN") && !names[at].StartsWith("DOOR") ? KeyedMotion.Wheels : null;
        }

        static bool Moving(controller c) => c != null && c.Count > 1 && c[c.Count - 1].Frame > 0 && c.Any(k => !Same(c[0], k));
        static bool Same(KeyPosition a, KeyPosition b) => a is linear_key p && b is linear_key q ? Vector3.DistanceSquared(Place(p), Place(q)) < 1e-8f
            : a is linear_key || b is linear_key || Math.Abs(Quaternion.Dot(Turn(a), Turn(b))) > 0.999999f;
        static double Apart(KeyPosition a, KeyPosition b) => a is linear_key p && b is linear_key q ? Vector3.Distance(Place(p), Place(q)) : a is linear_key || b is linear_key ? 0 : 1 - Math.Abs(Quaternion.Dot(Turn(a), Turn(b)));

        /// <summary>It turns on in one direction, so far round that running back would be wrong.</summary>
        static bool Turns(controller c)
        {
            if (c.Any(k => k is linear_key)) return false;
            var sum = Vector3.Zero;
            for (var i = 1; i < c.Count; i++)
            {
                var q = Quaternion.Inverse(Turn(c[i - 1])) * Turn(c[i]);
                if (q.W < 0) q = -q;
                var axis = new Vector3(q.X, q.Y, q.Z);
                if (axis.LengthSquared() > 1e-12f) sum += Vector3.Normalize(axis) * 2 * (float)Math.Acos(Math.Min(1, q.W));
            }
            return sum.Length() > Math.PI * 1.2;
        }

        static Vector3 Place(linear_key k) => new Vector3(k.X, k.Y, -k.Z);
        static Quaternion Turn(KeyPosition k)
        {
            var q = k is slerp_rot s ? new Quaternion(s.X, s.Y, -s.Z, s.W) : k is tcb_key t ? new Quaternion(t.X, t.Y, -t.Z, t.W) : Quaternion.Identity;
            return q.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(q);
        }

        /// <summary>The matrix of a part at a frame, as Open Rails works it out.</summary>
        Matrix Pose(Matrix rest, List<controller> keys, float frame)
        {
            if (keys == null) return Matrix.CreateRotationX(-MathHelper.TwoPi * frame / Last) * rest;
            foreach (var c in keys)
            {
                var i = 0;
                while (i + 1 < c.Count && c[i + 1].Frame <= frame) i++;
                KeyPosition a = c[i], b = c[Math.Min(i + 1, c.Count - 1)];
                var amount = a.Frame < b.Frame ? MathHelper.Clamp((frame - a.Frame) / (b.Frame - a.Frame), 0, 1) : 0;
                if (a is linear_key p && b is linear_key q) rest.Translation = Vector3.Lerp(Place(p), Place(q), amount);
                else
                {
                    var at = rest.Translation;
                    rest = Matrix.CreateFromQuaternion(Quaternion.Slerp(Turn(a), Turn(b), amount));
                    rest.Translation = at;
                }
            }
            return rest;
        }

        public void Put(Matrix[] locals, Matrix[] rest, float frame) { foreach (var (node, keys) in Moves) locals[node] = Pose(rest[node], keys, frame); }

        /// <summary>Where a part stands in the shape; the matrix of the topmost one is not used, as in Open Rails.</summary>
        public static Matrix World((string Name, int Parent)[] nodes, Matrix[] locals, int node)
        {
            var world = Matrix.Identity;
            for (var steps = 0; node >= 0 && node < nodes.Length && nodes[node].Parent >= 0 && steps < 256; node = nodes[node].Parent, steps++) world *= locals[node];
            return world;
        }
    }

    public enum MotionMode { Off, On, Loop }

    /// <summary>One animation of a shown file, in all its shapes that have it: the wheels of a whole train.</summary>
    public sealed class ShownMotion
    {
        sealed class Run { public ViewedShape Shape; public ViewedClip Clip; public float Frame; public bool Backwards; }

        public string Name;
        public KeyedMotion Key;
        MotionMode mode;
        /// <summary>100 = as fast as the frame rate in the file.</summary>
        public float Percent = 100;
        readonly List<Run> Runs = new List<Run>();
        /// <summary>All shapes are at rest, or at the end of what was switched on.</summary>
        public bool Still { get; private set; } = true;

        /// <summary>On = once to the end, where it stays. Off = back to the start: doors and the like go there, the rest jumps.</summary>
        public MotionMode Mode
        {
            get => mode;
            set
            {
                if (mode == value) return;
                mode = value; Still = false;
                foreach (var r in Runs)
                {
                    r.Backwards = false;
                    if (!r.Clip.Settles && (value == MotionMode.Off || value == MotionMode.On)) r.Frame = 0;
                }
            }
        }

        public static List<ShownMotion> Of(ViewedFile file)
        {
            var list = new List<ShownMotion>();
            foreach (var shape in file.Pieces.Select(p => p.Shape).Distinct())
                foreach (var clip in shape.Clips)
                {
                    var motion = list.FirstOrDefault(m => m.Name.Equals(clip.Name, StringComparison.OrdinalIgnoreCase));
                    if (motion == null) list.Add(motion = new ShownMotion { Name = clip.Name, Key = clip.Key });
                    motion.Runs.Add(new Run { Shape = shape, Clip = clip });
                }
            return list;
        }

        /// <summary>Seconds go by; true when something moved.</summary>
        public bool Step(float seconds)
        {
            if (Still) return false;
            var going = false;
            foreach (var r in Runs)
            {
                var way = seconds * r.Clip.Rate * Percent / 100;
                var last = r.Clip.Last;
                if (mode == MotionMode.Off) r.Frame = Math.Max(0, r.Frame - way);
                else if (mode == MotionMode.On) r.Frame = r.Frame > r.Clip.Far ? Math.Max(r.Clip.Far, r.Frame - way) : Math.Min(r.Clip.Far, r.Frame + way);
                else if (r.Clip.Back)
                {
                    // There and back again: 0 to twice the length, folded.
                    var at = ((r.Backwards ? 2 * last - r.Frame : r.Frame) + way) % (2 * last);
                    r.Backwards = at > last;
                    r.Frame = r.Backwards ? 2 * last - at : at;
                }
                else r.Frame = (r.Frame + way) % last;
                going |= mode == MotionMode.Loop || mode == MotionMode.On && r.Frame != r.Clip.Far || mode == MotionMode.Off && r.Frame > 0;
            }
            Still = !going;
            return true;
        }

        internal void Put(ViewedShape shape, Matrix[] locals)
        {
            foreach (var r in Runs) if (r.Shape == shape && (mode != MotionMode.Off || r.Frame > 0)) r.Clip.Put(locals, shape.Rest, r.Frame);
        }
    }
}
