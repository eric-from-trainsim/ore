// ORE - Other Route Editor
// File: Viewport/ObjectClipboard.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 00:29 UTC  Created. Edit > Cut / Copy / Paste (Ctrl+X / Ctrl+C / Ctrl+V, user). Copy keeps the selected
//                         objects (with their .w block text) in ORE's own clipboard. Paste puts copies on the ground
//                         under the mouse pointer (or the middle of the 3D view when the pointer is elsewhere),
//                         keeping their spacing, rotation and height above the ground; each copy gets a new UiD in
//                         the tile it lands in, and the pasted copies become the selection. One Undo step per paste.
//                         Saved by File > Save, which inserts them into the .w files. Cut = Copy + Delete.
//                         Can be copied: static objects, gantries, forests, transfers, telegraph poles and sound
//                         sources. Not: track pieces and objects with track database items (signals, speed posts,
//                         level crossings, platforms, sidings, car spawners, pickups, hazards), which need TDB changes.
//   2026-12-22 18:17 UTC  A copied gantry loses its auto-placement reference (GantryTag).
//   2026-12-26 00:44 UTC  New objects never get a UiD the track or road database still names in that tile (a deleted road that kept its line).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using ORTS.Common;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        sealed class ClipboardItem
        {
            public WorldObject Object;
            public string BlockText;
            public int TileX, TileZ;
            /// <summary>Height of the object above the ground under it when copied.</summary>
            public float AboveGround;
            /// <summary>Sound source .sms files (sound sources only).</summary>
            public List<string> SoundFiles;
        }

        readonly List<ClipboardItem> Clipboard = new List<ClipboardItem>();

        public int ClipboardCount { get { lock (Clipboard) return Clipboard.Count; } }

        /// <summary>Objects that can be copied: no track piece, no track database items.</summary>
        public static bool CanCopy(EditorObject obj)
        {
            if (obj?.Source == null || obj.Deleted || obj.Source.Position == null)
                return false;
            var type = obj.Source.GetType();
            return type == typeof(StaticObj) || type == typeof(BaseObj) || type == typeof(ForestObj) || type == typeof(TransferObj)
                || type == typeof(TelepoleObj) || type == typeof(SoundSourceObj);
        }

        float GroundAtWorld(int tileX, int tileZ, float x, float z)
        {
            var location = new WorldLocation(tileX, tileZ, x, 0, z);
            location.Normalize();
            return Viewer.Tiles.GetElevation(location);
        }

        /// <summary>Edit > Copy. Returns (copied, refused).</summary>
        public (int Copied, int Refused) CopySelected()
        {
            List<EditorObject> objects;
            lock (Lock)
                objects = Selected.Where(o => !o.Deleted).ToList();
            var items = new List<ClipboardItem>();
            var refused = 0;
            foreach (var obj in objects)
            {
                if (!CanCopy(obj))
                {
                    refused++;
                    continue;
                }
                var p = obj.Source.Position;
                var item = new ClipboardItem
                {
                    Object = WorldEdits.CloneObject(obj.Source),
                    TileX = obj.TileX,
                    TileZ = obj.TileZ,
                    AboveGround = p.Y - GroundAtWorld(obj.TileX, obj.TileZ, p.X, p.Z),
                };
                if (obj.Source is SoundSourceObj sound)
                    item.SoundFiles = new List<string>(sound.SoundFiles);
                else
                {
                    // A copy of an auto-placed gantry is the user's own: it leaves the run's reference behind.
                    item.BlockText = ORE.Formats.GantryTag.Remove(WorldEdits.AddedBlockText(obj.TileX, obj.TileZ, obj.Source.UID) ?? WorldFileWriter.ObjectBlockText(obj.WorldFilePath, obj.Source.UID));
                    if (item.BlockText == null)
                    {
                        refused++;
                        continue;
                    }
                }
                items.Add(item);
            }
            if (items.Count > 0)
                lock (Clipboard)
                {
                    Clipboard.Clear();
                    Clipboard.AddRange(items);
                }
            return (items.Count, refused);
        }

        /// <summary>Ground point under a point of the 3D view (window pixels), or null.</summary>
        public WorldLocation? GroundAtScreen(int x, int y)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            return GroundUnder(near, far);
        }

        /// <summary>Edit > Paste at a ground point. Returns (pasted, problems).</summary>
        public (int Pasted, List<string> Problems) PasteAt(WorldLocation ground)
        {
            var problems = new List<string>();
            List<ClipboardItem> items;
            lock (Clipboard)
                items = Clipboard.ToList();
            if (items.Count == 0)
                return (0, problems);
            // The first copied object lands on the ground point; the others keep their distance from it.
            var anchor = items[0];
            var anchorX = anchor.TileX * 2048.0 + anchor.Object.Position.X;
            var anchorZ = anchor.TileZ * 2048.0 + anchor.Object.Position.Z;
            var pasted = new List<EditorObject>();
            var soundCount = 0;
            foreach (var item in items)
            {
                var x = ground.TileX * 2048.0 + ground.Location.X + (item.TileX * 2048.0 + item.Object.Position.X - anchorX);
                var z = ground.TileZ * 2048.0 + ground.Location.Z + (item.TileZ * 2048.0 + item.Object.Position.Z - anchorZ);
                var tileX = (int)Math.Floor((x + 1024) / 2048);
                var tileZ = (int)Math.Floor((z + 1024) / 2048);
                var localX = (float)(x - tileX * 2048.0);
                var localZ = (float)(z - tileZ * 2048.0);
                var y = GroundAtWorld(tileX, tileZ, localX, localZ) + item.AboveGround;

                if (item.SoundFiles != null)
                {
                    var uid = WorldSoundEdits.AddSource(tileX, tileZ, new Vector3(localX, y, localZ), item.SoundFiles, out var error);
                    if (uid == null)
                        problems.Add("sound source: " + error);
                    else
                        soundCount++;
                    continue;
                }

                var path = Path.Combine(Viewer.Simulator.RoutePath, "WORLD", string.Format(System.Globalization.CultureInfo.InvariantCulture, "w{0:+000000;-000000}{1:+000000;-000000}.w", tileX, tileZ));
                if (!File.Exists(path))
                {
                    problems.Add(string.Format("tile {0} {1} has no .w file; {2} not pasted there", tileX, tileZ, item.Object.GetType().Name));
                    continue;
                }
                var copy = WorldEdits.CloneObject(item.Object);
                copy.Position.X = localX;
                copy.Position.Y = (float)Math.Round(y, 3);
                copy.Position.Z = localZ;
                EditorObject obj;
                var inFile = WorldFileWriter.MaxUid(path);
                lock (Lock)
                {
                    var list = GetTile(tileX, tileZ);
                    var used = Math.Max(inFile, list.Where(o => !o.IsSound).Select(o => o.Source.UID).DefaultIfEmpty(0u).Max());
                    copy.UID = Math.Max(used, TdbSession.HighestUidIn(tileX, tileZ)) + 1;
                    obj = new EditorObject { Source = copy, WorldFilePath = path, TileX = tileX, TileZ = tileZ };
                    obj.XnaMatrix = PlacementMatrix(copy);
                    SetShapePath(obj);
                    var updated = new List<EditorObject>(list) { obj };
                    Tiles[(tileX, tileZ)] = updated;
                }
                WorldEdits.AddObject(tileX, tileZ, copy, item.BlockText);
                WorldEdits.Record(tileX, tileZ, copy, null);
                pasted.Add(obj);
            }
            if (pasted.Count > 0)
            {
                lock (Lock)
                {
                    Selected.Clear();
                    Selected.AddRange(pasted);
                    Focus = pasted.Last();
                    foreach (var obj in pasted)
                        RememberRecent(obj);
                    Version++;
                }
                EditHistory.Done(new PasteAction(this, pasted));
            }
            return (pasted.Count + soundCount, problems);
        }

        /// <summary>One paste: undo deletes the pasted copies again, redo brings them back.</summary>
        sealed class PasteAction : IEditAction
        {
            readonly ObjectSelection Selection;
            readonly List<EditorObject> Objects;
            public PasteAction(ObjectSelection selection, List<EditorObject> objects)
            {
                Selection = selection;
                Objects = objects;
            }
            public string Description => Objects.Count == 1 ? "paste " + Objects[0].Kind : "paste " + Objects.Count + " objects";
            public void Undo() => Selection.SetDeleted(Objects, true);
            public void Redo() => Selection.SetDeleted(Objects, false);
        }
    }
}
