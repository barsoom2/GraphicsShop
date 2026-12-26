using System.Drawing.Drawing2D;

namespace GraphicsShop;

public class MainForm : Form
{
    private const int ThumbnailColumns = 4;
    private const int ThumbnailRows = 2;
    private const int MaxClips = ThumbnailColumns * ThumbnailRows;
    private const string VideoFilter =
        "Video files|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.3gp;*.mts;*.m2ts|All files|*.*";

    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _saveItem;
    private readonly ToolStripMenuItem _textItem;
    private readonly Panel _tools;
    private readonly Button _spliceButton;
    private readonly Button _spliceBlurButton;
    private readonly Panel _workArea;
    private readonly TableLayoutPanel _thumbnailGrid;
    private readonly VideoPlayer _player;
    private readonly StatusStrip _statusBar;
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 200 };

    private readonly List<ClipThumbnail> _thumbnails = new();
    private readonly List<ClipThumbnail> _ticked = new(); // up to two to splice, in playing order
    private readonly string _tempFolder = Path.Combine(Path.GetTempPath(), "GraphicsShop-" + Guid.NewGuid().ToString("N"));
    private CancellationTokenSource? _work; // set while saving
    private bool _opening;
    private bool _unsavedEdits; // clips changed since the last save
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

        _textItem = new ToolStripMenuItem("&Text", null, (_, _) => AddTitle());
        var overlaysMenu = new ToolStripMenuItem("&Overlays");
        overlaysMenu.DropDownItems.Add(_textItem);

        menu.Items.Add(fileMenu);
        menu.Items.Add(bulkMenu);
        menu.Items.Add(overlaysMenu);

        int iconSize = LogicalToDeviceUnits(40);
        _spliceButton = MakeToolButton("Splice", DrawSpliceIcon(iconSize, blurred: false), () => SpliceTicked(blur: false));
        _spliceBlurButton = MakeToolButton("Splice && blur", DrawSpliceIcon(iconSize, blurred: true), () => SpliceTicked(blur: true));
        _tools = new Panel { Dock = DockStyle.Left, Width = 100, Padding = new Padding(4) };
        _tools.Controls.Add(_spliceBlurButton); // docked last, so it goes below
        _tools.Controls.Add(_spliceButton);

        _thumbnailGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 220,
            ColumnCount = ThumbnailColumns,
            RowCount = ThumbnailRows,
        };
        for (int i = 0; i < ThumbnailColumns; i++)
            _thumbnailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / ThumbnailColumns));
        for (int i = 0; i < ThumbnailRows; i++)
            _thumbnailGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / ThumbnailRows));

        _player = new VideoPlayer();
        _player.SplitRequested += (_, time) => SplitClip(time);
        _player.FadeClicked += (_, _) => ToggleFade();
        _player.TitleClicked += (_, title) => EditTitle(title);
        _player.PlayFailed += (_, _) => BeginInvoke(() =>
            ShowError("This video can't be played.", "Windows may not have a codec for it."));

        _workArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        _workArea.Controls.Add(_player);
        _workArea.Controls.Add(_thumbnailGrid);

        _statusBar = new StatusStrip();
        _statusBar.Items.Add(_status);
        _statusBar.Items.Add(_progress);

        // Docking runs from the last control added to the first, so the fill area goes in first.
        Controls.Add(_workArea);
        Controls.Add(_tools);
        Controls.Add(_statusBar);
        Controls.Add(menu);
        MainMenuStrip = menu;

        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _player.LoadClip(null); // releases the file so the temporary folder can go
            try { if (Directory.Exists(_tempFolder)) Directory.Delete(_tempFolder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // left for Windows' temp cleanup
        };

        ResumeLayout(false);
        PerformLayout();
        RefreshUi();
    }

    private static Button MakeToolButton(string text, Image icon, Action action)
    {
        var button = new Button
        {
            Text = text,
            Image = icon,
            TextImageRelation = TextImageRelation.ImageAboveText,
            FlatStyle = FlatStyle.Flat,
            Dock = DockStyle.Top,
            Height = 76,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => action();
        return button;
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
        using var dlg = new OpenFileDialog { Title = "Open a video", Filter = VideoFilter };
        if (dlg.ShowDialog(this) == DialogResult.OK) await AddVideoAsync(dlg.FileName);
    }

    internal async Task AddVideoAsync(string path)
    {
        if (_thumbnails.Count >= MaxClips || _work != null || _opening) return;
        _opening = true; // keeps other changes from starting while this loads
        RefreshUi();
        VideoClip? clip = null;
        try
        {
            clip = await VideoSplicer.OpenAsync(path);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) ShowError($"Could not open {Path.GetFileName(path)}.", ex is IOException or UnauthorizedAccessException
                ? ex.Message
                : "The file may be damaged, or in a format that Windows has no codec for.");
        }
        _opening = false;
        if (IsDisposed) return;
        if (clip != null)
        {
            InsertClip(_thumbnails.Count, clip);
            _player.LoadClip(clip);
        }
        RefreshUi();
    }

    private void InsertClip(int index, VideoClip clip)
    {
        var thumbnail = new ClipThumbnail(clip);
        thumbnail.Click += (_, e) =>
        {
            if (e is MouseEventArgs { Button: not MouseButtons.Left } || _player.Clip == clip) return;
            _player.LoadClip(clip);
            RefreshUi();
        };
        thumbnail.TickClicked += (_, _) =>
        {
            // Two can be ticked at once; ticking a third lets go of the earliest.
            if (!_ticked.Remove(thumbnail)) _ticked.Add(thumbnail);
            if (_ticked.Count > 2) _ticked.RemoveAt(0);
            RefreshUi();
        };
        thumbnail.RemoveRequested += (_, _) =>
        {
            if (clip.IsSpliced && !clip.IsSaved && !Confirm($"\"{clip.Name}\" hasn't been saved. Remove it anyway?")) return;
            RemoveClip(thumbnail);
            RefreshUi();
        };
        _thumbnails.Insert(index, thumbnail);
        _ = LoadThumbnailAsync(thumbnail);
    }

    private static async Task LoadThumbnailAsync(ClipThumbnail thumbnail)
    {
        try
        {
            var image = await VideoSplicer.GetThumbnailAsync(thumbnail.Clip, 240);
            if (thumbnail.IsDisposed) image.Dispose();
            else thumbnail.SetImage(image);
        }
        catch (Exception) { } // the clip is still usable, and its name identifies it
    }

    private void RemoveClip(ClipThumbnail thumbnail)
    {
        if (_player.Clip == thumbnail.Clip) _player.LoadClip(null);
        _thumbnails.Remove(thumbnail);
        _ticked.Remove(thumbnail);
        _thumbnailGrid.Controls.Remove(thumbnail);
        thumbnail.Dispose();
    }

    /// <summary>Replaces the clip in the player with its two parts, and empties the player.</summary>
    private void SplitClip(TimeSpan time)
    {
        if (_player.Clip is not { } clip || _thumbnails.Count >= MaxClips || _work != null || _opening) return;
        int index = _thumbnails.FindIndex(t => t.Clip == clip);
        var (first, second) = clip.SplitAt(time);
        RemoveClip(_thumbnails[index]);
        InsertClip(index, first);
        InsertClip(index + 1, second);
        _unsavedEdits = true;
        RefreshUi();
    }

    /// <summary>Adds a clip that plays the two ticked ones in turn. They are only encoded when it is saved.</summary>
    private void SpliceTicked(bool blur)
    {
        if (_ticked.Count != 2 || _thumbnails.Count >= MaxClips || _work != null || _opening) return;
        var spliced = VideoClip.Splice(_ticked[0].Clip, _ticked[1].Clip, blur);
        _ticked.Clear();
        InsertClip(_thumbnails.Count, spliced);
        _player.LoadClip(spliced);
        _unsavedEdits = true;
        RefreshUi();
    }

    /// <summary>Makes the clip in the player end by fading to black, or undoes that.</summary>
    private void ToggleFade()
    {
        if (_player.Clip is not { } clip || _work != null || _opening) return;
        clip.SetFadeOut(!clip.FadesOut);
        _player.RefreshClip();
        _unsavedEdits = true;
        RefreshUi();
        _status.Text = clip.FadesOut ? "The end of this video now fades to black." : "The fade has been removed.";
    }

    /// <summary>Puts a one-second title at the playhead.</summary>
    private void AddTitle()
    {
        if (_player.Clip is not { } clip || _work != null || _opening) return;
        _player.Pause();
        var length = clip.Duration < TimeSpan.FromSeconds(1) ? clip.Duration : TimeSpan.FromSeconds(1);
        var start = _player.Position < clip.Duration - length ? _player.Position : clip.Duration - length;
        ChangeTitle(clip, null, new TextTitle("Text", "Arial", 150, start, length));
        _status.Text = "Click the title under the timeline to change its text, font, size and timing.";
    }

    private void EditTitle(TextTitle title)
    {
        if (_player.Clip is not { } clip || _work != null || _opening) return;
        _player.Pause();
        using var dlg = new TitleDialog(title, clip.Duration);
        var answer = dlg.ShowDialog(this);
        if (answer == DialogResult.OK && dlg.Result != title) ChangeTitle(clip, title, dlg.Result);
        else if (answer == DialogResult.Abort) ChangeTitle(clip, title, null);
    }

    private void ChangeTitle(VideoClip clip, TextTitle? old, TextTitle? replacement)
    {
        clip.ReplaceTitle(old, replacement);
        _player.RefreshClip();
        _unsavedEdits = true;
        RefreshUi();
    }

    private async Task SaveVideoAsync()
    {
        if (_player.Clip is not { } clip) return;
        _player.Pause();
        using var dlg = new SaveFileDialog
        {
            Title = $"Save \"{clip.Name}\"",
            Filter = "MP4 video|*.mp4",
            DefaultExt = "mp4",
            FileName = SuggestFileName(clip),
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) await SaveToAsync(clip, dlg.FileName);
    }

    internal static string SuggestFileName(VideoClip clip) =>
        string.Join(".", clip.Name.Split(Path.GetInvalidFileNameChars())) + ".mp4";

    internal async Task SaveToAsync(VideoClip clip, string path)
    {
        // Clips here still need the files they were cut from.
        if (_thumbnails.SelectMany(t => t.Clip.Segments).Any(s =>
            string.Equals(Path.GetFullPath(s.FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)))
        {
            ShowError("The video could not be saved.", "That file is open in GraphicsShop. Please choose another name.");
            return;
        }

        bool saved = false;
        await RunWorkAsync("Saving...", "The video could not be saved.", async (progress, cancel) =>
        {
            // Encode to a temporary file first, so a failure can't damage an existing one.
            Directory.CreateDirectory(_tempFolder);
            string temp = Path.Combine(_tempFolder, Guid.NewGuid().ToString("N") + ".mp4");
            await VideoSplicer.RenderAsync(clip, temp, progress, cancel);
            await Task.Run(() => File.Move(temp, path, overwrite: true));
            clip.IsSaved = true;
            _unsavedEdits = false;
            saved = true;
        });
        if (!IsDisposed && saved) _status.Text = $"Saved to {path}";
    }

    /// <summary>Runs a save with the controls locked and progress shown.</summary>
    private async Task RunWorkAsync(string message, string failure, Func<IProgress<double>, CancellationToken, Task> action)
    {
        _work = new CancellationTokenSource();
        RefreshUi();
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
            RefreshUi();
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
        else if (_unsavedEdits && _thumbnails.Count > 0
            && !Confirm("You have changed videos since you last saved. Close anyway?"))
        {
            e.Cancel = true;
        }
    }

    private void RefreshUi()
    {
        bool busy = _work != null || _opening;
        int count = _thumbnails.Count;
        _openItem.Enabled = !busy && count < MaxClips;
        _saveItem.Enabled = !busy && _player.Clip != null;
        _textItem.Enabled = !busy && _player.Clip != null;
        _tools.Visible = count > 0;
        _spliceButton.Enabled = _spliceBlurButton.Enabled = !busy && _ticked.Count == 2 && count < MaxClips;
        _workArea.Enabled = !busy;
        _workArea.Visible = count > 0;
        _workArea.BringToFront(); // must be docked last; first showing a panel can change the order
        _player.CanSplit = count < MaxClips;

        _thumbnailGrid.SuspendLayout();
        for (int i = 0; i < count; i++)
        {
            if (_thumbnails[i].Parent != _thumbnailGrid) _thumbnailGrid.Controls.Add(_thumbnails[i]);
            _thumbnailGrid.SetCellPosition(_thumbnails[i], new TableLayoutPanelCellPosition(i % ThumbnailColumns, i / ThumbnailColumns));
            _thumbnailGrid.Controls.SetChildIndex(_thumbnails[i], i); // tab order
            _thumbnails[i].Selected = _thumbnails[i].Clip == _player.Clip;
            _thumbnails[i].SpliceOrder = _ticked.IndexOf(_thumbnails[i]) + 1;
        }
        _thumbnailGrid.ResumeLayout();

        if (!busy)
        {
            _status.Text = count switch
            {
                0 => "Use File > Open Video to open a video.",
                MaxClips => $"That's the most videos there is room for ({MaxClips}). Remove one to split or splice.",
                _ when _ticked.Count == 2 => "Click Splice, or Splice & blur, to join the two ticked videos.",
                _ when _ticked.Count == 1 => "Tick a second video to splice.",
                _ when _player.Clip == null => "Click a video to play it, or tick two to splice.",
                _ => "Pause where you want to cut and click Split, or tick two videos to splice.",
            };
        }
    }

    private bool Confirm(string question) =>
        MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

    private void ShowError(string summary, string detail) =>
        MessageBox.Show(this, $"{summary}\n\n{detail}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Two pieces of film meeting at a slanted cut, which the blurred version softens.</summary>
    private static Bitmap DrawSpliceIcon(int size, bool blurred)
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
        if (!blurred) return icon;

        // Blur a copy, and show it through the middle of the sharp one.
        using var soft = new Bitmap(size, size);
        using (var s = Graphics.FromImage(soft))
        {
            s.Clear(SystemColors.Control);
            s.DrawImage(icon, 0, 0, size, size);
        }
        using var blur = VideoEffects.Blur(soft, size * 0.06);
        g.ResetTransform();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SetClip(new RectangleF(size * 0.27f, 0, size * 0.46f, size));
        g.DrawImage(blur, new Rectangle(0, 0, size, size));
        return icon;
    }
}
