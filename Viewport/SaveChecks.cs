// ORE - Other Route Editor
// File: Viewport/SaveChecks.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:51 UTC  Created (P6 save checks, run by Ctrl+S before anything is written).
//                         1. Files: the .w files of edited tiles and, with database changes, the route's .tdb / .rdb /
//                            .tit / .rit. Read-only ones: "Make writable and save" or Cancel. Ones another program holds
//                            open (Open Rails with the route loaded, an editor): Retry or Cancel.
//                         2. Cannot-save report (user decision 7: Save stays blocked until every row is fixed or ticked
//                            Ignore): edited or pasted objects whose position is outside their own tile; edited or pasted
//                            item objects (signals, speed posts, platforms, sidings, crossings, pickups, hazards, car
//                            spawners) whose TrItemId is missing, an empty placeholder, or on no track node; pieces
//                            toggled in with Z that can't be laid (unknown shape or section). Each row has Go to (closes
//                            the report and moves the camera there) and Ignore. Check again re-runs the checks.
//                         Saves write through a temp file and swap it in where ORE's writers allow (RouteTrkFile.SafeWrite);
//                         the summary line after a save lists what was written.
//   2026-12-27 04:36 UTC  The files that leave the route with this save are checked too (read-only, in use).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Orts.Formats.Msts;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public sealed class SaveFinding
    {
        public string Kind;
        public string Text;
        public bool HasPlace;
        public int TileX, TileZ;
        public float X, Y, Z;
        public bool Ignored;
    }

    public static class SaveChecks
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string WorldFile(string routePath, int tileX, int tileZ) =>
            Path.Combine(routePath, "WORLD", "w" + tileX.ToString("+000000;-000000", Inv) + tileZ.ToString("+000000;-000000", Inv) + ".w");

        /// <summary>Existing files the save is about to overwrite.</summary>
        public static List<string> TargetFiles(string routePath)
        {
            var files = new List<string>();
            foreach (var tile in WorldEdits.Snapshot().Keys)
                files.Add(WorldFile(routePath, tile.Item1, tile.Item2));
            if (TdbSession.UnsavedCount > 0)
                foreach (var pattern in new[] { "*.tdb", "*.rdb", "*.tit", "*.rit" })
                    try { files.AddRange(Directory.GetFiles(routePath, pattern)); } catch (Exception) { }
            files.AddRange(ORE.Terrain.TileFileList.WaitingFiles);
            return files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<string> ReadOnlyFiles(IEnumerable<string> files) =>
            files.Where(f => { try { return (File.GetAttributes(f) & FileAttributes.ReadOnly) != 0; } catch (Exception) { return false; } }).ToList();

        /// <summary>Files another program holds open so they can't be replaced.</summary>
        public static List<string> LockedFiles(IEnumerable<string> files)
        {
            var locked = new List<string>();
            foreach (var f in files)
            {
                try
                {
                    if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) continue;
                    using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                catch (IOException) { locked.Add(f); }
                catch (UnauthorizedAccessException) { locked.Add(f); }
            }
            return locked;
        }

        public static void MakeWritable(IEnumerable<string> files)
        {
            foreach (var f in files)
                File.SetAttributes(f, File.GetAttributes(f) & ~FileAttributes.ReadOnly);
        }

        /// <summary>The cannot-save rows.</summary>
        public static List<SaveFinding> Findings(ObjectSelection selection, string routePath)
        {
            var list = new List<SaveFinding>();
            var edits = WorldEdits.Snapshot();
            var itemRefs = new List<WorldItemRef>();
            foreach (var tile in edits)
            {
                var (tileX, tileZ) = tile.Key;
                foreach (var pair in tile.Value)
                {
                    var edit = pair.Value;
                    if (edit.Deleted) continue;
                    if (Math.Abs(edit.X) > 1024.5f || Math.Abs(edit.Z) > 1024.5f)
                        list.Add(new SaveFinding
                        {
                            Kind = "Outside its tile",
                            Text = string.Format(Inv, "UiD {0} ({1}) in tile {2} {3} is at x {4:F1} z {5:F1}, outside its tile (-1024..1024); move it back inside the tile",
                                pair.Key, edit.FileName, tileX, tileZ, edit.X, edit.Z),
                            HasPlace = true, TileX = tileX, TileZ = tileZ, X = Math.Max(-1024, Math.Min(1024, edit.X)), Y = edit.Y, Z = Math.Max(-1024, Math.Min(1024, edit.Z)),
                        });
                }
                if (selection == null) continue;
                List<EditorObject> objects;
                try { objects = selection.ObjectsInTile(tileX, tileZ); } catch (Exception) { continue; }
                var wFile = Path.GetFileName(WorldFile(routePath, tileX, tileZ));
                foreach (var obj in objects)
                {
                    if (!tile.Value.ContainsKey(obj.Source.UID)) continue;
                    var r = TrackPieces.ItemRefOf(obj.Source, tileX, tileZ, wFile);
                    if (r != null && r.Ids.Count > 0) itemRefs.Add(r);
                }
            }
            if (itemRefs.Count > 0 && TdbSession.Ready)
            {
                lock (TdbSession.Lock)
                {
                    foreach (var (model, name) in new[] { (TdbSession.Tdb, "TDB"), (TdbSession.Rdb, "RDB") })
                    {
                        if (model == null) continue;
                        foreach (var f in TdbCheck.WorldItemFindings(model, itemRefs, name))
                            list.Add(FromTdb(f, ".w item id"));
                        var onNodes = model.ItemNodes();
                        var db = model.IsRoad ? 1 : 0;
                        foreach (var r in itemRefs)
                            foreach (var (refDb, id) in r.Ids.Where(x => x.Db == db))
                            {
                                if (id < 0 || id >= model.Items.Count || model.Items[id] == null) continue;
                                if (model.Items[id].Name.Equals("EmptyItem", StringComparison.OrdinalIgnoreCase)) continue;
                                if (onNodes.ContainsKey(id)) continue;
                                list.Add(new SaveFinding
                                {
                                    Kind = "Item off track",
                                    Text = r.Kind + " UiD " + r.Key.UiD + " in " + r.WFile + ": " + name + " item " + id + " is not on any track node (move it onto the track, or Check TDB > Re-land items)",
                                    HasPlace = true, TileX = r.Key.TileX, TileZ = r.Key.TileZ, X = r.Position.X, Y = r.Position.Y, Z = r.Position.Z,
                                });
                            }
                    }
                }
            }
            if (TdbSession.Ready && TdbSession.PendingCount > 0)
            {
                List<PieceLayout> layouts = null;
                try { lock (TdbSession.Lock) layouts = TdbSession.PendingIncludeLayouts(); } catch (Exception) { }
                foreach (var layout in layouts ?? new List<PieceLayout>())
                    if (!string.IsNullOrEmpty(layout.Problem) || !layout.Segments.Any())
                    {
                        var k = layout.Piece.Key;
                        var first = layout.Segments.FirstOrDefault();
                        list.Add(new SaveFinding
                        {
                            Kind = "Pending Z",
                            Text = layout.Piece + ": toggled into the TDB with Z but can't be laid (" + (layout.Problem ?? "no track sections") + "); Z it out again or fix its shape",
                            HasPlace = first != null, TileX = first?.Start.TileX ?? k.TileX, TileZ = first?.Start.TileZ ?? k.TileZ,
                            X = first?.Start.P.X ?? 0, Y = first?.Start.P.Y ?? 0, Z = first?.Start.P.Z ?? 0,
                        });
                    }
            }
            return list;
        }

        static SaveFinding FromTdb(TdbFinding f, string kind) => new SaveFinding
        {
            Kind = kind, Text = f.Database + ": " + f.Text, HasPlace = f.HasPlace,
            TileX = f.Place.TileX, TileZ = f.Place.TileZ, X = f.Place.P.X, Y = f.Place.P.Y, Z = f.Place.P.Z,
        };
    }

    /// <summary>The cannot-save report: Save only when every row is ticked Ignore.</summary>
    public sealed class SaveCheckForm : Form
    {
        readonly Func<List<SaveFinding>> recheck;
        readonly ListView list;
        readonly Button save;
        readonly Label status;
        List<SaveFinding> findings;
        public SaveFinding GoTo { get; private set; }

        public SaveCheckForm(List<SaveFinding> first, Func<List<SaveFinding>> recheck)
        {
            this.recheck = recheck;
            findings = first;
            Text = "ORE - cannot save yet";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 420);
            MinimumSize = new Size(560, 280);
            ShowInTaskbar = false;
            var top = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(6),
                Text = "These would be saved broken. Fix each one (Go to closes this and takes the camera there, then save again) or tick Ignore to save it as it is. Save stays off until every row is ticked." };
            list = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, HideSelection = false };
            list.Columns.Add("Ignore", 60);
            list.Columns.Add("Kind", 120);
            list.Columns.Add("What", 640);
            list.ItemChecked += (s, e) => { if (e.Item.Tag is SaveFinding f) f.Ignored = e.Item.Checked; UpdateState(); };
            list.DoubleClick += (s, e) => GoToSelected();
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
            Button B(string text, Action click) { var b = new Button { Text = text, AutoSize = true }; b.Click += (s, e) => click(); buttons.Controls.Add(b); return b; }
            B("Go to", GoToSelected);
            B("Ignore all", () => { foreach (ListViewItem i in list.Items) i.Checked = true; });
            B("Check again", () => { findings = recheck(); Fill(); if (findings.Count == 0) DialogResult = DialogResult.OK; });
            save = B("Save", () => DialogResult = DialogResult.OK);
            B("Cancel", () => DialogResult = DialogResult.Cancel);
            status = new Label { AutoSize = true, Margin = new Padding(12, 8, 3, 3) };
            buttons.Controls.Add(status);
            Controls.Add(list);
            Controls.Add(top);
            Controls.Add(buttons);
            Fill();
        }

        void Fill()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var f in findings)
                list.Items.Add(new ListViewItem(new[] { "", f.Kind, f.Text }) { Tag = f, Checked = f.Ignored });
            list.EndUpdate();
            UpdateState();
        }

        void UpdateState()
        {
            var open = findings.Count(f => !f.Ignored);
            save.Enabled = open == 0;
            status.Text = open == 0 ? "All rows ignored: Save writes them as they are." : open + " row(s) still to fix or ignore.";
        }

        void GoToSelected()
        {
            if (list.SelectedItems.Count != 1 || !(list.SelectedItems[0].Tag is SaveFinding f) || !f.HasPlace) return;
            GoTo = f;
            DialogResult = DialogResult.Abort;
        }
    }
}
