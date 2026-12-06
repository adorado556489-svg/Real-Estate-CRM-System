using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Page heading: optional uppercase eyebrow, semibold title and secondary subtitle.</summary>
public sealed class PageTitle : Control
{
    private string _eyebrow = string.Empty;
    private string _title = string.Empty;
    private string _subtitle = string.Empty;

    public PageTitle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.Canvas;
        AccessibleRole = AccessibleRole.StaticText;
    }

    [Category("Appearance"), DefaultValue("")]
    public string Eyebrow
    {
        get => _eyebrow;
        set
        {
            _eyebrow = value ?? string.Empty;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue("")]
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue("")]
    public string Subtitle
    {
        get => _subtitle;
        set
        {
            _subtitle = value ?? string.Empty;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    private void UpdateAccessibleName() =>
        AccessibleName = _subtitle.Length == 0 ? _title : $"{_title} {_subtitle}";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        if (_eyebrow.Length > 0)
        {
            TextDraw.Draw(g, _eyebrow, Theme.GetFont(ThemeFont.Eyebrow, this),
                new Rectangle(0, 0, Width, this.Px(16)), Theme.BrandBlue);
            TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.PageTitle, this),
                new Rectangle(0, this.Px(17), Width, this.Px(31)), Theme.TextPrimary);
            TextDraw.Draw(g, _subtitle, Theme.GetFont(ThemeFont.Body, this),
                new Rectangle(0, this.Px(50), Width, this.Px(20)), Theme.TextSecondary);
        }
        else
        {
            TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.PageTitle, this),
                new Rectangle(0, 0, Width, this.Px(34)), Theme.TextPrimary);
            TextDraw.Draw(g, _subtitle, Theme.GetFont(ThemeFont.Body, this),
                new Rectangle(0, this.Px(36), Width, this.Px(20)), Theme.TextSecondary);
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }
}
