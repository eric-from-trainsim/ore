// ORE - Other Route Editor
// File: Orts/Viewer3D/GraphicsLeftovers.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 14:01 UTC  Created. User: memory grows after many terrain updates. The graphics library frees a vertex buffer, index
//                         buffer or texture only when Dispose is called, never when the object is merely dropped, so everything that
//                         was drawn anew left its old buffers behind. They are handed in here and freed once no frame can use them.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>Frees graphics memory of things that are drawn no more (editor only).</summary>
    public static class GraphicsLeftovers
    {
        /// <summary>Frames that must have been prepared before a dropped thing is certainly in none of them: one is drawn while
        /// the next is prepared.</summary>
        public const int SafeFrames = 4;

        sealed class Owned
        {
            public WeakReference Owner;
            public GraphicsResource[] Resources;
            /// <summary>The frame at which the owner was found gone; -1 while it lives.</summary>
            public long Gone = -1;
        }

        static readonly object Lock = new object();
        static List<Owned> List = new List<Owned>();
        static long frame, freed;
        static int lastSweep;

        /// <summary>Frames prepared so far.</summary>
        public static long Frame => Interlocked.Read(ref frame);
        /// <summary>Buffers and textures freed so far.</summary>
        public static long Freed => Interlocked.Read(ref freed);
        /// <summary>Things whose buffers are watched.</summary>
        public static int Watched { get { lock (Lock) return List.Count; } }

        [CallOnThread("Updater")]
        public static void NextFrame() => Interlocked.Increment(ref frame);

        /// <summary>These buffers belong to owner alone: they are freed some frames after nothing refers to it any more.</summary>
        public static void Own(object owner, params GraphicsResource[] resources)
        {
            if (!Program.EditorMode) return;
            var entry = new Owned { Owner = new WeakReference(owner), Resources = resources.Where(r => r != null).ToArray() };
            if (entry.Resources.Length > 0) lock (Lock) List.Add(entry);
        }

        /// <summary>Frees one buffer or texture now.</summary>
        public static void Free(GraphicsResource resource)
        {
            if (resource == null || resource.IsDisposed) return;
            resource.Dispose();
            Interlocked.Increment(ref freed);
        }

        /// <summary>Frees what belonged to things that are gone (at most every two seconds).</summary>
        [CallOnThread("Loader")]
        public static void Sweep(bool now = false)
        {
            if (!now && unchecked(Environment.TickCount - lastSweep) < 2000) return;
            lastSweep = Environment.TickCount;
            var free = new List<Owned>();
            lock (Lock)
            {
                var keep = new List<Owned>(List.Count);
                foreach (var entry in List)
                {
                    if (entry.Gone < 0 && !entry.Owner.IsAlive) entry.Gone = Frame;
                    if (entry.Gone >= 0 && Frame - entry.Gone >= SafeFrames) free.Add(entry); else keep.Add(entry);
                }
                List = keep;
            }
            foreach (var entry in free) foreach (var resource in entry.Resources) Free(resource);
        }
    }
}
