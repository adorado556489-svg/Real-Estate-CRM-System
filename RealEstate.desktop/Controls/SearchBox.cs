using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Rounded search field with a search icon and a "Ctrl+K" shortcut hint.</summary>
public sealed class SearchBox : Control
{
    public const string DefaultPlaceholder = "Search properties, leads, clients...";
    private const string ShortcutHint = "Ctrl+K";

    private readonly TextBox _textBox = new()
    {
        BorderStyle = BorderStyle.None,
        PlaceholderText = DefaultPlaceholder,
        AccessibleName = "Search properties, leads and clients",
        AccessibleDescription = "Shortcut: Ctrl+K",
        TabIndex = 0,
    };

    private Rectangle _hintBounds;

    public SearchBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Theme.Ivory;
        Cursor = Cursors.IBeam;
        TabStop = false;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = "Search";

        _textBox.BackColor = Theme.White;
        _textBox.ForeColor = Theme.TextPrimary;
        _textBox.GotFocus += (_, _) => Invalidate();
        _textBox.LostFocus += (_, _) => Invalidate();
        Controls.Add(_textBox);
        ApplyFont();
    }

    [Category("Appearance"), DefaultValue(DefaultPlaceholder)]
    public string Placeholder
    {
        get => _textBox.PlaceholderText;
        set => _textBox.PlaceholderText = value ?? string.Empty;
    }

    public void FocusInput()
    {
        _textBox.Focus();
        _textBox.SelectAll();
    }

    private void ApplyFont()
    {
        var font = Theme.GetFont(ThemeFont.Body, this);
        if (!ReferenceEquals(_textBox.Font, font))
        {
            _textBox.Font = font;
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);

        var hintSize = TextDraw.Measure(ShortcutHint, Theme.GetFont(ThemeFont.Small, this));
        int hintWidth = hintSize.Width + this.Px(12);
        int hintHeight = this.Px(22);
        _hintBounds = new Rectangle(Width - this.Px(9) - hintWidth, (Height - hintHeight) / 2, hintWidth, hintHeight);

        int textLeft = this.Px(38);
        int textHeight = _textBox.PreferredHeight;
        _textBox.Bounds = new Rectangle(textLeft, (Height - textHeight) / 2,
            Math.Max(0, _hintBounds.Left - this.Px(8) - textLeft), textHeight);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _textBox.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        bool focused = _textBox.Focused;
        float radius = this.PxF(Theme.Radius.Control);
        using (var path = Shapes.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), radius))
        using (var fill = new SolidBrush(Theme.White))
        using (var border = new Pen(focused ? Theme.AccentStrong : Theme.Border, focused ? this.PxF(1.5f) : 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        TextDraw.Draw(g, Glyphs.Search, Theme.GetFont(ThemeFont.IconSmall, this),
            new Rectangle(this.Px(14), 0, this.Px(16), Height), Theme.Taupe, TextDraw.CenterMiddle);

        // Shortcut hint (visual only; Ctrl+K is handled by the main form).
        Shapes.FillRounded(g, _hintBounds, this.PxF(4), Theme.Ivory);
        using (var hintPath = Shapes.RoundedRect(new RectangleF(_hintBounds.X + 0.5f, _hintBounds.Y + 0.5f, _hintBounds.Width - 1f, _hintBounds.Height - 1f), this.PxF(4)))
        using (var hintPen = new Pen(Theme.Border))
        {
            g.DrawPath(hintPen, hintPath);
        }
        TextDraw.Draw(g, ShortcutHint, Theme.GetFont(ThemeFont.Small, this), _hintBounds, Theme.TextSecondary, TextDraw.CenterMiddle);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyFont();
        PerformLayout();
        Invalidate();
    }
}
