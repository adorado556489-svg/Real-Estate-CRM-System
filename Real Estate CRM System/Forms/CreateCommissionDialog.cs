using System.ComponentModel;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Admin modal for previewing and creating a commission record from an eligible Won opportunity
/// using the active company-wide percentage commission rule.
/// </summary>
public sealed class CreateCommissionDialog : Form
{
    private sealed record DealChoice(EligibleCommissionDealDto Deal)
    {
        public override string ToString() =>
            $"{Deal.OpportunityCode} — {Deal.OpportunityTitle} ({Deal.LeadType} • {Formatters.CurrencyExact(Deal.OfferAmount)})";
    }

    private readonly CommissionsController _controller;
    private string _idempotencyKey = $"com-{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _dialogCts = new();
    private CancellationTokenSource? _previewCts;

    private readonly BufferedPanel _headerCard;
    private readonly Label _lblDeal;
    private readonly ComboBox _cmbDeal;
    private readonly CardPanel _previewCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _previewRows = [];
    private readonly Dictionary<string, Label> _previewValues = new(StringComparer.Ordinal);
    private readonly Label _lblNotes;
    private readonly TextBox _txtNotes;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnRefreshPreview;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnCreate;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;

    private List<EligibleCommissionDealDto> _deals = [];
    private CommissionPreviewDto? _currentPreview;
    private bool _isLoadingDeals;
    private bool _isLoadingPreview;
    private bool _isSubmitting;
    private bool _isClosingProgrammatically;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AgentCommissionDto? CreatedCommission { get; private set; }

    public CreateCommissionDialog(CrmApiClient api)
        : this(new CommissionsController(api ?? throw new ArgumentNullException(nameof(api))))
    {
    }

