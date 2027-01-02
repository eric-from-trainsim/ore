using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ORE.ConsistEditor.Services
{
    public sealed class RecentRootsStore
    {
        private readonly List<string> _roots = new List<string>();
        private readonly int _maxEntries;

        public RecentRootsStore(int maxEntries = 20)
        {
            _maxEntries = Math.Max(1, maxEntries);
        }

        public IReadOnlyList<string> Roots => _roots;

        public void Add(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string normalized = path.Trim();

            _roots.RemoveAll(r => string.Equals(r, normalized, StringComparison.OrdinalIgnoreCase));
            _roots.Insert(0, normalized);

            if (_roots.Count > _maxEntries)
                _roots.RemoveRange(_maxEntries, _roots.Count - _maxEntries);
        }

        public void Save(string filePath)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(_roots, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(filePath, json);
        }

        public void Load(string filePath)
        {
            _roots.Clear();
            if (!File.Exists(filePath)) return;

            List<string> loaded = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(filePath));
            if (loaded == null) return;

            foreach (string entry in loaded.AsEnumerable().Reverse())
                Add(entry);
        }
    }
}
