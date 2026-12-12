using System.ComponentModel;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Reusable transparent WinForms control rendering a <see cref="LoyaltyTierEmblem"/> award badge
/// cleanly across dialogs, cards, and summary strips at any DPI or size tier.
/// </summary>
public sealed class LoyaltyTierEmblemControl : Control
{
    private string? _tierCode;
    private LoyaltyEmblemSize _emblemSize = LoyaltyEmblemSize.Medium;
    private bool _alignRight;

    public LoyaltyTierEmblemControl()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        TabStop = false;
    }

    [Category("Appearance"), DefaultValue(null)]
    public string? TierCode
    {
        get => _tierCode;
        set
        {
            if (string.Equals(_tierCode, value, StringComparison.Ordinal))
            {
                return;
            }

            _tierCode = value;
            AccessibleName = LoyaltyTierEmblem.TryParseTier(value, out var tier)
                ? $"{LoyaltyTierEmblem.GetDisplayLabel(tier)} Loyalty Tier Emblem"
                : string.Empty;
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue(LoyaltyEmblemSize.Medium)]
    public LoyaltyEmblemSize EmblemSize
    {
        get => _emblemSize;
        set
        {
            if (_emblemSize == value)
            {
                return;
            }

            _emblemSize = value;
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue(false)]
    public bool AlignRight
    {
        get => _alignRight;
        set
        {
            if (_alignRight == value)
            {
                return;
            }

            _alignRight = value;
            Invalidate();
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (!LoyaltyTierEmblem.TryParseTier(_tierCode, out var tier))
        {
            return Size.Empty;
        }

        return LoyaltyTierEmblem.MeasureSize(this, tier, _emblemSize);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!LoyaltyTierEmblem.TryParseTier(_tierCode, out var tier))
        {
            return;
        }

        GraphicsQuality.Apply(e.Graphics);
        int anchorX = _alignRight ? Width - 1 : 0;
        LoyaltyTierEmblem.Draw(
            e.Graphics,
            this,
            tier,
            anchorX,
            Height / 2,
            _emblemSize,
            alignRight: _alignRight,
            maxWidth: Width);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }
}
