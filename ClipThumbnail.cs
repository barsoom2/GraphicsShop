using System.ComponentModel;

namespace GraphicsShop;

/// <summary>
/// A small still of a clip with its name. Click it to load the clip in the player, tick it to
/// choose it for splicing, and double-click the name (or press F2) to rename it.
/// </summary>
public class ClipThumbnail : Control
{
    private static readonly Color Accent = Color.FromArgb(0, 103, 192);

    private readonly Button _tick;
    private readonly Button? _remove;
    private readonly ToolTip _toolTip = new();
    private TextBox? _editor;
    private Bitmap? _image;
    private bool _selected;
    private int _spliceOrder;

    public VideoClip Clip { get; }
    public event EventHandler? RemoveRequested;
    public event EventHandler? TickClicked;
    public event EventHandler? Renamed;

    public ClipThumbnail(VideoClip clip)
    {
        Clip = clip;
        Dock = DockStyle.Fill;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

        _tick = MakeCornerButton("");
        _tick.Font = new Font(Font, FontStyle.Bold);
        _tick.Click += (_, _) => TickClicked?.Invoke(this, EventArgs.Empty);
        _toolTip.SetToolTip(_tick, "Choose for splicing");

        _remove = MakeCornerButton("\u00D7");
        _remove.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        _toolTip.SetToolTip(_remove, "Remove");

        var menu = new ContextMenuStrip();
        menu.Items.Add("Re&name", null, (_, _) => BeginRename());
        menu.Items.Add("Re&move", null, (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty));
        ContextMenuStrip = menu;

        ShowName();
    }

    private Button MakeCornerButton(string text)
    {
        int size = LogicalToDeviceUnits(22);
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            Cursor = Cursors.Default,
            Size = new Size(size, size),
            Padding = Padding.Empty,
        };
        button.FlatAppearance.BorderColor = Color.Gray;
        Controls.Add(button);
        return button;
    }

    private int Inset => LogicalToDeviceUnits(4);

    private Rectangle NameArea
    {
        get
        {
            int height = Font.Height + LogicalToDeviceUnits(4);
            return new Rectangle(Inset, Height - Inset - height, Math.Max(0, Width - 2 * Inset), height);
        }
    }

    /// <summary>True for the clip that is in the player.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    /// <summary>1 or 2 when chosen for splicing, in playing order; otherwise 0.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SpliceOrder
    {
        get => _spliceOrder;
        set
        {
            _spliceOrder = value;
            _tick.Text = value == 0 ? "" : value.ToString();
            _tick.BackColor = value == 0 ? Color.White : Accent;
            _tick.ForeColor = Color.White;
            ShowName();
        }
    }

    public void SetImage(Bitmap image)
    {
        _image?.Dispose();
        _image = image;
        Invalidate();
    }

    public void BeginRename()
    {
        if (_editor != null) return;
        var area = NameArea;
        var editor = new TextBox { Text = Clip.Name, Bounds = area, MaxLength = 150, AccessibleName = "Name" };
        editor.Top = Height - editor.Height; // text boxes choose their own height
        editor.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            e.SuppressKeyPress = true; // no beep
            EndRename(keep: e.KeyCode == Keys.Enter);
            Focus();
        };
        editor.LostFocus += (_, _) => EndRename(keep: true);
        _editor = editor;
        Controls.Add(editor);
        editor.BringToFront();
        editor.Focus();
        editor.SelectAll();
    }

    /// <summary>Finishes a rename, if one is under way.</summary>
    public void EndRename(bool keep)
    {
        if (_editor is not { } editor) return;
        _editor = null; // removing the box makes it lose focus, which would end the rename again
        string name = editor.Text.Trim();
        Controls.Remove(editor);
        editor.Dispose();
        if (!keep || name.Length == 0 || name == Clip.Name) return;
        Clip.Name = name;
        ShowName();
        Renamed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowName()
    {
        AccessibleName = Clip.Name;
        _tick.AccessibleName = (_spliceOrder == 0 ? "Choose for splicing: " : $"Chosen as video {_spliceOrder} for splicing: ") + Clip.Name;
        _remove!.AccessibleName = "Remove " + Clip.Name;
        _toolTip.SetToolTip(this, Clip.Name + "\nDouble-click the name to rename");
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_remove == null) return; // still being constructed
        _tick.Location = new Point(Inset, Inset);
        _remove.Location = new Point(Width - _remove.Width - Inset, Inset);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var nameArea = NameArea;
        var picture = new Rectangle(Inset, Inset, nameArea.Width, nameArea.Top - Inset);
        g.FillRectangle(Brushes.Black, picture);
        if (_image != null && picture.Width > 0 && picture.Height > 0)
        {
            double scale = Math.Min((double)picture.Width / _image.Width, (double)picture.Height / _image.Height);
            int w = (int)(_image.Width * scale), h = (int)(_image.Height * scale);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(_image, picture.X + (picture.Width - w) / 2, picture.Y + (picture.Height - h) / 2, w, h);
        }

        // The length keeps its place on the right however long the name is.
        string length = TimeText.Short(Clip.Duration);
        int lengthWidth = TextRenderer.MeasureText(g, length, Font).Width;
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, Clip.Name, Font, nameArea with { Width = nameArea.Width - lengthWidth }, ForeColor,
            flags | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, length, Font, nameArea, Color.DimGray, flags | TextFormatFlags.Right);

        if (_selected)
        {
            using var pen = new Pen(Accent, LogicalToDeviceUnits(3)) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }

    protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && NameArea.Contains(e.Location)) BeginRename();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        else if (e.KeyCode == Keys.F2) BeginRename();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _editor = null; // an unfinished rename is dropped
            _image?.Dispose();
            _tick.Font.Dispose();
            _toolTip.Dispose();
            ContextMenuStrip?.Dispose();
        }
        base.Dispose(disposing);
    }
}
