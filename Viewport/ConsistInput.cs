// ORE - Other Route Editor
// File: Viewport/ConsistInput.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:57 UTC  Created (user, 12-22: consist on track). ConsistTool holds the one consist standing in the 3D view
//                         and takes the pane's requests over to the updater thread; ObjectSelection (partial) reads the
//                         mouse: a click places the consist while Place is on, a left drag on a car slides the train.
//                         Keys: = forward, - back (Shift fast, Ctrl slow).
//   2026-12-23 02:13 UTC  Placed consists are stored with the route (user, 12-23): several stand at once, one is selected; each place,
//                         slide, flip, rename, note, hide and removal is an undo step in the ConsistStore. The trains follow the store:
//                         loaded within the viewing distance, taken off beyond it, put down again after undo or a new track database.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using ORE;
using ORTS.Common;
using Orts.Formats.Msts;
using Orts.Simulation;
using Orts.Simulation.RollingStocks;
using ORE.TrackDb;

namespace ORE
{
    /// <summary>State shared by the Consist pane (UI thread) and the 3D view (updater thread).</summary>
    public static class ConsistTool
    {
        /// <summary>The consists stored with the open route (null before a route is open).</summary>
        public static volatile ConsistStore Store;
        /// <summary>The trains standing in the 3D view, by the id of their stored consist. Changed on the updater thread only.</summary>
        public static readonly ConcurrentDictionary<int, ConsistOnTrack> Live = new ConcurrentDictionary<int, ConsistOnTrack>();
        /// <summary>Why a stored consist does not stand on the track.</summary>
        public static readonly ConcurrentDictionary<int, string> Troubles = new ConcurrentDictionary<int, string>();
        /// <summary>Id of the consist that slide, flip and the switch buttons work on; 0 = none.</summary>
        public static volatile int Selected;
        /// <summary>A loaded consist waiting for its place.</summary>
        public static volatile ConsistOnTrack Pending;
        /// <summary>The selected consist, when it stands in the 3D view.</summary>
        public static ConsistOnTrack Current => Live.TryGetValue(Selected, out var c) ? c : null;
        public static int UnsavedCount => Store?.UnsavedCount ?? 0;
        /// <summary>The next click on a track places the consist.</summary>
        public static volatile bool PlaceArmed;
        public static volatile bool Loading;
        /// <summary>Slide buttons held in the pane: -1, 0, 1.</summary>
        public static volatile int Hold;
        /// <summary>Slide speed of the buttons and keys, m/s.</summary>
        public static volatile float Speed = 5;
        public static volatile string Status = "Choose a consist, then Place.";
        public static volatile int Version;
        internal static readonly ConcurrentQueue<Action> Work = new ConcurrentQueue<Action>();

        public static void Say(string text) { Status = text; Version++; }

        /// <summary>Run on the updater thread at its next pass.</summary>
        public static void Do(Action action) => Work.Enqueue(action);

        /// <summary>True when a placed consist stands on this junction.</summary>
        public static bool StandsOn(Simulator simulator, TrJunctionNode junction)
        {
            var nodes = simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null || junction == null) return false;
            foreach (var consist in Live.Values)
                if (consist.Placed && consist.JunctionsUnder().Any(i => i < nodes.Length && nodes[i]?.TrJunctionNode == junction)) return true;
            return false;
        }

        /// <summary>A route opens: read its stored consists.</summary>
        public static void Open(string routePath)
        {
            Reset();
            var store = ConsistStore.Load(routePath);
            foreach (var problem in store.Problems) OreLog.Write("Consists: " + problem);
            Store = store;
            var count = store.All.Count;
            if (store.Unreadable) Say(store.Problems.Last());
            else if (count > 0) Say(count + " stored consist(s) on this route.");
        }

        /// <summary>What the list shows about a stored consist.</summary>
        public static string StateOf(PlacedConsist record) =>
            record.Hidden ? "hidden" : Troubles.TryGetValue(record.Id, out var trouble) ? trouble : Live.ContainsKey(record.Id) ? "on the track" : "not near";

        /// <summary>The route closed.</summary>
        public static void Reset()
        {
            while (Work.TryDequeue(out _)) { }
            Store = null; Pending = null; Selected = 0; Live.Clear(); Troubles.Clear(); PlaceArmed = false; Loading = false; Hold = 0;
            Say("Choose a consist, then Place.");
        }
    }
}

