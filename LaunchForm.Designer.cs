// ORE - Other Route Editor
// File: LaunchForm.Designer.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 03:09 UTC  Created. The launcher's controls and layout, moved here from LaunchForm.BuildLayout() so the
//                         form can be rearranged in Visual Studio's Windows Forms designer (user). Same controls, sizes,
//                         margins and events as before. Edit this file with the designer; code that fills or reads
//                         the controls stays in LaunchForm.cs.
//   2026-12-17 03:24 UTC  Open Route button moved into the selections section (column 2, new last row, full column
//                         width); "Required folders and files" list removed, the selections now span both left rows
//                         (user). The folder check and the offer to create missing folders still run (LaunchForm.cs).
//   2026-12-17 03:32 UTC  Open Route is a normal-height button stretched left to right across the drop-downs' width
//                         (anchored top/left/right, spans columns 2-3); an empty last row takes the spare height (user).
//   2026-12-17 03:33 UTC  Form can shrink: minimum size 700 x 420 (was 820 x 600), opens at 924 x 400 client; Details
//                         scrolls (user). Selections column 60 %, Details 40 % (was 55 / 45).
//   2026-12-17 05:02 UTC  Location row removed: its stations, platforms and sidings are now in the Starting at list (user).

//   2026-12-20 15:05 UTC  User: ORE logo (transparent icon) 150x150 in the lower left corner (LogoBox, SelectionsPanel last row);
//                         form a little taller (ClientSize 924x450, MinimumSize 700x490). Image loaded in LaunchForm.cs.
//   2026-12-28 06:36  User: Shape viewer button beside Settings.
namespace ORE
{
    partial class LaunchForm
    {
        /// <summary>Required designer variable.</summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>Clean up any resources being used.</summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.RootPanel = new System.Windows.Forms.TableLayoutPanel();
            this.SelectionsPanel = new System.Windows.Forms.TableLayoutPanel();
            this.ContentFolderLabel = new System.Windows.Forms.Label();
            this.FolderTextBox = new System.Windows.Forms.TextBox();
            this.BrowseButton = new System.Windows.Forms.Button();
            this.FolderLabel = new System.Windows.Forms.Label();
            this.FolderCombo = new System.Windows.Forms.ComboBox();
            this.RouteLabel = new System.Windows.Forms.Label();
            this.RouteCombo = new System.Windows.Forms.ComboBox();
            this.StartAtLabel = new System.Windows.Forms.Label();
            this.StartAtCombo = new System.Windows.Forms.ComboBox();
            this.MarkerLabel = new System.Windows.Forms.Label();
            this.MarkerCombo = new System.Windows.Forms.ComboBox();
            this.TimeLabel = new System.Windows.Forms.Label();
            this.EnvironmentPanel = new System.Windows.Forms.FlowLayoutPanel();
            this.TimeCombo = new System.Windows.Forms.ComboBox();
            this.SeasonLabel = new System.Windows.Forms.Label();
            this.SeasonCombo = new System.Windows.Forms.ComboBox();
            this.WeatherLabel = new System.Windows.Forms.Label();
            this.WeatherCombo = new System.Windows.Forms.ComboBox();
            this.DetailsGroup = new System.Windows.Forms.GroupBox();
            this.DetailsBox = new System.Windows.Forms.TextBox();
            this.StatusLabel = new System.Windows.Forms.Label();
            this.LogoBox = new System.Windows.Forms.PictureBox();
            this.ButtonsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this.SettingsButton = new System.Windows.Forms.Button();
            this.ShapeViewerButton = new System.Windows.Forms.Button();
            this.OpenButton = new System.Windows.Forms.Button();
            this.NewRouteButton = new System.Windows.Forms.Button();
            this.ReadOnlyBox = new System.Windows.Forms.CheckBox();
            this.ExitButton = new System.Windows.Forms.Button();
            this.RootPanel.SuspendLayout();
            this.SelectionsPanel.SuspendLayout();
            this.EnvironmentPanel.SuspendLayout();
            this.DetailsGroup.SuspendLayout();
            this.ButtonsPanel.SuspendLayout();
            this.SuspendLayout();
            //
            // RootPanel
            //
            this.RootPanel.ColumnCount = 2;
            this.RootPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 60F));
            this.RootPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 40F));
            this.RootPanel.Controls.Add(this.SelectionsPanel, 0, 0);
            this.RootPanel.Controls.Add(this.DetailsGroup, 1, 0);
            this.RootPanel.Controls.Add(this.StatusLabel, 0, 2);
            this.RootPanel.Controls.Add(this.ButtonsPanel, 1, 2);
            this.RootPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.RootPanel.Location = new System.Drawing.Point(0, 0);
            this.RootPanel.Name = "RootPanel";
            this.RootPanel.Padding = new System.Windows.Forms.Padding(12);
            this.RootPanel.RowCount = 3;
            this.RootPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.RootPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.RootPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.RootPanel.Size = new System.Drawing.Size(924, 450);
            this.RootPanel.TabIndex = 0;
            this.RootPanel.SetRowSpan(this.DetailsGroup, 2);
            this.RootPanel.SetRowSpan(this.SelectionsPanel, 2);
            //
            // SelectionsPanel
            //
            this.SelectionsPanel.AutoSize = true;
            this.SelectionsPanel.ColumnCount = 3;
            this.SelectionsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.SelectionsPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.Controls.Add(this.ContentFolderLabel, 0, 0);
            this.SelectionsPanel.Controls.Add(this.FolderTextBox, 1, 0);
            this.SelectionsPanel.Controls.Add(this.BrowseButton, 2, 0);
            this.SelectionsPanel.Controls.Add(this.FolderLabel, 0, 1);
            this.SelectionsPanel.Controls.Add(this.FolderCombo, 1, 1);
            this.SelectionsPanel.Controls.Add(this.RouteLabel, 0, 2);
            this.SelectionsPanel.Controls.Add(this.RouteCombo, 1, 2);
            this.SelectionsPanel.Controls.Add(this.NewRouteButton, 2, 2);
            this.SelectionsPanel.Controls.Add(this.StartAtLabel, 0, 3);
            this.SelectionsPanel.Controls.Add(this.StartAtCombo, 1, 3);
            this.SelectionsPanel.Controls.Add(this.MarkerLabel, 0, 4);
            this.SelectionsPanel.Controls.Add(this.MarkerCombo, 1, 4);
            this.SelectionsPanel.Controls.Add(this.TimeLabel, 0, 5);
            this.SelectionsPanel.Controls.Add(this.EnvironmentPanel, 1, 5);
            this.SelectionsPanel.Controls.Add(this.OpenButton, 1, 6);
            this.SelectionsPanel.Controls.Add(this.ReadOnlyBox, 0, 6);
            this.SelectionsPanel.Controls.Add(this.LogoBox, 0, 7);
            this.SelectionsPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.SelectionsPanel.Margin = new System.Windows.Forms.Padding(0, 0, 8, 0);
            this.SelectionsPanel.Name = "SelectionsPanel";
            this.SelectionsPanel.RowCount = 8;
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
            this.SelectionsPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.SelectionsPanel.TabIndex = 0;
            this.SelectionsPanel.SetColumnSpan(this.OpenButton, 2);
            this.SelectionsPanel.SetColumnSpan(this.LogoBox, 3);
            this.SelectionsPanel.SetColumnSpan(this.FolderCombo, 2);
            this.SelectionsPanel.SetColumnSpan(this.StartAtCombo, 2);
            this.SelectionsPanel.SetColumnSpan(this.MarkerCombo, 2);
            this.SelectionsPanel.SetColumnSpan(this.EnvironmentPanel, 2);
            //
            // ContentFolderLabel
            //
            this.ContentFolderLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.ContentFolderLabel.AutoSize = true;
            this.ContentFolderLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.ContentFolderLabel.Name = "ContentFolderLabel";
            this.ContentFolderLabel.Text = "Content folder:";
            //
            // FolderTextBox
            //
            this.FolderTextBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this.FolderTextBox.Name = "FolderTextBox";
            this.FolderTextBox.TabIndex = 1;
            this.FolderTextBox.TextChanged += new System.EventHandler(this.FolderTextBox_TextChanged);
            this.FolderTextBox.KeyDown += new System.Windows.Forms.KeyEventHandler(this.FolderTextBox_KeyDown);
            //
            // BrowseButton
            //
            this.BrowseButton.AutoSize = true;
            this.BrowseButton.Name = "BrowseButton";
            this.BrowseButton.TabIndex = 2;
            this.BrowseButton.Text = "Browse...";
            this.BrowseButton.Click += new System.EventHandler(this.BrowseButton_Click);
            //
            // FolderLabel
            //
            this.FolderLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.FolderLabel.AutoSize = true;
            this.FolderLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.FolderLabel.Name = "FolderLabel";
            this.FolderLabel.Text = "Folder:";
            //
            // FolderCombo
            //
            this.FolderCombo.Dock = System.Windows.Forms.DockStyle.Fill;
            this.FolderCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.FolderCombo.MaxDropDownItems = 20;
            this.FolderCombo.Name = "FolderCombo";
            this.FolderCombo.TabIndex = 3;
            this.FolderCombo.SelectedIndexChanged += new System.EventHandler(this.FolderCombo_SelectedIndexChanged);
            //
            // RouteLabel
            //
            this.RouteLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.RouteLabel.AutoSize = true;
            this.RouteLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.RouteLabel.Name = "RouteLabel";
            this.RouteLabel.Text = "Route:";
            //
            // RouteCombo
            //
            this.RouteCombo.Dock = System.Windows.Forms.DockStyle.Fill;
            this.RouteCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.RouteCombo.MaxDropDownItems = 20;
            this.RouteCombo.Name = "RouteCombo";
            this.RouteCombo.TabIndex = 4;
            this.RouteCombo.SelectedIndexChanged += new System.EventHandler(this.RouteCombo_SelectedIndexChanged);
            //
            // StartAtLabel
            //
            this.StartAtLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.StartAtLabel.AutoSize = true;
            this.StartAtLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.StartAtLabel.Name = "StartAtLabel";
            this.StartAtLabel.Text = "Starting at:";
            //
            // StartAtCombo
            //
            this.StartAtCombo.Dock = System.Windows.Forms.DockStyle.Fill;
            this.StartAtCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.StartAtCombo.MaxDropDownItems = 20;
            this.StartAtCombo.Name = "StartAtCombo";
            this.StartAtCombo.TabIndex = 5;
            this.StartAtCombo.SelectedIndexChanged += new System.EventHandler(this.StartAtCombo_SelectedIndexChanged);
            //
            // MarkerLabel
            //
            this.MarkerLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.MarkerLabel.AutoSize = true;
            this.MarkerLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.MarkerLabel.Name = "MarkerLabel";
            this.MarkerLabel.Text = "Marker:";
            //
            // MarkerCombo
            //
            this.MarkerCombo.Dock = System.Windows.Forms.DockStyle.Fill;
            this.MarkerCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.MarkerCombo.MaxDropDownItems = 20;
            this.MarkerCombo.Name = "MarkerCombo";
            this.MarkerCombo.TabIndex = 7;
            this.MarkerCombo.SelectedIndexChanged += new System.EventHandler(this.PlaceCombo_SelectedIndexChanged);
            //
            // TimeLabel
            //
            this.TimeLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.TimeLabel.AutoSize = true;
            this.TimeLabel.Margin = new System.Windows.Forms.Padding(3, 7, 6, 3);
            this.TimeLabel.Name = "TimeLabel";
            this.TimeLabel.Text = "Time:";
            //
            // EnvironmentPanel
            //
            this.EnvironmentPanel.AutoSize = true;
            this.EnvironmentPanel.Controls.Add(this.TimeCombo);
            this.EnvironmentPanel.Controls.Add(this.SeasonLabel);
            this.EnvironmentPanel.Controls.Add(this.SeasonCombo);
            this.EnvironmentPanel.Controls.Add(this.WeatherLabel);
            this.EnvironmentPanel.Controls.Add(this.WeatherCombo);
            this.EnvironmentPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.EnvironmentPanel.Margin = new System.Windows.Forms.Padding(0);
            this.EnvironmentPanel.Name = "EnvironmentPanel";
            this.EnvironmentPanel.TabIndex = 8;
            this.EnvironmentPanel.WrapContents = false;
            //
            // TimeCombo
            //
            this.TimeCombo.MaxDropDownItems = 12;
            this.TimeCombo.Name = "TimeCombo";
            this.TimeCombo.Size = new System.Drawing.Size(70, 23);
            this.TimeCombo.TabIndex = 0;
            //
            // SeasonLabel
            //
            this.SeasonLabel.AutoSize = true;
            this.SeasonLabel.Margin = new System.Windows.Forms.Padding(12, 7, 3, 0);
            this.SeasonLabel.Name = "SeasonLabel";
            this.SeasonLabel.Text = "Season:";
            //
            // SeasonCombo
            //
            this.SeasonCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.SeasonCombo.Name = "SeasonCombo";
            this.SeasonCombo.Size = new System.Drawing.Size(90, 23);
            this.SeasonCombo.TabIndex = 1;
            //
            // WeatherLabel
            //
            this.WeatherLabel.AutoSize = true;
            this.WeatherLabel.Margin = new System.Windows.Forms.Padding(12, 7, 3, 0);
            this.WeatherLabel.Name = "WeatherLabel";
            this.WeatherLabel.Text = "Weather:";
            //
            // WeatherCombo
            //
            this.WeatherCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.WeatherCombo.Name = "WeatherCombo";
            this.WeatherCombo.Size = new System.Drawing.Size(80, 23);
            this.WeatherCombo.TabIndex = 2;
            //
            // DetailsGroup
            //
            this.DetailsGroup.Controls.Add(this.DetailsBox);
            this.DetailsGroup.Dock = System.Windows.Forms.DockStyle.Fill;
            this.DetailsGroup.Name = "DetailsGroup";
            this.DetailsGroup.TabIndex = 2;
            this.DetailsGroup.TabStop = false;
            this.DetailsGroup.Text = "Details";
            //
            // DetailsBox
            //
            this.DetailsBox.BackColor = System.Drawing.SystemColors.Window;
            this.DetailsBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this.DetailsBox.Multiline = true;
            this.DetailsBox.Name = "DetailsBox";
            this.DetailsBox.ReadOnly = true;
            this.DetailsBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.DetailsBox.TabIndex = 0;
            //
            // LogoBox
            //
            this.LogoBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.LogoBox.BackColor = System.Drawing.Color.Transparent;
            this.LogoBox.Margin = new System.Windows.Forms.Padding(0, 6, 0, 0);
            this.LogoBox.Name = "LogoBox";
            this.LogoBox.Size = new System.Drawing.Size(150, 150);
            this.LogoBox.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this.LogoBox.TabStop = false;
            //
            // StatusLabel
            //
            this.StatusLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.StatusLabel.AutoSize = true;
            this.StatusLabel.Margin = new System.Windows.Forms.Padding(3, 10, 3, 3);
            this.StatusLabel.Name = "StatusLabel";
            //
            // ButtonsPanel
            //
            this.ButtonsPanel.Anchor = System.Windows.Forms.AnchorStyles.Right;
            this.ButtonsPanel.AutoSize = true;
            this.ButtonsPanel.Controls.Add(this.ShapeViewerButton);
            this.ButtonsPanel.Controls.Add(this.SettingsButton);
            this.ButtonsPanel.Controls.Add(this.ExitButton);
            this.ButtonsPanel.Margin = new System.Windows.Forms.Padding(3, 8, 0, 0);
            this.ButtonsPanel.Name = "ButtonsPanel";
            this.ButtonsPanel.TabIndex = 3;
            this.ButtonsPanel.WrapContents = false;
            //
            // ShapeViewerButton
            //
            this.ShapeViewerButton.AutoSize = true;
            this.ShapeViewerButton.Name = "ShapeViewerButton";
            this.ShapeViewerButton.TabIndex = 1;
            this.ShapeViewerButton.Text = "Shape viewer...";
            this.ShapeViewerButton.Click += new System.EventHandler(this.ShapeViewerButton_Click);
            //
            // SettingsButton
            //
            this.SettingsButton.AutoSize = true;
            this.SettingsButton.Name = "SettingsButton";
            this.SettingsButton.TabIndex = 0;
            this.SettingsButton.Text = "Settings...";
            this.SettingsButton.Click += new System.EventHandler(this.SettingsButton_Click);
            //
            // NewRouteButton
            //
            this.NewRouteButton.AutoSize = true;
            this.NewRouteButton.Enabled = false;
            this.NewRouteButton.Name = "NewRouteButton";
            this.NewRouteButton.TabIndex = 5;
            this.NewRouteButton.Text = "New route...";
            this.NewRouteButton.Click += new System.EventHandler(this.NewRouteButton_Click);
            //
            // ReadOnlyBox
            //
            this.ReadOnlyBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.ReadOnlyBox.AutoSize = true;
            this.ReadOnlyBox.Margin = new System.Windows.Forms.Padding(3, 10, 3, 3);
            this.ReadOnlyBox.Name = "ReadOnlyBox";
            this.ReadOnlyBox.TabIndex = 10;
            this.ReadOnlyBox.Text = "Read-only";
            //
            // OpenButton
            //
            this.OpenButton.AutoSize = true;
            this.OpenButton.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.OpenButton.Enabled = false;
            this.OpenButton.Margin = new System.Windows.Forms.Padding(3, 10, 3, 3);
            this.OpenButton.Name = "OpenButton";
            this.OpenButton.TabIndex = 9;
            this.OpenButton.Text = "Open Route";
            this.OpenButton.Click += new System.EventHandler(this.OpenButton_Click);
            //
            // ExitButton
            //
            this.ExitButton.AutoSize = true;
            this.ExitButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.ExitButton.Name = "ExitButton";
            this.ExitButton.TabIndex = 2;
            this.ExitButton.Text = "Exit";
            //
            // LaunchForm
            //
            this.AcceptButton = this.OpenButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.ExitButton;
            this.ClientSize = new System.Drawing.Size(924, 450);
            this.Controls.Add(this.RootPanel);
            this.Font = new System.Drawing.Font("Segoe UI", 9F);
            this.MinimumSize = new System.Drawing.Size(700, 490);
            this.Name = "LaunchForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "ORE - Other Route Editor";
            this.RootPanel.ResumeLayout(false);
            this.RootPanel.PerformLayout();
            this.SelectionsPanel.ResumeLayout(false);
            this.SelectionsPanel.PerformLayout();
            this.EnvironmentPanel.ResumeLayout(false);
            this.EnvironmentPanel.PerformLayout();
            this.DetailsGroup.ResumeLayout(false);
            this.DetailsGroup.PerformLayout();
            this.ButtonsPanel.ResumeLayout(false);
            this.ButtonsPanel.PerformLayout();
            this.ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel RootPanel;
        private System.Windows.Forms.TableLayoutPanel SelectionsPanel;
        private System.Windows.Forms.Label ContentFolderLabel;
        private System.Windows.Forms.TextBox FolderTextBox;
        private System.Windows.Forms.Button BrowseButton;
        private System.Windows.Forms.Label FolderLabel;
        private System.Windows.Forms.ComboBox FolderCombo;
        private System.Windows.Forms.Label RouteLabel;
        private System.Windows.Forms.ComboBox RouteCombo;
        private System.Windows.Forms.Label StartAtLabel;
        private System.Windows.Forms.ComboBox StartAtCombo;
        private System.Windows.Forms.Label MarkerLabel;
        private System.Windows.Forms.ComboBox MarkerCombo;
        private System.Windows.Forms.Label TimeLabel;
        private System.Windows.Forms.FlowLayoutPanel EnvironmentPanel;
        private System.Windows.Forms.ComboBox TimeCombo;
        private System.Windows.Forms.Label SeasonLabel;
        private System.Windows.Forms.ComboBox SeasonCombo;
        private System.Windows.Forms.Label WeatherLabel;
        private System.Windows.Forms.ComboBox WeatherCombo;
        private System.Windows.Forms.GroupBox DetailsGroup;
        private System.Windows.Forms.TextBox DetailsBox;
        private System.Windows.Forms.Label StatusLabel;
        private System.Windows.Forms.PictureBox LogoBox;
        private System.Windows.Forms.FlowLayoutPanel ButtonsPanel;
        private System.Windows.Forms.Button SettingsButton;
        private System.Windows.Forms.Button ShapeViewerButton;
        private System.Windows.Forms.Button OpenButton;
        private System.Windows.Forms.Button NewRouteButton;
        private System.Windows.Forms.CheckBox ReadOnlyBox;
        private System.Windows.Forms.Button ExitButton;
    }
}
