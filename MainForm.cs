using System.Drawing.Drawing2D;

namespace GraphicsShop;

public class MainForm : Form
{
    private const string VideoFilter =
        "Video files|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.3gp;*.mts;*.m2ts|All files|*.*";

    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _saveItem;
    private readonly Panel _tools;
    private readonly Button _spliceButton;
    private readonly TableLayoutPanel _videoArea;
    private readonly StatusStrip _statusBar;
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 200 };

    private readonly List<VideoPane> _videos = new(); // at most two
    private readonly string _tempFolder = Path.Combine(Path.GetTempPath(), "GraphicsShop-" + Guid.NewGuid().ToString("N"));
    private CancellationTokenSource? _work; // set while splicing or saving
    private bool _closeWhenDone;

    public MainForm()
    {
        SuspendLayout(); // scaling is applied to the finished window by ResumeLayout below
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "GraphicsShop";
        ClientSize = new Size(1000, 700);
        MinimumSize = new Size(640, 400);
        StartPosition = FormStartPosition.CenterScreen;

        var menu = new MenuStrip();

        _openItem = new ToolStripMenuItem("&Open Video...", null, async (_, _) => await OpenVideoAsync())
        { ShortcutKeys = Keys.Control | Keys.O };
        _saveItem = new ToolStripMenuItem("&Save Video As...", null, async (_, _) => await SaveVideoAsync())
        { ShortcutKeys = Keys.Control | Keys.S };

        var fileMenu = new ToolStripMenuItem("&File");
        fileMenu.DropDownItems.Add(_openItem);
        fileMenu.DropDownItems.Add(_saveItem);
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add(new ToolStripMenuItem("&Close", null, (_, _) => Close()));

        var bulkMenu = new ToolStripMenuItem("&Bulk");
        bulkMenu.DropDownItems.Add(new ToolStripMenuItem("&Resize...", null, (_, _) =>
        {
            using var dlg = new BulkResizeDialog();
            dlg.ShowDialog(this);
        }));
        bulkMenu.DropDownItems.Add(new ToolStripMenuItem("Re&name...", null, (_, _) =>
        {
            using var dlg = new BulkRenameDialog();
            dlg.ShowDialog(this);
        }));

        menu.Items.Add(fileMenu);
        menu.Items.Add(bulkMenu);

        int iconSize = LogicalToDeviceUnits(40);
        _spliceButton = new Button
        {
            Text = "Splice",
            Image = DrawSpliceIcon(iconSize),
            TextImageRelation = TextImageRelation.ImageAboveText,
            FlatStyle = FlatStyle.Flat,
            Dock = DockStyle.Top,
            Height = 76,
        };
        _spliceButton.FlatAppearance.BorderSize = 0;
        _spliceButton.Click += async (_, _) => await SpliceAsync();
        _tools = new Panel { Dock = DockStyle.Left, Width = 76, Padding = new Padding(4) };
        _tools.Controls.Add(_spliceButton);

        _videoArea = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, Padding = new Padding(12) };
        _videoArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _statusBar = new StatusStrip();
        _statusBar.Items.Add(_status);
        _statusBar.Items.Add(_progress);

        // Docking runs from the last control added to the first, so the fill area goes in first.
        Controls.Add(_videoArea);
        Controls.Add(_tools);
        Controls.Add(_statusBar);
        Controls.Add(menu);
        MainMenuStrip = menu;

        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            foreach (var video in _videos) video.Dispose();
            try { if (Directory.Exists(_tempFolder)) Directory.Delete(_tempFolder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // left for Windows' temp cleanup
        };

        ResumeLayout(false);
        PerformLayout();
        RefreshLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // On a small or highly scaled screen the default size may not fit.
        var screen = Screen.FromControl(this).WorkingArea;
        if (Width > screen.Width || Height > screen.Height)
        {
            Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
            CenterToScreen();
        }
    }

    private async Task OpenVideoAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Title = _videos.Count == 0 ? "Open the first video" : "Open the second video",
            Filter = VideoFilter,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) await AddVideoAsync(dlg.FileName);
    }

    internal async Task AddVideoAsync(string path)
    {
        if (_videos.Count >= 2 || _work != null) return;
        _openItem.Enabled = false; // keep a second open from starting while this one loads
        try
        {
            int rotation = await VideoSplicer.GetRotationAsync(path);
            if (!IsDisposed) AddPane(new VideoPane(path, Path.GetFileName(path), isSpliced: false, rotation));
        }
        catch (Exception ex)
        {
            ShowError($"Could not open {Path.GetFileName(path)}.", ex.Message);
        }
        if (!IsDisposed) RefreshLayout();
    }

    private void AddPane(VideoPane pane)
    {
        pane.RemoveRequested += (_, _) =>
        {
            if (pane.IsUnsaved && !Confirm("The spliced video hasn't been saved. Remove it anyway?")) return;
            RemovePane(pane);
            RefreshLayout();
        };
        pane.LoadFailed += (_, message) => BeginInvoke(() =>
        {
            if (!_videos.Contains(pane)) return;
            if (!pane.IsSpliced)
            {
                RemovePane(pane);
                RefreshLayout();
            }
            ShowError($"Could not play {Path.GetFileName(pane.FilePath)}.", message);
        });
        _videos.Add(pane);
    }

    private void RemovePane(VideoPane pane)
    {
        _videos.Remove(pane);
        _videoArea.Controls.Remove(pane);
        pane.Dispose();
    }

    internal async Task SpliceAsync()
    {
        if (_videos.Count != 2 || _work != null) return;
        var (first, second) = (_videos[0], _videos[1]);
        first.Pause();
        second.Pause();

        string output = Path.Combine(_tempFolder, Guid.NewGuid().ToString("N") + ".mp4");
        await RunWorkAsync("Splicing...", "The videos could not be spliced.", async (progress, cancel) =>
        {
            Directory.CreateDirectory(_tempFolder);
            await VideoSplicer.SpliceAsync(first.FilePath, second.FilePath, output, progress, cancel);
            RemovePane(first);
            RemovePane(second);
            AddPane(new VideoPane(output, "Spliced video", isSpliced: true, rotation: 0));
        });
    }

    private async Task SaveVideoAsync()
    {
        var spliced = _videos.FirstOrDefault(v => v.IsSpliced);
        if (spliced == null) return;
        using var dlg = new SaveFileDialog
        {
            Title = "Save the spliced video",
            Filter = "MP4 video|*.mp4",
            DefaultExt = "mp4",
            FileName = "Spliced.mp4",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) await SaveToAsync(spliced, dlg.FileName);
    }

    internal async Task SaveToAsync(VideoPane spliced, string path)
    {
        await RunWorkAsync("Saving...", "The video could not be saved.", async (_, _) =>
        {
            await Task.Run(() => File.Copy(spliced.FilePath, path, overwrite: true));
            spliced.IsUnsaved = false;
        });
        if (!IsDisposed && !spliced.IsUnsaved) _status.Text = $"Saved to {path}";
    }

    /// <summary>Runs a splice or save with the controls locked and progress shown.</summary>
    private async Task RunWorkAsync(string message, string failure, Func<IProgress<double>, CancellationToken, Task> action)
    {
        _work = new CancellationTokenSource();
        RefreshLayout();
        _status.Text = message;
        _progress.Value = 0;
        _progress.Visible = true;
        try
        {
            await action(new Progress<double>(p => _progress.Value = (int)Math.Clamp(p, 0, 100)), _work.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closeWhenDone) ShowError(failure, ex.Message);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            _progress.Visible = false;
            RefreshLayout();
        }
        if (_closeWhenDone)
        {
            _closeWhenDone = false;
            Close();
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_work != null)
        {
            // Stop the work first; RunWorkAsync closes the window once it has ended.
            e.Cancel = true;
            _closeWhenDone = true;
            _status.Text = "Stopping...";
            _work.Cancel();
        }
        else if (_videos.Any(v => v.IsUnsaved) && !Confirm("The spliced video hasn't been saved. Close anyway?"))
        {
            e.Cancel = true;
        }
    }

    private void RefreshLayout()
    {
        bool busy = _work != null;
        _openItem.Enabled = !busy && _videos.Count < 2;
        _saveItem.Enabled = !busy && _videos.Any(v => v.IsSpliced);
        _tools.Visible = _videos.Count > 0;
        _spliceButton.Enabled = !busy && _videos.Count == 2;
        _videoArea.Enabled = !busy;

        _videoArea.SuspendLayout();
        _videoArea.ColumnCount = Math.Max(1, _videos.Count);
        _videoArea.ColumnStyles.Clear();
        for (int i = 0; i < _videoArea.ColumnCount; i++)
            _videoArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / _videoArea.ColumnCount));
        for (int i = 0; i < _videos.Count; i++)
        {
            if (_videos[i].Parent != _videoArea) _videoArea.Controls.Add(_videos[i]);
            _videoArea.SetCellPosition(_videos[i], new TableLayoutPanelCellPosition(i, 0));
        }
        _videoArea.ResumeLayout();

        if (!busy)
        {
            _status.Text = _videos.Count switch
            {
                0 => "Use File > Open Video to open a video.",
                1 when _videos[0].IsUnsaved => "Spliced. Use File > Save Video As to keep it.",
                1 => "Open a second video to splice.",
                _ => "Click Splice to join the videos, left then right.",
            };
        }
    }

    private bool Confirm(string question) =>
        MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

    private void ShowError(string summary, string detail) =>
        MessageBox.Show(this, $"{summary}\n\n{detail}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Two pieces of film meeting at a slanted cut.</summary>
    private static Bitmap DrawSpliceIcon(int size)
    {
        var icon = new Bitmap(size, size);
        using var g = Graphics.FromImage(icon);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(size / 40f, size / 40f);

        using var left = new SolidBrush(Color.FromArgb(0, 103, 192));
        using var right = new SolidBrush(Color.FromArgb(232, 119, 34));
        g.FillPolygon(left, new PointF[] { new(1, 8), new(22, 8), new(16, 32), new(1, 32) });
        g.FillPolygon(right, new PointF[] { new(24, 8), new(39, 8), new(39, 32), new(18, 32) });
        foreach (float x in new[] { 4f, 11f, 26f, 33f })
        {
            float shift = x is 11f or 26f ? -2f : 0f; // follow the slant of the cut
            g.FillRectangle(Brushes.White, x + (x == 26f ? 1.5f : 0f), 11, 4, 4);
            g.FillRectangle(Brushes.White, x + shift, 25, 4, 4);
        }
        return icon;
    }
}
