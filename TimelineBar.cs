using System.ComponentModel;

namespace GraphicsShop;

/// <summary>A progress bar with a tick for each second. Click or drag to move through the video.</summary>
public class TimelineBar : Control
{
    private static readonly int[] Steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 };

    private TimeSpan _duration;
    private TimeSpan _position;

    /// <summary>Raised with the chosen time when the user clicks or drags.</summary>
    public event EventHandler<TimeSpan>? Seeking;

    public TimelineBar()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Timeline";
        AccessibleRole = AccessibleRole.ProgressBar;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TimeSpan Duration
    {
        get => _duration;
        set { _duration = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TimeSpan Position
    {
        get => _position;
        set { _position = value; Invalidate(); }
    }

    internal const int EdgeWidth = 10; // room for the marker at both ends; the title track lines up with this
    private int Edge => LogicalToDeviceUnits(EdgeWidth);
    private int TrackWidth => Math.Max(1, Width - 2 * Edge);

    private float XOf(double seconds) => Edge + (float)(seconds / _duration.TotalSeconds * TrackWidth);

    /// <summary>Seconds between ticks: 1, unless the video is so long that the ticks would merge.</summary>
    internal int TickStep => StepFor(LogicalToDeviceUnits(4));

    private int StepFor(int minPixels)
    {
        double pixelsPerSecond = TrackWidth / Math.Max(0.001, _duration.TotalSeconds);
        foreach (int step in Steps)
            if (step * pixelsPerSecond >= minPixels) return step;
        return Steps[^1];
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int trackTop = LogicalToDeviceUnits(6), trackHeight = LogicalToDeviceUnits(10);
        var track = new Rectangle(Edge, trackTop, TrackWidth, trackHeight);
        g.FillRectangle(Brushes.Silver, track);
        if (_duration <= TimeSpan.Zero) return;

        float x = XOf(Math.Clamp(_position.TotalSeconds, 0, _duration.TotalSeconds));
        using var accent = new SolidBrush(Color.FromArgb(0, 103, 192));
        g.FillRectangle(accent, Edge, trackTop, x - Edge, trackHeight);

        int tickTop = track.Bottom + LogicalToDeviceUnits(2);
        int step = TickStep;
        int labelStep = Math.Max(step, StepFor(LogicalToDeviceUnits(50)));
        using var pen = new Pen(Color.DimGray);
        for (int s = 0; s <= _duration.TotalSeconds; s += step)
        {
            bool labelled = s % labelStep == 0;
            float tx = XOf(s);
            g.DrawLine(pen, tx, tickTop, tx, tickTop + LogicalToDeviceUnits(labelled ? 9 : 5));
            if (!labelled) continue;
            string text = TimeText.Short(TimeSpan.FromSeconds(s));
            int textWidth = TextRenderer.MeasureText(g, text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int left = Math.Clamp((int)tx - textWidth / 2, 0, Math.Max(0, Width - textWidth));
            TextRenderer.DrawText(g, text, Font, new Point(left, tickTop + LogicalToDeviceUnits(9)), ForeColor, TextFormatFlags.NoPadding);
        }

        int half = LogicalToDeviceUnits(2);
        g.FillRectangle(Brushes.Black, x - half, trackTop - LogicalToDeviceUnits(4), 2 * half, trackHeight + LogicalToDeviceUnits(8));
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); SeekTo(e); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SeekTo(e); }

    private void SeekTo(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _duration <= TimeSpan.Zero) return;
        Seeking?.Invoke(this, _duration * Math.Clamp((e.X - Edge) / (double)TrackWidth, 0, 1));
    }
}
