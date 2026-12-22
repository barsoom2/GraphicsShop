using System.Windows.Forms.Integration;
using System.Windows.Threading;
using Wpf = System.Windows;
using WpfControls = System.Windows.Controls;
using WpfMedia = System.Windows.Media;

namespace GraphicsShop;

/// <summary>Shows one video: its first frame as a thumbnail, with play/pause and remove buttons.</summary>
public class VideoPane : UserControl
{
    private readonly WpfControls.MediaElement _player = new()
    {
        LoadedBehavior = WpfControls.MediaState.Manual,
        UnloadedBehavior = WpfControls.MediaState.Manual,
        ScrubbingEnabled = true, // draws the current frame while paused
        Stretch = WpfMedia.Stretch.Uniform,
    };
    private readonly Label _title = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _time = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Button _playButton = new() { Text = "Play", Enabled = false };
    private readonly Button _removeButton = new() { Text = "Remove" };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _playing;

    public string FilePath { get; }

    /// <summary>True when this is a splice result that lives in a temporary file.</summary>
    public bool IsSpliced { get; }

    /// <summary>True until a splice result has been saved.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsUnsaved { get; set; }

    public event EventHandler? RemoveRequested;
    public event EventHandler<string>? LoadFailed;

    public VideoPane(string filePath, string title, bool isSpliced, int rotation)
    {
        FilePath = filePath;
        IsSpliced = isSpliced;
        IsUnsaved = isSpliced;
        Dock = DockStyle.Fill;
        _title.Text = title;
        _playButton.Size = _removeButton.Size = LogicalToDeviceUnits(new Size(90, 30));

        // The player ignores the rotation stored in the file, so apply it here.
        _player.LayoutTransform = new WpfMedia.RotateTransform(rotation);

        var frame = new WpfControls.Grid { Background = WpfMedia.Brushes.Black };
        frame.Children.Add(_player);
        var host = new VideoHost { Dock = DockStyle.Fill, Child = frame, TabStop = false };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(_playButton);
        buttons.Controls.Add(_removeButton);
        buttons.Controls.Add(_time);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(28)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_title, 0, 0);
        layout.Controls.Add(host, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);

        _playButton.Click += (_, _) => { if (_playing) Pause(); else Play(); };
        _removeButton.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        _timer.Tick += (_, _) => UpdateTime();
        _player.MediaOpened += (_, _) => { _playButton.Enabled = true; UpdateTime(); };
        _player.MediaEnded += (_, _) => { Pause(); _player.Position = TimeSpan.Zero; UpdateTime(); };
        // The error WPF gives here is often misleading ("cannot find the file" for a damaged one).
        _player.MediaFailed += (_, _) => LoadFailed?.Invoke(this,
            "The file may be damaged, or in a format that Windows has no codec for.");

        _player.Source = new Uri(filePath);
        _player.Pause(); // opens the file and shows its first frame
    }

    public void Play()
    {
        _player.Play();
        SetPlaying(true);
    }

    public void Pause()
    {
        _player.Pause();
        SetPlaying(false);
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        _playButton.Text = playing ? "Pause" : "Play";
        _timer.IsEnabled = playing;
    }

    private void UpdateTime()
    {
        if (!_player.NaturalDuration.HasTimeSpan) return;
        _time.Text = $"{Format(_player.Position)} / {Format(_player.NaturalDuration.TimeSpan)}";
    }

    private static string Format(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _player.Close(); // releases the file
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// A host that never takes keyboard focus. ElementHost can throw a NullReferenceException when
    /// the window is activated and WinForms picks it as the control to focus.
    /// </summary>
    private sealed class VideoHost : ElementHost
    {
        protected override void Select(bool directed, bool forward) { }
    }
}
