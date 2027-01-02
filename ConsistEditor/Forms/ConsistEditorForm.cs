using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using ORE.ConsistEditor.Models;
using ORE.ConsistEditor.Services;

namespace ORE.ConsistEditor.Forms
{
    /// <summary>
    /// WinForms Consist Editor shell matching the reference layout:
    /// Left: Consist list + Rolling stock list | Top right: Individual 3D viewport |
    /// Middle right: Item metadata grid | Summary bar | Bottom: Locked side-elevation consist strip.
    /// </summary>
    public sealed class ConsistEditorForm : Form
    {
        private readonly ConsistEditorService _editorService = new ConsistEditorService();
        private readonly ConsistUndoRedoStack _undoRedo = new ConsistUndoRedoStack();
        private readonly WorkspaceValidator _validator = new WorkspaceValidator();
        private readonly OpenRailsRollingStockAdapter _stockAdapter = new OpenRailsRollingStockAdapter();
        private readonly OpenRailsConsistAdapter _consistAdapter = new OpenRailsConsistAdapter();
        private readonly RecentRootsStore _recentRoots = new RecentRootsStore();
        private static readonly string RecentRootsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ORE - Other Route Editor",
            "ConsistEditor-RecentRoots.json");

        private readonly List<Consist> _allConsists = new List<Consist>();
        private readonly List<RollingStock> _allStock = new List<RollingStock>();
        private OpenRailsReaderOptions _options = new OpenRailsReaderOptions();
        private ShapeViewerLoader _viewerLoader;
        private readonly Dictionary<string, ViewedFile> _viewedFileCache =
            new Dictionary<string, ViewedFile>(StringComparer.OrdinalIgnoreCase);
        private Consist _currentConsist;
        private RollingStock _currentStock;

        private ListBox _conList;
        private TextBox _conSearch;
        private TreeView _stockTree;
        private ContextMenuStrip _treeContextMenu;
        private string _treeContextFilePath;
        private TreeView _activeConsistTree;
        private ComboBox _stockTypeFilter;
        private TextBox _stockSearch;
        private NumericUpDown _addCount;
        private TextBox _conFileName;
        private TextBox _conDisplayName;
        private NumericUpDown _conDurability;
        private Label _lblTotalMass, _lblEngMass, _lblWagMass, _lblLength, _lblUnits;
        private Label _lblEngName, _lblEngFile, _lblEngDir, _lblEngShape;
        private Label _lblEngType, _lblEngBrakes, _lblEngCouplings, _lblEngSize;
        private Label _lblItemMass, _lblEngSpeed, _lblEngForce, _lblEngPower;
        private ShapeView _individualView;
        private ShapeView _consistView;
        private HScrollBar _consistScrollBar;

        // Loading progress overlay
        private Panel _loadingOverlay;
        private Label _loadingLabel;
        private ProgressBar _loadingBar;
        private bool _isLoading;

        // Background viewport loading
        private readonly object _viewerLock = new object();
        private CancellationTokenSource _stockLoadCts;
        private CancellationTokenSource _consistLoadCts;
        private ContextMenuStrip _consistContextMenu;
        private ToolStripMenuItem _ctxMoveForward;
        private ToolStripMenuItem _ctxMoveBackward;
        private int _contextUnitIndex = -1;
        private string _lastRenderedConsistId;
        private readonly List<(int UnitIndex, float StartZ, float EndZ)> _consistUnitSpans =
            new List<(int, float, float)>();


        public ConsistEditorForm(string initialRoot = "")
        {
            Text = BuildInfo.Title("ORE Consist Editor");
            Width = 1360;
            Height = 820;
            MinimumSize = new Size(1024, 640);
            StartPosition = FormStartPosition.CenterScreen;

            BuildUi();

            try { _recentRoots.Load(RecentRootsFile); }
            catch (Exception ex) { ShapeViewerLog.Write("Recent roots not read: " + ex.Message); }

            string recentRoot = _recentRoots.Roots.FirstOrDefault(Directory.Exists);
            string oreRoot = new OreSettings().LastContentFolder;
            string startupRoot = !string.IsNullOrWhiteSpace(initialRoot) ? initialRoot
                               : !string.IsNullOrWhiteSpace(recentRoot) ? recentRoot
                               : oreRoot;

            ShapeViewerLog.Write($"Startup root check: arg='{initialRoot}', recent='{recentRoot}', ore='{oreRoot}', chosen='{startupRoot}'");
            if (!string.IsNullOrWhiteSpace(startupRoot) && Directory.Exists(startupRoot))
                Shown += (s, e) => LoadRoot(startupRoot);
        }

