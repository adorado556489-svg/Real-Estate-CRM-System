using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Page heading: optional uppercase eyebrow, semibold title and secondary subtitle.</summary>
public sealed class PageTitle : Control
{
    private readonly ToolTip _toolTip = new();
    private string _eyebrow = string.Empty;
    private string _title = string.Empty;
    private string _subtitle = string.Empty;
    private string _lastToolTipText = string.Empty;

    public PageTitle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Theme.Canvas;
        AccessibleRole = AccessibleRole.StaticText;
    }

    public static int RecommendedLogicalHeight(bool hasEyebrow) => hasEyebrow ? 76 : 64;

    [Category("Appearance"), DefaultValue("")]
    public string Eyebrow
    {
        get => _eyebrow;
        set
        {
            _eyebrow = value ?? string.Empty;
            UpdateAccessibleName();
            UpdateToolTip();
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
            UpdateToolTip();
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
            UpdateToolTip();
            Invalidate();
        }
    }

    private void UpdateAccessibleName() =>
        AccessibleName = _subtitle.Length == 0 ? _title : $"{_title} {_subtitle}";

    private void UpdateToolTip()
    {
        if (IsDisposed || Width <= 0)
        {
            return;
        }

        bool titleClipped = _title.Length > 0 && TextDraw.Measure(_title, Theme.GetFont(ThemeFont.PageTitle, this)).Width > Width;
        bool subtitleClipped = _subtitle.Length > 0 && TextDraw.Measure(_subtitle, Theme.GetFont(ThemeFont.Body, this)).Width > Width;
        string nextTip = (titleClipped || subtitleClipped)
            ? (_subtitle.Length > 0 ? $"{_title}\n{_subtitle}" : _title)
            : string.Empty;

        if (!string.Equals(nextTip, _lastToolTipText, StringComparison.Ordinal))
        {
            _lastToolTipText = nextTip;
            _toolTip.SetToolTip(this, string.IsNullOrEmpty(nextTip) ? null : nextTip);
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateToolTip();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        var titleFont = Theme.GetFont(ThemeFont.PageTitle, this);
        var subtitleFont = Theme.GetFont(ThemeFont.Body, this);
        int titleH = Math.Max(this.Px(35), TextDraw.Measure("Ag", titleFont).Height + this.Px(2));
        int subtitleH = Math.Max(this.Px(21), TextDraw.Measure("Ag", subtitleFont).Height + this.Px(2));

        if (_eyebrow.Length > 0)
        {
            var eyebrowFont = Theme.GetFont(ThemeFont.Eyebrow, this);
            int eyebrowH = Math.Max(this.Px(16), TextDraw.Measure("AG", eyebrowFont).Height + this.Px(1));
            TextDraw.Draw(g, _eyebrow, eyebrowFont,
                new Rectangle(0, 0, Width, eyebrowH), Theme.BrandBlue);
            int titleY = eyebrowH + this.Px(1);
            TextDraw.Draw(g, _title, titleFont,
                new Rectangle(0, titleY, Width, titleH), Theme.TextPrimary);
            int subtitleY = titleY + titleH + this.Px(1);
            TextDraw.Draw(g, _subtitle, subtitleFont,
                new Rectangle(0, subtitleY, Width, Math.Max(subtitleH, Height - subtitleY)), Theme.TextSecondary);
        }
        else
        {
            TextDraw.Draw(g, _title, titleFont,
                new Rectangle(0, 0, Width, titleH), Theme.TextPrimary);
            int subtitleY = titleH + this.Px(2);
            TextDraw.Draw(g, _subtitle, subtitleFont,
                new Rectangle(0, subtitleY, Width, Math.Max(subtitleH, Height - subtitleY)), Theme.TextSecondary);
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateToolTip();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}
