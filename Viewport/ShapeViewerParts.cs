// ORE - Other Route Editor
// File: Viewport/ShapeViewerParts.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:28  Created. User: a tree of the named parts of the shown shapes and their textures, each with a check box that
//                         switches it off.
//   2026-12-29 00:34  User: Convert to PNG for the textures shown from .ace and .dds files: one of them, or all of a part, shape or file.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Imagery;

namespace ORE
{
    /// <summary>Files, their shapes, the named parts as they hang on each other, and the textures of each part.</summary>
    sealed class PartsPane : Panel
    {
        /// <summary>A double-click on a check box would change the box on the screen without a word to the program.</summary>
        sealed class PartsTree : TreeView
        {
            protected override void WndProc(ref Message m)
            {
                const int leftDown = 0x0201, leftDouble = 0x0203;
                if (m.Msg == leftDouble)
                {
                    var at = m.LParam.ToInt64();
                    if (HitTest((short)(at & 0xffff), (short)(at >> 16 & 0xffff)).Location == TreeViewHitTestLocations.StateImage) m.Msg = leftDown;
                }
                base.WndProc(ref m);
            }
        }

        enum Kind { Group, Part, PartTexture, Textures, Texture }

        sealed class Item
        {
            public Kind Kind;
            public ShownFile File;
            public ViewedPiece Piece;
            public int Node = -1;
            public string Texture;
            /// <summary>The same entry when the tree is made again.</summary>
            public string Key;
            public ShapeSwitches Switches => File.Switches(Piece.Shape);
        }

        const int MostFiles = 40;
        readonly PartsTree Tree = new PartsTree { Dock = DockStyle.Fill, CheckBoxes = true, HideSelection = false, ShowNodeToolTips = false, BorderStyle = BorderStyle.None };
        readonly ComboBox Off = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Margin = new Padding(0, 3, 4, 3) };
        readonly ToolTip Tips = new ToolTip();
        readonly ShapeView View3D;
        List<ShownFile> Listed = new List<ShownFile>();
        int Level;
        bool Filling;
        bool Converting;
        string PngFolder;
        readonly Button Png = new Button { Text = "To PNG...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 4, 2) };

        /// <summary>How a dialog is shown: in ORE the 3D view has to know that it waits.</summary>
        public Func<Func<DialogResult>, DialogResult> Modal = show => show();
        /// <summary>A line for the bottom of the window.</summary>
        public Action<string> Say = text => { };

        public PartsPane(ShapeView view)
        {
            View3D = view;
            Off.Items.AddRange(new object[] { "plain faces", "no faces" });
            Off.SelectedIndex = 0;
            Off.SelectedIndexChanged += (s, e) => View3D.HideFaces = Off.SelectedIndex == 1;
            Tips.SetToolTip(Off, "What is shown where a texture is switched off: the faces without a picture, or nothing");
            var all = new Button { Text = "All on", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 4, 2) };
            Tips.SetToolTip(all, "Every part and every texture is shown again");
            all.Click += (s, e) => EverythingOn();
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(5, 0, 0, 0) };
            bar.Controls.Add(new Label { Text = "Parts", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(0, 7, 8, 0) });
            bar.Controls.Add(all);
            bar.Controls.Add(new Label { Text = "Texture off:", AutoSize = true, Margin = new Padding(4, 7, 0, 0) });
            bar.Controls.Add(Off);
            Tips.SetToolTip(Png, "Save the chosen texture as a PNG picture. With a part, a shape or a file chosen: all of its .ace and .dds textures.");
            Png.Click += (s, e) => ToPng(Tree.SelectedNode);
            bar.Controls.Add(Png);
            Controls.Add(Tree);
            Controls.Add(bar);