        private void BuildUi()
        {
            var menu = new MenuStrip();
            var fileMenu = new ToolStripMenuItem("&File");
            fileMenu.DropDownItems.Add("Open Content Root...", null, (s, e) => PromptOpenRoot());
            fileMenu.DropDownItems.Add("New Consist", null, (s, e) => CreateNewConsist());
            fileMenu.DropDownItems.Add("Save Consist", null, (s, e) => SaveCurrentConsist());
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add("Exit", null, (s, e) => Close());

            var editMenu = new ToolStripMenuItem("&Edit");
            editMenu.DropDownItems.Add("Undo", null, (s, e) => Undo());
            editMenu.DropDownItems.Add("Redo", null, (s, e) => Redo());

            var conMenu = new ToolStripMenuItem("&Consist");
            conMenu.DropDownItems.Add("Reverse", null, (s, e) => ReverseCurrent());
            conMenu.DropDownItems.Add("Clone", null, (s, e) => CloneCurrent());
            conMenu.DropDownItems.Add("Delete", null, (s, e) => DeleteCurrent());

            var viewMenu = new ToolStripMenuItem("&View");
            var orthoItem = new ToolStripMenuItem("Orthographic (3D Viewer)") { CheckOnClick = true };
            orthoItem.CheckedChanged += (s, e) =>
            {
                if (_individualView == null) return;
                _individualView.Orthographic = orthoItem.Checked;
                _individualView.Invalidate();
            };

            void SetOrthoView(float yaw, float pitch)
            {
                if (_individualView == null) return;
                orthoItem.Checked = true;
                _individualView.Orthographic = true;
                _individualView.LookFrom(yaw, pitch);
            }

            viewMenu.DropDownItems.Add("Re-center (3D Viewer)", null, (s, e) => _individualView?.Fit());
            viewMenu.DropDownItems.Add("3D Perspective (3/4)", null, (s, e) =>
            {
                if (_individualView == null) return;
                orthoItem.Checked = false;
                _individualView.Orthographic = false;
                _individualView.LookFrom(0.6f, 0.3f);
            });
            viewMenu.DropDownItems.Add(orthoItem);
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            viewMenu.DropDownItems.Add("Front", null, (s, e) => SetOrthoView(0f, 0f));
            viewMenu.DropDownItems.Add("Back", null, (s, e) => SetOrthoView(MathHelper.Pi, 0f));
            viewMenu.DropDownItems.Add("Left", null, (s, e) => SetOrthoView(-MathHelper.PiOver2, 0f));
            viewMenu.DropDownItems.Add("Right", null, (s, e) => SetOrthoView(MathHelper.PiOver2, 0f));
            viewMenu.DropDownItems.Add("Top", null, (s, e) => SetOrthoView(0f, MathHelper.PiOver2 - 0.001f));
            viewMenu.DropDownItems.Add("Bottom", null, (s, e) => SetOrthoView(0f, -MathHelper.PiOver2 + 0.001f));

            menu.Items.AddRange(new ToolStripItem[] { fileMenu, editMenu, conMenu, viewMenu });
            MainMenuStrip = menu;

            var outerSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal
            };

