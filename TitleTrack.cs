using System.ComponentModel;

namespace GraphicsShop;

/// <summary>A line under the timeline with a block for each title. Click a block to edit it.</summary>
public class TitleTrack : Control
{
    private VideoClip? _clip;
    private TextTitle? _hovered;
    private readonly ToolTip _toolTip = new();

    public event EventHandler<TextTitle>? TitleClicked;

    public TitleTrack()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Titles";
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public VideoClip? Clip
    {
        get => _clip;
        set { _clip = value; Invalidate(); }
    }

    internal Rectangle GetBlock(TextTitle title)
    {
        int edge = LogicalToDeviceUnits(TimelineBar.EdgeWidth);
        double scale = Math.Max(1, Width - 2 * edge) / _clip!.Duration.TotalSeconds;
        double left = title.ShownFrom.TotalSeconds * scale;
        double right = Math.Min(title.ShownTo.TotalSeconds, _clip.Duration.TotalSeconds) * scale;
        int width = Math.Max(LogicalToDeviceUnits(8), (int)(right - left)); // always wide enough to click
        return new Rectangle(edge + (int)left, 1, width, Height - 3);
    }

    private TextTitle? TitleAt(Point point) =>
        _clip?.Titles.LastOrDefault(t => GetBlock(t).Contains(point)); // the last one drawn is on top

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int edge = LogicalToDeviceUnits(TimelineBar.EdgeWidth);
        var line = new Rectangle(edge, 1, Math.Max(1, Width - 2 * edge), Height - 3);
        using var back = new SolidBrush(Color.FromArgb(226, 226, 226));
        g.FillRectangle(back, line);
        if (_clip == null) return;
        if (_clip.Titles.Count == 0)
        {
            TextRenderer.DrawText(g, "Titles: use Overlays > Text to add one", Font, line, Color.DimGray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        foreach (var title in _clip.Titles)
        {
            var block = GetBlock(title);
            using var fill = new SolidBrush(title == _hovered ? Color.FromArgb(245, 145, 65) : Color.FromArgb(232, 119, 34));
            g.FillRectangle(fill, block);
            g.DrawRectangle(Pens.White, block);
            TextRenderer.DrawText(g, title.Text.ReplaceLineEndings(" "), Font, block, Color.Black,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHovered(TitleAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(null);
    }

    private void SetHovered(TextTitle? title)
    {
        if (ReferenceEquals(title, _hovered)) return;
        _hovered = title;
        Cursor = title == null ? Cursors.Default : Cursors.Hand;
        _toolTip.SetToolTip(this, title == null ? "" : title.Text + "\nClick to edit");
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && TitleAt(e.Location) is { } title) TitleClicked?.Invoke(this, title);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
