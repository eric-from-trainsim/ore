// ORE - Other Route Editor
// File: Viewport/ConsistOnTrack.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:57 UTC  Created (user, 12-22: place an equipment consist on the track, slide it along the TDB vector and
//                         through junctions, flip it after placing; nothing is saved).
//                         A .con file loaded as an Open Rails train standing on the track of the 3D view: Load (any thread),
//                         Place (front of the train at a point), Slide, Flip (end for end where it stands). Open Rails works
//                         out where every car and bogie goes (Train.CalculatePositionOfCars). No route file is touched.
//   2026-12-23 02:12 UTC  Consists are stored with the route (user, 12-23): Restore finds a stored front and rear on the track again and
//                         sets the switches between them; Stored gives the place to store. Replaces Reattach.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using Orts.Simulation;
using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using ORE.TrackDb;

namespace ORE
{
    public sealed class ConsistOnTrack
    {
        /// <summary>Metres kept free between the train and the end of the line.</summary>
        const float EndMargin = 0.1f;

        public Train Train { get; private set; }
        public string FilePath { get; private set; }
        public string Name { get; private set; }
        /// <summary>Cars left out, with the reason.</summary>
        public List<string> Problems { get; } = new List<string>();
        public bool Placed { get; private set; }
        public bool Flipped { get; private set; }
        /// <summary>The stored consist this train stands for; another one in the store means the train must be put down again.</summary>
        public PlacedConsist Record { get; set; }
        /// <summary>Cars whose wheels the 3D view had read when the cars were last placed.</summary>
        public int WheelsRead { get; set; } = -1;

        /// <summary>Length over the whole train, couplers included (as Train.CalculatePositionOfCars counts it).</summary>
        public float LengthM
        {
            get
            {
                var length = 0f;
                for (var i = 0; i < Train.Cars.Count; i++)
                    length += Train.Cars[i].CarLengthM + (i < Train.Cars.Count - 1 ? Train.Cars[i].CouplerSlackM + Train.Cars[i].GetCouplerZeroLengthM() : 0);
                return length;
            }
        }

