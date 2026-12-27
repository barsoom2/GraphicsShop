using System.ComponentModel;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using WpfControls = System.Windows.Controls;
using WpfEffects = System.Windows.Media.Effects;
using WpfMedia = System.Windows.Media;

namespace GraphicsShop;

/// <summary>Plays one clip, with a timeline and Play/Pause and Split buttons.</summary>
public class VideoPlayer : UserControl
{
    // Pieces shorter than this are too short to be useful, or to encode reliably.
    private static readonly TimeSpan MinPiece = TimeSpan.FromSeconds(0.1);

    private readonly WpfControls.Grid _screen = new() { Background = WpfMedia.Brushes.Black, ClipToBounds = true };
    private readonly TimelineBar _timeline = new() { Dock = DockStyle.Fill };
    private readonly TitleTrack _titleTrack = new() { Dock = DockStyle.Fill };
    private readonly TitleLayer _titles = new();
    private readonly Button _playButton = new() { Text = "Play" };
    private readonly Button _splitButton = new() { Text = "Split" };
    private readonly Button _fadeButton = new() { Text = "Fade" };
    private readonly Label _time = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(20) };

    // One media element per segment in use. The next segment is opened ahead of time so that
    // playback can run across the join.
    private readonly Dictionary<int, SegmentView> _views = new();
    private SegmentView? _current;
    private bool _playing;
    private bool _canSplit = true;
    private TimeSpan _position; // within the clip

    public VideoClip? Clip { get; private set; }
    public TimeSpan Position => _position;

    /// <summary>Raised with the time in the clip at which to split it.</summary>
    public event EventHandler<TimeSpan>? SplitRequested;
    /// <summary>Raised to add a fade to black at the end of the clip, or take it away.</summary>
    public event EventHandler? FadeClicked;
    public event EventHandler<TextTitle>? TitleClicked;
    public event EventHandler? PlayFailed;

    /// <summary>False when there is no room for another clip.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CanSplit
    {
        get => _canSplit;
        set { _canSplit = value; UpdateView(_position); }
    }

    public VideoPlayer()
    {
        Dock = DockStyle.Fill;

        var host = new VideoHost { Dock = DockStyle.Fill, Child = _screen, TabStop = false };

        _playButton.Size = _splitButton.Size = new Size(90, 30); // the main window scales this for high-DPI displays
        _fadeButton.Size = new Size(110, 30);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(_playButton);
        buttons.Controls.Add(_splitButton);
        buttons.Controls.Add(_fadeButton);
        buttons.Controls.Add(_time);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(host, 0, 0);
        layout.Controls.Add(_timeline, 0, 1);
        layout.Controls.Add(_titleTrack, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        Controls.Add(layout);

        _playButton.Click += (_, _) => { if (_playing) Pause(); else Play(); };
        _splitButton.Click += (_, _) => { if (IsSplitPoint(_position)) SplitRequested?.Invoke(this, _position); };
        _fadeButton.Click += (_, _) => { if (Clip != null) FadeClicked?.Invoke(this, EventArgs.Empty); };
        _timeline.Seeking += (_, time) => Seek(time);
        _titleTrack.TitleClicked += (_, title) => TitleClicked?.Invoke(this, title);
        WpfControls.Panel.SetZIndex(_titles, 1); // above the video
        _screen.Children.Add(_titles);
        _timer.Tick += (_, _) => OnTick();
        UpdateView(TimeSpan.Zero);
    }

    /// <summary>Shows a clip, paused at its start. Null empties the player and releases its files.</summary>
    public void LoadClip(VideoClip? clip)
    {
        SetPlaying(false);
        _current = null;
        foreach (int index in _views.Keys.ToList()) CloseView(index);
        Clip = clip;
        if (clip == null) UpdateView(TimeSpan.Zero);
        else Seek(TimeSpan.Zero);
    }

    /// <summary>Picks up a change to the effects or titles on the clip that is loaded.</summary>
    public void RefreshClip()
    {
        if (Clip == null) return;
        foreach (var (index, view) in _views) view.Segment = Clip.Segments[index];
        UpdateView(_position);
    }

    public void Play()
    {
        if (Clip == null || _current is not { IsOpen: true }) return;
        if (_position >= Clip.Duration) Seek(TimeSpan.Zero);
        SetPlaying(true);
        _current.Play();
    }

    public void Pause()
    {
        if (_current == null) return;
        var position = _playing && _current.IsOpen ? _current.ClipPosition : _position;
        _current.Media.Pause();
        SetPlaying(false);
        Seek(position); // so that the frame on show is exactly the one a split would use
    }

    public void Seek(TimeSpan position)
    {
        if (Clip == null) return;
        position = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, Clip.Duration.Ticks));

        int index = 0;
        var start = TimeSpan.Zero;
        while (index < Clip.Segments.Count - 1 && position >= start + Clip.Segments[index].Duration)
            start += Clip.Segments[index++].Duration;

        ShowSegment(index);
        _current!.MoveTo(position);
        UpdateView(position);
    }

    private void ShowSegment(int index)
    {
        var view = GetView(index);
        if (view != _current)
        {
            _current?.Media.Pause();
            _current = view;
            foreach (var other in _views.Values.Where(v => v != view)) other.Hide();
            if (_playing) view.Play();
        }

        // Keep the first segment for going back to the start, and get the next one ready.
        int next = index + 1;
        foreach (int old in _views.Keys.Where(i => i != 0 && i != index && i != next).ToList()) CloseView(old);
        if (next < Clip!.Segments.Count && !_views.ContainsKey(next)) GetView(next);
        else if (_views.TryGetValue(next, out var ready)) ready.MoveTo(ready.ClipStart);
    }

    private SegmentView GetView(int index)
    {
        if (_views.TryGetValue(index, out var view)) return view;

        var segment = Clip!.Segments[index];
        var start = Clip.Segments.Take(index).Aggregate(TimeSpan.Zero, (total, s) => total + s.Duration);
        view = new SegmentView(segment, start);
        view.Media.MediaOpened += (_, _) =>
        {
            view.Opened();
            if (view != _current) return;
            if (_playing) view.Play();
            UpdateView(_position);
        };
        view.Media.SizeChanged += (_, _) => { if (view == _current) view.ShowEffects(_position); }; // blur depends on size
        view.Media.MediaEnded += (_, _) => { if (view == _current && _playing) Advance(); };
        view.Media.MediaFailed += (_, _) =>
        {
            if (!_views.ContainsValue(view)) return;
            SetPlaying(false);
            PlayFailed?.Invoke(this, EventArgs.Empty);
        };
        _views[index] = view;
        _screen.Children.Add(view.Media);
        view.Media.Source = new Uri(segment.FilePath);
        view.Media.Pause(); // opens the file and shows a frame
        return view;
    }

    private void CloseView(int index)
    {
        if (!_views.Remove(index, out var view)) return;
        view.Media.Close(); // releases the file
        _screen.Children.Remove(view.Media);
    }

    private void OnTick()
    {
        if (_current is not { IsOpen: true }) return;
        if (_current.Media.Position >= _current.Segment.End) Advance();
        else UpdateView(_current.ClipPosition);
    }

    /// <summary>Moves on from the end of a segment: to the next one, or back to the start of the clip.</summary>
    private void Advance()
    {
        var end = _current!.ClipStart + _current.Segment.Duration;
        if (end < Clip!.Duration)
        {
            Seek(end);
            return;
        }
        _current.Media.Pause();
        SetPlaying(false);
        Seek(TimeSpan.Zero);
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        _playButton.Text = playing ? "Pause" : "Play";
        _timer.IsEnabled = playing;
        UpdateView(_position);
    }

    private bool IsSplitPoint(TimeSpan t) =>
        Clip != null && _current is { IsOpen: true } && !_playing && _canSplit
        && t >= MinPiece && Clip.Duration - t >= MinPiece;

    private void UpdateView(TimeSpan position)
    {
        _position = position;
        _timeline.Duration = Clip?.Duration ?? TimeSpan.Zero;
        _timeline.Position = position;
        _titleTrack.Clip = Clip;
        _titles.Show(Clip, position, FadeAt(position));
        _time.Text = Clip == null ? "" : $"{TimeText.Precise(position)} / {TimeText.Precise(Clip.Duration)}";
        _playButton.Enabled = _current is { IsOpen: true };
        _splitButton.Enabled = IsSplitPoint(position);
        _fadeButton.Enabled = Clip != null;
        _fadeButton.Text = Clip is { FadesOut: true } ? "Remove fade" : "Fade";
        _current?.ShowEffects(position);
    }

    private double FadeAt(TimeSpan position) => _current == null ? 0
        : _current.Segment.StrengthAt(EffectKind.FadeToBlack, _current.Segment.Start + (position - _current.ClipStart));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            foreach (var view in _views.Values) view.Media.Close();
        }
        base.Dispose(disposing);
    }

    private sealed class SegmentView
    {
        private TimeSpan _target; // in the file

        public VideoSegment Segment { get; set; }
        public TimeSpan ClipStart { get; } // where the segment starts within the clip
        public bool IsOpen { get; private set; }
        public WpfControls.MediaElement Media { get; }

        public SegmentView(VideoSegment segment, TimeSpan clipStart)
        {
            Segment = segment;
            ClipStart = clipStart;
            _target = segment.Start;
            Media = new WpfControls.MediaElement
            {
                LoadedBehavior = WpfControls.MediaState.Manual,
                UnloadedBehavior = WpfControls.MediaState.Manual,
                ScrubbingEnabled = true, // draws the current frame while paused
                IsMuted = true, // until it is really played; see Opened
                Stretch = WpfMedia.Stretch.Uniform,
                Opacity = 0,
                // The player ignores the rotation stored in the file, so apply it here.
                LayoutTransform = new WpfMedia.RotateTransform(segment.Rotation),
            };
        }

        public TimeSpan ClipPosition
        {
            get
            {
                var inSegment = Media.Position - Segment.Start;
                return ClipStart + TimeSpan.FromTicks(Math.Clamp(inSegment.Ticks, 0, Segment.Duration.Ticks));
            }
        }

        public void MoveTo(TimeSpan clipPosition)
        {
            _target = Segment.Start + (clipPosition - ClipStart);
            if (IsOpen && Media.Position != _target) Media.Position = _target;
        }

        public void Hide()
        {
            Media.Opacity = 0;
            Media.Effect = null;
        }

        /// <summary>Shows the picture with the effects for a time in the clip, as they will be when saved.</summary>
        public void ShowEffects(TimeSpan clipPosition)
        {
            var fileTime = Segment.Start + (clipPosition - ClipStart);
            Media.Opacity = 1 - Segment.StrengthAt(EffectKind.FadeToBlack, fileTime); // the screen behind is black

            double spread = Segment.StrengthAt(EffectKind.Blur, fileTime) * VideoEffects.MaxBlur
                * Math.Min(Media.ActualWidth, Media.ActualHeight);
            if (spread < 0.2)
            {
                Media.Effect = null;
                return;
            }
            if (Media.Effect is not WpfEffects.BlurEffect blur)
                Media.Effect = blur = new WpfEffects.BlurEffect { RenderingBias = WpfEffects.RenderingBias.Performance };
            blur.Radius = Math.Min(100, spread * 3); // WPF measures out to where the blur ends, about three deviations
        }

        public void Opened()
        {
            IsOpen = true;
            // The first time that a MediaElement plays, it forgets its position and starts from the
            // beginning of the file. Get that over with now, so that Play carries on from the right place.
            Media.Play();
            Media.Position = _target;
            Media.Pause();
        }

        public void Play()
        {
            Media.IsMuted = false;
            Media.Play();
        }
    }

    /// <summary>Draws the titles over the video, inside the frame that a saved video would have.</summary>
    private sealed class TitleLayer : System.Windows.FrameworkElement
    {
        private VideoClip? _clip;
        private TimeSpan _position;
        private bool _drawn;

        public TitleLayer() => IsHitTestVisible = false;

        public void Show(VideoClip? clip, TimeSpan position, double fade)
        {
            _clip = clip;
            _position = position;
            Opacity = 1 - fade;
            bool needed = clip != null && clip.Titles.Any(t => t.IsShownAt(position));
            if (needed || _drawn) InvalidateVisual();
            _drawn = needed;
        }

        protected override void OnRender(WpfMedia.DrawingContext context)
        {
            if (_clip == null || ActualWidth <= 0 || ActualHeight <= 0) return;
            var picture = _clip.Segments[0].PictureSize; // which decides the shape of the saved video
            double width = ActualWidth, height = ActualHeight;
            if (!picture.IsEmpty)
            {
                double scale = Math.Min(width / picture.Width, height / picture.Height);
                (width, height) = (picture.Width * scale, picture.Height * scale);
            }
            context.PushTransform(new WpfMedia.TranslateTransform((ActualWidth - width) / 2, (ActualHeight - height) / 2));
            context.PushClip(new WpfMedia.RectangleGeometry(new System.Windows.Rect(0, 0, width, height)));
            TitleArt.Draw(context, _clip.Titles, _position, width, height);
            context.Pop();
            context.Pop();
        }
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
