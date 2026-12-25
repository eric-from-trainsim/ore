// ORE - Other Route Editor
// File: TrackDb/ConsistStore.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 02:13 UTC  Created (user, 12-23: a storage object for consists placed in the editor). <route>\ORE-consists.dat:
//                         one PlacedConsist block per consist (id, name, .con file, front and rear on the ground, length,
//                         flipped, hidden, note). Places are positions, not track nodes: a rebuild of the track database
//                         renumbers the nodes. Only ORE reads the file. Written by Ctrl+S, with .bak.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ORE.TrackDb
{
    /// <summary>A place in the world: tile and metres in it.</summary>
    public struct ConsistPlace
    {
        public int TileX, TileZ;
        public float X, Y, Z;

        public ConsistPlace(int tileX, int tileZ, float x, float y, float z) { TileX = tileX; TileZ = tileZ; X = x; Y = y; Z = z; }

        /// <summary>Distance on the map, metres.</summary>
        public double FlatDistance(int tileX, int tileZ, float x, float z)
        {
            var dx = (TileX - tileX) * 2048.0 + X - x;
            var dz = (TileZ - tileZ) * 2048.0 + Z - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>One consist standing on the route. Never changed once it is in the store: use With... for a changed copy.</summary>
    public sealed class PlacedConsist
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public int Id { get; private set; }
        public string Name { get; private set; } = "";
        /// <summary>File name in TRAINS\CONSISTS.</summary>
        public string Consist { get; private set; } = "";
        public ConsistPlace Front { get; private set; }
        public ConsistPlace Rear { get; private set; }
        /// <summary>Length when it was stored, metres: tells how far the rear is along the track.</summary>
        public float LengthM { get; private set; }
        public bool Flipped { get; private set; }
        public bool Hidden { get; private set; }
        public string Note { get; private set; } = "";
        /// <summary>Fields this version of ORE does not know; written back as they were.</summary>
        List<StfBlock> Unknown = new List<StfBlock>();

        public PlacedConsist(int id, string name, string consist) { Id = id; Name = Clean(name); Consist = Clean(consist); }

        PlacedConsist Copy() => (PlacedConsist)MemberwiseClone();
        internal PlacedConsist WithId(int id) { var c = Copy(); c.Id = id; return c; }
        public PlacedConsist WithName(string name) { var c = Copy(); c.Name = Clean(name); return c; }
        public PlacedConsist WithNote(string note) { var c = Copy(); c.Note = Clean(note); return c; }
        public PlacedConsist WithHidden(bool hidden) { var c = Copy(); c.Hidden = hidden; return c; }
        public PlacedConsist WithPlace(ConsistPlace front, ConsistPlace rear, float lengthM, bool flipped)
        {
            var c = Copy(); c.Front = front; c.Rear = rear; c.LengthM = lengthM; c.Flipped = flipped; return c;
        }

        /// <summary>One line, without the characters an MSTS text can't hold inside quotes.</summary>
        static string Clean(string text) =>
            string.Join(" ", (text ?? "").Replace('"', '\'').Replace('\\', '/').Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

        public StfBlock ToBlock()
        {
            var block = new StfBlock("PlacedConsist");
            void Add(string name, params string[] values)
            {
                var b = new StfBlock(name);
                foreach (var v in values) b.Items.Add(new StfValue(v));
                block.Items.Add(b);
            }
            string N(float v) => v.ToString("0.###", Inv);
            string[] P(ConsistPlace p) => new[] { p.TileX.ToString(Inv), p.TileZ.ToString(Inv), N(p.X), N(p.Y), N(p.Z) };
            Add("Id", Id.ToString(Inv));
            Add("Name", "\"" + Name + "\"");
            Add("Consist", "\"" + Consist + "\"");
            Add("Front", P(Front));
            Add("Rear", P(Rear));
            Add("Length", N(LengthM));
            Add("Flipped", Flipped ? "1" : "0");
            Add("Hidden", Hidden ? "1" : "0");
            if (Note.Length > 0) Add("Note", "\"" + Note + "\"");
            foreach (var other in Unknown) block.Items.Add(other);
            return block;
        }

        /// <summary>Throws FormatException when a needed field is missing or not a number.</summary>
        public static PlacedConsist FromBlock(StfBlock block)
        {
            string[] Values(string name, int count)
            {
                var v = block.Block(name)?.Values.Select(x => x.Raw.Trim('"')).ToArray();
                if (v == null || v.Length < count) throw new FormatException(name + " is missing or too short");
                return v;
            }
            string Text(string name) => string.Join(" ", block.Block(name)?.Values.Select(x => x.Raw.Trim('"')) ?? new string[0]);
            float F(string text)
            {
                var f = float.Parse(text, NumberStyles.Float, Inv);
                return float.IsNaN(f) || float.IsInfinity(f) ? throw new FormatException(text + " is not a usable number") : f;
            }
            ConsistPlace Place(string name)
            {
                var v = Values(name, 5);
                return new ConsistPlace(int.Parse(v[0], Inv), int.Parse(v[1], Inv), F(v[2]), F(v[3]), F(v[4]));
            }
            var c = new PlacedConsist(int.Parse(Values("Id", 1)[0], Inv), Text("Name"), Values("Consist", 1)[0])
            {
                Front = Place("Front"), Rear = Place("Rear"), Flipped = Text("Flipped") == "1", Hidden = Text("Hidden") == "1", Note = Clean(Text("Note")),
            };
            c.LengthM = block.Block("Length") != null ? F(Values("Length", 1)[0]) : (float)c.Front.FlatDistance(c.Rear.TileX, c.Rear.TileZ, c.Rear.X, c.Rear.Z);
            if (c.Name.Length == 0) c.Name = Path.GetFileNameWithoutExtension(c.Consist);
            var known = new HashSet<string>(new[] { "Id", "Name", "Consist", "Front", "Rear", "Length", "Flipped", "Hidden", "Note" }, StringComparer.OrdinalIgnoreCase);
            c.Unknown = block.Blocks.Where(b => !known.Contains(b.Name)).ToList();
            return c;
        }

        internal string SavedText() => StfDocument.ItemText(ToBlock());
    }

    /// <summary>The consists of one route. Safe to use from any thread.</summary>
    public sealed class ConsistStore
    {
        public const string FileName = "ORE-consists.dat";
        readonly object Lock = new object();
        readonly SortedDictionary<int, PlacedConsist> Records = new SortedDictionary<int, PlacedConsist>();
        Dictionary<int, string> Saved = new Dictionary<int, string>();
        /// <summary>Blocks that could not be read, or belong to a later version: written back as they were.</summary>
        readonly List<StfItem> Kept = new List<StfItem>();
        int LastId;
        public string FilePath { get; private set; }
        /// <summary>What was wrong with the file.</summary>
        public List<string> Problems { get; } = new List<string>();
        /// <summary>The file is there but can't be read: it is not overwritten.</summary>
        public bool Unreadable { get; private set; }
        public int Version { get; private set; }

        public static ConsistStore Load(string routePath)
        {
            var store = new ConsistStore { FilePath = Path.Combine(routePath, FileName) };
            try
            {
                var existing = Directory.Exists(routePath)
                    ? Directory.GetFiles(routePath).FirstOrDefault(f => string.Equals(Path.GetFileName(f), FileName, StringComparison.OrdinalIgnoreCase)) : null;
                if (existing == null) return store;
                store.FilePath = existing;
                foreach (var item in StfDocument.FromBytes(File.ReadAllBytes(existing)).Items)
                {
                    var block = item as StfBlock;
                    if (block == null || !block.Name.Equals("PlacedConsist", StringComparison.OrdinalIgnoreCase))
                    {
                        if (block == null || !block.Name.Equals("Comment", StringComparison.OrdinalIgnoreCase)) store.Kept.Add(item);
                        continue;
                    }
                    try
                    {
                        var c = PlacedConsist.FromBlock(block);
                        if (c.Id <= 0 || store.Records.ContainsKey(c.Id)) c = c.WithId(store.Records.Keys.Append(0).Max() + 1);
                        store.Records[c.Id] = c;
                    }
                    catch (Exception error) when (error is FormatException || error is OverflowException)
                    {
                        store.Problems.Add("a consist was not read (kept in the file): " + error.Message);
                        store.Kept.Add(item);
                    }
                }
                store.LastId = store.Records.Keys.Append(0).Max();
                store.Saved = store.Texts();
            }
            catch (Exception error)
            {
                store.Unreadable = true;
                store.Problems.Add(FileName + " can't be read: " + error.Message);
            }
            return store;
        }

        Dictionary<int, string> Texts() => Records.ToDictionary(r => r.Key, r => r.Value.SavedText());

        public List<PlacedConsist> All { get { lock (Lock) return Records.Values.ToList(); } }
        public PlacedConsist Get(int id) { lock (Lock) return Records.TryGetValue(id, out var c) ? c : null; }

        /// <summary>A number no consist of this session has had, so undo can bring a removed one back.</summary>
        public int NewId() { lock (Lock) return ++LastId; }

        /// <summary>The name, or "name 2", "name 3"... when it is taken.</summary>
        public string FreeName(string name)
        {
            lock (Lock)
            {
                bool Taken(string n) => Records.Values.Any(r => r.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
                if (!Taken(name)) return name;
                for (var i = 2; ; i++) if (!Taken(name + " " + i)) return name + " " + i;
            }
        }

        /// <summary>Put a consist in, replace it, or take it out (null).</summary>
        public void Set(int id, PlacedConsist consist)
        {
            lock (Lock)
            {
                if (consist == null) Records.Remove(id); else Records[id] = consist;
                Version++;
            }
        }

        /// <summary>How many consists differ from the file.</summary>
        public int UnsavedCount
        {
            get
            {
                lock (Lock)
                {
                    if (countedVersion == Version) return counted;
                    var now = Texts();
                    counted = now.Count(t => !Saved.TryGetValue(t.Key, out var s) || s != t.Value) + Saved.Keys.Count(k => !now.ContainsKey(k));
                    countedVersion = Version;
                    return counted;
                }
            }
        }
        int counted, countedVersion = -1;

        /// <summary>Write the file (backup of the old one first).</summary>
        public bool Save(out string backup, out string error)
        {
            backup = null; error = null;
            if (UnsavedCount == 0) return true;
            if (Unreadable) { error = Problems.LastOrDefault() + ". It was left as it is; repair or rename it, then open the route again."; return false; }
            try
            {
                ORE.Formats.RouteAccess.Demand(FilePath);
                lock (Lock)
                {
                    var doc = new StfDocument();
                    var note = new StfBlock("Comment");
                    note.Items.Add(new StfValue("\"Consists placed in ORE, for the editor only. Open Rails does not read this file.\""));
                    doc.Items.Add(note);
                    foreach (var c in Records.Values) doc.Items.Add(c.ToBlock());
                    doc.Items.AddRange(Kept);
                    var bytes = doc.Encode(doc.ToCanonicalText() + "\r\n");
                    if (File.Exists(FilePath))
                    {
                        backup = ORE.Formats.BackupStore.Copy(FilePath, FilePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".bak").Backup;
                    }
                    var temp = FilePath + ".tmp";
                    File.WriteAllBytes(temp, bytes);
                    File.Move(temp, FilePath, true);
                    Saved = Texts();
                    Version++;
                }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = e.Message;
                return false;
            }
        }
    }
}
