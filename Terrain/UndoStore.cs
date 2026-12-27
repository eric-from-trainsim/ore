// ORE - Other Route Editor
// File: Terrain/UndoStore.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 14:03 UTC  Created. User: cache to disk instead of keeping everything in memory. An undo step of a terrain edit holds whole
//                         tiles before and after it (up to 2 x 16 MB with a material map). They go to files in the temporary folder
//                         now, equal contents once only (one step's after is the next one's before), and are deleted when no
//                         step needs them any more.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace ORE.Terrain
{
    /// <summary>Contents kept for undo: in memory until they are written to a file in the background, then on disk only.</summary>
    public static class UndoStore
    {
        /// <summary>One content; its file goes when nothing refers to it any more.</summary>
        public sealed class Content
        {
            readonly object Gate = new object();
            readonly int length;
            byte[] data;
            string file;

            internal Content(byte[] bytes) { data = bytes; length = bytes.Length; Interlocked.Add(ref inMemory, length); }

            /// <summary>The bytes (not to be changed by the caller).</summary>
            public byte[] Bytes()
            {
                lock (Gate)
                {
                    if (data != null) return data;
                    var bytes = new byte[length];
                    using (var stream = new DeflateStream(File.OpenRead(file), CompressionMode.Decompress))
                        for (int at = 0, n; at < length; at += n)
                            if ((n = stream.Read(bytes, at, length - at)) == 0) throw new EndOfStreamException("the undo file " + file + " is too short");
                    return bytes;
                }
            }

            internal void Write(string path)
            {
                using (var stream = new DeflateStream(File.Create(path), CompressionLevel.Fastest)) stream.Write(data, 0, length);
                lock (Gate) { file = path; data = null; }
                Interlocked.Add(ref inMemory, -length);
                Interlocked.Increment(ref files);
            }

            ~Content()
            {
                if (file == null) { Interlocked.Add(ref inMemory, -length); return; }
                try { File.Delete(file); Interlocked.Decrement(ref files); } catch (Exception) { }
            }
        }

        static readonly object Lock = new object();
        static readonly Dictionary<string, WeakReference<Content>> Known = new Dictionary<string, WeakReference<Content>>();
        static BlockingCollection<Content> waiting;
        static string folder;
        static long inMemory, number;
        static int files, sinceClean;

        /// <summary>Bytes still in memory (not written yet, or no folder / a full disk).</summary>
        public static long InMemory => Interlocked.Read(ref inMemory);
        public static int Files => files;

        /// <summary>Where the files go; without a folder everything stays in memory.</summary>
        public static void Open(string path)
        {
            lock (Lock)
            {
                folder = path;
                if (path == null || waiting != null) return;
                waiting = new BlockingCollection<Content>();
                new Thread(Writer) { IsBackground = true, Name = "ORE undo files", Priority = ThreadPriority.BelowNormal }.Start();
            }
        }

        /// <summary>The program ends: nothing more is written, and the files go.</summary>
        public static void Close()
        {
            string path;
            lock (Lock) { path = folder; folder = null; }
            try { if (path != null && Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { }
        }

        public static Content Keep(byte[] bytes) => bytes == null ? null : Keep((ReadOnlySpan<byte>)bytes);
        public static Content Keep(ushort[] values) => values == null ? null : Keep(MemoryMarshal.AsBytes((ReadOnlySpan<ushort>)values));

        static Content Keep(ReadOnlySpan<byte> bytes)
        {
            var key = bytes.Length + " " + Convert.ToBase64String(SHA256.HashData(bytes));
            lock (Lock)
            {
                if (Known.TryGetValue(key, out var weak) && weak.TryGetTarget(out var known)) return known;
                var made = new Content(bytes.ToArray());
                Known[key] = new WeakReference<Content>(made);
                if (++sinceClean > 500)
                {
                    sinceClean = 0;
                    foreach (var k in new List<string>(Known.Keys)) if (!Known[k].TryGetTarget(out _)) Known.Remove(k);
                }
                if (folder != null) waiting.Add(made);
                return made;
            }
        }

        static void Writer()
        {
            var told = false;
            foreach (var content in waiting.GetConsumingEnumerable())
            {
                string to;
                lock (Lock) to = folder;
                if (to == null) continue;
                try
                {
                    Directory.CreateDirectory(to);
                    content.Write(Path.Combine(to, Interlocked.Increment(ref number) + ".undo"));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // It stays in memory, so undo still works.
                    if (!told) Trace.TraceWarning("ORE terrain: undo data can't be written to {0}, it stays in memory: {1}", to, e.Message);
                    told = true;
                }
            }
        }
    }
}
