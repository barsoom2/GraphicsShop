using System.ComponentModel;

namespace GraphicsShop;

/// <summary>Edits a title. DialogResult.Abort means that it should be removed.</summary>
public class TitleDialog : Form
{
    private readonly TextTitle _original;
    private readonly TimeSpan _clipLength;
    private readonly TextBox _text = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, Height = 60, ScrollBars = ScrollBars.Vertical };
    private readonly ComboBox _font = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown _size = new() { Minimum = 10, Maximum = 1000, Width = 90 };
    private readonly NumericUpDown _start = new() { DecimalPlaces = 1, Increment = 0.1m, Width = 90 };
    private readonly NumericUpDown _length = new() { DecimalPlaces = 1, Increment = 0.1m, Width = 90 };
    private readonly NumericUpDown _stay = new() { DecimalPlaces = 1, Increment = 0.1m, Width = 90 };
    private readonly decimal _shownStart;
    private readonly decimal _shownLength;
    private readonly decimal _shownStay;

    /// <summary>The edited title, once the dialog has been closed with OK.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TextTitle Result { get; private set; }

    public TitleDialog(TextTitle title, TimeSpan clipLength)
    {
        Result = _original = title;
        _clipLength = clipLength;

        SuspendLayout(); // scaling is applied to the finished window by ResumeLayout below
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Text Overlay";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 280);

        foreach (var family in FontFamily.Families) _font.Items.Add(family.Name);
        _text.Text = title.Text.ReplaceLineEndings();
        if (!_font.Items.Contains(title.Font)) _font.Items.Add(title.Font);
        _font.SelectedItem = title.Font;
        _size.Value = Math.Clamp((decimal)title.Size, _size.Minimum, _size.Maximum);
        decimal total = Math.Max(0.1m, Seconds(clipLength));
        _start.Maximum = total - 0.1m;
        _length.Maximum = _stay.Maximum = total;
        _start.Value = Math.Clamp(Seconds(title.ShownFrom), 0, _start.Maximum);
        // What is left of each part, if splitting has cut some of the title off.
        var settled = title.SettledFrom < title.ShownFrom ? title.ShownFrom
            : title.SettledFrom > title.ShownTo ? title.ShownTo : title.SettledFrom;
        _length.Value = Math.Clamp(Seconds(settled - title.ShownFrom), 0, total);
        _stay.Value = Math.Clamp(Seconds(title.ShownTo - settled), 0, total);
        _shownStart = _start.Value;
        _shownLength = _length.Value;
        _shownStay = _stay.Value;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Size = ClientSize, // without a real starting size, the fields get squashed before docking applies
            Padding = new Padding(10),
            ColumnCount = 2,
            RowCount = 7,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        AddRow("&Text:", _text);
        AddRow("&Font:", _font);
        AddRow("&Size:", _size);
        AddRow("&Appears at (seconds):", _start);
        AddRow("S&hrinks over (seconds):", _length);
        AddRow("Sta&y for (seconds):", _stay);

        var ok = new Button { Text = "OK", Size = new Size(90, 30) };
        var cancel = new Button { Text = "Cancel", Size = new Size(90, 30), DialogResult = DialogResult.Cancel };
        var remove = new Button { Text = "&Remove", Size = new Size(90, 30), DialogResult = DialogResult.Abort };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(remove);
        layout.Controls.Add(buttons, 0, 6);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);

        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Accept();
        Shown += (_, _) => { _text.Focus(); _text.SelectAll(); };
        ResumeLayout(false);
        PerformLayout();

        void AddRow(string label, Control field)
        {
            int row = layout.Controls.Count / 2;
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, 0, row);
            layout.Controls.Add(field, 1, row);
        }
    }

    private static decimal Seconds(TimeSpan time) => Math.Round((decimal)time.TotalSeconds, 1);

    private void Accept()
    {
        if (string.IsNullOrWhiteSpace(_text.Text))
        {
            MessageBox.Show(this, "Please enter some text, or click Remove to delete this title.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (_length.Value + _stay.Value < 0.1m)
        {
            MessageBox.Show(this, "Please give the text some time to shrink or to stay.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Result = _original with { Text = _text.Text.Trim().ReplaceLineEndings("\n"), Font = (string)_font.SelectedItem!, Size = (double)_size.Value };
        if (_start.Value != _shownStart || _length.Value != _shownLength || _stay.Value != _shownStay)
        {
            // New times make it a whole title again, if splitting had cut part of it off.
            var start = TimeSpan.FromSeconds((double)_start.Value);
            var length = TimeSpan.FromSeconds((double)_length.Value);
            var stay = TimeSpan.FromSeconds((double)_stay.Value);
            // Nothing can be shown after the video ends.
            if (start + length > _clipLength) length = _clipLength - start;
            if (start + length + stay > _clipLength) stay = _clipLength - start - length;
            Result = Result with { Start = start, Length = length, Stay = stay, CutFromStart = default, CutFromEnd = default };
        }
        DialogResult = DialogResult.OK;
    }
}
