namespace GraphicsShop;

public class BulkResizeDialog : Form
{
    private readonly TextBox _sourceBox = new() { Dock = DockStyle.Fill };
    private readonly TextBox _targetBox = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _maxWidth = new() { Minimum = 1, Maximum = 100000, Value = 1920, Width = 100 };
    private readonly NumericUpDown _maxHeight = new() { Minimum = 1, Maximum = 100000, Value = 1080, Width = 100 };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Margin = new Padding(3, 8, 3, 3) };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready." };
    private readonly Button _startButton = new() { Text = "Go", Size = new Size(90, 30) };
    private readonly Button _closeButton = new() { Text = "Close", Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
    private bool _running;

    public BulkResizeDialog()
    {
        // Sizes below are in 96-DPI pixels; scale them on high-DPI displays.
        SuspendLayout(); // scaling is applied to the finished window by ResumeLayout below
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Bulk Resize";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 300);
        AcceptButton = _startButton;
        CancelButton = _closeButton;

        var layout = new TableLayoutPanel
        {
            Size = ClientSize, // without a real starting size, the fields get squashed before docking applies
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            ColumnCount = 3,
            RowCount = 7,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // source
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // target
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // max width
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // max height
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));   // progress bar
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // status text
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // buttons

        layout.Controls.Add(MakeLabel("Source folder:"), 0, 0);
        layout.Controls.Add(_sourceBox, 1, 0);
        layout.Controls.Add(MakeBrowseButton(_sourceBox, "Choose the folder containing the original images"), 2, 0);

        layout.Controls.Add(MakeLabel("Target folder:"), 0, 1);
        layout.Controls.Add(_targetBox, 1, 1);
        layout.Controls.Add(MakeBrowseButton(_targetBox, "Choose the folder for the resized copies"), 2, 1);

        layout.Controls.Add(MakeLabel("Max width (px):"), 0, 2);
        layout.Controls.Add(_maxWidth, 1, 2);

        layout.Controls.Add(MakeLabel("Max height (px):"), 0, 3);
        layout.Controls.Add(_maxHeight, 1, 3);

        layout.Controls.Add(_progress, 0, 4);
        layout.SetColumnSpan(_progress, 3);

        layout.Controls.Add(_status, 0, 5);
        layout.SetColumnSpan(_status, 3);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.Add(_closeButton);
        buttons.Controls.Add(_startButton);
        layout.Controls.Add(buttons, 0, 6);
        layout.SetColumnSpan(buttons, 3);

        Controls.Add(layout);

        _startButton.Click += async (_, _) => await RunAsync();
        FormClosing += (_, e) =>
        {
            if (_running) e.Cancel = true; // don't close mid-run
        };

        ResumeLayout(false);
        PerformLayout();
    }

    private static Label MakeLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    private Button MakeBrowseButton(TextBox target, string description)
    {
        var button = new Button { Text = "Browse...", AutoSize = true };
        button.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true };
            if (Directory.Exists(target.Text)) fbd.InitialDirectory = target.Text;
            if (fbd.ShowDialog(this) == DialogResult.OK) target.Text = fbd.SelectedPath;
        };
        return button;
    }

    private async Task RunAsync()
    {
        string source = _sourceBox.Text.Trim();
        string target = _targetBox.Text.Trim();
        int maxW = (int)_maxWidth.Value;
        int maxH = (int)_maxHeight.Value;

        if (!Directory.Exists(source))
        {
            MessageBox.Show(this, "Please choose an existing source folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrEmpty(target))
        {
            MessageBox.Show(this, "Please choose a target folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.Equals(Path.GetFullPath(source).TrimEnd('\\'), Path.GetFullPath(target).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Source and target folders must be different.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var files = Directory.EnumerateFiles(source)
            .Where(f => ImageResizer.SupportedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .ToList();

        if (files.Count == 0)
        {
            MessageBox.Show(this, "No images found in the source folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Directory.CreateDirectory(target);

        SetRunning(true);
        _progress.Maximum = files.Count;
        _progress.Value = 0;

        var failures = new List<string>();
        var progress = new Progress<(int done, string name)>(p =>
        {
            _progress.Value = p.done;
            _status.Text = $"{p.done} / {files.Count}  {p.name}";
        });

        await Task.Run(() =>
        {
            IProgress<(int, string)> report = progress;
            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                string name = Path.GetFileName(file);
                try
                {
                    ImageResizer.ResizeFile(file, Path.Combine(target, name), maxW, maxH);
                }
                catch (Exception ex)
                {
                    failures.Add($"{name}: {ex.Message}");
                }
                report.Report((i + 1, name));
            }
        });

        SetRunning(false);
        int ok = files.Count - failures.Count;
        _status.Text = $"Done. {ok} of {files.Count} images resized.";

        if (failures.Count > 0)
        {
            MessageBox.Show(this,
                $"{failures.Count} image(s) could not be resized:\n\n" + string.Join("\n", failures.Take(20)),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SetRunning(bool running)
    {
        _running = running;
        _startButton.Enabled = !running;
        _closeButton.Enabled = !running;
        UseWaitCursor = running;
    }
}
