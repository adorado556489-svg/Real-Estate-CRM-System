using System.Drawing.Drawing2D;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Corporate WinForms sign-in window authenticating company staff via POST /auth/login
/// into the strictly in-memory UserSession. Uses ApiConnectionSettings internally without
/// exposing server configuration or self-registration controls.
/// </summary>
public sealed class LoginForm : Form
{
    private const int CardPadTop = 22;
    private const int CardLogoSize = 58;

    private static readonly int SystemDpi = ReadSystemDpi();

    private readonly LoginController _controller;
    private readonly CancellationTokenSource _formCts = new();
    private readonly List<Font> _ownedFonts = [];

    private readonly LoginCardPanel _card;
    private readonly Label _lblEyebrow;
    private readonly Label _lblBrandTagline;
    private readonly Label _lblHeading;
    private readonly Label _lblSubtitle;
    private readonly Label _lblEmail;
    private readonly LoginInputContainer _emailInputBox;
    private readonly TextBox _txtEmail;
    private readonly Label _lblPassword;
    private readonly LoginInputContainer _passwordInputBox;
    private readonly TextBox _txtPassword;
    private readonly InlineToggleButton _btnTogglePassword;
    private readonly ErrorBannerPanel _errorBanner;
    private readonly Label _lblError;
    private readonly LoginPrimaryButton _btnSignIn;
    private readonly Label _lblAdminNotice;

    private Font? _eyebrowFont;
    private Font? _taglineFont;
    private Font? _headingFont;
    private Font? _subtitleFont;
    private Font? _labelFont;
    private Font? _inputFont;
    private Font? _toggleFont;
    private Font? _errorFont;
    private Font? _buttonFont;
    private Font? _noticeFont;

    private int _headerDividerY;
    private int _footerDividerY;
    private bool _layingOut;
    private bool _isSubmitting;
    private bool _passwordVisible;

    public LoginForm(CrmApiClient api, UserSession session)
        : this(new LoginController(
            api ?? throw new ArgumentNullException(nameof(api)),
            session ?? throw new ArgumentNullException(nameof(session))))
    {
    }

