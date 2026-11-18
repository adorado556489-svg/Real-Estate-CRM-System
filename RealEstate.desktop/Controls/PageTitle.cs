using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Page heading: serif title with a short secondary line (e.g. the date).</summary>
public sealed class PageTitle : Control
{
    private string _title = string.Empty;
    private string _subtitle = string.Empty;

    public PageTitle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.Ivory;
        AccessibleRole = AccessibleRole.StaticText;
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

        TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.PageTitle, this),
            new Rectangle(0, 0, Width, this.Px(38)), Theme.TextPrimary);
        TextDraw.Draw(g, _subtitle, Theme.GetFont(ThemeFont.Body, this),
            new Rectangle(0, this.Px(40), Width, this.Px(22)), Theme.TextSecondary);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }
}
