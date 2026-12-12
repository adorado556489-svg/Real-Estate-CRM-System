using RealEstate.desktop.Controls;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms.Helpers;

/// <summary>
/// Helpers for sizing and positioning modal WinForms dialogs inside the active Windows working area
/// across resolutions and DPI scaling factors.
/// </summary>
internal static class ResponsiveDialogLayout
{
    public static Rectangle GetWorkingArea(Form dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        Control? anchor = dialog.Owner ?? Form.ActiveForm;
        if (anchor is { IsDisposed: false })
        {
            return Screen.FromControl(anchor).WorkingArea;
        }

        if (dialog.IsHandleCreated)
        {
            return Screen.FromControl(dialog).WorkingArea;
        }

        return Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
    }

    public static Size GetFrameChromeSize(Form dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        if (dialog.IsHandleCreated)
        {
            int frameW = dialog.Width - dialog.ClientSize.Width;
            int frameH = dialog.Height - dialog.ClientSize.Height;
            if (frameW >= 0 && frameH > 0)
            {
                return new Size(frameW, frameH);
            }
        }

        Size border = dialog.FormBorderStyle is FormBorderStyle.Sizable or FormBorderStyle.SizableToolWindow
            ? SystemInformation.FrameBorderSize
            : SystemInformation.FixedFrameBorderSize;

        int estimatedW = Math.Max(dialog.Px(16), border.Width * 2);
        int estimatedH = Math.Max(dialog.Px(39), SystemInformation.CaptionHeight + border.Height * 2);
        return new Size(estimatedW, estimatedH);
    }

    public static Size GetMaxClientSize(Form dialog, int marginLogical = 24)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        Rectangle wa = GetWorkingArea(dialog);
        Size chrome = GetFrameChromeSize(dialog);
        int margin = dialog.Px(marginLogical);

        int maxOuterW = Math.Max(dialog.Px(340), wa.Width - margin * 2);
        int maxOuterH = Math.Max(dialog.Px(280), wa.Height - margin * 2);

        return new Size(
            Math.Max(dialog.Px(300), maxOuterW - chrome.Width),
            Math.Max(dialog.Px(220), maxOuterH - chrome.Height));
    }

    public static void CenterAndClampToWorkingArea(Form dialog, bool recenterOnParent)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (dialog.IsDisposed || dialog.WindowState != FormWindowState.Normal)
        {
            return;
        }

        Rectangle wa = GetWorkingArea(dialog);
        int x = dialog.Left;
        int y = dialog.Top;

        if (recenterOnParent)
        {
            Rectangle reference = dialog.Owner is { IsDisposed: false } owner
                ? owner.Bounds
                : wa;

            x = reference.Left + (reference.Width - dialog.Width) / 2;
            y = reference.Top + (reference.Height - dialog.Height) / 2;
        }

        int maxX = Math.Max(wa.Left, wa.Right - dialog.Width);
        int maxY = Math.Max(wa.Top, wa.Bottom - dialog.Height);
        int clampedX = Math.Clamp(x, wa.Left, maxX);
        int clampedY = Math.Clamp(y, wa.Top, maxY);

        if (clampedX != dialog.Left || clampedY != dialog.Top)
        {
            dialog.Location = new Point(clampedX, clampedY);
        }
    }

    /// <summary>
    /// Ensures a Sizable dialog clamps its MinimumSize and initial ClientSize to the Windows working area,
    /// centers relative to its parent on Load, and re-clamps cleanly on DPI changes.
    /// </summary>
    public static void AttachResponsiveSizing(
        Form dialog,
        int preferredLogicalWidth,
        int preferredLogicalHeight,
        int minLogicalWidth,
        int minLogicalHeight)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        void Fit(bool recenter)
        {
            if (dialog.IsDisposed)
            {
                return;
            }

            Rectangle wa = GetWorkingArea(dialog);
            Size maxClient = GetMaxClientSize(dialog);

            int maxOuterW = Math.Max(dialog.Px(320), wa.Width - dialog.Px(32));
            int maxOuterH = Math.Max(dialog.Px(260), wa.Height - dialog.Px(32));
            int minW = Math.Min(dialog.Px(minLogicalWidth), maxOuterW);
            int minH = Math.Min(dialog.Px(minLogicalHeight), maxOuterH);
            dialog.MinimumSize = new Size(Math.Min(wa.Width, minW), Math.Min(wa.Height, minH));

            int targetW = Math.Min(dialog.Px(preferredLogicalWidth), maxClient.Width);
            int targetH = Math.Min(dialog.Px(preferredLogicalHeight), maxClient.Height);

            if (recenter)
            {
                dialog.ClientSize = new Size(targetW, targetH);
                CenterAndClampToWorkingArea(dialog, recenterOnParent: true);
            }
            else if (!dialog.IsHandleCreated)
            {
                dialog.ClientSize = new Size(targetW, targetH);
            }
            else
            {
                int clampedW = Math.Min(dialog.ClientSize.Width, maxClient.Width);
                int clampedH = Math.Min(dialog.ClientSize.Height, maxClient.Height);
                if (clampedW != dialog.ClientSize.Width || clampedH != dialog.ClientSize.Height)
                {
                    dialog.ClientSize = new Size(clampedW, clampedH);
                }

                CenterAndClampToWorkingArea(dialog, recenterOnParent: false);
            }
        }

        Fit(recenter: false);
        dialog.Load += (_, _) => Fit(recenter: true);
        dialog.DpiChanged += (_, _) => Fit(recenter: false);
    }
}

