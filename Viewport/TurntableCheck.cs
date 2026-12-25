// ORE - Other Route Editor
// File: Viewport/TurntableCheck.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 05:51 UTC  Created. Turntable consistency check (user, brought forward from P1): reads every .w file of
//                         the route for track pieces (TrackObj), finds the ones whose shape has a rotating or moving
//                         animated part (TurntableEdits.FromShape), and compares them with openrails\turntables.dat
//                         and the track database:
//                           - count on the first line vs the number of table blocks
//                           - entry whose WFile / UiD is not a track piece any more
//                           - TrackShapeIndex not the piece's own, or not in tsection.dat
//                           - Animation not a matrix of the piece's shape, or the shape has no animated part
//                           - X / Z offset more than 5 cm, or diameter / length more than 10 cm, from the shape's values
//                           - animated piece with no entry
//                           - .tdb sections of the piece naming a path the tsection shape doesn't have (Open Rails
//                             stops loading the route on that)
//                         Each finding says what its fix does; fixes go through TurntableEdits (undoable, Ctrl+S).
//   2026-12-17 06:13 UTC  Header line check (Open Rails skips the first line): fix repairs files from the earlier build.
//   2026-12-17 06:41 UTC  Candidates only: tsection shape with 5+ paths or a .tdb node with more than 10 pins at the piece
//                         (user: switch stands were still taken for turntables).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Orts.Formats.Msts;
using ORTS.Common;
using Orts.Simulation;
using MstsWorldFile = Orts.Formats.Msts.WorldFile;

namespace Orts.Viewer3D
{
    public static class TurntableCheck
    {
        /// <summary>A track piece read from a .w file.</summary>
        public sealed class Piece
        {
            public string WFile;
            public int TileX, TileZ;
            public int UiD;
            public uint SectionIdx;
            public string ShapeFile;
            public string ShapePath;
            public float X, Y, Z;
            /// <summary>Values from the shape when it has a rotating / moving part, else null.</summary>
            public TurntableEdits.TableValues FromShape;
            public string ShapeNote;
            public HashSet<string> MatrixNames;
            public WorldLocation Location => new WorldLocation(TileX, TileZ, X, Y, Z);
        }

        public sealed class ScanResult
        {
            public readonly Dictionary<string, Piece> Pieces = new Dictionary<string, Piece>(StringComparer.OrdinalIgnoreCase);
            public int WorldFiles;
            public readonly List<string> Problems = new List<string>();
            public static string Key(string wfile, int uid) => (wfile ?? "") + "|" + uid;
        }

        public enum Severity { Error, Warning, Info }

        public sealed class Finding
        {
            public Severity Severity;
            public string Table;
            public string Problem;
            /// <summary>What the fix does, or null when there is no automatic fix.</summary>
            public string FixText;
            public Func<bool> Fix;
            public WorldLocation? Place;
        }

        /// <summary>Switches have 2 to 4 paths (three-way, double slip); moving tables many more.</summary>
        const int MinTablePaths = 5;
        const int MinTablePins = 10;
        const float OffsetToleranceM = 0.05f;
        const float SizeToleranceM = 0.1f;

        /// <summary>Background thread: read every .w file and the shapes of track pieces that may be moving tables.</summary>
        public static ScanResult Scan(Simulator simulator, Action<string> progress)
        {
            var result = new ScanResult();
            var worldFolder = Path.Combine(simulator.RoutePath, "WORLD");
            if (!Directory.Exists(worldFolder))
            {
                result.Problems.Add("No WORLD folder in the route.");
                return result;
            }
            var files = Directory.GetFiles(worldFolder, "w*.w");
            var shapeCache = new Dictionary<string, (TurntableEdits.TableValues Values, string Note, HashSet<string> Matrices)>(StringComparer.OrdinalIgnoreCase);
            var tsection = simulator.TSectionDat;

            // Track nodes with more than 10 pins (user): a turntable / transfer table, never a switch.
            var manyPins = new HashSet<string>();
            var nodes = simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes != null)
                foreach (var node in nodes)
                    if (node?.UiD != null && node.TrPins != null && node.TrPins.Length > MinTablePins)
                        manyPins.Add(node.UiD.WorldTileX + "|" + node.UiD.WorldTileZ + "|" + node.UiD.WorldId);

