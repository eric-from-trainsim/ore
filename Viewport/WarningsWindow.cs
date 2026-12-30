// ORE - Other Route Editor
// File: Viewport/WarningsWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 19:38 UTC  Created. Warnings window (F10), docked along the bottom of the 3D window:
//                         the warnings from WarningLog, de-duplicated and grouped by kind with counts.
//                         Clicking a warning moves the camera to the place it refers to (world object
//                         from the .w file by UiD, track database node, or tile).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 02:02 UTC  Showing it again while open no longer throws.
//   2026-12-17 04:55 UTC  Esc clears the selection (user) and returns to the 3D window.
//   2026-12-23 19:00 UTC  The title shows the key mapped now.
//   2026-12-30 18:11 UTC  A close of this window is told to EditorLayout, so that a second click does not close ORE.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Orts.Common;
using ORTS.Common;
using WorldFile = Orts.Formats.Msts.WorldFile;
using Orts.Viewer3D;

namespace ORE
{
    /// <summary>
    /// Tool window owned by the 3D window. While "Docked" is ticked it sits along the bottom of the 3D view
    /// and follows it when the 3D window moves or is resized; dragging it away undocks it. Closing only hides it.
    /// </summary>
    class WarningsWindow : Form
    {
        readonly Viewer Viewer;
        readonly Form GameForm;
        readonly TreeView Tree;
        readonly Label Summary;
        readonly Label Status;
        readonly CheckBox DockedBox;
        readonly Timer RefreshTimer;
        readonly Dictionary<WarningGroup, TreeNode> GroupNodes = new Dictionary<WarningGroup, TreeNode>();
        readonly Dictionary<WarningEntry, TreeNode> EntryNodes = new Dictionary<WarningEntry, TreeNode>();
        readonly Dictionary<string, WorldFile> WorldFiles = new Dictionary<string, WorldFile>(StringComparer.OrdinalIgnoreCase);
        int ShownVersion = -1;
        bool Snapping;

        const int DockedHeight = 200;