namespace Orts.Viewer3D
{
    public sealed partial class ObjectSelection
    {
        const float ConsistTrackReachM = 5f;
        readonly Stopwatch ConsistClock = Stopwatch.StartNew();
        int ConsistReload = TrackDbReload.Version;
        /// <summary>The next look at which consists are near the camera.</summary>
        double ConsistNextLook;
        int ConsistStoreSeen = -1;
        readonly Stopwatch ConsistTime = Stopwatch.StartNew();
        /// <summary>The stored state before the slide that is going on (null = none).</summary>
        PlacedConsist ConsistBefore;
        readonly HashSet<string> ConsistReported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Consists are loaded within the viewing distance and taken off beyond this many times it.</summary>
        const double ConsistKeepFactor = 1.25;
        bool ConsistStopped;
        TrainCar ConsistGrabbed;
        Vector3 ConsistGrabLocal;

        void ConsistMessage(string text, bool warning = false)
        {
            ConsistTool.Say(text);
            Viewer.Simulator.Confirmer?.Message(warning ? ConfirmLevel.Warning : ConfirmLevel.Information, text);
        }

        // ------------------------------------------------------------------ requests of the pane (any thread)

        /// <summary>Load a .con in the background; then arm the next click, or place it at the camera's track.</summary>
        public void ConsistBegin(string file, bool atCamera)
        {
            if (ConsistTool.Loading) return;
            if (ConsistTool.Pending?.FilePath.Equals(file, StringComparison.OrdinalIgnoreCase) == true)
            {
                ConsistTool.Do(() => ConsistReady(atCamera));
                return;
            }
            ConsistTool.Loading = true;
            ConsistTool.Say("Loading " + System.IO.Path.GetFileNameWithoutExtension(file) + "...");
            Task.Run(() =>
            {
                try
                {
                    var loaded = ConsistOnTrack.Load(Viewer.Simulator, file);
                    ConsistTool.Do(() =>
                    {
                        ConsistTool.Loading = false;
                        ConsistTool.Pending = loaded;
                        ConsistReport(loaded);
                        ConsistReady(atCamera);
                    });
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE consist {0}: {1}", file, error);
                    ConsistTool.Do(() =>
                    {
                        ConsistTool.Loading = false;
                        ConsistMessage("Consist not loaded: " + (error.InnerException ?? error).Message, true);
                    });
                }
            });
        }

        /// <summary>Cars left out go to the warnings, once per .con.</summary>
        void ConsistReport(ConsistOnTrack loaded)
        {
            if (!ConsistReported.Add(loaded.FilePath)) return;
            foreach (var problem in loaded.Problems) Trace.TraceWarning("ORE consist {0}: {1}", loaded.Name, problem);
        }

        public void ConsistSelect(int id) => ConsistTool.Do(() =>
        {
            ConsistEndSlide();
            ConsistTool.Selected = ConsistTool.Store?.Get(id) != null ? id : 0;
            ConsistTool.Version++;
        });

        public void ConsistFlip() => ConsistTool.Do(() =>
        {
            ConsistEndSlide();
            var consist = ConsistTool.Current;
            var before = ConsistTool.Store?.Get(ConsistTool.Selected);
            if (consist == null || before == null || !consist.Flip()) { ConsistMessage("Select a consist on the track first, then flip it", true); return; }
            ConsistStoreAs(consist, before, consist.Stored(before), "flip consist " + before.Name);
            ConsistMessage(before.Name + " turned end for end");
        });

        public void ConsistRemove() => ConsistTool.Do(() =>
        {
            ConsistEndSlide();
            var record = ConsistTool.Store?.Get(ConsistTool.Selected);
            if (record == null) return;
            ConsistStoreAs(null, record, null, "remove consist " + record.Name);
            ConsistTool.Say(record.Name + " removed. Undo brings it back.");
        });

        public void ConsistRename(int id, string name) => ConsistChange(id, r => string.IsNullOrWhiteSpace(name) ? r : r.WithName(name), "rename consist");
        public void ConsistNote(int id, string note) => ConsistChange(id, r => r.WithNote(note), "note on consist");
        public void ConsistHide(int id, bool hidden) => ConsistChange(id, r => r.WithHidden(hidden), hidden ? "hide consist" : "show consist");