/// <summary>
/// Reusable two-region dialog shell with an AutoScroll body canvas and a docked fixed bottom footer
/// so action buttons always stay accessible within the Windows working area.
/// </summary>
internal sealed class ResponsiveDialogShell
{
    private readonly Form _dialog;
    private readonly int _preferredClientWidthLogical;
    private readonly int _minClientWidthLogical;
    private readonly BufferedPanel _bodyScrollHost;
    private readonly BufferedPanel _bodyCanvas;
    private readonly BufferedPanel _footerPanel;

    private Action? _lastRelayout;
    private bool _hasCenteredOnLoad;
    private bool _isUpdating;

    public BufferedPanel BodyScrollHost => _bodyScrollHost;
    public BufferedPanel BodyCanvas => _bodyCanvas;
    public BufferedPanel FooterPanel => _footerPanel;

    public ResponsiveDialogShell(
        Form dialog,
        int preferredClientWidthLogical,
        int minClientWidthLogical = 420,
        Color? bodyBackColor = null,
        Color? footerBackColor = null)
    {
        _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
        _preferredClientWidthLogical = preferredClientWidthLogical;
        _minClientWidthLogical = minClientWidthLogical;

        Color bodyColor = bodyBackColor ?? Theme.Ivory;
        Color footerColor = footerBackColor ?? Theme.Ivory;

        _bodyScrollHost = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = false,
            BackColor = bodyColor,
        };

        _bodyCanvas = new BufferedPanel
        {
            Location = Point.Empty,
            BackColor = bodyColor,
        };
        _bodyScrollHost.Controls.Add(_bodyCanvas);

