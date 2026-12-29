// ORE - Other Route Editor
// File: Viewport/HiddenObjects.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 19:07 UTC  Created. User: right-click to hide an object in the 3D view for this session, and View > Restore hidden objects. Hiding only
//                         leaves the object out of the drawn tile and out of picking: nothing is written, the route and the track database keep it.
//                         The list lives in memory only, so File > Open, File > Reopen and closing ORE end it.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Orts.Viewer3D
{
    /// <summary>The objects left out of the 3D view in this session, by tile and UiD.</summary>
    public static class HiddenObjects
    {
        static readonly object Lock = new object();
        static readonly HashSet<(int TileX, int TileZ, uint Uid)> Keys = new HashSet<(int, int, uint)>();

        public static int Count { get { lock (Lock) return Keys.Count; } }

        public static bool IsHidden(int tileX, int tileZ, uint uid)
        {
            lock (Lock) return Keys.Count > 0 && Keys.Contains((tileX, tileZ, uid));
        }

        /// <summary>Hides these objects and has their tiles drawn again. Returns how many were not hidden before.</summary>
        public static int Hide(IEnumerable<(int TileX, int TileZ, uint Uid)> objects)
        {
            List<(int TileX, int TileZ, uint Uid)> added;
            lock (Lock) added = objects.Where(k => Keys.Add(k)).ToList();
            Redraw(added);
            if (ORE.DebugLog.On) ORE.DebugLog.Write("hidden objects", "hidden " + added.Count + ", in all " + Count);
            return added.Count;
        }

        /// <summary>Shows everything again. Returns how many objects were hidden.</summary>
        public static int RestoreAll()
        {
            List<(int TileX, int TileZ, uint Uid)> back;
            lock (Lock)
            {
                back = Keys.ToList();
                Keys.Clear();
            }
            Redraw(back);
            if (ORE.DebugLog.On) ORE.DebugLog.Write("hidden objects", "restored " + back.Count);
            return back.Count;
        }

        /// <summary>An object got another tile or number: it stays hidden under the new one.</summary>
        public static void Renamed((int TileX, int TileZ, uint Uid) from, (int TileX, int TileZ, uint Uid) to)
        {
            lock (Lock)
                if (Keys.Remove(from)) Keys.Add(to);
        }

        /// <summary>A new object takes this number: it must be seen, whatever had the number before.</summary>
        public static void Forget(int tileX, int tileZ, uint uid)
        {
            lock (Lock) Keys.Remove((tileX, tileZ, uid));
        }

        /// <summary>Loader thread: takes the hidden objects out of a tile that was read for drawing only.</summary>
        public static void TakeOut(int tileX, int tileZ, Orts.Formats.Msts.WorldFile file)
        {
            if (file?.Tr_Worldfile == null) return;
            HashSet<uint> uids;
            lock (Lock)
            {
                if (Keys.Count == 0) return;
                uids = new HashSet<uint>(Keys.Where(k => k.TileX == tileX && k.TileZ == tileZ).Select(k => k.Uid));
            }
            if (uids.Count > 0) file.Tr_Worldfile.RemoveAll(w => uids.Contains(w.UID));
        }

        static void Redraw(IEnumerable<(int TileX, int TileZ, uint Uid)> objects)
        {
            foreach (var tile in objects.Select(k => (k.TileX, k.TileZ)).Distinct())
                WorldEdits.RequestReload(tile.TileX, tile.TileZ);
        }
    }

    public partial class ObjectSelection
    {
        /// <summary>True for an object that View > Restore hidden objects would bring back.</summary>
        static bool IsHidden(EditorObject obj) => obj.Source != null && HiddenObjects.IsHidden(obj.TileX, obj.TileZ, obj.Source.UID);

        /// <summary>The objects of a tile that can be seen (markers of sounds and car spawners).</summary>
        public List<EditorObject> ShownInTile(int tileX, int tileZ) => ObjectsInTile(tileX, tileZ).Where(o => !IsHidden(o)).ToList();

        /// <summary>Hides the selected objects in the 3D view and unselects them. Returns how many.</summary>
        public int HideSelected()
        {
            List<(int, int, uint)> keys;
            lock (Lock)
            {
                keys = Selected.Where(o => !o.Deleted && o.Source != null).Select(o => (o.TileX, o.TileZ, o.Source.UID)).ToList();
                Selected.Clear();
                Focus = null;
                LastClickX = int.MinValue;   // the next click on the same spot is a fresh pick
            }
            var hidden = HiddenObjects.Hide(keys);
            Version++;
            return hidden;
        }

        /// <summary>Shows the hidden objects again. Returns how many there were.</summary>
        public int RestoreHidden()
        {
            var back = HiddenObjects.RestoreAll();
            Version++;
            return back;
        }
    }
}