        void ConsistChange(int id, Func<PlacedConsist, PlacedConsist> change, string what) => ConsistTool.Do(() =>
        {
            ConsistEndSlide();
            var before = ConsistTool.Store?.Get(id);
            if (before == null) return;
            var after = change(before);
            if (after.Name == before.Name && after.Note == before.Note && after.Hidden == before.Hidden) return;
            ConsistTool.Live.TryGetValue(id, out var live);
            ConsistStoreAs(live, before, after, what + " " + after.Name);
        });

        /// <summary>Put a changed consist in the store, with an undo step. live = the train already stands as in "after".</summary>
        void ConsistStoreAs(ConsistOnTrack live, PlacedConsist before, PlacedConsist after, string description)
        {
            var store = ConsistTool.Store;
            var id = (after ?? before).Id;
            if (live != null && after != null) live.Record = after;
            store.Set(id, after);
            ConsistTool.Troubles.TryRemove(id, out _);
            ConsistNextLook = 0;
            ConsistTool.Version++;
            var action = new ConsistAction(store, id, before, after, description);
            lock (Lock) PendingUiActions.Add(() => EditHistory.Done(action));
        }

        /// <summary>Undo and redo of a stored consist; the train follows at the next pass of the updater.</summary>
        sealed class ConsistAction : IEditAction
        {
            readonly ConsistStore Store; readonly int Id; readonly PlacedConsist Before, After;
            public string Description { get; }
            public ConsistAction(ConsistStore store, int id, PlacedConsist before, PlacedConsist after, string description)
            {
                Store = store; Id = id; Before = before; After = after; Description = description;
            }
            void Set(PlacedConsist consist)
            {
                Store.Set(Id, consist);
                ConsistTool.Troubles.TryRemove(Id, out _);
                ConsistTool.Version++;
            }
            public void Undo() => Set(Before);
            public void Redo() => Set(After);
        }

        public void ConsistLookAt() => ConsistTool.Do(() =>
        {
            var record = ConsistTool.Store?.Get(ConsistTool.Selected);
            if (record == null) return;
            var consist = ConsistTool.Current;
            Viewer.EditorCamera?.LookAt(consist != null ? consist.Train.Cars[consist.Train.Cars.Count / 2].WorldPosition.WorldLocation
                : new WorldLocation(record.Front.TileX, record.Front.TileZ, record.Front.X, record.Front.Y, record.Front.Z));
        });

        /// <summary>Throw the first switch ahead of (or behind) the consist.</summary>
        public void ConsistThrowSwitch(bool behind) => ConsistTool.Do(() =>
        {
            var consist = ConsistTool.Current;
            if (consist == null || !consist.Placed) return;
            var from = new Traveller(behind ? consist.Train.RearTDBTraveller : consist.Train.FrontTDBTraveller);
            if (behind) from.ReverseDirection();
            var junction = Switches.NextJunction(from);
            if (junction == null) { ConsistMessage(behind ? "No switch behind the consist" : "No switch ahead of the consist", true); return; }
            var diverging = Switches.Throw(Viewer, junction);
            ConsistMessage((behind ? "Switch behind" : "Switch ahead") + ": " + (diverging ? "diverging route" : "main route"));
        });

        // ------------------------------------------------------------------ updater thread

        /// <summary>Take a train out of the 3D view; what is stored stays.</summary>
        void ConsistTakeOff(int id)
        {
            if (!ConsistTool.Live.TryRemove(id, out var consist)) return;
            if (ConsistGrabbed != null && consist.Train.Cars.Contains(ConsistGrabbed)) ConsistGrabbed = null;
            Viewer.Simulator.Trains.Remove(consist.Train);
            Switches.Version++;
            ConsistTool.Version++;
        }

        void ConsistPutOn(int id, ConsistOnTrack consist)
        {
            ConsistTool.Live[id] = consist;
            if (!Viewer.Simulator.Trains.Contains(consist.Train)) Viewer.Simulator.Trains.Add(consist.Train);
            Switches.Version++;
            ConsistTool.Version++;
        }

