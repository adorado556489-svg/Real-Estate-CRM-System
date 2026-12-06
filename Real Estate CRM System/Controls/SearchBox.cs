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
    private bool _isHovered;

    public SearchBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Theme.White;
        Cursor = Cursors.IBeam;
        TabStop = false;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = "Search";

        _textBox.BackColor = Theme.White;
        _textBox.ForeColor = Theme.TextPrimary;
        _textBox.GotFocus += (_, _) => Invalidate();
        _textBox.LostFocus += (_, _) => Invalidate();
        _textBox.MouseEnter += (_, _) => SetHovered(true);
        _textBox.MouseLeave += (_, _) => SetHovered(false);
        Controls.Add(_textBox);
        ApplyFont();
    }

    private void SetHovered(bool hovered)
    {
        if (_isHovered != hovered)
        {
            _isHovered = hovered;
            Invalidate();
        }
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

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        if (Width <= 2 || Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);

        bool focused = _textBox.Focused;
        float borderWidth = focused ? this.PxF(1.75f) : 1f;
        float inset = borderWidth / 2f;
        float radius = this.PxF(Theme.Radius.Control);
        Color borderColor = focused
            ? Theme.FocusBlue
            : _isHovered
                ? Theme.BorderHover
                : Theme.Border;

        using (var path = Shapes.RoundedRect(
            new RectangleF(inset, inset, Width - borderWidth - 0.5f, Height - borderWidth - 0.5f), radius))
        using (var fill = new SolidBrush(Theme.White))
        using (var border = new Pen(borderColor, borderWidth))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        TextDraw.Draw(g, Glyphs.Search, Theme.GetFont(ThemeFont.IconSmall, this),
            new Rectangle(this.Px(14), 0, this.Px(16), Height),
            focused ? Theme.BrandBlue : Theme.TextMuted, TextDraw.CenterMiddle);

        // Shortcut hint (visual only; Ctrl+K is handled by the main form).
        Shapes.FillRounded(g, _hintBounds, this.PxF(Theme.Radius.Small), Theme.SurfaceSubtle);
        using (var hintPath = Shapes.RoundedRect(new RectangleF(_hintBounds.X + 0.5f, _hintBounds.Y + 0.5f, _hintBounds.Width - 1f, _hintBounds.Height - 1f), this.PxF(Theme.Radius.Small)))
        using (var hintPen = new Pen(Theme.Divider))
        {
            g.DrawPath(hintPen, hintPath);
        }
        TextDraw.Draw(g, ShortcutHint, Theme.GetFont(ThemeFont.Small, this), _hintBounds, Theme.TextMuted, TextDraw.CenterMiddle);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyFont();
        PerformLayout();
        Invalidate();
    }
}