    public LoginForm(LoginController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BrandLogo.ApplyWindowIcon(this);
        BackColor = Theme.Ivory;

        Text = $"{AppInfo.ApplicationName} — Sign In";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = true;
        MinimizeBox = true;

        var workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        int minWidth = Math.Min(this.Px(460), Math.Max(360, workingArea.Width - 32));
        int minHeight = Math.Min(this.Px(580), Math.Max(440, workingArea.Height - 32));
        MinimumSize = new Size(minWidth, minHeight);

        int initialWidth = Math.Min(this.Px(900), Math.Max(minWidth, workingArea.Width - this.Px(48)));
        int initialHeight = Math.Min(this.Px(680), Math.Max(minHeight, workingArea.Height - this.Px(48)));
        ClientSize = new Size(initialWidth, initialHeight);

        _card = new LoginCardPanel();
        _card.Paint += OnCardPaint;

        _lblEyebrow = new Label
        {
            Text = Theme.Track(AppInfo.BrandName),
            ForeColor = Theme.Bronze,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.BottomCenter,
        };

        _lblBrandTagline = new Label
        {
            Text = AppInfo.BrandTagline,
            ForeColor = Theme.TextMuted,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
        };

        _lblHeading = new Label
        {
            Text = "Sign in to your account",
            ForeColor = Theme.Midnight,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
        };

        _lblSubtitle = new Label
        {
            Text = "Enter your company credentials to access your workspace.",
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
        };

        _lblEmail = new Label
        {
            Text = "Email Address",
            ForeColor = Theme.Midnight,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _txtEmail = new TextBox
        {
            MaxLength = 256,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.PureWhite,
            ForeColor = Theme.Midnight,
            PlaceholderText = "name@company.com",
            AccessibleName = "Email address",
            TabIndex = 0,
        };

        _emailInputBox = new LoginInputContainer(_txtEmail, trailingControl: null)
        {
            TabIndex = 0,
        };

        _lblPassword = new Label
        {
            Text = "Password",
            ForeColor = Theme.Midnight,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _txtPassword = new TextBox
        {
            MaxLength = 128,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.PureWhite,
            ForeColor = Theme.Midnight,
            PlaceholderText = "Enter your password",
            UseSystemPasswordChar = true,
            AccessibleName = "Password",
            TabIndex = 0,
        };

        _btnTogglePassword = new InlineToggleButton
        {
            Text = "Show",
            AccessibleName = "Show password",
            TabIndex = 1,
        };
        _btnTogglePassword.Click += (_, _) => TogglePasswordVisibility();

        _passwordInputBox = new LoginInputContainer(_txtPassword, _btnTogglePassword)
        {
            TabIndex = 1,
        };

        _txtEmail.TextChanged += (_, _) =>
        {
            _emailInputBox.SetInvalid(false);
            ClearError();
        };
        _txtPassword.TextChanged += (_, _) =>
        {
            _passwordInputBox.SetInvalid(false);
            ClearError();
        };

        _errorBanner = new ErrorBannerPanel
        {
            Visible = false,
        };

        _lblError = new Label
        {
            AutoSize = false,
            UseMnemonic = false,
            ForeColor = Theme.ErrorText,
            BackColor = Theme.ErrorFill,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _errorBanner.Controls.Add(_lblError);

        _btnSignIn = new LoginPrimaryButton
        {
            Text = "Sign In",
            TabIndex = 2,
        };
        _btnSignIn.Click += async (_, _) => await SubmitLoginAsync();

        _lblAdminNotice = new Label
        {
            Text = "Company-provisioned accounts only. Contact your administrator for account access or assistance.",
            ForeColor = Theme.TextMuted,
            BackColor = Theme.PureWhite,
            AutoSize = false,
            TextAlign = ContentAlignment.TopCenter,
        };

        _card.Controls.AddRange([
            _lblEyebrow,
            _lblBrandTagline,
            _lblHeading,
            _lblSubtitle,
            _lblEmail,
            _emailInputBox,
            _lblPassword,
            _passwordInputBox,
            _errorBanner,
            _btnSignIn,
            _lblAdminNotice,
        ]);

        Controls.Add(_card);

        RebuildFonts();
        LayoutControls();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && !_btnTogglePassword.Focused)
        {
            if (!_isSubmitting)
            {
                _ = SubmitLoginAsync();
            }

            return true;
        }

        if (keyData == Keys.Escape && !_isSubmitting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _txtEmail.Focus();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        LayoutControls();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutControls();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        RebuildFonts();
        LayoutControls();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var rect = ClientRectangle;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        using var bgBrush = new SolidBrush(Theme.Ivory);
        e.Graphics.FillRectangle(bgBrush, rect);

        // Restrained top Gold brand hairline
        using var goldBrush = new SolidBrush(Theme.RoyalGold);
        e.Graphics.FillRectangle(goldBrush, 0, 0, rect.Width, this.Px(3));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _txtPassword.Text = string.Empty;
        _formCts.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _formCts.Dispose();
        }

        base.Dispose(disposing);

        if (disposing)
        {
            DisposeOwnedFonts();
        }
    }

    private void RebuildFonts()
    {
        var previousFonts = _ownedFonts.ToArray();
        _ownedFonts.Clear();

        _eyebrowFont = CreateScaledFont("Segoe UI Semibold", 8.25f);
        _taglineFont = CreateScaledFont("Segoe UI", 8.75f);
        _headingFont = CreateScaledFont("Segoe UI Semibold", 16.5f);
        _subtitleFont = CreateScaledFont("Segoe UI", 9.5f);
        _labelFont = CreateScaledFont("Segoe UI Semibold", 9f);
        _inputFont = CreateScaledFont("Segoe UI", 10.5f);
        _toggleFont = CreateScaledFont("Segoe UI Semibold", 8.5f);
        _errorFont = CreateScaledFont("Segoe UI", 8.75f);
        _buttonFont = CreateScaledFont("Segoe UI Semibold", 10.5f);
        _noticeFont = CreateScaledFont("Segoe UI", 8.5f);

        _lblEyebrow.Font = _eyebrowFont;
        _lblBrandTagline.Font = _taglineFont;
        _lblHeading.Font = _headingFont;
        _lblSubtitle.Font = _subtitleFont;
        _lblEmail.Font = _labelFont;
        _txtEmail.Font = _inputFont;
        _lblPassword.Font = _labelFont;
        _txtPassword.Font = _inputFont;
        _btnTogglePassword.Font = _toggleFont;
        _lblError.Font = _errorFont;
        _btnSignIn.Font = _buttonFont;
        _lblAdminNotice.Font = _noticeFont;

        foreach (var oldFont in previousFonts)
        {
            oldFont.Dispose();
        }
    }

    private Font CreateScaledFont(string family, float pointSize)
    {
        int dpi = Math.Max(96, DeviceDpi);
        var font = new Font(family, pointSize * dpi / SystemDpi, FontStyle.Regular, GraphicsUnit.Point);
        _ownedFonts.Add(font);
        return font;
    }

    private void DisposeOwnedFonts()
    {
        foreach (var font in _ownedFonts)
        {
            font.Dispose();
        }

        _ownedFonts.Clear();
    }

    private void LayoutControls()
    {
        if (_card is null || _layingOut || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        _layingOut = true;
        try
        {
            int outerPad = this.Px(18);
            int cardWidth = Math.Min(this.Px(450), Math.Max(this.Px(340), ClientSize.Width - outerPad * 2));
            int padX = this.Px(36);
            int padTop = this.Px(CardPadTop);
            int padBottom = this.Px(20);
            int innerWidth = Math.Max(this.Px(240), cardWidth - padX * 2);

            int y = padTop;

            // Prominent official Gold A logo sits centered in OnCardPaint at top of Pure White card
            int logoSize = this.Px(CardLogoSize);
            y += logoSize + this.Px(8);

            _lblEyebrow.Bounds = new Rectangle(padX, y, innerWidth, this.Px(18));
            _lblBrandTagline.Bounds = new Rectangle(padX, _lblEyebrow.Bottom + this.Px(2), innerWidth, this.Px(18));
            y = _lblBrandTagline.Bottom + this.Px(10);

            _headerDividerY = y;
            y += this.Px(14);

            // Heading and subtitle
            int headingH = MeasureWrappedHeight(_lblHeading.Text, _lblHeading.Font, innerWidth, this.Px(30));
            _lblHeading.Bounds = new Rectangle(padX, y, innerWidth, headingH);
            y = _lblHeading.Bottom + this.Px(4);

            int subtitleH = MeasureWrappedHeight(_lblSubtitle.Text, _lblSubtitle.Font, innerWidth, this.Px(20));
            _lblSubtitle.Bounds = new Rectangle(padX, y, innerWidth, subtitleH);
            y = _lblSubtitle.Bottom + this.Px(14);

            // Email field
            _lblEmail.Bounds = new Rectangle(padX, y, innerWidth, this.Px(20));
            y = _lblEmail.Bottom + this.Px(5);

            int inputH = this.Px(40);
            _emailInputBox.Bounds = new Rectangle(padX, y, innerWidth, inputH);
            y = _emailInputBox.Bottom + this.Px(12);

            // Password field
            _lblPassword.Bounds = new Rectangle(padX, y, innerWidth, this.Px(20));
            y = _lblPassword.Bottom + this.Px(5);

            _passwordInputBox.Bounds = new Rectangle(padX, y, innerWidth, inputH);
            y = _passwordInputBox.Bottom + this.Px(14);

            // Error banner (dynamic height so wrapped API messages never clip)
            if (_errorBanner.Visible)
            {
                int accentW = this.Px(4);
                int errPadX = this.Px(12);
                int errPadY = this.Px(9);
                int textAvail = Math.Max(this.Px(120), innerWidth - accentW - errPadX * 2);
                int measuredH = MeasureWrappedHeight(_lblError.Text, _lblError.Font, textAvail, this.Px(20));
                int bannerH = Math.Max(this.Px(42), measuredH + errPadY * 2);

                _errorBanner.Bounds = new Rectangle(padX, y, innerWidth, bannerH);
                _lblError.Bounds = new Rectangle(
                    accentW + errPadX,
                    errPadY,
                    textAvail,
                    Math.Max(this.Px(20), bannerH - errPadY * 2));
                y = _errorBanner.Bottom + this.Px(12);
            }

            // Primary Sign In CTA
            _btnSignIn.Bounds = new Rectangle(padX, y, innerWidth, this.Px(42));
            y = _btnSignIn.Bottom + this.Px(14);

            _footerDividerY = y;
            y += this.Px(10);

            // Admin-managed account policy notice
            int noticeH = MeasureWrappedHeight(_lblAdminNotice.Text, _lblAdminNotice.Font, innerWidth, this.Px(30));
            _lblAdminNotice.Bounds = new Rectangle(padX, y, innerWidth, noticeH);

            int cardHeight = _lblAdminNotice.Bottom + padBottom;
            int neededWindowHeight = cardHeight + outerPad * 2;
            int cardLeft = Math.Max(outerPad, (ClientSize.Width - cardWidth) / 2);
            int cardTop;

            if (neededWindowHeight > ClientSize.Height)
            {
                AutoScrollMinSize = new Size(0, neededWindowHeight);
                cardTop = outerPad + AutoScrollPosition.Y;
            }
            else
            {
                if (AutoScrollMinSize != Size.Empty)
                {
                    AutoScrollMinSize = Size.Empty;
                }

                cardTop = Math.Max(outerPad, (ClientSize.Height - cardHeight) / 2);
            }

            _card.Bounds = new Rectangle(cardLeft, cardTop, cardWidth, cardHeight);
            _card.Invalidate();
        }
        finally
        {
            _layingOut = false;
        }
    }

    private void OnCardPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        GraphicsQuality.Apply(g);

        int padX = this.Px(36);
        int padTop = this.Px(CardPadTop);
        int logoSize = this.Px(CardLogoSize);
        int innerWidth = Math.Max(this.Px(120), _card.Width - padX * 2);

        // Prominent official geometric Gold A logo centered cleanly at top of the Pure White card
        float logoLeft = (_card.Width - logoSize) / 2f;
        var emblemRect = new RectangleF(logoLeft, padTop, logoSize, logoSize);
        BrandLogo.Draw(g, emblemRect);

        // Refined horizontal dividers inside card
        using var dividerPen = new Pen(Theme.Divider, 1f);
        if (_headerDividerY > 0)
        {
            g.DrawLine(dividerPen, padX, _headerDividerY, padX + innerWidth, _headerDividerY);
        }

        if (_footerDividerY > 0)
        {
            g.DrawLine(dividerPen, padX, _footerDividerY, padX + innerWidth, _footerDividerY);
        }
    }

    private void TogglePasswordVisibility()
    {
        _passwordVisible = !_passwordVisible;
        _txtPassword.UseSystemPasswordChar = !_passwordVisible;
        _btnTogglePassword.Text = _passwordVisible ? "Hide" : "Show";
        _btnTogglePassword.AccessibleName = _passwordVisible ? "Hide password" : "Show password";
        _txtPassword.Focus();
        _txtPassword.SelectionStart = _txtPassword.TextLength;
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
    }

    private void ClearError()
    {
        if (!_errorBanner.Visible)
        {
            return;
        }

        _lblError.Text = string.Empty;
        _errorBanner.Visible = false;
        LayoutControls();
    }

    private void SetSubmittingState(bool submitting)
    {
        _isSubmitting = submitting;
        _emailInputBox.SetReadOnlyState(submitting);
        _passwordInputBox.SetReadOnlyState(submitting);
        _btnTogglePassword.Enabled = !submitting;
        _btnSignIn.Enabled = !submitting;
        _btnSignIn.Text = submitting ? "Signing in..." : "Sign In";
        Cursor = submitting ? Cursors.WaitCursor : Cursors.Default;
    }

    private async Task SubmitLoginAsync()
    {
        if (_isSubmitting)
        {
            return;
        }

        ClearError();
        _emailInputBox.SetInvalid(false);
        _passwordInputBox.SetInvalid(false);

        var validation = _controller.ValidateCredentials(_txtEmail.Text, _txtPassword.Text);
        if (!validation.IsValid)
        {
            if (validation.InvalidField == LoginInputField.Email)
            {
                _emailInputBox.SetInvalid(true);
                ShowError(validation.ErrorMessage ?? "Please enter a valid email address.");
                _txtEmail.Focus();
            }
            else
            {
                _passwordInputBox.SetInvalid(true);
                ShowError(validation.ErrorMessage ?? "Please enter your password.");
                _txtPassword.Focus();
            }

            return;
        }

        SetSubmittingState(true);
        try
        {
            var result = await _controller.SignInAsync(_txtEmail.Text, _txtPassword.Text, _formCts.Token);
            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded)
            {
                _txtPassword.Text = string.Empty;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (result.InvalidField == LoginInputField.Email)
            {
                _emailInputBox.SetInvalid(true);
            }
            else if (result.InvalidField == LoginInputField.Password)
            {
                _passwordInputBox.SetInvalid(true);
            }

            ShowError(result.ErrorMessage ?? "Sign in failed. Please check your credentials and try again.");

            if (result.FocusField == LoginInputField.Email)
            {
                _txtEmail.Focus();
            }
            else if (result.FocusField == LoginInputField.Password)
            {
                if (result.SelectPasswordText)
                {
                    _txtPassword.SelectAll();
                }

                _txtPassword.Focus();
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                SetSubmittingState(false);
            }
        }
    }

    private int MeasureWrappedHeight(string text, Font font, int width, int minimumHeight)
    {
        if (string.IsNullOrWhiteSpace(text) || width <= 0)
        {
            return minimumHeight;
        }

        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(1, width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);

        return Math.Max(minimumHeight, measured.Height + this.Px(2));
    }

    private static int ReadSystemDpi()
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            return Math.Max(96, (int)Math.Round(g.DpiY));
        }
        catch
        {
            return 96;
        }
    }