            var upperSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical
            };

            var leftTabs = new TabControl { Dock = DockStyle.Fill };

            // Tab 1: Consists
            var tabConsists = new TabPage("Consists");
            var conTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 56, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            _conSearch = new TextBox { Width = 280, PlaceholderText = "Filter consists..." };
            _conSearch.TextChanged += (s, e) => RefreshConsistList();
            conTop.Controls.Add(new Label { Text = "Consists", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
            conTop.Controls.Add(_conSearch);

            _conList = new ListBox { Dock = DockStyle.Fill };
            _conList.SelectedIndexChanged += (s, e) => SelectConsist(_conList.SelectedItem as Consist);
            tabConsists.Controls.Add(_conList);
            tabConsists.Controls.Add(conTop);

            // Tab 2: Rolling Stock
            var tabStock = new TabPage("Rolling Stock");
            var stockTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 108, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            _stockTypeFilter = new ComboBox { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList };
            _stockTypeFilter.Items.AddRange(new object[] { "ALL", "Electric", "Diesel", "Steam", "Carriage", "Freight", "Tender", "EOT" });
            _stockTypeFilter.SelectedIndex = 0;
            _stockTypeFilter.SelectedIndexChanged += (s, e) => RefreshStockList();

            _stockSearch = new TextBox { Width = 280, PlaceholderText = "Search rolling stock..." };
            _stockSearch.TextChanged += (s, e) => RefreshStockList();

            var addBar = new FlowLayoutPanel { Width = 280, Height = 30, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            _addCount = new NumericUpDown { Width = 52, Minimum = 1, Maximum = 100, Value = 1 };
            var btnBeg = new Button { Text = "Beg", Width = 48 };
            var btnCur = new Button { Text = "Cur", Width = 48 };
            var btnEnd = new Button { Text = "End", Width = 48 };
            btnBeg.Click += (s, e) => AddSelectedStock(InsertPosition.Beginning);
            btnCur.Click += (s, e) => AddSelectedStock(InsertPosition.AfterSelected);
            btnEnd.Click += (s, e) => AddSelectedStock(InsertPosition.End);
            addBar.Controls.AddRange(new Control[] { _addCount, btnBeg, btnCur, btnEnd });

            stockTop.Controls.Add(new Label { Text = "Rolling Stock", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
            stockTop.Controls.Add(_stockTypeFilter);
            stockTop.Controls.Add(_stockSearch);
            stockTop.Controls.Add(addBar);

            BuildTreeContextMenu();

            _stockTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true };
            _stockTree.AfterSelect += (s, e) =>
            {
                if (e.Node?.Parent == null && e.Node?.Tag is RollingStock rs)
                    SelectStock(rs);
            };
            _stockTree.NodeMouseDoubleClick += (s, e) =>
            {
                if (e.Node.Parent == null && e.Node.Tag is RollingStock)
                    AddSelectedStock(InsertPosition.End, 1);
            };
            _stockTree.NodeMouseClick += TreeView_NodeMouseClick;
            tabStock.Controls.Add(_stockTree);
            tabStock.Controls.Add(stockTop);

            // Tab 3: Active Consist TreeView
            var tabActive = new TabPage("Active Consist");
            _activeConsistTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true };
            _activeConsistTree.AfterSelect += (s, e) =>
            {
                if (e.Node?.Parent == null && e.Node?.Tag is ConsistUnit unit && unit.RollingStock != null)
                    SelectStock(unit.RollingStock);
            };
            _activeConsistTree.NodeMouseClick += TreeView_NodeMouseClick;
            tabActive.Controls.Add(_activeConsistTree);

            leftTabs.TabPages.Add(tabConsists);
            leftTabs.TabPages.Add(tabStock);
            leftTabs.TabPages.Add(tabActive);
            upperSplit.Panel1.Controls.Add(leftTabs);

            // Right side: Individual viewport (top) + Info grid (middle)
            var rightTable = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            rightTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _individualView = new ShapeView(4)
            {
                Dock = DockStyle.Fill,
                Shade = 0.56f,
                ShowGrid = true
            };

            var infoGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 4, Padding = new Padding(4) };
            for (int c = 0; c < 3; c++) infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));

            _lblEngName = MakeLabel("Name: --");
            _lblEngFile = MakeLabel("File Name: --");
            _lblEngDir = MakeLabel("Dir Name: --");
            _lblEngShape = MakeLabel("Shape: --");
            _lblEngType = MakeLabel("Type: --");
            _lblEngBrakes = MakeLabel("Brakes: --");
            _lblEngCouplings = MakeLabel("Couplings: --");
            _lblEngSize = MakeLabel("Size: --");
            _lblItemMass = MakeLabel("Mass: --");
            _lblEngSpeed = MakeLabel("Max. Speed: --");
            _lblEngForce = MakeLabel("Max. Force: --");
            _lblEngPower = MakeLabel("Max. Power: --");

            infoGrid.Controls.Add(_lblEngName, 0, 0);
            infoGrid.Controls.Add(_lblEngFile, 0, 1);
            infoGrid.Controls.Add(_lblEngDir, 0, 2);
            infoGrid.Controls.Add(_lblEngShape, 0, 3);
            infoGrid.Controls.Add(_lblEngType, 1, 0);
            infoGrid.Controls.Add(_lblEngBrakes, 1, 1);
            infoGrid.Controls.Add(_lblEngCouplings, 1, 2);
            infoGrid.Controls.Add(_lblEngSize, 1, 3);
            infoGrid.Controls.Add(_lblItemMass, 2, 0);
            infoGrid.Controls.Add(_lblEngSpeed, 2, 1);
            infoGrid.Controls.Add(_lblEngForce, 2, 2);
            infoGrid.Controls.Add(_lblEngPower, 2, 3);

            rightTable.Controls.Add(_individualView, 0, 0);
            rightTable.Controls.Add(infoGrid, 0, 1);
            upperSplit.Panel2.Controls.Add(rightTable);
            outerSplit.Panel1.Controls.Add(upperSplit);

            // Bottom area: Summary bar + sequence/UID header bar + side-elevation consist strip
            var summaryBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4), WrapContents = false };
            _conFileName = new TextBox { Width = 150, ReadOnly = true };
            _conDisplayName = new TextBox { Width = 200 };
            _conDisplayName.TextChanged += (s, e) =>
            {
                if (_currentConsist == null) return;
                _currentConsist.DisplayName = _conDisplayName.Text;
                _currentConsist.IsModified = true;
            };
            _conDurability = new NumericUpDown { Width = 60, DecimalPlaces = 2, Increment = 0.05M, Minimum = 0, Maximum = 1, Value = 1 };
            _conDurability.ValueChanged += (s, e) =>
            {
                if (_currentConsist == null) return;
                _currentConsist.Durability = (double)_conDurability.Value;
                _currentConsist.IsModified = true;
            };

            _lblTotalMass = MakeLabel("Total Mass: 0 t");
            _lblEngMass = MakeLabel("Eng Mass: 0 t");
            _lblWagMass = MakeLabel("Wag Mass: 0 t");
            _lblLength = MakeLabel("Length: 0 m");
            _lblUnits = MakeLabel("Units: 0");

            summaryBar.Controls.AddRange(new Control[]
            {
                MakeLabel("File:"), _conFileName,
                MakeLabel("Name:"), _conDisplayName,
                _lblTotalMass, _lblEngMass, _lblWagMass, _lblLength, _lblUnits,
                MakeLabel("Durability:"), _conDurability
            });

            _consistScrollBar = new HScrollBar { Dock = DockStyle.Bottom, Minimum = 0, Maximum = 0, LargeChange = 1 };
            _consistView = new ShapeView(4)
            {
                Dock = DockStyle.Fill,
                Shade = 0.56f,
                ShowGrid = false,
                LockRotation = true,
                Orthographic = true
            };
            _consistScrollBar.ValueChanged += (s, e) => ScrollConsistView();
            BuildConsistContextMenu();
            _consistView.MouseUp += ConsistView_MouseUp;

            outerSplit.Panel2.Controls.Add(_consistView);
            outerSplit.Panel2.Controls.Add(_consistScrollBar);
            outerSplit.Panel2.Controls.Add(summaryBar);

            Controls.Add(outerSplit);
            Controls.Add(menu);

            // Progress overlay
            _loadingLabel = new Label
            {
                Text = "Loading...",
                Dock = DockStyle.Top,
                Height = 28,
                TextAlign = ContentAlignment.MiddleCenter
            };
            _loadingBar = new ProgressBar
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                Style = ProgressBarStyle.Continuous
            };
            _loadingOverlay = new Panel
            {
                Width = 420,
                Height = 82,
                Padding = new Padding(16, 12, 16, 12),
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            _loadingOverlay.Controls.Add(_loadingLabel);
            _loadingOverlay.Controls.Add(_loadingBar);
            Controls.Add(_loadingOverlay);
            _loadingOverlay.BringToFront();

            Resize += (s, e) => CenterLoadingOverlay();

            Load += (s, e) =>
            {
                SetSplit(outerSplit, 520, 200, 130);
                SetSplit(upperSplit, 320, 240, 240);
            };
        }

        private static Label MakeLabel(string text) =>
            new Label { Text = text, AutoSize = true, Margin = new Padding(6, 6, 6, 2) };

        private static void SetSplit(SplitContainer split, int desired, int min1, int min2)
        {
            int available = split.Orientation == Orientation.Horizontal ? split.Height : split.Width;
            if (available <= min1 + min2) return;
            split.Panel1MinSize = min1;
            split.Panel2MinSize = min2;
            split.SplitterDistance = Math.Clamp(desired, min1, available - min2);
        }

        private void PromptOpenRoot()
        {
            using var dlg = new FolderBrowserDialog { Description = "Select MSTS / Open Rails folder containing TRAINS" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                LoadRoot(dlg.SelectedPath);
        }

        private void CenterLoadingOverlay()
        {
            if (_loadingOverlay == null) return;
            _loadingOverlay.Left = (ClientSize.Width - _loadingOverlay.Width) / 2;
            _loadingOverlay.Top = (ClientSize.Height - _loadingOverlay.Height) / 2;
        }

        public void LoadRoot(string rootPath) => _ = LoadRootAsync(rootPath);

        private async Task LoadRootAsync(string rootPath)
        {
            if (_isLoading) return;

            WorkspaceValidationResult result = _validator.ValidateRoot(rootPath);
            if (!result.IsValid)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, result.Diagnostics), "Invalid Content Root", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _isLoading = true;
            _options = new OpenRailsReaderOptions { RootPath = rootPath };
            _viewedFileCache.Clear();
            _viewerLoader = new ShapeViewerLoader(Enumerable.Empty<ViewedShape>(), CancellationToken.None)
            {
                ContentPath = rootPath
            };
            Text = $"{BuildInfo.Title("ORE Consist Editor")}   [ {rootPath} ]";
            try
            {
                _recentRoots.Add(rootPath);
                _recentRoots.Save(RecentRootsFile);
            }
            catch
            {
                // Ignore persistence errors so loading can proceed.
            }

            CenterLoadingOverlay();
            _loadingLabel.Text = "Finding rolling stock and consists...";
            _loadingBar.Value = 0;
            _loadingBar.Maximum = 100;
            _loadingOverlay.Visible = true;
            _loadingOverlay.BringToFront();
            UseWaitCursor = true;

            var progress = new Progress<(string Text, int Done, int Total)>(p =>
            {
                _loadingLabel.Text = p.Text;
                _loadingBar.Maximum = Math.Max(1, p.Total);
                _loadingBar.Value = Math.Clamp(p.Done, 0, _loadingBar.Maximum);
            });

            try
            {
                var (stockList, consistList) = await Task.Run(() => ScanWorkspace(_options, progress));

                _allStock.Clear();
                _allStock.AddRange(stockList);
                _allConsists.Clear();
                _allConsists.AddRange(consistList);

                _loadingLabel.Text = "Updating lists...";
                RefreshStockList();
                RefreshConsistList();
            }
            finally
            {
                _loadingOverlay.Visible = false;
                UseWaitCursor = false;
                _isLoading = false;
            }
        }

        private (List<RollingStock> Stock, List<Consist> Consists) ScanWorkspace(
            OpenRailsReaderOptions options,
            IProgress<(string Text, int Done, int Total)> progress)
        {
            var stockFiles = new List<(string Path, string Category)>();
            string[] stockExts = { ".eng", ".wag", ".eot" };

            void Collect(string rootDir, string category)
            {
                if (!Directory.Exists(rootDir)) return;
                foreach (string subDir in Directory.EnumerateDirectories(rootDir))
                {
                    foreach (string file in Directory.EnumerateFiles(subDir))
                    {
                        if (stockExts.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                            stockFiles.Add((file, category));
                    }
                }
            }

            Collect(options.TrainsetPath, "trainset");
            Collect(options.EotPath, "orts_eot");

            var consistFiles = Directory.Exists(options.ConsistsPath)
                ? Directory.EnumerateFiles(options.ConsistsPath, "*.con", SearchOption.TopDirectoryOnly).ToList()
                : new List<string>();

            int total = stockFiles.Count + consistFiles.Count;
            int done = 0;

            var loadedStock = new List<RollingStock>(stockFiles.Count);
            foreach (var (file, category) in stockFiles)
            {
                try
                {
                    RollingStock stock = _stockAdapter.LoadFromFile(file, category, options);
                    if (stock != null) loadedStock.Add(stock);
                }
                catch
                {
                    // Skip unreadable files without halting the scan.
                }

                done++;
                if (done % 25 == 0 || done == total)
                    progress.Report(($"Loading rolling stock ({done:N0} / {total:N0})...", done, total));
            }

            var loadedConsists = new List<Consist>(consistFiles.Count);
            foreach (string file in consistFiles)
            {
                try
                {
                    loadedConsists.Add(_consistAdapter.LoadFromFile(file));
                }
                catch
                {
                    // Skip unreadable files without halting the scan.
                }

                done++;
                if (done % 25 == 0 || done == total)
                    progress.Report(($"Loading consists ({done:N0} / {total:N0})...", done, total));
            }

            var stockByPath = loadedStock
                .GroupBy(s => s.NormalizedPath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (Consist consist in loadedConsists)
            {
                foreach (ConsistUnit unit in consist.Units)
                {
                    string key = OpenRailsRollingStockAdapter.ResolveRollingStockPath(options, unit)
                        .Replace('\\', '/')
                        .ToLowerInvariant();
                    if (stockByPath.TryGetValue(key, out RollingStock match))
                    {
                        unit.RollingStock = match;
                        unit.RollingStockId = match.Id;
                    }
                }
                _editorService.Recalculate(consist);
            }

            return (loadedStock, loadedConsists);
        }

        private void RefreshConsistList()
        {
            string search = _conSearch.Text ?? string.Empty;
            IEnumerable<Consist> query = _allConsists;
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(c =>
                    (c.DisplayName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (c.ConName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (c.FileName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            _conList.BeginUpdate();
            _conList.Items.Clear();
            foreach (Consist c in query.OrderBy(c => c.ShowName, StringComparer.OrdinalIgnoreCase))
                _conList.Items.Add(c);
            _conList.EndUpdate();
        }

        private void RefreshStockList()
        {
            string typeText = _stockTypeFilter.SelectedItem?.ToString() ?? "ALL";
            string search = _stockSearch.Text ?? string.Empty;

            IEnumerable<RollingStock> query = _allStock;
            if (typeText != "ALL")
                query = query.Where(s => s.Category.ToString().StartsWith(typeText, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(s =>
                    (s.DisplayName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (s.EngName ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            _stockTree.BeginUpdate();
            _stockTree.Nodes.Clear();
            foreach (RollingStock s in query.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                var node = new TreeNode(s.DisplayName)
                {
                    Tag = s,
                    ToolTipText = Path.Combine(s.DirectoryPath, s.FileName)
                };
                PopulateStockDetailNodes(node, s);
                _stockTree.Nodes.Add(node);
            }
            _stockTree.EndUpdate();
        }

        private void SelectConsist(Consist consist)
        {
            _currentConsist = consist;
            _undoRedo.Clear();
            UpdateConsistSummary();
        }

        private void SelectStock(RollingStock stock)
        {
            _currentStock = stock;
            if (stock == null)
            {
                ShowStockInViewport(null);
                return;
            }

            _lblEngName.Text = $"Name: {stock.DisplayName}";
            _lblEngFile.Text = $"File Name: {stock.FileName}";
            _lblEngDir.Text = $"Dir Name: {stock.RelativeFolder}";
            _lblEngShape.Text = $"Shape: {stock.ShapeName}";
            _lblEngType.Text = $"Type: {stock.Category}";
            _lblEngBrakes.Text = $"Brakes: {stock.BrakeSystemType}";
            _lblEngCouplings.Text = $"Couplings: {string.Join(", ", stock.Couplings.Select(c => c.Type))}";
            _lblEngSize.Text = $"Size: {stock.SizeX:F2} x {stock.SizeY:F2} x {stock.SizeZ:F2} m";
            _lblItemMass.Text = $"Mass: {stock.MassTonnes:F1} t";
            _lblEngSpeed.Text = stock.IsEngine ? $"Max. Speed: {stock.MaxSpeedKmh:F0} km/h" : "Max. Speed: --";
            _lblEngForce.Text = stock.IsEngine ? $"Max. Force: {stock.MaxForceNewtons / 1000.0:F1} kN" : "Max. Force: --";
            _lblEngPower.Text = stock.IsEngine ? $"Max. Power: {stock.MaxPowerKw:F0} kW" : "Max. Power: --";

            ShowStockInViewport(stock);
        }

        private async void ShowStockInViewport(RollingStock stock)
        {
            _stockLoadCts?.Cancel();
            if (_viewerLoader == null || _individualView == null) return;
            if (stock == null)
            {
                _individualView.Show(new List<ShownFile>(), fit: true);
                return;
            }

            string fullPath = Path.Combine(stock.DirectoryPath, stock.FileName);
            if (!File.Exists(fullPath)) return;

            var cts = _stockLoadCts = new CancellationTokenSource();
            var token = cts.Token;

            try
            {
                ViewedFile viewed = await Task.Run(() =>
                {
                    if (token.IsCancellationRequested) return null;
                    lock (_viewerLock)
                    {
                        return _viewerLoader.Load(fullPath);
                    }
                }, token);

                if (token.IsCancellationRequested || viewed == null || viewed.Pieces.Count == 0) return;
                _viewedFileCache[fullPath] = viewed;
                _individualView.Show(new List<ShownFile> { new ShownFile { File = viewed } }, fit: true);
                RefreshStockTreeNode(stock);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Stock viewport load failed: " + ex.Message);
            }
        }

        private async void ShowConsistInViewport()
        {
            _consistLoadCts?.Cancel();
            if (_viewerLoader == null || _consistView == null) return;

            if (_currentConsist == null || _currentConsist.Units.Count == 0)
            {
                _lastRenderedConsistId = null;
                _consistUnitSpans.Clear();
                _consistView.SetLabels(null);
                _consistView.Show(new List<ShownFile>(), fit: true);
                return;
            }

            var consist = _currentConsist;
            var options = _options;
            var cts = _consistLoadCts = new CancellationTokenSource();
            var token = cts.Token;

            try
            {
                var (combined, layout, spans, totalLength) = await Task.Run(() =>
                {
                    var result = new ViewedFile
                    {
                        File = Path.Combine(consist.DirectoryPath ?? string.Empty, consist.FileName ?? string.Empty),
                        Name = consist.ShowName
                    };

                    var labels = new List<ViewLabel>();
                    var unitSpans = new List<(int UnitIndex, float StartZ, float EndZ)>();
                    float at = 0f;
                    int seq = 1;

                    for (int unitIdx = 0; unitIdx < consist.Units.Count; unitIdx++)
                    {
                        ConsistUnit unit = consist.Units[unitIdx];
                        token.ThrowIfCancellationRequested();
                        string fullPath = OpenRailsRollingStockAdapter.ResolveRollingStockPath(options, unit);
                        if (!File.Exists(fullPath)) continue;

                        ViewedFile car;
                        lock (_viewerLock)
                        {
                            car = _viewerLoader.Load(fullPath);
                        }
                        if (car.Pieces.Count == 0) continue;
                        lock (_viewedFileCache) { _viewedFileCache[fullPath] = car; }

                        float carLen = car.Length;
                        if (carLen <= 0f)
                        {
                            var box = car.Box(0);
                            carLen = Math.Max(1f, box.Max.Z - box.Min.Z);
                        }

                        var place = (unit.IsFlipped ? Matrix.CreateRotationY(MathHelper.Pi) : Matrix.Identity)
                                  * Matrix.CreateTranslation(0f, 0f, at + carLen / 2f);

                        foreach (ViewedPiece piece in car.Pieces)
                        {
                            result.Pieces.Add(new ViewedPiece
                            {
                                Shape = piece.Shape,
                                World = piece.World * place,
                                TextureFolders = piece.TextureFolders
                            });
                        }

                        unitSpans.Add((unitIdx, at, at + carLen));
                        float topY = Math.Max(4.2f, car.Box(0).Max.Y);
                        labels.Add(new ViewLabel
                        {
                            Position = new Vector3(0f, topY + 0.6f, at + carLen / 2f),
                            Text = $"{seq++} · UID {unit.Uid}"
                        });
                        at += carLen;
                        result.Cars++;
                    }

                    // Center the whole consist and labels around Z = 0.
                    float halfLen = at / 2f;
                    foreach (ViewedPiece piece in result.Pieces)
                        piece.World *= Matrix.CreateTranslation(0f, 0f, -halfLen);
                    foreach (ViewLabel lbl in labels)
                        lbl.Position.Z -= halfLen;
                    for (int i = 0; i < unitSpans.Count; i++)
                        unitSpans[i] = (unitSpans[i].UnitIndex, unitSpans[i].StartZ - halfLen, unitSpans[i].EndZ - halfLen);

                    result.Length = at;
                    return (result, labels, unitSpans, at);
                }, token);

                if (token.IsCancellationRequested) return;

                bool isSameConsist = string.Equals(_lastRenderedConsistId, consist.Id, StringComparison.Ordinal);
                var savedCamera = isSameConsist ? _consistView.CaptureCamera() : default;

                _consistUnitSpans.Clear();
                _consistUnitSpans.AddRange(spans);
                _consistView.SetLabels(layout);
                _consistView.Show(new List<ShownFile> { new ShownFile { File = combined } }, fit: false);

                if (isSameConsist)
                {
                    _consistView.RestoreCamera(savedCamera);
                }
                else
                {
                    float frontCenterZ = spans.Count > 0
                        ? (spans[0].StartZ + spans[0].EndZ) / 2f
                        : -totalLength / 2f;
                    const float hundredFeetMeters = 12f;
                    _consistView.LookAt(-MathHelper.PiOver2, 0f, new Vector3(0f, 2.2f, frontCenterZ), hundredFeetMeters);
                    _lastRenderedConsistId = consist.Id;
                }
                RefreshActiveConsistTree();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Consist viewport load failed: " + ex.Message);
            }
        }

        private void BuildConsistContextMenu()
        {
            _consistContextMenu = new ContextMenuStrip();
            var flipItem = new ToolStripMenuItem("Flip", null, (s, e) => ContextFlipUnit());
            _ctxMoveForward = new ToolStripMenuItem("Move Forward", null, (s, e) => ContextMoveUnit(-1));
            _ctxMoveBackward = new ToolStripMenuItem("Move Backward", null, (s, e) => ContextMoveUnit(1));
            var deleteItem = new ToolStripMenuItem("Delete", null, (s, e) => ContextDeleteUnit());

            _consistContextMenu.Items.AddRange(new ToolStripItem[]
            {
                flipItem,
                _ctxMoveForward,
                _ctxMoveBackward,
                new ToolStripSeparator(),
                deleteItem
            });
        }

        private void ConsistView_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            if (_currentConsist == null || _consistUnitSpans.Count == 0) return;

            float? worldZ = _consistView.WorldZAt(e.Location);
            if (worldZ == null) return;

            int hitIndex = -1;
            foreach (var span in _consistUnitSpans)
            {
                if (worldZ.Value >= span.StartZ && worldZ.Value <= span.EndZ)
                {
                    hitIndex = span.UnitIndex;
                    break;
                }
            }
            if (hitIndex < 0 || hitIndex >= _currentConsist.Units.Count) return;

            _contextUnitIndex = hitIndex;
            _ctxMoveForward.Enabled = hitIndex > 0;
            _ctxMoveBackward.Enabled = hitIndex < _currentConsist.Units.Count - 1;
            _consistContextMenu.Show(_consistView, e.Location);
        }

        private void ContextFlipUnit()
        {
            if (_currentConsist == null || _contextUnitIndex < 0 || _contextUnitIndex >= _currentConsist.Units.Count) return;
            _undoRedo.Record(_currentConsist);
            _editorService.FlipUnit(_currentConsist, _contextUnitIndex);
            UpdateConsistSummary();
        }

        private void ContextMoveUnit(int delta)
        {
            if (_currentConsist == null || _contextUnitIndex < 0) return;
            int target = _contextUnitIndex + delta;
            if (target < 0 || target >= _currentConsist.Units.Count) return;
            _undoRedo.Record(_currentConsist);
            _editorService.MoveUnit(_currentConsist, _contextUnitIndex, target);
            UpdateConsistSummary();
        }

        private void ContextDeleteUnit()
        {
            if (_currentConsist == null || _contextUnitIndex < 0 || _contextUnitIndex >= _currentConsist.Units.Count) return;
            _undoRedo.Record(_currentConsist);
            _editorService.RemoveUnit(_currentConsist, _contextUnitIndex);
            UpdateConsistSummary();
        }

        private void ScrollConsistView()
        {
            if (_consistView == null || _currentConsist == null || _currentConsist.Units.Count == 0) return;
            float halfLen = (float)_currentConsist.Metrics.TotalLengthMeters / 2f;
            if (halfLen <= 0f) return;

            int max = Math.Max(1, _consistScrollBar.Maximum);
            float t = (float)_consistScrollBar.Value / max;
            _consistView.FocusAlongZ(-halfLen + t * (halfLen * 2f));
        }

        private void AddSelectedStock(InsertPosition pos, int? explicitCount = null)
        {
            if (_currentConsist == null || _currentStock == null) return;
            _undoRedo.Record(_currentConsist);
            int count = explicitCount ?? (int)_addCount.Value;
            _editorService.AddUnits(_currentConsist, _currentStock, pos, null, count);
            UpdateConsistSummary();
        }

        private void CreateNewConsist()
        {
            var con = new Consist
            {
                ConName = "new",
                DirectoryPath = _options.ConsistsPath,
                FileName = "new.con",
                IsNew = true
            };
            _allConsists.Add(con);
            RefreshConsistList();
            SelectConsist(con);
        }

        private void CloneCurrent()
        {
            if (_currentConsist == null) return;
            var clone = new Consist
            {
                ConName = _currentConsist.ConName + "_copy",
                DisplayName = _currentConsist.DisplayName,
                DirectoryPath = _currentConsist.DirectoryPath,
                IsNew = true
            };
            clone.FileName = clone.ConName + ".con";
            clone.Units.AddRange(_currentConsist.Units.Select(u => u.DeepCopy()));
            _editorService.Recalculate(clone);
            _allConsists.Add(clone);
            RefreshConsistList();
            SelectConsist(clone);
        }

        private void DeleteCurrent()
        {
            if (_currentConsist == null) return;
            _allConsists.Remove(_currentConsist);
            _currentConsist = null;
            RefreshConsistList();
            UpdateConsistSummary();
        }

        private void ReverseCurrent()
        {
            if (_currentConsist == null) return;
            _undoRedo.Record(_currentConsist);
            _editorService.ReverseConsist(_currentConsist);
            UpdateConsistSummary();
        }

        private void Undo()
        {
            if (_currentConsist != null && _undoRedo.Undo(_currentConsist))
            {
                _editorService.Recalculate(_currentConsist);
                UpdateConsistSummary();
            }
        }

        private void Redo()
        {
            if (_currentConsist != null && _undoRedo.Redo(_currentConsist))
            {
                _editorService.Recalculate(_currentConsist);
                UpdateConsistSummary();
            }
        }

        private async void SaveCurrentConsist()
        {
            if (_currentConsist == null) return;
            string target = Path.Combine(_currentConsist.DirectoryPath, string.IsNullOrEmpty(_currentConsist.FileName) ? _currentConsist.ConName + ".con" : _currentConsist.FileName);
            await ConsistWriter.WriteAtomicAsync(_currentConsist, target);
            _currentConsist.IsNew = false;
            _currentConsist.IsModified = false;
        }

        private void RefreshActiveConsistTree()
        {
            if (_activeConsistTree == null) return;
            _activeConsistTree.BeginUpdate();
            _activeConsistTree.Nodes.Clear();

            if (_currentConsist != null)
            {
                for (int i = 0; i < _currentConsist.Units.Count; i++)
                {
                    ConsistUnit unit = _currentConsist.Units[i];
                    string name = (unit.RollingStock != null && !string.IsNullOrWhiteSpace(unit.RollingStock.DisplayName))
                        ? unit.RollingStock.DisplayName
                        : unit.EntityName;
                    string prefix = (unit.IsBroken ? "[BROKEN] " : string.Empty) + (unit.IsFlipped ? "[F] " : string.Empty);

                    var root = new TreeNode($"{i + 1} · UID {unit.Uid}: {prefix}{name}") { Tag = unit };
                    root.Nodes.Add($"Kind: {unit.Kind}");
                    root.Nodes.Add($"Folder: {unit.RelativeFolder}");
                    root.Nodes.Add($"Entity: {unit.EntityName}");
                    root.Nodes.Add($"Flipped: {(unit.IsFlipped ? "Yes" : "No")}");

                    if (unit.RollingStock != null)
                    {
                        var rs = unit.RollingStock;
                        root.Nodes.Add($"Category: {rs.Category}");
                        root.Nodes.Add($"Mass: {rs.MassTonnes:F1} t");
                        root.Nodes.Add($"Length: {rs.FullLengthMeters:F2} m");
                        if (!string.IsNullOrWhiteSpace(rs.ShapeName))
                            root.Nodes.Add($"Shape: {rs.ShapeName}");
                        if (rs.Couplings.Count > 0)
                            root.Nodes.Add($"Couplings: {string.Join(", ", rs.Couplings.Select(c => c.Type))}");

                        PopulateStockDetailNodes(root, rs);
                    }
                    else
                    {
                        root.Nodes.Add("Status: Missing / Not Loaded");
                    }

                    _activeConsistTree.Nodes.Add(root);
                }
            }

            _activeConsistTree.EndUpdate();
        }

        private void BuildTreeContextMenu()
        {
            _treeContextMenu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Open in ORE-ShapeViewer", null, (s, e) => OpenInShapeViewer(_treeContextFilePath));
            _treeContextMenu.Items.Add(openItem);
        }

        private void TreeView_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (e.Button != MouseButtons.Right || e.Node == null) return;
            if (sender is TreeView tv) tv.SelectedNode = e.Node;

            string filePath = GetOpenableFilePath(e.Node);
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;

            _treeContextFilePath = filePath;
            _treeContextMenu.Show(Cursor.Position);
        }

        private static string GetOpenableFilePath(TreeNode node)
        {
            if (node == null) return null;
            if (node.Tag is RollingStock rs)
                return Path.Combine(rs.DirectoryPath, rs.FileName);
            if (node.Tag is ConsistUnit unit && unit.RollingStock != null)
                return Path.Combine(unit.RollingStock.DirectoryPath, unit.RollingStock.FileName);
            if (node.Tag is string path && ShapeViewerLoader.CanShow(path))
                return path;
            return null;
        }

        private void OpenInShapeViewer(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;

            string exePath = Path.Combine(ProgramFolders.Root, ShapeViewerProgram.ProgramName);
            var info = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                WorkingDirectory = ProgramFolders.Root
            };
            if (!string.IsNullOrEmpty(_options.RootPath))
            {
                info.ArgumentList.Add("--content");
                info.ArgumentList.Add(_options.RootPath);
            }
            info.ArgumentList.Add(filePath);

            try { using (Process.Start(info)) { } }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not start {ShapeViewerProgram.ProgramName}:\n\n{ex.Message}",
                    "ORE Consist Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshStockTreeNode(RollingStock stock)
        {
            if (_stockTree == null || stock == null) return;
            foreach (TreeNode node in _stockTree.Nodes)
            {
                if (!ReferenceEquals(node.Tag, stock)) continue;
                if (node.Nodes.Cast<TreeNode>().Any(n => n.Text == "Shapes")) break;
                bool wasExpanded = node.IsExpanded;
                _stockTree.BeginUpdate();
                node.Nodes.Clear();
                PopulateStockDetailNodes(node, stock);
                if (wasExpanded) node.Expand();
                _stockTree.EndUpdate();
                break;
            }
        }

        private void PopulateStockDetailNodes(TreeNode parent, RollingStock rs)
        {
            if (rs == null) return;

            // Includes (SourceFiles[0] is the primary .eng/.wag/.eot; rest are included files)
            if (rs.SourceFiles.Count > 1)
            {
                var incNode = new TreeNode($"Includes ({rs.SourceFiles.Count - 1})");
                for (int sIdx = 1; sIdx < rs.SourceFiles.Count; sIdx++)
                {
                    string incPath = rs.SourceFiles[sIdx];
                    string display = File.Exists(incPath)
                        ? Path.GetFileName(incPath)
                        : "[MISSING] " + Path.GetFileName(incPath);
                    incNode.Nodes.Add(new TreeNode(display) { ToolTipText = incPath });
                }
                parent.Nodes.Add(incNode);
            }

            // Shapes: Named Parts hierarchy + Textures (populated once the shape is loaded in a viewport)
            string stockPath = Path.Combine(rs.DirectoryPath, rs.FileName);
            ViewedFile viewed = null;
            lock (_viewedFileCache) { _viewedFileCache.TryGetValue(stockPath, out viewed); }
            if (viewed == null || viewed.Pieces.Count == 0) return;

            var shapesNode = new TreeNode("Shapes");
            var seenShapes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ViewedPiece piece in viewed.Pieces)
            {
                if (piece.Shape == null || !seenShapes.Add(piece.Shape.File)) continue;
                var shapeNode = new TreeNode(Path.GetFileName(piece.Shape.File))
                {
                    Tag = piece.Shape.File,
                    ToolTipText = piece.Shape.File
                };

                var partsNode = new TreeNode($"Named Parts ({piece.Shape.Nodes.Length})");
                AddPartHierarchyNodes(partsNode, piece.Shape.Nodes);
                shapeNode.Nodes.Add(partsNode);

                var texNode = new TreeNode($"Textures ({piece.Shape.Textures.Count})");
                foreach (string texName in piece.Shape.Textures)
                {
                    string resolved = ShapeViewerLoader.TextureFile(piece.TextureFolders, texName, "");
                    string label = string.IsNullOrEmpty(resolved) ? $"[MISSING] {texName}" : texName;
                    texNode.Nodes.Add(new TreeNode(label) { ToolTipText = resolved ?? "Missing texture" });
                }
                shapeNode.Nodes.Add(texNode);

                shapesNode.Nodes.Add(shapeNode);
            }
            parent.Nodes.Add(shapesNode);
        }

        private static void AddPartHierarchyNodes(TreeNode parentNode, (string Name, int Parent)[] nodes)
        {
            if (nodes == null || nodes.Length == 0) return;
            var treeNodes = new TreeNode[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                string label = string.IsNullOrWhiteSpace(nodes[i].Name) ? $"Node {i}" : nodes[i].Name;
                treeNodes[i] = new TreeNode(label);
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                int p = nodes[i].Parent;
                if (p >= 0 && p < nodes.Length && p != i)
                    treeNodes[p].Nodes.Add(treeNodes[i]);
                else
                    parentNode.Nodes.Add(treeNodes[i]);
            }
        }

        private void UpdateConsistSummary()
        {
            if (_currentConsist == null)
            {
                _conFileName.Text = string.Empty;
                _conDisplayName.Text = string.Empty;
                _conFileName.ReadOnly = true;
                _lblTotalMass.Text = "Total Mass: 0 t";
                _lblEngMass.Text = "Eng Mass: 0 t";
                _lblWagMass.Text = "Wag Mass: 0 t";
                _lblLength.Text = "Length: 0 m";
                _lblUnits.Text = "Units: 0";
                _consistScrollBar.Maximum = 0;
                RefreshActiveConsistTree();
                ShowConsistInViewport();
                return;
            }

            _conFileName.ReadOnly = !_currentConsist.IsNew;
            _conFileName.Text = _currentConsist.ConName;
            _conDisplayName.Text = _currentConsist.DisplayName;
            _conDurability.Value = (decimal)Math.Clamp(_currentConsist.Durability, 0.0, 1.0);
            _lblTotalMass.Text = $"Total Mass: {_currentConsist.Metrics.TotalMassTonnes:F1} t";
            _lblEngMass.Text = $"Eng Mass: {_currentConsist.Metrics.EngineMassTonnes:F1} t";
            _lblWagMass.Text = $"Wag Mass: {_currentConsist.Metrics.WagonMassTonnes:F1} t";
            _lblLength.Text = $"Length: {_currentConsist.Metrics.TotalLengthMeters:F1} m";
            _lblUnits.Text = $"Units: {_currentConsist.Metrics.UnitCount}";
            _consistScrollBar.Maximum = Math.Max(0, _currentConsist.Units.Count - 1);
            RefreshActiveConsistTree();
            ShowConsistInViewport();
        }
    }
}