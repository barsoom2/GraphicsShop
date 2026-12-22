namespace GraphicsShop;

public class BulkRenameDialog : Form
{
    private readonly TextBox _folderBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _baseNameBox = new() { Width = 200 };
    private readonly NumericUpDown _startNumber = new() { Minimum = 0, Maximum = 999999999, Value = 1, Width = 100 };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Margin = new Padding(3, 8, 3, 3) };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready." };
    private readonly Button _goButton = new() { Text = "Go", Size = new Size(90, 30) };
    private readonly Button _closeButton = new() { Text = "Close", Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
    private bool _running;

    public BulkRenameDialog()
    {
        // Sizes below are in 96-DPI pixels; scale them on high-DPI displays.
        SuspendLayout(); // scaling is applied to the finished window by ResumeLayout below
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Bulk Rename";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 245);
        AcceptButton = _goButton;
        CancelButton = _closeButton;

        var layout = new TableLayoutPanel
        {
            Size = ClientSize, // without a real starting size, the fields get squashed before docking applies
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            ColumnCount = 3,
            RowCount = 6,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // folder
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // base name
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // start number
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));   // progress bar
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // status text
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // buttons

        layout.Controls.Add(MakeLabel("Folder:"), 0, 0);
        layout.Controls.Add(_folderBox, 1, 0);
        layout.Controls.Add(MakeBrowseButton(), 2, 0);

        layout.Controls.Add(MakeLabel("Base name:"), 0, 1);
        layout.Controls.Add(_baseNameBox, 1, 1);

        layout.Controls.Add(MakeLabel("Start number:"), 0, 2);
        layout.Controls.Add(_startNumber, 1, 2);

        layout.Controls.Add(_progress, 0, 3);
        layout.SetColumnSpan(_progress, 3);

        layout.Controls.Add(_status, 0, 4);
        layout.SetColumnSpan(_status, 3);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.Add(_closeButton);
        buttons.Controls.Add(_goButton);
        layout.Controls.Add(buttons, 0, 5);
        layout.SetColumnSpan(buttons, 3);

        Controls.Add(layout);

        _goButton.Click += async (_, _) => await RunAsync();
        FormClosing += (_, e) =>
        {
            if (_running) e.Cancel = true; // don't close mid-run
        };

        ResumeLayout(false);
        PerformLayout();
    }

    private static Label MakeLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    private Button MakeBrowseButton()
    {
        var button = new Button { Text = "Browse...", AutoSize = true };
        button.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Choose the folder whose files will be renamed", UseDescriptionForTitle = true };
            if (Directory.Exists(_folderBox.Text)) fbd.InitialDirectory = _folderBox.Text;
            if (fbd.ShowDialog(this) == DialogResult.OK) _folderBox.Text = fbd.SelectedPath;
        };
        return button;
    }

    private async Task RunAsync()
    {
        string folder = _folderBox.Text.Trim();
        string baseName = _baseNameBox.Text.Trim();
        long start = (long)_startNumber.Value;

        if (!Directory.Exists(folder))
        {
            Warn("Please choose an existing folder.");
            return;
        }
        if (FileRenamer.ValidateBaseName(baseName) is string error)
        {
            Warn(error);
            return;
        }

        var files = FileRenamer.GetFiles(folder);
        if (files.Count == 0)
        {
            MessageBox.Show(this, "There are no files in that folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string first = baseName + start + Path.GetExtension(files[0]);
        string last = baseName + (start + files.Count - 1) + Path.GetExtension(files[^1]);
        var answer = MessageBox.Show(this,
            $"Rename {files.Count} file(s) in\n{folder}\n\nas {first} ... {last}?\n\nFiles are numbered in name order. This can't be undone.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK) return;

        SetRunning(true);
        _progress.Maximum = files.Count;
        _progress.Value = 0;

        var progress = new Progress<(int done, string name)>(p =>
        {
            _progress.Value = p.done;
            _status.Text = $"{p.done} / {files.Count}  {p.name}";
        });

        var failures = await Task.Run(() => FileRenamer.RenameAll(files, baseName, start, progress));

        SetRunning(false);

        if (failures.Count == 0)
        {
            _status.Text = $"Done. {files.Count} file(s) renamed.";
        }
        else
        {
            _status.Text = "Finished with problems.";
            MessageBox.Show(this,
                "Some files could not be renamed:\n\n" + string.Join("\n", failures.Take(20)),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Warn(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void SetRunning(bool running)
    {
        _running = running;
        _goButton.Enabled = !running;
        _closeButton.Enabled = !running;
        UseWaitCursor = running;
    }
}
