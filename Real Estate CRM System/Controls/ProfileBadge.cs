using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Signed-in user area: initials avatar, name, role and a chevron.</summary>
public sealed class ProfileBadge : InteractiveControl
{
    private readonly ToolTip _toolTip = new();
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

    public int GetRecommendedWidth()
    {
        int nameW = TextDraw.Measure(_displayName, Theme.GetFont(ThemeFont.BodySemibold, this)).Width;
        int roleW = TextDraw.Measure(_role, Theme.GetFont(ThemeFont.Small, this)).Width;
        int chevronW = Enabled ? this.Px(24) : this.Px(10);
        int textW = Math.Max(nameW, roleW);
        return Math.Clamp(this.Px(4 + 36 + 10) + textW + chevronW, this.Px(180), this.Px(268));
    }

    private void UpdateAccessibleName()
    {
        AccessibleName = _displayName.Length == 0 ? "User profile" : $"Signed in as {_displayName}, {_role}";
        if (!IsDisposed)
        {
            string tip = _displayName.Length == 0
                ? string.Empty
                : (_role.Length > 0 ? $"{_displayName}\n{_role}" : _displayName);
            _toolTip.SetToolTip(this, string.IsNullOrEmpty(tip) ? null : tip);
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        GraphicsQuality.Apply(g);

        float radius = this.PxF(Theme.Radius.Control);
        if (Enabled && IsHovered)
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
            Theme.Midnight, Theme.Champagne);

        int textLeft = avatar.Right + this.Px(10);
        int chevronWidth = Enabled ? this.Px(24) : this.Px(8);
        int textWidth = Math.Max(0, Width - textLeft - chevronWidth);
        TextDraw.Draw(g, _displayName, Theme.GetFont(ThemeFont.BodySemibold, this),
            new Rectangle(textLeft, centerY - this.Px(19), textWidth, this.Px(20)), Theme.TextPrimary);
        TextDraw.Draw(g, _role, Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(textLeft, centerY + this.Px(1), textWidth, this.Px(18)), Theme.TextMuted);

        if (Enabled)
        {
            TextDraw.Draw(g, Glyphs.ChevronDown, Theme.GetFont(ThemeFont.IconTiny, this),
                new Rectangle(Width - chevronWidth, 0, this.Px(16), Height), Theme.TextMuted, TextDraw.CenterMiddle);
        }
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