        _footerPanel = new BufferedPanel
        {
            Dock = DockStyle.Bottom,
            BackColor = footerColor,
        };
        _footerPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Divider);
            e.Graphics.DrawLine(pen, 0, 0, Math.Max(0, _footerPanel.Width - 1), 0);
        };

        _dialog.Controls.Add(_footerPanel);
        _dialog.Controls.Add(_bodyScrollHost);
        // Reserve the bottom footer strip before the DockStyle.Fill body fills remaining height.
        _footerPanel.SendToBack();
        _bodyScrollHost.BringToFront();

        _dialog.Load += (_, _) =>
        {
            if (_dialog.IsDisposed)
            {
                return;
            }

            _lastRelayout?.Invoke();
            _hasCenteredOnLoad = true;
            ResponsiveDialogLayout.CenterAndClampToWorkingArea(_dialog, recenterOnParent: true);
        };

        _dialog.DpiChanged += (_, _) =>
        {
            if (_dialog.IsDisposed)
            {
                return;
            }

            _lastRelayout?.Invoke();
            ResponsiveDialogLayout.CenterAndClampToWorkingArea(_dialog, recenterOnParent: false);
        };
    }

    public void ApplyLayout(
        Func<int, int> layoutBodyAtWidth,
        int footerHeight,
        Action<int> layoutFooterAtWidth)
    {
        ApplyLayout(layoutBodyAtWidth, () => footerHeight, layoutFooterAtWidth);
    }

    public void ApplyLayout(
        Func<int, int> layoutBodyAtWidth,
        Func<int> getFooterHeight,
        Action<int> layoutFooterAtWidth)
    {
        ArgumentNullException.ThrowIfNull(layoutBodyAtWidth);
        ArgumentNullException.ThrowIfNull(getFooterHeight);
        ArgumentNullException.ThrowIfNull(layoutFooterAtWidth);

        _lastRelayout = () => ApplyLayout(layoutBodyAtWidth, getFooterHeight, layoutFooterAtWidth);
        if (_isUpdating || _dialog.IsDisposed)
        {
            return;
        }

        _isUpdating = true;
        try
        {
            Size maxClient = ResponsiveDialogLayout.GetMaxClientSize(_dialog);
            int preferredW = _dialog.Px(_preferredClientWidthLogical);
            int minW = Math.Min(_dialog.Px(_minClientWidthLogical), maxClient.Width);
            int targetClientW = Math.Clamp(preferredW, minW, maxClient.Width);
            int footerHeight = Math.Max(0, getFooterHeight());

            _dialog.SuspendLayout();
            _bodyScrollHost.SuspendLayout();
            _bodyCanvas.SuspendLayout();
            _footerPanel.SuspendLayout();
            try
            {
                int contentH = Math.Max(0, layoutBodyAtWidth(targetClientW));
                bool needsScroll = (contentH + footerHeight) > maxClient.Height;

                if (needsScroll)
                {
                    int scrollW = SystemInformation.VerticalScrollBarWidth;
                    int innerW = Math.Max(_dialog.Px(260), targetClientW - scrollW);
                    contentH = Math.Max(0, layoutBodyAtWidth(innerW));

                    int scrollY = _bodyScrollHost.AutoScrollPosition.Y;
                    _bodyCanvas.Bounds = new Rectangle(0, scrollY, innerW, contentH);
                    _bodyScrollHost.AutoScroll = true;
                    _bodyScrollHost.AutoScrollMinSize = new Size(0, contentH);
                    _bodyScrollHost.VerticalScroll.SmallChange = _dialog.Px(24);
                    _footerPanel.Height = footerHeight;
                    layoutFooterAtWidth(targetClientW);
                    _dialog.ClientSize = new Size(targetClientW, maxClient.Height);
                }
                else
                {
                    _bodyScrollHost.AutoScrollPosition = Point.Empty;
                    _bodyScrollHost.AutoScrollMinSize = Size.Empty;
                    _bodyScrollHost.AutoScroll = false;
                    _bodyCanvas.Bounds = new Rectangle(0, 0, targetClientW, contentH);
                    _footerPanel.Height = footerHeight;
                    layoutFooterAtWidth(targetClientW);
                    _dialog.ClientSize = new Size(targetClientW, Math.Min(contentH + footerHeight, maxClient.Height));
                }
            }
            finally
            {
                _footerPanel.ResumeLayout(false);
                _bodyCanvas.ResumeLayout(false);
                _bodyScrollHost.ResumeLayout(false);
                _dialog.ResumeLayout(true);
            }

            _bodyCanvas.Invalidate();
            _footerPanel.Invalidate();

            if (_dialog.IsHandleCreated)
            {
                ResponsiveDialogLayout.CenterAndClampToWorkingArea(_dialog, recenterOnParent: !_hasCenteredOnLoad);
            }
        }
        finally
        {
            _isUpdating = false;
        }
    }

    public void ScrollControlIntoView(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (_dialog.IsDisposed || !control.Visible || !_bodyScrollHost.AutoScroll)
        {
            return;
        }

        _bodyScrollHost.ScrollControlIntoView(control);
    }
}