        /// <summary>
        /// Make the trains in the 3D view follow the store: near consists are loaded one after the other in the background,
        /// far, hidden and removed ones are taken off, changed ones (undo) are put down again.
        /// </summary>
        void ConsistFollowStore()
        {
            var store = ConsistTool.Store;
            if (store == null) return;
            var records = store.All;
            foreach (var id in ConsistTool.Live.Keys.Where(k => records.All(r => r.Id != k)).ToList()) ConsistTakeOff(id);
            if (ConsistTool.Selected != 0 && records.All(r => r.Id != ConsistTool.Selected)) { ConsistTool.Selected = 0; ConsistTool.Version++; }
            var camera = Viewer.Camera;
            var reach = Math.Max(1000.0, Viewer.Settings.ViewingDistance);
            PlacedConsist next = null; var nextAway = double.MaxValue;
            foreach (var record in records)
            {
                ConsistTool.Live.TryGetValue(record.Id, out var live);
                double Away(ConsistPlace p) => p.FlatDistance(camera.TileX, camera.TileZ, camera.Location.X, camera.Location.Z);
                var away = Math.Min(Away(record.Front), Away(record.Rear));
                if (live != null && (record.Hidden || away > reach * ConsistKeepFactor + record.LengthM)) { ConsistTakeOff(record.Id); continue; }
                if (record.Hidden || ConsistTool.Troubles.ContainsKey(record.Id)) continue;
                if (live != null)
                {
                    if (!ReferenceEquals(live.Record, record)) ConsistPutDown(live, record);
                }
                else if (away <= reach + record.LengthM && away < nextAway) { next = record; nextAway = away; }
            }
            if (next != null && !ConsistTool.Loading) ConsistLoadStored(next);
        }

        /// <summary>Stand a loaded train where the stored consist stood; when that fails the list tells why.</summary>
        void ConsistPutDown(ConsistOnTrack consist, PlacedConsist record)
        {
            string problem;
            try { problem = consist.Restore(Viewer.Simulator, record); }
            catch (Exception error) { problem = error.Message; }
            if (problem == null) { ConsistPutOn(record.Id, consist); return; }
            ConsistTakeOff(record.Id);
            ConsistTool.Troubles[record.Id] = "off track: " + problem;
            ConsistMessage(record.Name + " is not shown: " + problem + ". It stays in the list", true);
        }

        void ConsistLoadStored(PlacedConsist record)
        {
            var sim = Viewer.Simulator;
            var store = ConsistTool.Store;
            ConsistTool.Loading = true;
            Task.Run(() =>
            {
                ConsistOnTrack loaded = null;
                string problem = null;
                try
                {
                    var file = ConsistOnTrack.Files(sim.BasePath).FirstOrDefault(f => System.IO.Path.GetFileName(f).Equals(record.Consist, StringComparison.OrdinalIgnoreCase));
                    if (file == null) problem = "missing " + record.Consist;
                    else loaded = ConsistOnTrack.Load(sim, file);
                }
                catch (Exception error) { problem = "not loaded: " + (error.InnerException ?? error).Message; }
                ConsistTool.Do(() =>
                {
                    ConsistTool.Loading = false;
                    if (ConsistTool.Store != store) return;
                    if (problem != null)
                    {
                        ConsistTool.Troubles[record.Id] = problem;
                        Trace.TraceWarning("ORE consist {0}: {1}", record.Name, problem);
                        ConsistTool.Version++;
                        return;
                    }
                    ConsistReport(loaded);
                    // It may have been moved, hidden or removed meanwhile.
                    var now = store.Get(record.Id);
                    if (now != null && !now.Hidden && !ConsistTool.Live.ContainsKey(now.Id)) ConsistPutDown(loaded, now);
                    ConsistNextLook = 0;
                });
            });
        }

        /// <summary>A slide is over: store the new place as one undo step.</summary>
        void ConsistEndSlide()
        {
            var before = ConsistBefore;
            ConsistBefore = null;
            if (before == null || !ConsistTool.Live.TryGetValue(before.Id, out var consist) || ConsistTool.Store?.Get(before.Id) != before) return;
            ConsistStoreAs(consist, before, consist.Stored(before), "slide consist " + before.Name);
        }

