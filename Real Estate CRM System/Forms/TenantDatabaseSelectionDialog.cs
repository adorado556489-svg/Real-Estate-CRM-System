using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal tenant database picker shown after sign-in when the authenticated API response
/// sets RequiresDatabaseSelection = true and no single default tenant database is selected.
/// Uses only API-supplied TenantDatabases summaries and updates in-memory UserSession state only.
/// </summary>
public sealed class TenantDatabaseSelectionDialog : Form
{
    private readonly UserSession _session;

    private readonly CardPanel _card;
    private readonly Label _lblAccountTitle;
    private readonly Label _lblAccountValue;
    private readonly Label _lblCompanyTitle;
    private readonly Label _lblCompanyValue;
    private readonly Label _lblDatabaseTitle;
    private readonly ComboBox _cmbDatabases;
    private readonly Label _lblSessionNote;
    private readonly Panel _errorBanner;
    private readonly Label _lblError;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnContinue;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private bool _isInitialized;

    public TenantDatabaseSelectionDialog(UserSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));

        if (!_session.IsAuthenticated || _session.User is null || _session.Company is null)
        {
            throw new InvalidOperationException("An authenticated session is required to select a tenant database.");
        }

        if (_session.TenantDatabases.Count == 0)
        {
            throw new InvalidOperationException("No active tenant databases are available for this session.");
        }

        SuspendLayout();
        try
        {
            Text = $"{AppInfo.ApplicationName} — Select Tenant Database";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Ivory;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;

            _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 540, minClientWidthLogical: 420);

        var smallSemibold = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);

        _card = new CardPanel
        {
            Title = "Select Tenant Database",
            Subtitle = "Your company has multiple active tenant databases. Choose one to open.",
            ContentInset = Theme.Metrics.CardInset,
        };

        string displayUser = string.IsNullOrWhiteSpace(_session.User.FullName)
            ? _session.User.Email
            : $"{_session.User.FullName} ({_session.User.Email})";
        string role = string.IsNullOrWhiteSpace(_session.Role) ? string.Empty : $"  ·  {_session.Role}";

        _lblAccountTitle = new Label
        {
            Text = "Signed-In Account",
            Font = smallSemibold,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            AutoSize = false,
        };

        _lblAccountValue = new Label
        {
            Text = $"{displayUser}{role}",
            Font = Theme.GetFont(ThemeFont.BodySemibold, this),
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            AutoEllipsis = true,
            AutoSize = false,
        };

        _lblCompanyTitle = new Label
        {
            Text = "Company",
            Font = smallSemibold,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            AutoSize = false,
        };

        _lblCompanyValue = new Label
        {
            Text = $"{_session.Company.CompanyName} ({_session.Company.CompanyCode})",
            Font = bodyFont,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            AutoEllipsis = true,
            AutoSize = false,
        };

        _lblDatabaseTitle = new Label
        {
            Text = "Active Tenant Database *",
            Font = smallSemibold,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
            AutoSize = false,
        };

        _cmbDatabases = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = bodyFont,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            AccessibleName = "Tenant database",
            TabIndex = 0,
        };
        GridStyler.ConfigureAutoDropDownWidth(_cmbDatabases, this);

        PopulateDatabases();

        _lblSessionNote = new Label
        {
            Text = "This selection is kept in memory for your current sign-in session only and can be changed later in Settings.",
            Font = smallFont,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            AutoSize = false,
        };

        _errorBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(10), this.Px(8), this.Px(10), this.Px(8)),
        };

        _lblError = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Font = smallFont,
            ForeColor = Theme.NegativeDelta,
            BackColor = Color.Transparent,
        };
        _errorBanner.Controls.Add(_lblError);

        _btnCancel = new SecondaryButton
        {
            Text = "Sign Out",
            TabIndex = 2,
        };
        _btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        _btnContinue = new PrimaryButton
        {
            Text = "Continue",
            TabIndex = 1,
        };
        _btnContinue.Click += (_, _) => ConfirmSelection();

        _card.Controls.AddRange(
        [
            _lblAccountTitle,
            _lblAccountValue,
            _lblCompanyTitle,
            _lblCompanyValue,
            _lblDatabaseTitle,
            _cmbDatabases,
            _lblSessionNote,
            _errorBanner,
        ]);

        _shell.BodyCanvas.Controls.Add(_card);
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnContinue]);
        _validation = new FieldValidationFeedback(_shell, () =>
        {
            if (_errorBanner.Visible)
            {
                _errorBanner.Visible = false;
                LayoutControls();
            }
        });
        _validation.AttachAutoClear(_cmbDatabases);
        _isInitialized = true;
        LayoutControls();
        }
        finally
        {
            ResumeLayout(false);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && !_btnCancel.Focused)
        {
            ConfirmSelection();
            return true;
        }

        if (keyData == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        LayoutControls();
    }

    private void PopulateDatabases()
    {
        _cmbDatabases.Items.Clear();

        int? preferredId = _session.ActiveCompanyDatabaseId ?? _session.DefaultCompanyDatabaseId;
        int selectedIndex = 0;

        for (int i = 0; i < _session.TenantDatabases.Count; i++)
        {
            var db = _session.TenantDatabases[i];
            bool isDefault = _session.DefaultCompanyDatabaseId.HasValue &&
                             db.CompanyDatabaseId == _session.DefaultCompanyDatabaseId.Value;

            _cmbDatabases.Items.Add(new TenantDatabaseOption(db, isDefault));
            if (preferredId.HasValue && db.CompanyDatabaseId == preferredId.Value)
            {
                selectedIndex = i;
            }
        }

        if (_cmbDatabases.Items.Count > 0)
        {
            _cmbDatabases.SelectedIndex = selectedIndex;
        }
    }

    private void ConfirmSelection()
    {
        _errorBanner.Visible = false;
        _validation.Clear();

        if (_cmbDatabases.SelectedItem is not TenantDatabaseOption option || option.Database.CompanyDatabaseId <= 0)
        {
            _validation.MarkInvalid(_cmbDatabases);
            ShowError("Please select a valid active tenant database to continue.");
            _validation.FocusFirstInvalid();
            return;
        }

        try
        {
            _session.SetActiveCompanyDatabase(option.Database.CompanyDatabaseId);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception)
        {
            _validation.MarkInvalid(_cmbDatabases);
            ShowError(InputValidation.FriendlyUnexpectedSaveError("selecting the active tenant database"));
            _validation.FocusFirstInvalid();
        }
    }

    private void ShowError(string message)
    {
        _lblError.Text = message;
        _errorBanner.Visible = true;
        LayoutControls();
        _shell.ScrollControlIntoView(_errorBanner);
    }

    private void LayoutControls()
    {
        if (!_isInitialized || _card is null || _shell is null || IsDisposed)
        {
            return;
        }

        int outerPad = this.Px(20);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int cardWidth = Math.Max(this.Px(300), canvasWidth - outerPad * 2);
                int inset = this.Px(Theme.Metrics.CardInset);
                int headerH = this.Px(Theme.Metrics.CardHeader);
                int innerW = Math.Max(this.Px(220), cardWidth - inset * 2);
                int y = headerH + this.Px(4);

                _lblAccountTitle.Bounds = new Rectangle(inset, y, innerW, this.Px(18));
                y = _lblAccountTitle.Bottom + this.Px(2);

                _lblAccountValue.Bounds = new Rectangle(inset, y, innerW, this.Px(22));
                y = _lblAccountValue.Bottom + this.Px(12);

                _lblCompanyTitle.Bounds = new Rectangle(inset, y, innerW, this.Px(18));
                y = _lblCompanyTitle.Bottom + this.Px(2);

                _lblCompanyValue.Bounds = new Rectangle(inset, y, innerW, this.Px(22));
                y = _lblCompanyValue.Bottom + this.Px(16);

                _lblDatabaseTitle.Bounds = new Rectangle(inset, y, innerW, this.Px(20));
                y = _lblDatabaseTitle.Bottom + this.Px(4);

                _cmbDatabases.Bounds = new Rectangle(inset, y, innerW, this.Px(32));
                y = _cmbDatabases.Bottom + this.Px(10);

                _lblSessionNote.Bounds = new Rectangle(inset, y, innerW, this.Px(36));
                y = _lblSessionNote.Bottom + this.Px(10);

                if (_errorBanner.Visible)
                {
                    int errH = LeadDialogHelper.MeasureHeight(this, _lblError.Text, _lblError.Font, innerW - this.Px(20), this.Px(40));
                    _errorBanner.Bounds = new Rectangle(inset, y, innerW, errH);
                    y = _errorBanner.Bottom + this.Px(10);
                }

                int cardHeight = y + this.Px(Theme.Metrics.CardBottomInset);
                _card.Bounds = new Rectangle(outerPad, outerPad, cardWidth, cardHeight);
                return _card.Bottom + outerPad;
            },
            footerHeight,
            footerWidth =>
            {
                int cardWidth = Math.Max(this.Px(300), footerWidth - outerPad * 2);
                int continueW = this.Px(136);
                int cancelW = this.Px(108);
                _btnContinue.Bounds = new Rectangle(outerPad + cardWidth - continueW, footerPadY, continueW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnContinue.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private sealed class TenantDatabaseOption
    {
        public TenantDatabaseSummaryDto Database { get; }
        private readonly bool _isDefault;

        public TenantDatabaseOption(TenantDatabaseSummaryDto database, bool isDefault)
        {
            Database = database;
            _isDefault = isDefault;
        }

        public override string ToString()
        {
            string name = string.IsNullOrWhiteSpace(Database.CompanyName)
                ? $"Database #{Database.CompanyDatabaseId}"
                : Database.CompanyName.Trim();
            string code = string.IsNullOrWhiteSpace(Database.CompanyCode)
                ? string.Empty
                : $" ({Database.CompanyCode.Trim()})";
            string suffix = _isDefault ? " [Default]" : string.Empty;
            return $"{name}{code} — ID #{Database.CompanyDatabaseId}{suffix}";
        }
    }
}