    public CreateCommissionDialog(CommissionsController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        Text = "Create Commission Record";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 620, minClientWidthLogical: 460);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.Clear(Theme.Ivory);
            TextDraw.Draw(g, "Preview & Create Agent Commission", Theme.GetFont(ThemeFont.CardTitle, this),
                new Rectangle(0, this.Px(2), _headerCard.Width, this.Px(26)), Theme.BrandNavy);
            TextDraw.Draw(g, "Eligible Buyer and Seller Won opportunities are calculated using the active company-wide percentage rule.",
                Theme.GetFont(ThemeFont.Small, this), new Rectangle(0, this.Px(30), _headerCard.Width, this.Px(20)), Theme.TextSecondary);
        };

        _lblDeal = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "Eligible Won Opportunity (Required)",
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _cmbDeal = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _cmbDeal.SelectedIndexChanged += async (_, _) => await LoadPreviewForSelectionAsync();

        _previewCard = new CardPanel
        {
            Title = "Live Calculation Preview",
            Subtitle = "Exact rate, credited agent snapshot, EarnedDate (from ClosedAt), and read-only payment context.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildPreviewRows();

        _lblNotes = new Label
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "Admin Notes (Optional, max 1000 chars)",
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _txtNotes = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Optional notes recorded on this commission...",
        };

        _statusBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblStatus = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = Theme.NegativeDelta };
        _statusBanner.Controls.Add(_lblStatus);

        _btnRefreshPreview = new SecondaryButton { Text = "Refresh Preview", Enabled = false };
        _btnRefreshPreview.Click += async (_, _) => await LoadPreviewForSelectionAsync();

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSubmitting)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnCreate = new PrimaryButton { Text = "Create Commission", Enabled = false };
        _btnCreate.Click += async (_, _) => await CreateAsync();

        _shell.BodyCanvas.Controls.AddRange(
        [
            _headerCard,
            _lblDeal,
            _cmbDeal,
            _previewCard,
            _lblNotes,
            _txtNotes,
            _statusBanner,
        ]);
        _shell.FooterPanel.Controls.AddRange([_btnRefreshPreview, _btnCancel, _btnCreate]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(_cmbDeal, _txtNotes);

        LayoutControls();
        Shown += async (_, _) => await LoadEligibleDealsAsync();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
    }

    private void BuildPreviewRows()
    {
        AddPreviewRow("Deal", "Won Opportunity & Property");
        AddPreviewRow("LeadType", "Lead Type & Client");
        AddPreviewRow("CreditedAgent", "Credited Agent (Snapshot)");
        AddPreviewRow("EarnedDate", "Earned Date (ClosedAt UTC)");
        AddPreviewRow("AppliedRule", "Active Company Rule");
        AddPreviewRow("BasisAmount", "Basis Amount (Accepted Offer)", UiValueKind.Numeric);
        AddPreviewRow("CommissionAmount", "Calculated Commission", UiValueKind.Numeric);
        AddPreviewRow("PaymentContext", "Payment Progress (Info)");
    }

    private void AddPreviewRow(string key, string labelText, UiValueKind valueKind = UiValueKind.Text)
    {
        var kl = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Text = labelText,
            TextAlign = ContentAlignment.TopLeft,
        };
        var vl = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Text = "—",
        };
        UiAlignment.Apply(vl, valueKind);
        _previewCard.Controls.Add(kl);
        _previewCard.Controls.Add(vl);
        _previewRows.Add((kl, vl));
        _previewValues[key] = vl;
    }

    private void LayoutControls()
    {
        if (_disposed) return;

        int pad = this.Px(20);
        int btnH = this.Px(36);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int w = Math.Max(this.Px(300), canvasWidth - pad * 2);
                int y = pad;

                _headerCard.Bounds = new Rectangle(pad, y, w, this.Px(54));
                y = _headerCard.Bottom + this.Px(8);

                _lblDeal.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _cmbDeal.Font = Theme.GetFont(ThemeFont.Body, this);
                _lblDeal.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblDeal.Bottom + this.Px(4);
                _cmbDeal.Bounds = new Rectangle(pad, y, w, this.Px(32));
                y = _cmbDeal.Bottom + this.Px(12);

                int inset = this.Px(Theme.Metrics.CardInset);
                int headerH = this.Px(Theme.Metrics.CardHeader);
                int innerW = Math.Max(this.Px(200), w - inset * 2);
                int keyW = this.Px(188);
                int valW = Math.Max(this.Px(120), innerW - keyW - this.Px(10));
                var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                var valFont = Theme.GetFont(ThemeFont.Body, this);

                int py = headerH;
                foreach (var (kl, vl) in _previewRows)
                {
                    kl.Font = keyFont;
                    vl.Font = valFont;
                    int rowH = LeadDialogHelper.MeasureHeight(this, vl.Text, valFont, valW, this.Px(24), 4);
                    kl.Bounds = new Rectangle(inset, py, keyW, rowH);
                    vl.Bounds = new Rectangle(inset + keyW + this.Px(10), py, valW, rowH);
                    py += rowH + this.Px(4);
                }

                _previewCard.Bounds = new Rectangle(pad, y, w, py + this.Px(Theme.Metrics.CardBottomInset));
                y = _previewCard.Bottom + this.Px(12);

                _lblNotes.Font = Theme.GetFont(ThemeFont.SmallSemibold, this);
                _txtNotes.Font = Theme.GetFont(ThemeFont.Body, this);
                _lblNotes.Bounds = new Rectangle(pad, y, w, this.Px(22));
                y = _lblNotes.Bottom + this.Px(4);
                _txtNotes.Bounds = new Rectangle(pad, y, w, this.Px(64));
                y = _txtNotes.Bottom + this.Px(10);

                if (_statusBanner.Visible)
                {
                    var errFont = Theme.GetFont(ThemeFont.Small, this);
                    _lblStatus.Font = errFont;
                    int bh = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, errFont, w - this.Px(24), this.Px(36), 12);
                    _statusBanner.Bounds = new Rectangle(pad, y, w, bh);
                    y = _statusBanner.Bottom + this.Px(10);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int w = Math.Max(this.Px(300), footerWidth - pad * 2);
                int refreshW = GridStyler.MeasureButtonWidth(this, _btnRefreshPreview, 132);
                int createW = GridStyler.MeasureButtonWidth(this, _btnCreate, 152);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 92);
                _btnCreate.Bounds = new Rectangle(pad + w - createW, footerPadY, createW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnCreate.Left - this.Px(8) - cancelW, footerPadY, cancelW, btnH);
                _btnRefreshPreview.Bounds = new Rectangle(pad, footerPadY, refreshW, btnH);
            });
    }

    private void UpdateActionButtons()
    {
        if (_disposed) return;

        bool isAdmin = _controller.IsAdmin;
        bool busy = _isLoadingDeals || _isLoadingPreview || _isSubmitting;
        bool hasSelection = _cmbDeal.SelectedItem is DealChoice;
        _cmbDeal.Enabled = isAdmin && !_isLoadingDeals && !_isSubmitting && _deals.Count > 0;
        _txtNotes.Enabled = isAdmin && !_isSubmitting;
        _btnRefreshPreview.Enabled = isAdmin && !busy && hasSelection;
        _btnCreate.Enabled = isAdmin && !busy && _currentPreview is not null;
    }

    private void ClearPreviewValues(string placeholder = "—")
    {
        _currentPreview = null;
        foreach (var lbl in _previewValues.Values)
        {
            lbl.Text = placeholder;
        }
        UpdateActionButtons();
        LayoutControls();
    }

    private void BindPreview(CommissionPreviewDto preview)
    {
        _currentPreview = preview;
        _previewValues["Deal"].Text = $"{preview.OpportunityCode} • {preview.PropertyCode} — {preview.PropertyName}";
        _previewValues["LeadType"].Text = $"{preview.LeadType} • {preview.LeadFullName}" +
            (string.IsNullOrWhiteSpace(preview.CustomerCode) ? string.Empty : $" ({preview.CustomerCode})");
        _previewValues["CreditedAgent"].Text = string.IsNullOrWhiteSpace(preview.CreditedAgentEmail)
            ? preview.CreditedAgentFullName
            : $"{preview.CreditedAgentFullName} ({preview.CreditedAgentEmail})";
        _previewValues["EarnedDate"].Text = preview.EarnedDate;
        _previewValues["AppliedRule"].Text = $"{preview.AppliedRuleCode} — {preview.AppliedRuleName} ({preview.AppliedRatePercent:0.####}%)";
        _previewValues["BasisAmount"].Text = Formatters.CurrencyExact(preview.BasisAmount);
        _previewValues["CommissionAmount"].Text = Formatters.CurrencyExact(preview.CommissionAmount);
        _previewValues["PaymentContext"].Text = string.Equals(preview.DealPaymentProgressStatus, "NotApplicable", StringComparison.OrdinalIgnoreCase)
            ? preview.DealPaymentProgressDisplay
            : $"{preview.DealPaymentProgressDisplay} (Collected {Formatters.CurrencyExact(preview.DealTotalCompletedAmount)})";
        UpdateActionButtons();
        LayoutControls();
    }

    private void ShowBanner(string message, bool isError = true)
    {
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.BrandBlue, Theme.White, 0.10f);
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.BrandNavy;
        _lblStatus.Text = message;
        _statusBanner.Visible = true;
        LayoutControls();
        if (isError)
        {
            _shell.ScrollControlIntoView(_statusBanner);
        }
    }

    private async Task LoadEligibleDealsAsync()
    {
        if (_isLoadingDeals || _disposed) return;

        if (!_controller.IsAdmin)
        {
            ClearPreviewValues("Restricted");
            ShowBanner("Only Administrators can create commissions.");
            UpdateActionButtons();
            return;
        }

        _isLoadingDeals = true;
        _cmbDeal.Enabled = false;
        ClearPreviewValues("Loading eligible deals...");

        try
        {
            var result = await _controller.GetEligibleDealsAsync(_dialogCts.Token);
            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded || result.Data is null)
            {
                ClearPreviewValues("Unavailable");
                ShowBanner(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedLoadError("eligible Won deals"));
                return;
            }

            _deals = result.Data.ToList();
            _cmbDeal.Items.Clear();
            foreach (var deal in _deals)
            {
                _cmbDeal.Items.Add(new DealChoice(deal));
            }

            if (_deals.Count == 0)
            {
                ClearPreviewValues("No eligible Won deals");
                ShowBanner("There are currently no eligible Won opportunities without an active commission record.", isError: false);
                return;
            }

            _statusBanner.Visible = false;
            _cmbDeal.Enabled = true;
            _cmbDeal.SelectedIndex = 0;
        }
        finally
        {
            _isLoadingDeals = false;
            UpdateActionButtons();
        }
    }

    private async Task LoadPreviewForSelectionAsync()
    {
        if (_disposed || _isSubmitting || !_controller.IsAdmin || _cmbDeal.SelectedItem is not DealChoice choice)
        {
            return;
        }

        _idempotencyKey = $"com-{Guid.NewGuid():N}";
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_dialogCts.Token);
        _previewCts = cts;

        _isLoadingPreview = true;
        _statusBanner.Visible = false;
        ClearPreviewValues("Calculating preview...");

        try
        {
            var result = await _controller.PreviewCommissionAsync(choice.Deal.SalesOpportunityId, cts.Token);
            if (_disposed || cts.IsCancellationRequested || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (!result.Succeeded || result.Data is null)
            {
                ClearPreviewValues(result.ApiError is not null ? "Ineligible" : "Unavailable");
                ShowBanner(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedLoadError("the commission preview"));
                return;
            }

            BindPreview(result.Data);
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingPreview = false;
                UpdateActionButtons();
            }
        }
    }

    private async Task CreateAsync()
    {
        if (_isSubmitting || _isLoadingDeals || _isLoadingPreview || _disposed) return;

        if (!_controller.IsAdmin)
        {
            ShowBanner("Only Administrators can create commissions.");
            return;
        }

        _validation.Clear();
        if (_currentPreview is null)
        {
            _validation.MarkInvalid(_cmbDeal);
            ShowBanner("Select an eligible Won opportunity with a valid commission preview first.");
            _validation.FocusFirstInvalid();
            return;
        }

        if (!InputValidation.ValidateOptionalText(_txtNotes.Text, "Admin Notes", 1000, out string? notes, out string? notesError, allowMultiline: true))
        {
            _validation.MarkInvalid(_txtNotes);
            ShowBanner(notesError!);
            _validation.FocusFirstInvalid();
            return;
        }

        string agentText = string.IsNullOrWhiteSpace(_currentPreview.CreditedAgentEmail)
            ? _currentPreview.CreditedAgentFullName
            : $"{_currentPreview.CreditedAgentFullName} ({_currentPreview.CreditedAgentEmail})";

        bool confirmed = WorkflowConfirmationDialog.Confirm(this, new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm Create Commission — {_currentPreview.OpportunityCode}",
            HeaderTitle = "Create Immutable Commission Snapshot",
            HeaderSubtitle = $"{_currentPreview.OpportunityCode}  •  {Formatters.CurrencyExact(_currentPreview.CommissionAmount)}",
            BadgeText = "Pending",
            SummaryTitle = "Final Commission Snapshot",
            SummarySubtitle = "Verify calculated rate, amount, and credited agent before recording.",
            Rows =
            [
                ("Won Opportunity", $"{_currentPreview.OpportunityCode} • {_currentPreview.PropertyCode} — {_currentPreview.PropertyName}", UiValueKind.Text),
                ("Credited Agent", agentText, UiValueKind.Text),
                ("Active Company Rule", $"{_currentPreview.AppliedRuleCode} — {_currentPreview.AppliedRuleName} ({_currentPreview.AppliedRatePercent:0.####}%)", UiValueKind.Text),
                ("Basis Amount", Formatters.CurrencyExact(_currentPreview.BasisAmount), UiValueKind.Numeric),
                ("Calculated Commission", Formatters.CurrencyExact(_currentPreview.CommissionAmount), UiValueKind.Numeric),
                ("Earned Date (UTC)", _currentPreview.EarnedDate, UiValueKind.Text),
            ],
            ImpactMessage = "Creating this commission permanently snapshots the applied rule, percentage rate, basis amount, commission amount, and credited agent. Created commissions cannot be edited or deleted (only Approved, Marked Paid, or Cancelled).",
            ConfirmButtonText = "Yes, Create Commission",
            CancelButtonText = "No",
            Severity = WorkflowConfirmationSeverity.Standard,
            DangerConfirmButton = false,
        });

        if (!confirmed || _disposed)
        {
            return;
        }

        _isSubmitting = true;
        UpdateActionButtons();
        _btnCancel.Enabled = false;
        _cmbDeal.Enabled = false;
        _txtNotes.Enabled = false;
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            LayoutControls();
        }

        try
        {
            var result = await _controller.CreateCommissionAsync(new CreateCommissionRequestDto
            {
                SalesOpportunityId = _currentPreview.SalesOpportunityId,
                ExpectedCommissionRuleId = _currentPreview.CommissionRuleId,
                ExpectedRatePercent = _currentPreview.AppliedRatePercent,
                Notes = notes,
                IdempotencyKey = _idempotencyKey,
            }, _dialogCts.Token);

            if (_disposed || result.WasCanceled) return;

            if (result.SessionExpired)
            {
                CloseProgrammatically(DialogResult.Cancel);
                return;
            }

            if (result.Succeeded && result.Data is not null)
            {
                CreatedCommission = result.Data;
                CloseProgrammatically(DialogResult.OK);
                return;
            }

            if (result.ApiError is not null)
            {
                _validation.ApplyApiFieldErrors(result.ApiError, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["SalesOpportunityId"] = _cmbDeal,
                    ["Notes"] = _txtNotes,
                });
            }

            ShowBanner(result.ErrorMessage ?? InputValidation.FriendlyUnexpectedSaveError("creating the commission"));
        }
        finally
        {
            _isSubmitting = false;
            if (!_disposed && !_isClosingProgrammatically)
            {
                _btnCancel.Enabled = true;
                UpdateActionButtons();
                LayoutControls();
            }
        }
    }

    private void CloseProgrammatically(DialogResult result)
    {
        if (_disposed)
        {
            return;
        }

        _isClosingProgrammatically = true;
        _isSubmitting = false;
        DialogResult = result;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSubmitting)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isSubmitting && !_isClosingProgrammatically && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }

        if (!e.Cancel && !_disposed)
        {
            _previewCts?.Cancel();
            _dialogCts.Cancel();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}