    private sealed class LoginCardPanel : Panel
    {
        public LoginCardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            DoubleBuffered = true;
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            GraphicsQuality.Apply(g);

            float radius = this.PxF(12f);
            var cardBounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 2.5f);

            if (Height > 6)
            {
                var shadowBounds = new RectangleF(0.5f, 1.5f, Width - 1.5f, Height - 2.5f);
                using var shadowPath = Shapes.RoundedRect(shadowBounds, radius);
                using var shadowPen = new Pen(Color.FromArgb(20, 23, 23, 23), 1f);
                g.DrawPath(shadowPen, shadowPath);
            }

            using var path = Shapes.RoundedRect(cardBounds, radius);
            using (var fillBrush = new SolidBrush(Theme.PureWhite))
            {
                g.FillPath(fillBrush, path);
            }

            // Crisp Royal Gold accent strip across top of Pure White card, clipped to rounded top corners.
            var previousClip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            using (var accentBrush = new SolidBrush(Theme.RoyalGold))
            {
                g.FillRectangle(accentBrush, 0f, 0f, Width, this.PxF(4f));
            }
            g.Clip = previousClip;

            using (var borderPen = new Pen(Theme.Border, 1f))
            {
                g.DrawPath(borderPen, path);
            }

            base.OnPaint(e);
        }
    }

    private sealed class LoginInputContainer : Panel
    {
        private readonly TextBox _input;
        private readonly Control? _trailingControl;
        private bool _isHovered;
        private bool _isFocused;
        private bool _isReadOnly;
        private bool _isInvalid;

        public LoginInputContainer(TextBox input, Control? trailingControl)
        {
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _trailingControl = trailingControl;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Theme.PureWhite;
            Cursor = Cursors.IBeam;

            Controls.Add(_input);
            if (_trailingControl is not null)
            {
                Controls.Add(_trailingControl);
            }

            _input.GotFocus += (_, _) => SetFocused(true);
            _input.LostFocus += (_, _) => SetFocused(false);
            _input.MouseEnter += (_, _) => SetHovered(true);
            _input.MouseLeave += (_, _) => SetHovered(false);

            if (_trailingControl is not null)
            {
                _trailingControl.MouseEnter += (_, _) => SetHovered(true);
                _trailingControl.MouseLeave += (_, _) => SetHovered(false);
            }
        }

        public void SetReadOnlyState(bool readOnly)
        {
            _isReadOnly = readOnly;
            _input.ReadOnly = readOnly;
            _input.TabStop = !readOnly;
            _input.BackColor = readOnly ? Theme.SurfaceSubtle : Theme.PureWhite;
            _input.ForeColor = readOnly ? Theme.TextMuted : Theme.Midnight;
            Cursor = readOnly ? Cursors.WaitCursor : Cursors.IBeam;
            Invalidate();
        }

        public void SetInvalid(bool invalid)
        {
            if (_isInvalid != invalid)
            {
                _isInvalid = invalid;
                Invalidate();
            }
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);

            int padX = this.Px(12);
            int rightEdge = Width - padX;

            if (_trailingControl is not null)
            {
                int toggleW = this.Px(54);
                int toggleH = this.Px(28);
                int toggleMargin = this.Px(7);
                _trailingControl.Bounds = new Rectangle(
                    Width - toggleMargin - toggleW,
                    Math.Max(0, (Height - toggleH) / 2),
                    toggleW,
                    toggleH);
                rightEdge = _trailingControl.Left - this.Px(6);
            }

            int inputHeight = Math.Max(this.Px(18), _input.PreferredHeight);
            int inputTop = Math.Max(0, (Height - inputHeight) / 2);
            _input.Bounds = new Rectangle(
                padX,
                inputTop,
                Math.Max(this.Px(80), rightEdge - padX),
                inputHeight);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!_isReadOnly)
            {
                _input.Focus();
            }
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
            g.Clear(Theme.PureWhite);
            GraphicsQuality.Apply(g);

            float borderWidth = !_isReadOnly && (_isFocused || _isInvalid) ? this.PxF(1.75f) : 1f;
            float inset = borderWidth / 2f;
            var bounds = new RectangleF(inset, inset, Width - borderWidth - 0.5f, Height - borderWidth - 0.5f);
            float radius = this.PxF(8f);

            Color fill = _isReadOnly ? Theme.SurfaceSubtle : (_isInvalid ? Theme.ErrorFill : Theme.PureWhite);
            Color border = _isReadOnly
                ? Theme.Border
                : _isInvalid
                    ? Theme.ErrorAccent
                    : _isFocused
                        ? Theme.RoyalGold
                        : _isHovered
                            ? Theme.BorderHover
                            : Theme.Border;

            using var path = Shapes.RoundedRect(bounds, radius);
            using (var fillBrush = new SolidBrush(fill))
            {
                g.FillPath(fillBrush, path);
            }

            using (var pen = new Pen(border, borderWidth))
            {
                g.DrawPath(pen, path);
            }
        }

        private void SetFocused(bool focused)
        {
            if (_isFocused != focused)
            {
                _isFocused = focused;
                Invalidate();
            }
        }

        private void SetHovered(bool hovered)
        {
            if (_isHovered != hovered)
            {
                _isHovered = hovered;
                Invalidate();
            }
        }
    }

    private sealed class InlineToggleButton : InteractiveControl
    {
        public InlineToggleButton()
        {
            BackColor = Theme.PureWhite;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            AccessibleName = Text;
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Enabled ? Theme.PureWhite : Theme.SurfaceSubtle);
            GraphicsQuality.Apply(g);

            var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = this.PxF(6f);

            if (!Enabled)
            {
                TextDraw.Draw(g, Text, Font, ClientRectangle, Theme.TextMuted, TextDraw.CenterMiddle);
                return;
            }

            if (IsHovered)
            {
                Shapes.FillRounded(g, bounds, radius, Theme.SkyTint);
            }

            if (IsFocusVisible)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, radius, Theme.FocusBlue);
            }

            Color textColor = IsHovered || Focused ? Theme.Bronze : Theme.TextSecondary;
            TextDraw.Draw(g, Text, Font, ClientRectangle, textColor, TextDraw.CenterMiddle);
        }
    }

    private sealed class ErrorBannerPanel : Panel
    {
        public ErrorBannerPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Theme.PureWhite;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.PureWhite);
            GraphicsQuality.Apply(g);

            float radius = this.PxF(6f);
            var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);

            using var path = Shapes.RoundedRect(bounds, radius);
            using (var fill = new SolidBrush(Theme.ErrorFill))
            {
                g.FillPath(fill, path);
            }

            var previousClip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            using (var accentBrush = new SolidBrush(Theme.ErrorAccent))
            {
                g.FillRectangle(accentBrush, 0f, 0f, this.PxF(4f), Height);
            }
            g.Clip = previousClip;

            using (var border = new Pen(Theme.ErrorBorder, 1f))
            {
                g.DrawPath(border, path);
            }
        }
    }

    private sealed class LoginPrimaryButton : InteractiveControl
    {
        private bool _isPressed;

        public LoginPrimaryButton()
        {
            BackColor = Theme.PureWhite;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            AccessibleName = Text;
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.WaitCursor;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Enabled && e.Button == MouseButtons.Left)
            {
                _isPressed = true;
                Invalidate();
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_isPressed)
            {
                _isPressed = false;
                Invalidate();
            }

            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _isPressed = false;
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.PureWhite);
            GraphicsQuality.Apply(g);

            var bounds = new RectangleF(0f, 0f, Width - 1f, Height - 1f);
            float radius = this.PxF(8f);

            Color fill = !Enabled
                ? Theme.DisabledBlueFill
                : _isPressed
                    ? Theme.BrandBluePressed
                    : IsHovered
                        ? Theme.BrandBlueHover
                        : Theme.RoyalGold;

            Shapes.FillRounded(g, bounds, radius, fill);

            if (Enabled && IsFocusVisible)
            {
                Surface.PaintFocusRing(g, this, ClientRectangle, radius, Theme.FocusBlue);
            }

            Color textColor = Enabled ? Theme.PrimaryButtonText : Theme.PrimaryButtonDisabledText;
            TextDraw.Draw(g, Text, Font, ClientRectangle, textColor, TextDraw.CenterMiddle);
        }
    }
}