        void ConsistReady(bool atCamera)
        {
            var left = ConsistTool.Pending.Problems.Count;
            var note = left > 0 ? string.Format(" ({0} car(s) left out, see the log)", left) : "";
            if (atCamera)
            {
                ConsistPlaceAt(Viewer.EditorCamera.Location, "no track within 5 m under the camera");
                return;
            }
            ConsistTool.PlaceArmed = true;
            ConsistMessage("Click a track to place " + ConsistTool.Pending.Name + note);
        }

        bool ConsistPlaceAt(WorldLocation place, string noTrack)
        {
            var consist = ConsistTool.Pending;
            var store = ConsistTool.Store;
            if (consist == null || store == null) return false;
            ConsistEndSlide();
            var sim = Viewer.Simulator;
            var nodes = sim.TDB?.TrackDB?.TrackNodes;
            Traveller at = null;
            if (nodes != null && Viewer.EditorTrackLines != null && Viewer.EditorTrackLines.FindTrack(place, ConsistTrackReachM, out var nodeIndex))
            {
                // The node of the line as drawn; the nearest point on it.
                try { at = new Traveller(sim.TSectionDat, nodes, nodes[nodeIndex], place.TileX, place.TileZ, place.Location.X, place.Location.Z, Traveller.TravellerDirection.Forward); }
                catch (Exception) { }
            }
            if (at == null) { ConsistMessage("Consist: " + noTrack, true); return false; }
            // The front faces away from the camera; Flip turns it round afterwards.
            var view = MathHelper.ToRadians(Viewer.EditorCamera.HeadingDegrees);
            if (Math.Cos(at.RotY - view) < 0) at.ReverseDirection();
            var problem = consist.Place(at);
            if (problem != null) { ConsistMessage("Consist: " + problem, true); return false; }
            ConsistTool.PlaceArmed = false;
            ConsistTool.Pending = null;
            var id = store.NewId();
            var record = consist.Stored(new PlacedConsist(id, store.FreeName(consist.Name), System.IO.Path.GetFileName(consist.FilePath)));
            ConsistPutOn(id, consist);
            ConsistTool.Selected = id;
            ConsistStoreAs(consist, null, record, "place consist " + record.Name);
            ConsistMessage(string.Format("{0} placed: {1} cars, {2:0} m. Drag it, or hold = / - to slide", record.Name, consist.Train.Cars.Count, consist.LengthM));
            return true;
        }

        /// <summary>Every frame: the pane's requests, held slide buttons and keys, reloads of the track database.</summary>
        void UpdateConsist()
        {
            var seconds = Math.Min(0.25f, (float)ConsistClock.Elapsed.TotalSeconds);
            ConsistClock.Restart();
            while (ConsistTool.Work.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE consist: {0}", error);
                    ConsistMessage("Consist: " + error.Message, true);
                }
            }
            if (ConsistReload != TrackDbReload.Version)
            {
                // New track databases: every train is put down again, and those off the track get another try.
                ConsistReload = TrackDbReload.Version;
                ConsistEndSlide();
                foreach (var live in ConsistTool.Live.Values) live.Record = null;
                ConsistTool.Troubles.Clear();
                ConsistNextLook = 0;
            }
            if (ConsistBefore == null && (ConsistStoreSeen != (ConsistTool.Store?.Version ?? 0) || ConsistTime.Elapsed.TotalSeconds >= ConsistNextLook))
            {
                ConsistStoreSeen = ConsistTool.Store?.Version ?? 0;
                ConsistNextLook = ConsistTime.Elapsed.TotalSeconds + 0.5;
                ConsistFollowStore();
            }
            // The 3D view reads each car's bogies when it first draws it: then place the cars again.
            foreach (var live in ConsistTool.Live.Values)
            {
                var wheels = live.Train.Cars.Count(c => c.WheelAxlesLoaded);
                if (wheels != live.WheelsRead) { live.WheelsRead = wheels; live.Recalculate(); }
            }

            var consist = ConsistTool.Current;
            var way = consist == null ? 0 : ConsistTool.Hold;
            if (consist != null && way == 0) way = (EditorKeys.Down("ConsistForward") ? 1 : 0) - (EditorKeys.Down("ConsistBack") ? 1 : 0);
            if (way == 0)
            {
                if (ConsistGrabbed == null) { ConsistStopped = false; ConsistEndSlide(); }
                return;
            }
            var speed = ConsistTool.Speed * (EditorKeys.Down("CameraFast") ? 10f : EditorKeys.Down("CameraSlow") ? 0.1f : 1f);
            ConsistSlide(consist, way * speed * seconds);
        }

