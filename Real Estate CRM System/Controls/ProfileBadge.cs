using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Signed-in user area: initials avatar, name, role and a chevron.</summary>
public sealed class ProfileBadge : InteractiveControl
{
    private string _displayName = string.Empty;
    private string _role = string.Empty;

    public ProfileBadge()
    {
        BackColor = Theme.White;
        AccessibleRole = AccessibleRole.PushButton;
        UpdateAccessibleName();
    }

    [Category("Appearance"), DefaultValue("")]
    public string DisplayName
    {
        get => _displayName;
        set
        {
            _displayName = value ?? string.Empty;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    [Category("Appearance"), DefaultValue("")]
    public string Role
    {
        get => _role;
        set
        {
            _role = value ?? string.Empty;
            UpdateAccessibleName();
            Invalidate();
        }
    }

    private void UpdateAccessibleName() =>
        AccessibleName = _displayName.Length == 0 ? "User profile" : $"Signed in as {_displayName}, {_role}";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        if (IsHovered)
        {
            Shapes.FillRounded(g, new RectangleF(0, 0, Width - 1, Height - 1), radius, Theme.SkyTint);
        }

        if (IsFocusVisible)
        {
            Surface.PaintFocusRing(g, this, ClientRectangle, radius);
        }

        int avatarSize = this.Px(36);
        int centerY = Height / 2;
        var avatar = new Rectangle(this.Px(4), centerY - avatarSize / 2, avatarSize, avatarSize);
        Avatar.Draw(g, avatar, Formatters.Initials(_displayName), Theme.GetFont(ThemeFont.SmallSemibold, this),
            Theme.BrandNavy, Theme.White);

        int textLeft = avatar.Right + this.Px(10);
        int chevronWidth = this.Px(24);
        int textWidth = Math.Max(0, Width - textLeft - chevronWidth);
        TextDraw.Draw(g, _displayName, Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(textLeft, centerY - this.Px(19), textWidth, this.Px(20)), Theme.TextPrimary);
        TextDraw.Draw(g, _role, Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(textLeft, centerY + this.Px(1), textWidth, this.Px(18)), Theme.TextMuted);

        TextDraw.Draw(g, Glyphs.ChevronDown, Theme.GetFont(ThemeFont.IconTiny, this),
            new Rectangle(Width - chevronWidth, 0, this.Px(16), Height), Theme.TextMuted, TextDraw.CenterMiddle);
    }
}
