using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// White content card (12px radius, 1px border, optional top brand accent bar) with optional title,
/// subtitle, header divider and header action link. Child controls sit below the header.
/// </summary>
public class CardPanel : Panel
{
    private readonly CardActionLink _link = new() { Visible = false };
    private readonly ToolTip _toolTip = new();
    private string _title = string.Empty;
    private string _subtitle = string.Empty;
    private string _lastToolTipText = string.Empty;
    private int _contentInset = Theme.Metrics.CardInset;
    private bool _showAccentStrip = true;

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Theme.White;

        _link.Click += (_, _) => ActionClicked?.Invoke(this, EventArgs.Empty);
        Controls.Add(_link);
    }

    /// <summary>Raised when the header link is activated (mouse, Enter or Space).</summary>
    public event EventHandler? ActionClicked;

    [Category("Appearance"), DefaultValue(true)]
    public bool ShowAccentStrip
    {
        get => _showAccentStrip;
        set
        {
            if (_showAccentStrip == value)
            {
                return;
            }

            _showAccentStrip = value;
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
            AccessibleName = _title;
            PerformLayout();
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
            AccessibleDescription = _subtitle;
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue("")]
    public string ActionText
    {
        get => _link.Text;
        set
        {
            _link.Text = value ?? string.Empty;
            _link.Visible = _link.Text.Length > 0;
            PerformLayout();
            Invalidate();
        }
    }

    [Category("Behavior"), DefaultValue(0)]
    public int ActionTabIndex
    {
        get => _link.TabIndex;
        set => _link.TabIndex = value;
    }

    /// <summary>Horizontal inset (logical px) for child content; rows with their own padding use less.</summary>
    [Category("Layout"), DefaultValue(Theme.Metrics.CardInset)]
    public int ContentInset
    {
        get => _contentInset;
        set
        {
            _contentInset = Math.Max(0, value);
            PerformLayout();
        }
    }

    private bool HasHeader => _title.Length > 0;

    public override Rectangle DisplayRectangle
    {
        get
        {
            int inset = this.Px(_contentInset);
            int top = HasHeader ? this.Px(Theme.Metrics.CardHeader) : this.Px(Theme.Metrics.CardInset);
            int bottom = this.Px(Theme.Metrics.CardBottomInset);
            return new Rectangle(inset, top, Math.Max(0, Width - inset * 2), Math.Max(0, Height - top - bottom));
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);

        if (_link.Visible)
        {
            var size = _link.GetIdealSize();
            int maxW = Math.Max(this.Px(40), Width - this.Px(24));
            int linkW = Math.Min(size.Width, maxW);
            _link.Bounds = new Rectangle(Width - this.Px(12) - linkW, this.Px(15), linkW, size.Height);
        }

        UpdateHeaderToolTip();
    }

    private void UpdateHeaderToolTip()
    {
        if (IsDisposed || Width <= 0 || !HasHeader)
        {
            return;
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int titleRight = _link.Visible ? _link.Left - this.Px(8) : Width - inset;
        int titleWidth = Math.Max(0, titleRight - inset);
        int subtitleWidth = Math.Max(0, Width - inset * 2);

        bool titleClipped = _title.Length > 0 && TextDraw.Measure(_title, Theme.GetFont(ThemeFont.CardTitle, this)).Width > titleWidth;
        bool subtitleClipped = _subtitle.Length > 0 && TextDraw.Measure(_subtitle, Theme.GetFont(ThemeFont.Small, this)).Width > subtitleWidth;

        string nextTip = (titleClipped || subtitleClipped)
            ? (_subtitle.Length > 0 ? $"{_title}\n{_subtitle}" : _title)
            : string.Empty;

        if (!string.Equals(nextTip, _lastToolTipText, StringComparison.Ordinal))
        {
            _lastToolTipText = nextTip;
            _toolTip.SetToolTip(this, string.IsNullOrEmpty(nextTip) ? null : nextTip);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, this, Theme.Border, showAccentStrip: _showAccentStrip);

        if (!HasHeader)
        {
            base.OnPaint(e);
            return;
        }

        int inset = this.Px(Theme.Metrics.CardInset);
        int titleRight = _link.Visible ? _link.Left - this.Px(8) : Width - inset;
        int titleWidth = Math.Max(0, titleRight - inset);
        int subtitleWidth = Math.Max(0, Width - inset * 2);

        TextDraw.Draw(g, _title, Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(inset, this.Px(15), titleWidth, this.Px(25)), Theme.TextPrimary);
        TextDraw.Draw(g, _subtitle, Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(inset, this.Px(41), subtitleWidth, this.Px(19)), Theme.TextSecondary);

        int dividerY = this.Px(68);
        if (Width > inset * 2 && Height > dividerY)
        {
            using var dividerPen = new Pen(Theme.Divider);
            g.DrawLine(dividerPen, inset, dividerY, Width - inset, dividerY);
        }

        base.OnPaint(e);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        PerformLayout();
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