            for (var i = 0; i < files.Length; i++)
            {
                if (i % 100 == 0)
                    progress?.Invoke(string.Format(CultureInfo.InvariantCulture, "Turntable check: reading .w files {0} of {1}...", i, files.Length));
                var name = Path.GetFileName(files[i]);
                if (name.Length < 15 || !int.TryParse(name.Substring(1, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var tileX)
                    || !int.TryParse(name.Substring(8, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var tileZ))
                    continue;
                MstsWorldFile world;
                try
                {
                    world = new MstsWorldFile(files[i]);
                }
                catch (Exception error)
                {
                    result.Problems.Add(name + ": " + error.Message);
                    continue;
                }
                result.WorldFiles++;
                foreach (var track in world.Tr_Worldfile.OfType<TrackObj>())
                {
                    var piece = new Piece
                    {
                        WFile = name,
                        TileX = tileX,
                        TileZ = tileZ,
                        UiD = (int)track.UID,
                        SectionIdx = track.SectionIdx,
                        ShapeFile = track.FileName,
                        X = track.Position?.X ?? 0,
                        Y = track.Position?.Y ?? 0,
                        Z = track.Position?.Z ?? 0,
                    };
                    result.Pieces[ScanResult.Key(name, piece.UiD)] = piece;

                    // Moving table candidates (switches never): a tsection shape with many paths, or a track node with
                    // more than 10 pins at this piece. Only those shapes are read (once each).
                    var paths = 0;
                    try { paths = tsection?.TrackShapes?.Get(track.SectionIdx)?.SectionIdxs?.Length ?? 0; } catch (Exception) { }
                    if ((paths < MinTablePaths && !manyPins.Contains(tileX + "|" + tileZ + "|" + piece.UiD)) || string.IsNullOrEmpty(track.FileName))
                        continue;
                    piece.ShapePath = Path.Combine(simulator.BasePath, "Global", "Shapes", track.FileName);
                    if (!shapeCache.TryGetValue(track.FileName + "|" + track.SectionIdx, out var shape))
                    {
                        var values = TurntableEdits.FromShape(piece.ShapePath, track.SectionIdx, out var note);
                        shapeCache[track.FileName + "|" + track.SectionIdx] = shape = (values, note, MatrixNamesOf(piece.ShapePath));
                    }
                    piece.FromShape = shape.Values;
                    piece.ShapeNote = shape.Note;
                    piece.MatrixNames = shape.Matrices;
                }
            }
            progress?.Invoke(string.Format(CultureInfo.InvariantCulture, "Turntable check: {0} .w files read.", result.WorldFiles));
            return result;
        }

        static HashSet<string> MatrixNamesOf(string shapePath)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(shapePath))
                    foreach (var m in new ShapeFile(shapePath, true).shape.matrices)
                        names.Add(m.Name);
            }
            catch (Exception)
            {
                // Unreadable shape: no names, reported by FromShape's note.
            }
            return names;
        }

        /// <summary>UI thread: compare the scan with turntables.dat (as edited) and the track database.</summary>
        public static List<Finding> Check(Simulator simulator, ScanResult scan)
        {
            var findings = new List<Finding>();
            var headerProblem = TurntableEdits.HeaderProblem();
            if (headerProblem != null)
                findings.Add(new Finding
                {
                    Severity = Severity.Error,
                    Table = "turntables.dat",
                    Problem = headerProblem + " (Open Rails then can't read the table count)",
                    FixText = "repair the header line",
                    Fix = TurntableEdits.FixHeader,
                });
            var (count, blocks, fileExists) = TurntableEdits.CountInfo();
            if (fileExists && headerProblem == null && count != blocks)
            {
                findings.Add(new Finding
                {
                    Severity = Severity.Error,
                    Table = "turntables.dat",
                    Problem = count == null ? "no table count after the header line" : string.Format(CultureInfo.InvariantCulture, "the count says {0} table(s), the file has {1}", count, blocks),
                    FixText = "set the count to " + blocks,
                    Fix = TurntableEdits.FixCount,
                });
            }

            var tables = TurntableEdits.All();
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (wfile, uid, v) in tables)
            {
                var key = ScanResult.Key(wfile, uid);
                listed.Add(key);
                var name = (v.Kind == TurntableEdits.TransferKind ? "Transfer table " : "Turntable ") + wfile + " UiD " + uid;
                if (!scan.Pieces.TryGetValue(key, out var piece))
                {
                    var tileExists = File.Exists(Path.Combine(simulator.RoutePath, "WORLD", wfile));
                    findings.Add(new Finding
                    {
                        Severity = Severity.Error,
                        Table = name,
                        Problem = tileExists ? "the .w file has no track piece with this UiD" : "the .w file does not exist",
                        FixText = "remove the entry",
                        Fix = () => TurntableEdits.Set(wfile, uid, null, "remove stale moving table " + uid) == null,
                    });
                    continue;
                }

                // tsection.dat shape
                TrackShape trackShape = null;
                try { trackShape = simulator.TSectionDat?.TrackShapes?.Get((uint)v.TrackShapeIndex); } catch (Exception) { }
                if (trackShape == null)
                    findings.Add(new Finding { Severity = Severity.Error, Table = name, Place = piece.Location,
                        Problem = "TrackShapeIndex " + v.TrackShapeIndex + " is not in tsection.dat",
                        FixText = piece.SectionIdx != v.TrackShapeIndex ? "use the piece's own " + piece.SectionIdx : null,
                        Fix = piece.SectionIdx != v.TrackShapeIndex ? Patch(wfile, uid, piece, x => x.TrackShapeIndex = (int)piece.SectionIdx) : null });
                else if (piece.SectionIdx != v.TrackShapeIndex)
                    findings.Add(new Finding { Severity = Severity.Error, Table = name, Place = piece.Location,
                        Problem = "TrackShapeIndex " + v.TrackShapeIndex + " but the track piece uses " + piece.SectionIdx,
                        FixText = "use " + piece.SectionIdx, Fix = Patch(wfile, uid, piece, x => x.TrackShapeIndex = (int)piece.SectionIdx) });

                // Animation
                var shape = piece.FromShape;
                if (shape == null)
                    findings.Add(new Finding { Severity = Severity.Warning, Table = name, Place = piece.Location,
                        Problem = "the piece's shape " + piece.ShapeFile + " has no rotating or moving part (" + (piece.ShapeNote ?? "not checked: one path only") + "); Open Rails can't move it" });
                else
                {
                    if (piece.MatrixNames != null && !piece.MatrixNames.Contains(v.Animation))
                        findings.Add(new Finding { Severity = Severity.Error, Table = name, Place = piece.Location,
                            Problem = "Animation \"" + v.Animation + "\" is not a part of " + piece.ShapeFile,
                            FixText = "use \"" + shape.Animation + "\"", Fix = Patch(wfile, uid, piece, x => x.Animation = shape.Animation) });
                    if (shape.Kind != v.Kind)
                        findings.Add(new Finding { Severity = Severity.Warning, Table = name, Place = piece.Location,
                            Problem = "listed as " + Kind(v.Kind) + " but the shape's part " + (shape.Kind == TurntableEdits.TransferKind ? "moves sideways" : "rotates") });
                    if (Math.Abs(shape.XOffset - v.XOffset) > OffsetToleranceM || Math.Abs(shape.ZOffset - v.ZOffset) > OffsetToleranceM)
                        findings.Add(new Finding { Severity = Severity.Warning, Table = name, Place = piece.Location,
                            Problem = string.Format(CultureInfo.InvariantCulture, "offset X {0} Z {1}, the shape's pivot is X {2} Z {3}", v.XOffset, v.ZOffset, shape.XOffset, shape.ZOffset),
                            FixText = "use the shape's X / Z", Fix = Patch(wfile, uid, piece, x => { x.XOffset = shape.XOffset; x.ZOffset = shape.ZOffset; }) });
                    if (shape.Size > 0 && Math.Abs(shape.Size - v.Size) > SizeToleranceM)
                        findings.Add(new Finding { Severity = Severity.Warning, Table = name, Place = piece.Location,
                            Problem = string.Format(CultureInfo.InvariantCulture, "{0} {1} m, the shape gives {2} m", v.Kind == TurntableEdits.TransferKind ? "length" : "diameter", v.Size, shape.Size),
                            FixText = "use " + shape.Size.ToString("0.###", CultureInfo.InvariantCulture) + " m", Fix = Patch(wfile, uid, piece, x => x.Size = shape.Size) });
                }

                // Track database: paths the tsection shape doesn't have.
                if (trackShape != null)
                {
                    var paths = trackShape.SectionIdxs?.Length ?? 0;
                    var bad = BadTdbPaths(simulator, piece, paths);
                    if (bad > 0)
                        findings.Add(new Finding { Severity = Severity.Error, Table = name, Place = piece.Location,
                            Problem = bad + " .tdb section(s) at this piece name a path above the " + paths + " of TrackShapeIndex " + v.TrackShapeIndex + " (Open Rails stops loading the route); the .tdb needs rebuilding or the index is wrong" });
                }
            }

            // Animated pieces with no entry.
            foreach (var piece in scan.Pieces.Values.Where(p => p.FromShape != null && !listed.Contains(ScanResult.Key(p.WFile, p.UiD))))
            {
                var shape = piece.FromShape;
                var p = piece;
                findings.Add(new Finding
                {
                    Severity = Severity.Info,
                    Table = p.WFile + " UiD " + p.UiD + " (" + p.ShapeFile + ")",
                    Place = p.Location,
                    Problem = "the shape has a " + (shape.Kind == TurntableEdits.TransferKind ? "moving" : "rotating") + " part \"" + shape.Animation + "\" but turntables.dat has no entry, so it won't move",
                    FixText = "add it as a " + Kind(shape.Kind),
                    Fix = () => TurntableEdits.Set(p.WFile, p.UiD, Copy(shape, (int)p.SectionIdx), "add moving table " + p.UiD) == null,
                });
            }
            return findings.OrderBy(f => f.Severity).ThenBy(f => f.Table, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string Kind(string kind) => kind == TurntableEdits.TransferKind ? "transfer table" : "turntable";

        static TurntableEdits.TableValues Copy(TurntableEdits.TableValues v, int trackShapeIndex) => new TurntableEdits.TableValues
        {
            Kind = v.Kind, Animation = v.Animation, Size = v.Size, XOffset = v.XOffset, YOffset = v.YOffset, ZOffset = v.ZOffset,
            TrackShapeIndex = trackShapeIndex, MaxAngle = v.MaxAngle, VerticalTransfer = v.VerticalTransfer,
        };

        /// <summary>A fix that changes some values of an existing entry (read again when the fix runs).</summary>
        static Func<bool> Patch(string wfile, int uid, Piece piece, Action<TurntableEdits.TableValues> change)
        {
            return () =>
            {
                var current = TurntableEdits.Find(wfile, uid);
                if (current == null)
                    return false;
                change(current);
                return TurntableEdits.Set(wfile, uid, current, "fix moving table " + uid) == null;
            };
        }

        static int BadTdbPaths(Simulator simulator, Piece piece, int paths)
        {
            var nodes = simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null)
                return 0;
            var bad = 0;
            foreach (var node in nodes)
            {
                var sections = node?.TrVectorNode?.TrVectorSections;
                if (sections == null)
                    continue;
                foreach (var section in sections)
                    if (section.WFNameX == piece.TileX && section.WFNameZ == piece.TileZ && section.WorldFileUiD == piece.UiD && section.Flag1 / 2 >= paths)
                        bad++;
            }
            return bad;
        }
    }
}