            Tree.AfterCheck += (s, e) => { if (!Filling) Switch(e.Node); };
            Tree.AfterSelect += (s, e) => Mark(e.Node?.Tag as Item);
            Tree.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Right) Tree.SelectedNode = e.Node; };
            Tree.NodeMouseHover += (s, e) => { var tip = Tip(e.Node?.Tag as Item); if (Tips.GetToolTip(Tree) != tip) Tips.SetToolTip(Tree, tip); };
            var menu = new ContextMenuStrip();
            var only = menu.Items.Add("Show only this", null, (s, e) => Only(Tree.SelectedNode));
            menu.Items.Add("Everything on", null, (s, e) => EverythingOn());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Expand all below", null, (s, e) => Tree.SelectedNode?.ExpandAll());
            menu.Items.Add(new ToolStripSeparator());
            var png = menu.Items.Add("Convert to PNG...", null, (s, e) => ToPng(Tree.SelectedNode));
            menu.Opening += (s, e) =>
            {
                var count = Sources(Tree.SelectedNode).Count;
                png.Enabled = count > 0 && !Converting;
                png.Text = count > 1 ? "Convert " + count + " textures to PNG..." : "Convert to PNG...";
            };
            menu.Opening += (s, e) => { e.Cancel = Tree.SelectedNode == null; only.Enabled = Tree.SelectedNode?.Tag is Item i && (i.Kind == Kind.Part || i.Kind == Kind.PartTexture || i.Kind == Kind.Texture); };
            Tree.ContextMenuStrip = menu;
        }

        /// <summary>The tree for these files at this detail level; what was open stays open.</summary>
        public void Set(List<ShownFile> files, int level)
        {
            if (level == Level && files.SequenceEqual(Listed)) return;
            var open = new HashSet<string>(Nodes(Tree.Nodes).Where(n => n.IsExpanded).Select(n => ((Item)n.Tag).Key));
            var had = new HashSet<ShownFile>(Listed);
            Listed = files.ToList(); Level = level;
            View3D.Mark(null, null, null);
            Filling = true;
            Tree.BeginUpdate();
            Tree.Nodes.Clear();
            foreach (var f in files.Take(MostFiles))
            {
                var pieces = f.File.Pieces.GroupBy(p => p.Shape).ToList();
                if (pieces.Count == 0) continue;
                var key = f.File.File;
                var top = Entry(Tree.Nodes, f.File.Name, new Item { File = f, Key = key });
                foreach (var same in pieces)
                {
                    var shape = same.Key; var piece = same.First();
                    var name = Path.GetFileName(shape.File);
                    var below = f.File.File.EndsWith(".s", StringComparison.OrdinalIgnoreCase) ? top
                        : Entry(top.Nodes, name + (same.Count() > 1 ? "  (" + same.Count() + " times)" : ""), new Item { File = f, Piece = piece, Key = key + "|" + shape.File });
                    Parts(below, f, piece, key + "|" + shape.File);
                }
                if (!had.Contains(f)) { top.Expand(); for (var n = top.FirstNode; n != null && ((Item)n.Tag).Kind != Kind.Textures && ((Item)n.Tag).Kind != Kind.PartTexture && n.Level < 3; n = n.FirstNode) n.Expand(); }
            }
            if (files.Count > MostFiles) Tree.Nodes.Add(new TreeNode((files.Count - MostFiles) + " more files") { Tag = new Item { Key = "" }, Checked = true });
            foreach (var n in Nodes(Tree.Nodes).ToList()) if (open.Contains(((Item)n.Tag).Key)) n.Expand();
            ShowSwitches();
            Tree.EndUpdate();
            Filling = false;
            if (Tree.Nodes.Count > 0) Tree.Nodes[0].EnsureVisible();
        }

        static TreeNode Entry(TreeNodeCollection to, string text, Item item) { var n = new TreeNode(text) { Tag = item }; to.Add(n); return n; }

        void Parts(TreeNode top, ShownFile file, ViewedPiece piece, string key)
        {
            var shape = piece.Shape;
            var used = shape.Level(Level).Parts.GroupBy(p => p.Node).ToDictionary(g => g.Key, g => g.ToList());
            void Add(TreeNodeCollection to, int node, string name)
            {
                used.TryGetValue(node, out var parts);
                var faces = (parts?.Sum(p => p.Count) ?? 0) / 3;
                var entry = Entry(to, (name.Length == 0 ? "(no name)" : name) + "  (" + (faces == 0 ? "no faces" : faces.ToString("N0") + (faces == 1 ? " triangle" : " triangles")) + ")",
                    new Item { Kind = Kind.Part, File = file, Piece = piece, Node = node, Key = key + "|" + node });
                foreach (var t in (parts ?? new List<ViewedPart>()).Select(p => p.Texture).Distinct(StringComparer.OrdinalIgnoreCase))
                    Entry(entry.Nodes, t.Length == 0 ? "(no texture)" : t, new Item { Kind = Kind.PartTexture, File = file, Piece = piece, Node = node, Texture = t, Key = key + "|" + node + "|" + t });
                if (node >= 0) for (var i = 0; i < shape.Nodes.Length; i++) if (shape.Nodes[i].Parent == node) Add(entry.Nodes, i, shape.Nodes[i].Name);
            }
            for (var i = 0; i < shape.Nodes.Length; i++) if (shape.Nodes[i].Parent < 0) Add(top.Nodes, i, shape.Nodes[i].Name);
            if (used.ContainsKey(-1)) Add(top.Nodes, -1, "");
            if (shape.Textures.Count == 0) return;
            var all = Entry(top.Nodes, "Textures", new Item { Kind = Kind.Textures, File = file, Piece = piece, Key = key + "|textures" });
            foreach (var t in shape.Textures.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                Entry(all.Nodes, t, new Item { Kind = Kind.Texture, File = file, Piece = piece, Texture = t, Key = key + "|textures|" + t });
        }

        static IEnumerable<TreeNode> Nodes(TreeNodeCollection from) => from.Cast<TreeNode>().SelectMany(n => new[] { n }.Concat(Nodes(n.Nodes)));

        /// <summary>The named parts of a shape that use a texture, at any detail level.</summary>
        static IEnumerable<int> Users(ViewedShape shape, string texture) =>
            shape.Levels.SelectMany(l => l.Parts).Where(p => p.Texture.Equals(texture, StringComparison.OrdinalIgnoreCase)).Select(p => p.Node).Distinct();

        void Switch(TreeNode node)
        {
            Apply(node, node.Checked);
            Refresh_();
        }

        static void Apply(TreeNode node, bool on)
        {
            var i = (Item)node.Tag;
            if (i.File == null) return;
            switch (i.Kind)
            {
                case Kind.PartTexture: i.Switches.Texture(i.Node, i.Texture, on); break;
                case Kind.Texture: foreach (var n in Users(i.Piece.Shape, i.Texture)) i.Switches.Texture(n, i.Texture, on); break;
                case Kind.Textures: foreach (TreeNode n in node.Nodes) Apply(n, on); break;
                default:
                    // A part takes along what hangs on it; textures have their own switches.
                    if (i.Kind == Kind.Part) i.Switches.Part(i.Node, on);
                    foreach (TreeNode n in node.Nodes) if (((Item)n.Tag).Kind <= Kind.Part) Apply(n, on);
                    break;
            }
        }

        void Refresh_()
        {
            Filling = true;
            Tree.BeginUpdate();
            ShowSwitches();
            Tree.EndUpdate();
            Filling = false;
            View3D.Invalidate();
        }

        void ShowSwitches() { foreach (TreeNode n in Tree.Nodes) ShowSwitch(n); }

        /// <summary>Checked = shown. A file, a shape and "Textures" are checked while anything in them is.</summary>
        static bool ShowSwitch(TreeNode node)
        {
            var i = (Item)node.Tag;
            var below = false;
            foreach (TreeNode n in node.Nodes) { var on = ShowSwitch(n); if (i.Kind == Kind.Textures || ((Item)n.Tag).Kind <= Kind.Part) below |= on; }
            var state = i.File == null || (i.Kind == Kind.Part ? i.Switches.PartOn(i.Node)
                : i.Kind == Kind.PartTexture ? i.Switches.TextureOn(i.Node, i.Texture)
                : i.Kind == Kind.Texture ? Users(i.Piece.Shape, i.Texture).Any(n => i.Switches.TextureOn(n, i.Texture)) : below);
            if (node.Checked != state) node.Checked = state;
            return state || i.Kind == Kind.Part && below;
        }

        void EverythingOn()
        {
            foreach (var f in Listed) foreach (var p in f.File.Pieces) f.Switches(p.Shape).AllOn();
            Refresh_();
        }

        /// <summary>A part with what hangs on it, or everything that has a texture; the other shown files stay as they are.</summary>
        void Only(TreeNode node)
        {
            if (!(node?.Tag is Item i) || i.File == null || i.Piece == null) return;
            var keep = i.Kind == Kind.Part ? i.Piece.Shape.Below(i.Node) : i.Kind == Kind.PartTexture ? new HashSet<int> { i.Node } : new HashSet<int>(Users(i.Piece.Shape, i.Texture));
            foreach (var shape in i.File.File.Pieces.Select(p => p.Shape).Distinct())
                foreach (var n in Enumerable.Range(-1, shape.Nodes.Length + 1))
                    i.File.Switches(shape).Part(n, shape == i.Piece.Shape && keep.Contains(n));
            Refresh_();
        }

        /// <summary>The .ace and .dds files that are shown for an entry and what hangs on it; no entry = everything.</summary>
        List<string> Sources(TreeNode node)
        {
            var items = (node == null ? Nodes(Tree.Nodes) : new[] { node }.Concat(Nodes(node.Nodes))).Select(n => (Item)n.Tag);
            return items.Where(i => i.Piece != null && !string.IsNullOrEmpty(i.Texture)).Select(i => View3D.FileOf(i.Piece, i.Texture))
                .Where(f => f != null && (f.EndsWith(".ace", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Saves the pictures; the textures themselves stay as they are.</summary>
        async void ToPng(TreeNode node)
        {
            if (Converting) return;
            var from = Sources(node);
            if (from.Count == 0) { Say("Convert to PNG: no .ace or .dds texture there. Choose a texture, a part or a file in the Parts list."); return; }
            var jobs = new List<(string From, string To)>();
            if (from.Count == 1)
            {
                using (var dialog = new SaveFileDialog { Title = "Convert " + Path.GetFileName(from[0]) + " to PNG", Filter = "PNG picture (*.png)|*.png", DefaultExt = "png", AddExtension = true, OverwritePrompt = true,
                    FileName = Path.GetFileNameWithoutExtension(from[0]) + ".png", InitialDirectory = PngFolder ?? Path.GetDirectoryName(from[0]) })
                {
                    if (Modal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
                    jobs.Add((from[0], dialog.FileName));
                    PngFolder = Path.GetDirectoryName(dialog.FileName);
                }
            }
            else
            {
                using (var dialog = new FolderBrowserDialog { Description = "Folder for " + from.Count + " PNG pictures", UseDescriptionForTitle = true, ShowNewFolderButton = true, SelectedPath = PngFolder ?? Path.GetDirectoryName(from[0]) })
                {
                    if (Modal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
                    PngFolder = dialog.SelectedPath;
                }
                jobs = PngNames(from, PngFolder);
                var there = jobs.Where(j => File.Exists(j.To)).ToList();
                if (there.Count > 0)
                {
                    var answer = Modal(() => MessageBox.Show(this, there.Count + " of the " + jobs.Count + " pictures are in this folder already, for example " + Path.GetFileName(there[0].To) + ".\n\nYes: replace them.\nNo: keep them and write only the others.",
                        "Convert to PNG", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2));
                    if (answer == DialogResult.Cancel) return;
                    if (answer == DialogResult.No) jobs = jobs.Except(there).ToList();
                }
            }
            Converting = true; Png.Enabled = false;
            var failed = new List<string>(); var done = 0;
            foreach (var (file, to) in jobs)
            {
                Say("Converting to PNG: " + (done + failed.Count + 1) + " of " + jobs.Count + ", " + Path.GetFileName(file));
                try { await Task.Run(() => Convert(file, to)); done++; }
                catch (Exception error) { failed.Add(Path.GetFileName(file) + ": " + error.Message); }
                if (IsDisposed) return;
            }
            Converting = false; Png.Enabled = true;
            if (failed.Count > 0) ShapeViewerLog.Problems("Convert to PNG", failed.Select(f => "Error: " + f));
            Say("Convert to PNG: " + (jobs.Count == 1 && done == 1 ? jobs[0].To + " saved." : done == 0 ? "nothing saved." : done + (done == 1 ? " picture" : " pictures") + " saved in " + PngFolder + ".")
                + (failed.Count > 0 ? " " + failed.Count + " not converted: " + failed[0] : ""));
        }

        /// <summary>A name for each picture; two textures of one name from different folders get two pictures.</summary>
        internal static List<(string From, string To)> PngNames(IEnumerable<string> from, string folder)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var jobs = new List<(string, string)>();
            foreach (var file in from)
            {
                var name = Path.GetFileNameWithoutExtension(file); var free = name;
                for (var n = 2; !used.Add(free); n++) free = name + "-" + n;
                jobs.Add((file, Path.Combine(folder, free + ".png")));
            }
            return jobs;
        }

        /// <summary>Written beside its place first: a picture that can't be finished doesn't spoil the one that was there.</summary>
        static void Convert(string from, string to)
        {
            ORE.Formats.RouteAccess.Demand(to);
            RgbaImage image;
            try { image = TextureReader.Read(from, true); }
            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException || error is ArgumentException || error is EndOfStreamException) { throw new InvalidDataException("the file is damaged or not a texture", error); }
            var part = to + ".tmp";
            try { ImageCodec.SavePngAlpha(image, part); File.Move(part, to, true); }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        void Mark(Item i)
        {
            if (i?.Piece == null || i.Kind == Kind.Group || i.Kind == Kind.Textures) { View3D.Mark(null, null, null); return; }
            var nodes = i.Kind == Kind.Part ? i.Piece.Shape.Below(i.Node) : null;
            View3D.Mark(i.File, i.Piece.Shape, p => nodes != null ? nodes.Contains(p.Node) : (i.Kind == Kind.Texture || p.Node == i.Node) && p.Texture.Equals(i.Texture, StringComparison.OrdinalIgnoreCase));
        }

        string Tip(Item i)
        {
            if (i?.File == null) return "";
            if (i.Texture != null) return i.Texture.Length == 0 ? "The shape names no texture for these faces" : View3D.FileOf(i.Piece, i.Texture) ?? "Missing: " + i.Texture;
            return i.Kind == Kind.Group ? i.Piece?.Shape.File ?? i.File.File.File : i.Kind == Kind.Textures ? "Each texture for the whole shape" : "";
        }

        protected override void Dispose(bool disposing) { if (disposing) Tips.Dispose(); base.Dispose(disposing); }
    }
}