        void ConsistSlide(ConsistOnTrack consist, float distance)
        {
            if (ConsistBefore == null) ConsistBefore = consist.Record;
            consist.Slide(distance, out var stopped);
            if (stopped && !ConsistStopped) ConsistMessage("Consist stopped: end of the track line");
            ConsistStopped = stopped;
        }

        (Vector3 From, Vector3 Way) PointerRay(int x, int y)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            return (near, Vector3.Normalize(far - near));
        }

        /// <summary>The mouse for the consist: place it, or drag it along the track. True = the left button was used.</summary>
        bool HandleConsistInput()
        {
            if (ConsistTool.Pending == null && ConsistTool.Live.IsEmpty) return false;
            var x = UserInput.MouseX; var y = UserInput.MouseY;
            var pressed = UserInput.IsMouseLeftButtonPressed && InsideView(x, y);
            if (ConsistTool.PlaceArmed)
            {
                if (!pressed) return false;
                var ground = GroundAtScreen(x, y);
                if (ground.HasValue) ConsistPlaceAt(ground.Value, "no track within 5 m of the click");
                return true;
            }
            var camera = Viewer.Camera;
            if (ConsistGrabbed == null)
            {
                if (!pressed || TerrainSession.Active || SpikeTool.Running || PlaceTool.Mode != ToolMode.Select) return false;
                var (from, way) = PointerRay(x, y);
                float? at = null; TrainCar car = null; var hitId = 0;
                foreach (var live in ConsistTool.Live)
                {
                    var hit = live.Value.Hit(from, way, camera.TileX, camera.TileZ, out var hitCar);
                    if (hit.HasValue && (!at.HasValue || hit.Value < at.Value)) { at = hit; car = hitCar; hitId = live.Key; }
                }
                if (!at.HasValue || HitsSelection(from, way, at.Value)) return false;
                if (hitId != ConsistTool.Selected)
                {
                    ConsistEndSlide();
                    ConsistTool.Selected = hitId;
                    ConsistTool.Say(ConsistTool.Store?.Get(hitId)?.Name + " selected");
                }
                ConsistGrabbed = car;
                ConsistGrabLocal = Vector3.Transform(from + way * at.Value, Matrix.Invert(ConsistOnTrack.InTile(car, camera.TileX, camera.TileZ)));
                return true;
            }
            if (!UserInput.IsMouseLeftButtonDown)
            {
                ConsistGrabbed = null;
                ConsistStopped = false;
                ConsistEndSlide();
                return true;
            }
            var consist = ConsistTool.Current;
            if (consist == null || !consist.Train.Cars.Contains(ConsistGrabbed)) { ConsistGrabbed = null; return false; }
            // Slide until the grabbed point is level with the pointer: a plane through that point facing the camera,
            // but holding the track direction, then the offset along the track.
            var grabbed = Vector3.Transform(ConsistGrabLocal, ConsistOnTrack.InTile(ConsistGrabbed, camera.TileX, camera.TileZ));
            var front = ConsistOnTrack.TowardsFront(ConsistGrabbed);
            var (origin, look) = PointerRay(x, y);
            var normal = Vector3.Cross(front, Vector3.Cross(look, front));
            if (normal.LengthSquared() < 0.01f) return true;    // looking straight along the track
            normal.Normalize();
            var slope = Vector3.Dot(look, normal);
            if (Math.Abs(slope) < 0.05f) return true;
            var reach = Vector3.Dot(grabbed - origin, normal) / slope;
            if (reach <= 0) return true;
            var along = Vector3.Dot(origin + look * reach - grabbed, front);
            if (Math.Abs(along) > 0.01f) ConsistSlide(consist, MathHelper.Clamp(along, -50f, 50f));
            return true;
        }

        /// <summary>A selected object under the pointer in front of the car keeps the mouse (moving objects comes first).</summary>
        bool HitsSelection(Vector3 from, Vector3 way, float consistAt)
        {
            var hits = PickAll(from, from + way * consistAt);
            lock (Lock) return hits.Any(h => Selected.Contains(h));
        }
    }
}