        /// <summary>The content folder's consist files, by name.</summary>
        public static List<string> Files(string basePath)
        {
            var folder = Path.Combine(basePath ?? "", "TRAINS", "CONSISTS");
            return !Directory.Exists(folder) ? new List<string>()
                : Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).Equals(".con", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Read a .con and every engine and wagon in it. Cars that can't be read are left out (Problems).</summary>
        public static ConsistOnTrack Load(Simulator simulator, string file)
        {
            var cfg = new ConsistFile(file, false).Train?.TrainCfg ?? throw new InvalidDataException("no Train ( TrainCfg ... ) in the file");
            var result = new ConsistOnTrack { FilePath = file, Name = Path.GetFileNameWithoutExtension(file) };
            // STATIC: Open Rails treats it as a parked train (lights off, never driven).
            var train = new Train(simulator) { TrainType = Train.TRAINTYPE.STATIC, Name = result.Name };
            result.Train = train;
            foreach (var wagon in cfg.WagonList)
            {
                var path = Path.Combine(simulator.BasePath, "TRAINS", wagon.IsEOT ? "ORTS_EOT" : "TRAINSET", wagon.Folder ?? "", wagon.Name + (wagon.IsEngine ? ".eng" : wagon.IsEOT ? ".eot" : ".wag"));
                if (!File.Exists(path)) { result.Problems.Add("missing " + path); continue; }
                var before = train.Cars.Count;
                try
                {
                    var car = RollingStock.Load(simulator, train, path);
                    car.Flipped = wagon.Flip;
                    car.UiD = wagon.UiD;
                    car.CarID = "ORE - " + car.UiD;
                    car.FreightAnimations?.Load(wagon.LoadDataList);
                }
                catch (Exception error)
                {
                    while (train.Cars.Count > before) train.Cars.RemoveAt(train.Cars.Count - 1);
                    result.Problems.Add(Path.GetFileName(path) + ": " + (error.InnerException ?? error).Message);
                }
            }
            if (train.Cars.Count == 0)
                throw new InvalidDataException(cfg.WagonList.Count == 0 ? "the consist is empty" : "no car could be loaded; first problem: " + result.Problems.First());
            train.CheckFreight();
            return result;
        }

        /// <summary>
        /// Stand the train with its front at the traveller, facing its way. Near the end of a line it moves forward until the
        /// rear fits. Returns null, or why it can't stand there (the train then stays where it was).
        /// </summary>
        public string Place(Traveller at)
        {
            var length = LengthM;
            var rear = new Traveller(at);
            var room = -TrackWalk.Move(rear, -(length + EndMargin), out var stopped, align: true);
            if (stopped)
            {
                var front = new Traveller(at);
                var ahead = TrackWalk.Move(front, length + 2 * EndMargin - room, out stopped, align: true);
                if (stopped)
                    return string.Format("the track is too short here: the consist is {0:0} m long, there are {1:0} m", length, room + ahead);
            }
            TrackWalk.Move(rear, EndMargin, out _);
            Train.RearTDBTraveller = rear;
            Recalculate();
            Placed = true;
            return null;
        }

        /// <summary>Positions of every car from the rear of the train (also after a car's wheels were read by the 3D view).</summary>
        public void Recalculate() => Train.CalculatePositionOfCars(0, 0);

        /// <summary>Slide along the track: + forward, - back, through junctions as they are set. Returns the metres moved.</summary>
        public float Slide(float distance, out bool stopped)
        {
            stopped = false;
            if (!Placed || distance == 0) return 0;
            var end = new Traveller(distance > 0 ? Train.FrontTDBTraveller : Train.RearTDBTraveller);
            var sign = Math.Sign(distance);
            var moved = Math.Abs(TrackWalk.Move(end, distance + sign * EndMargin, out stopped, align: true)) - EndMargin;
            if (moved <= 0) return 0;
            Train.CalculatePositionOfCars(0, sign * moved);
            return sign * moved;
        }

        /// <summary>Turn the whole train end for end where it stands (only once it is placed).</summary>
        public bool Flip()
        {
            if (!Placed) return false;
            Train.ReverseCars();
            Flipped = !Flipped;
            // The couplers count from the other end now, so the length can differ by a few centimetres.
            var problem = Place(FrontAt(LengthM));
            if (problem != null) Recalculate();
            return true;
        }

        Traveller FrontAt(float length)
        {
            var front = new Traveller(Train.RearTDBTraveller);
            TrackWalk.Move(front, length, out _);
            return front;
        }

        /// <summary>Track node indexes of the junctions the train stands on: their switches must not be thrown.</summary>
        public HashSet<uint> JunctionsUnder()
        {
            var nodes = new HashSet<uint>();
            if (Placed) TrackWalk.Move(new Traveller(Train.RearTDBTraveller), LengthM, out _, false, n => nodes.Add(n.Index));
            return nodes;
        }

        static ConsistPlace PlaceOf(Traveller t) => new ConsistPlace(t.TileX, t.TileZ, t.X, t.Y, t.Z);

        /// <summary>The stored consist with this train's place, length and way round.</summary>
        public PlacedConsist Stored(PlacedConsist record) => record.WithPlace(PlaceOf(Train.FrontTDBTraveller), PlaceOf(Train.RearTDBTraveller), LengthM, Flipped);

        /// <summary>Put the train down where a stored consist stood. Returns null, or why it can't stand there.</summary>
        public string Restore(Simulator simulator, PlacedConsist record)
        {
            var at = FindFront(simulator, record);
            if (at == null) return "no track there now";
            var turn = record.Flipped != Flipped;
            if (turn) { Train.ReverseCars(); Flipped = !Flipped; }
            var problem = Place(at);
            if (problem != null)
            {
                if (turn) { Train.ReverseCars(); Flipped = !Flipped; }
                return problem;
            }
            Record = record;
            WheelsRead = -1;
            return null;
        }

        /// <summary>How far a stored place may be from the track, metres on the map and in height.</summary>
        const float OffTrackM = 2f, OffHeightM = 3f;
        /// <summary>Ways over the switches tried at most.</summary>
        const int MaxWays = 200;

        /// <summary>
        /// The front of a stored consist on the track as it is now, facing away from its rear. The switches between front and
        /// rear are set so that the way back leads over the stored rear. Null = no track leads from one to the other.
        /// </summary>
        static Traveller FindFront(Simulator simulator, PlacedConsist record)
        {
            var nodes = simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null) return null;
            foreach (var front in TravellersAt(simulator, nodes, record.Front))
                foreach (var turned in new[] { false, true })
                {
                    if (turned) front.ReverseDirection();
                    if (SetWayBack(front, record)) return front;
                }
            return null;
        }

        /// <summary>Travellers on every track at a place, the nearest first.</summary>
        static List<Traveller> TravellersAt(Simulator simulator, TrackNode[] nodes, ConsistPlace place)
        {
            var found = new List<(double Off, Traveller At)>();
            foreach (var node in nodes)
            {
                var sections = node?.TrVectorNode?.TrVectorSections;
                if (sections == null) continue;
                // Only nodes with a section near the place: Open Rails answers "not on this node" with an exception.
                if (!sections.Any(s => place.FlatDistance(s.TileX, s.TileZ, s.X, s.Z) < SectionLength(simulator, s) + 5)) continue;
                try
                {
                    var t = new Traveller(simulator.TSectionDat, nodes, node, place.TileX, place.TileZ, place.X, place.Z, Traveller.TravellerDirection.Forward);
                    var off = place.FlatDistance(t.TileX, t.TileZ, t.X, t.Z);
                    if (off <= OffTrackM && Math.Abs(t.Y - place.Y) <= OffHeightM) found.Add((off, t));
                }
                catch (Exception) { }
            }
            return found.OrderBy(f => f.Off).Select(f => f.At).ToList();
        }