        public WarningsWindow(Viewer viewer, Form gameForm)
        {
            Viewer = viewer;
            GameForm = gameForm;

            ORE.EditorKeys.Follow(this, () => Text = "Warnings" + ORE.EditorKeys.Hint("WarningsWindow"));
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            MinimumSize = new Size(300, 120);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                // Esc clears the selection here too (user).
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Viewer.EditorSelection?.RequestClearSelection();
                    GameForm?.Activate();
                    GameForm?.Focus();
                }
            };

            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = false,
                Padding = new Padding(4, 2, 4, 0),
            };
            DockedBox = new CheckBox { Text = "Docked", Checked = true, AutoSize = true, Margin = new Padding(0, 3, 12, 0) };
            DockedBox.CheckedChanged += (s, e) => { if (DockedBox.Checked) SnapToGameForm(); };
            Summary = new Label { AutoSize = true, Margin = new Padding(0, 5, 12, 0), Text = "No warnings" };
            var hint = new Label { AutoSize = true, Margin = new Padding(0, 5, 0, 0), ForeColor = SystemColors.GrayText, Text = "Click a warning to go to its place." };
            top.Controls.AddRange(new Control[] { DockedBox, Summary, hint });

            Tree = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false,
                ShowNodeToolTips = true,
                FullRowSelect = true,
                Font = new Font("Consolas", 9f),
            };
            Tree.NodeMouseClick += (s, e) =>
            {
                // Clicking the +/- box only opens or closes the group.
                if (e.Button == MouseButtons.Left && (Tree.HitTest(e.Location).Location & TreeViewHitTestLocations.PlusMinus) == 0)
                    GoTo(e.Node);
            };
            Tree.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && Tree.SelectedNode != null) GoTo(Tree.SelectedNode); };

            Status = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 20, Padding = new Padding(4, 2, 4, 0), Text = "" };

            Controls.Add(Tree);
            Controls.Add(Status);
            Controls.Add(top);

            GameForm.Move += (s, e) => SnapToGameForm();
            GameForm.Resize += (s, e) => SnapToGameForm();

            RefreshTimer = new Timer { Interval = 500 };
            RefreshTimer.Tick += (s, e) => RefreshList();
            RefreshTimer.Start();
        }

        public void ShowDocked()
        {
            if (!Visible)
                Show(GameForm);
            else
                Activate();
            SnapToGameForm();
            RefreshList();
        }

        void SnapToGameForm()
        {
            if (!DockedBox.Checked || GameForm.WindowState == FormWindowState.Minimized)
                return;
            var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
            Snapping = true;
            Bounds = new Rectangle(area.Left, area.Bottom - DockedHeight, area.Width, DockedHeight);
            Snapping = false;
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            // Dragged away by the user: stop following the 3D window.
            if (!Snapping && Visible && DockedBox.Checked && MouseButtons == MouseButtons.Left)
                DockedBox.Checked = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing by the user only hides the window (F10 brings it back); it is disposed with the 3D window.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                EditorLayout.WindowClosed();
                return;
            }
            RefreshTimer.Stop();
            base.OnFormClosing(e);
        }

        /// <summary>Add new warnings and update counts (only when something changed).</summary>
        void RefreshList()
        {
            var log = WarningLog.Current;
            if (!Visible || log.Version == ShownVersion)
                return;

            Tree.BeginUpdate();
            lock (log.Lock)
            {
                ShownVersion = log.Version;
                foreach (var group in log.Groups)
                {
                    if (!GroupNodes.TryGetValue(group, out var groupNode))
                    {
                        groupNode = new TreeNode { Tag = group };
                        GroupNodes.Add(group, groupNode);
                        Tree.Nodes.Add(groupNode);
                        group.Changed = true;
                    }
                    if (!group.Changed)
                        continue;
                    group.Changed = false;
                    groupNode.Text = string.Format(CultureInfo.InvariantCulture, "[{0}] {1}", group.Count, group.Pattern);
                    groupNode.ForeColor = group.Level <= TraceEventType.Error ? Color.Firebrick : SystemColors.WindowText;
                    groupNode.ToolTipText = group.Entries.Count == 1 ? group.Entries[0].Message
                        : string.Format(CultureInfo.InvariantCulture, "{0} different messages, {1} in all", group.Entries.Count, group.Count);

                    foreach (var entry in group.Entries)
                    {
                        if (!EntryNodes.TryGetValue(entry, out var entryNode))
                        {
                            entryNode = new TreeNode { Tag = entry };
                            EntryNodes.Add(entry, entryNode);
                            groupNode.Nodes.Add(entryNode);
                            entry.Changed = true;
                        }
                        if (!entry.Changed)
                            continue;
                        entry.Changed = false;
                        entryNode.Text = entry.Count > 1
                            ? string.Format(CultureInfo.InvariantCulture, "{0}  (x{1})", entry.Message, entry.Count)
                            : entry.Message;
                        entryNode.ForeColor = entry.PlaceKind == WarningPlaceKind.None ? SystemColors.GrayText
                            : entry.Level <= TraceEventType.Error ? Color.Firebrick : SystemColors.WindowText;
                        entryNode.ToolTipText = entry.PlaceKind == WarningPlaceKind.None
                            ? "No place in the route for this warning."
                            : "Click to go to " + entry.PlaceText;
                    }
                }
                Summary.Text = log.Total == 0 ? "No warnings"
                    : string.Format(CultureInfo.InvariantCulture, "{0} warnings: {1} different, {2} kinds",
                        log.Total, EntryNodes.Count, GroupNodes.Count);
            }
            Tree.EndUpdate();
        }

        /// <summary>Move the camera to the place of the clicked warning (a group with one message counts as that message).</summary>
        void GoTo(TreeNode node)
        {
            WarningEntry entry = node.Tag as WarningEntry;
            if (entry == null && node.Tag is WarningGroup group)
            {
                lock (WarningLog.Current.Lock)
                    if (group.Entries.Count == 1)
                        entry = group.Entries[0];
                if (entry == null)
                    return; // a group with several messages: open it and click one
            }
            if (entry.PlaceKind == WarningPlaceKind.None)
            {
                Status.Text = "This warning does not name a place in the route.";
                return;
            }
            var camera = Viewer.EditorCamera;
            if (camera == null)
                return;

            try
            {
                if (FindPlace(entry, out var place, out var description))
                {
                    camera.LookAt(place);
                    Status.Text = "Moved to " + description + ".";
                }
                else
                    Status.Text = description;
            }
            catch (Exception error)
            {
                Status.Text = "Could not find the place: " + error.Message;
                Trace.WriteLine("ORE warnings window: " + error);
            }
        }

        bool FindPlace(WarningEntry entry, out WorldLocation place, out string description)
        {
            place = WorldLocation.None;
            var inv = CultureInfo.InvariantCulture;
            switch (entry.PlaceKind)
            {
                case WarningPlaceKind.WorldObject:
                {
                    var worldFile = GetWorldFile(entry.TileX, entry.TileZ, out var fileName);
                    var worldObject = worldFile?.Tr_Worldfile?.FirstOrDefault(o => o.UID == (uint)entry.Id && o.Position != null);
                    if (worldObject != null)
                    {
                        place = new WorldLocation(entry.TileX, entry.TileZ, worldObject.Position.X, worldObject.Position.Y, worldObject.Position.Z);
                        description = string.Format(inv, "{0} object {1}{2}", fileName, entry.Id,
                            string.IsNullOrEmpty(worldObject.FileName) ? "" : " (" + worldObject.FileName + ")");
                        return true;
                    }
                    // Object not in the file (or the file is missing): at least go to the tile.
                    place = TileCentre(entry.TileX, entry.TileZ);
                    description = string.Format(inv, "the middle of tile {0} {1} (object {2} not found in {3})",
                        entry.TileX, entry.TileZ, entry.Id, fileName);
                    return true;
                }
                case WarningPlaceKind.TrackNode:
                {
                    var nodes = Viewer.Simulator.TDB?.TrackDB?.TrackNodes;
                    var node = nodes != null && entry.Id >= 0 && entry.Id < nodes.Length ? nodes[entry.Id] : null;
                    if (node == null)
                    {
                        description = string.Format(inv, "Track node {0} is not in the track database.", entry.Id);
                        return false;
                    }
                    if (node.UiD != null)
                    {
                        place = new WorldLocation(node.UiD.TileX, node.UiD.TileZ, node.UiD.X, node.UiD.Y, node.UiD.Z);
                        description = string.Format(inv, "track node {0} ({1})", entry.Id, node.TrJunctionNode != null ? "junction" : "end");
                        return true;
                    }
                    var sections = node.TrVectorNode?.TrVectorSections;
                    if (sections != null && sections.Length > 0)
                    {
                        var section = sections[0];
                        place = new WorldLocation(section.TileX, section.TileZ, section.X, section.Y, section.Z);
                        description = string.Format(inv, "the start of track node {0} (track section)", entry.Id);
                        return true;
                    }
                    description = string.Format(inv, "Track node {0} has no position.", entry.Id);
                    return false;
                }
                case WarningPlaceKind.Tile:
                    place = TileCentre(entry.TileX, entry.TileZ);
                    description = string.Format(inv, "the middle of tile {0} {1}", entry.TileX, entry.TileZ);
                    return true;
            }
            description = "This warning does not name a place in the route.";
            return false;
        }

        WorldLocation TileCentre(int tileX, int tileZ)
        {
            var place = new WorldLocation(tileX, tileZ, 0, 0, 0);
            try
            {
                place.Location.Y = Viewer.Tiles.GetElevation(place);
            }
            catch (Exception)
            {
                // Terrain not loaded yet: the camera keeps above the ground by itself (stick to terrain).
            }
            return place;
        }

        /// <summary>The route's .w file for a tile, read once (MSTS name: w-011538+014422.w).</summary>
        WorldFile GetWorldFile(int tileX, int tileZ, out string fileName)
        {
            fileName = string.Format(CultureInfo.InvariantCulture, "w{0:+000000;-000000}{1:+000000;-000000}.w", tileX, tileZ);
            if (WorldFiles.TryGetValue(fileName, out var worldFile))
                return worldFile;
            var path = Path.Combine(Viewer.Simulator.RoutePath, "WORLD", fileName);
            worldFile = File.Exists(path) ? new WorldFile(path) : null;
            WorldFiles[fileName] = worldFile;
            return worldFile;
        }
    }
}