        static float SectionLength(Simulator simulator, TrVectorSection section)
        {
            var s = simulator.TSectionDat.TrackSections.Get(section.SectionIndex);
            if (s == null) return 0;
            return s.SectionCurve != null ? s.SectionCurve.Radius * Math.Abs(MathHelper.ToRadians(s.SectionCurve.Angle)) : s.SectionSize?.Length ?? 0;
        }

        /// <summary>Set the switches behind the front so that the way back passes closest to the stored rear. False = no way does
        /// (the switches are then as they were).</summary>
        static bool SetWayBack(Traveller front, PlacedConsist record)
        {
            var before = new Dictionary<TrJunctionNode, int>();
            double best = OffTrackM;
            List<(TrJunctionNode Junction, int Route)> bestWay = null;
            var ways = new Queue<List<(TrJunctionNode Junction, int Route)>>();
            ways.Enqueue(new List<(TrJunctionNode, int)>());
            for (var tried = 0; tried < MaxWays && ways.Count > 0 && best > 0.05; tried++)
            {
                var way = ways.Dequeue();
                foreach (var b in before) b.Key.SelectedRoute = b.Value;
                foreach (var (junction, route) in way) junction.SelectedRoute = route;
                var passed = new List<TrackNode>();
                var off = NearestOnWayBack(front, record, passed);
                if (off < best) { best = off; bestWay = way; }
                // The other route of every switch met after the last one set here.
                var last = way.Count == 0 ? -1 : passed.FindIndex(n => n.TrJunctionNode == way[way.Count - 1].Junction);
                for (var i = last + 1; i < passed.Count; i++)
                {
                    var junction = passed[i].TrJunctionNode;
                    if (way.Any(w => w.Junction == junction)) continue;
                    if (!before.ContainsKey(junction)) before[junction] = junction.SelectedRoute;
                    for (var route = 0; route < passed[i].Outpins; route++)
                        if (route != junction.SelectedRoute) ways.Enqueue(new List<(TrJunctionNode, int)>(way) { (junction, route) });
                }
            }
            foreach (var b in before) b.Key.SelectedRoute = b.Value;
            if (bestWay == null) return false;
            foreach (var (junction, route) in bestWay) junction.SelectedRoute = route;
            return true;
        }

        /// <summary>Smallest distance to the stored rear on the way back from the front, near the stored length.</summary>
        static double NearestOnWayBack(Traveller front, PlacedConsist record, List<TrackNode> passed)
        {
            const float slack = 5f;
            var t = new Traveller(front);
            var best = double.MaxValue;
            TrackWalk.Move(t, -Math.Max(0, record.LengthM - slack), out var stopped, facing: n => passed.Add(n));
            for (var i = 0; !stopped && i <= 2 * slack / 0.1f; i++)
            {
                if (Math.Abs(t.Y - record.Rear.Y) <= OffHeightM) best = Math.Min(best, record.Rear.FlatDistance(t.TileX, t.TileZ, t.X, t.Z));
                TrackWalk.Move(t, -0.1f, out stopped, facing: n => passed.Add(n));
            }
            if (stopped && Math.Abs(t.Y - record.Rear.Y) <= OffHeightM) best = Math.Min(best, record.Rear.FlatDistance(t.TileX, t.TileZ, t.X, t.Z));
            return best;
        }

        /// <summary>Unit vector (XNA world axes) from a car towards the front of the train.</summary>
        public static Vector3 TowardsFront(TrainCar car)
        {
            var m = car.WorldPosition.XNAMatrix;
            return Vector3.Normalize(car.Flipped ? m.Backward : m.Forward);
        }

        /// <summary>Distance along a ray (camera tile axes, XNA) to the nearest car's box, or null.</summary>
        public float? Hit(Vector3 origin, Vector3 direction, int tileX, int tileZ, out TrainCar car)
        {
            car = null;
            float? best = null;
            if (!Placed) return null;
            foreach (var c in Train.Cars)
            {
                var inverse = Matrix.Invert(InTile(c, tileX, tileZ));
                var from = Vector3.Transform(origin, inverse);
                var to = Vector3.TransformNormal(direction, inverse);
                var half = new Vector3(Math.Max(1f, c.CarWidthM / 2), 0, c.CarLengthM / 2);
                var at = new Ray(from, to).Intersects(new BoundingBox(new Vector3(-half.X, -0.5f, -half.Z), new Vector3(half.X, Math.Max(1.5f, c.CarHeightM), half.Z)));
                if (at.HasValue && (!best.HasValue || at.Value < best.Value)) { best = at; car = c; }
            }
            return best;
        }

        /// <summary>A car's matrix relative to a tile (XNA axes).</summary>
        public static Matrix InTile(TrainCar car, int tileX, int tileZ)
        {
            var m = car.WorldPosition.XNAMatrix;
            m.M41 += (car.WorldPosition.TileX - tileX) * 2048f;
            m.M43 -= (car.WorldPosition.TileZ - tileZ) * 2048f;
            return m;
        }
    }
}
