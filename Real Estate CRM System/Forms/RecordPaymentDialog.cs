using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Common;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// Modal dialog for recording a Customer Payment against an eligible active Buyer Customer,
/// Won Sales Opportunity, and Accepted Offer with live remaining-balance validation.
/// </summary>
public sealed class RecordPaymentDialog : Form
{
    private sealed record CustomerOption(CustomerDto Customer)
    {
        public override string ToString() => $"{Customer.CustomerCode} — {Customer.FullName}";
    }

    private sealed record OpportunityOption(SalesOpportunityDto Opportunity)
    {
        public override string ToString() =>
            $"{Opportunity.OpportunityCode} — {Opportunity.PropertyCode} ({Opportunity.Title})";
    }

    private sealed record OfferOption(int OfferId, decimal OfferAmount)
    {
        public override string ToString() => $"Offer #{OfferId} — {Formatters.CurrencyExact(OfferAmount)} (Accepted)";
    }

    private sealed record NamedOption(string Label, string ApiValue)
    {
        public override string ToString() => Label;
    }

    private readonly PaymentsController _controller;
    private readonly int? _preselectedCustomerId;
    private readonly int? _preselectedOpportunityId;
    private readonly CancellationTokenSource _dialogCts = new();

    private readonly BufferedPanel _headerCard;
    private readonly CardPanel _balanceCard;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _balanceRows = [];
    private readonly Label _lblOfferAmountValue = CreateBalanceValueLabel(UiValueKind.Numeric);
    private readonly Label _lblTotalPaidValue = CreateBalanceValueLabel(UiValueKind.Numeric);
    private readonly Label _lblRemainingValue = CreateBalanceValueLabel(UiValueKind.Numeric);
    private readonly Label _lblProgressValue = CreateBalanceValueLabel(UiValueKind.Text);

    private readonly ComboBox _cmbCustomer;
    private readonly ComboBox _cmbOpportunity;
    private readonly ComboBox _cmbOffer;
    private readonly TextBox _txtAmount;
    private readonly DateTimePicker _dtpPaymentDate;
    private readonly ComboBox _cmbPaymentType;
    private readonly ComboBox _cmbPaymentMethod;
    private readonly TextBox _txtReference;
    private readonly TextBox _txtNotes;

    private readonly List<(Label Caption, Control Input)> _fieldRows = [];
    private readonly Panel _confirmBanner;
    private readonly Label _lblConfirmSummary;
    private readonly CheckBox _chkConfirm;
    private readonly Panel _statusBanner;
    private readonly Label _lblStatus;
    private readonly SecondaryButton _btnCancel;
    private readonly PrimaryButton _btnSave;
    private readonly ResponsiveDialogShell _shell;
    private readonly FieldValidationFeedback _validation;
    private readonly ActionConfirmationState _confirmState = new();

    private List<CustomerDto> _eligibleCustomers = [];
    private List<SalesOpportunityDto> _eligibleOpportunities = [];
    private OpportunityPaymentSummaryDto? _currentSummary;
    private string _currentIdempotencyKey = Guid.NewGuid().ToString("N");
    private bool _isLoadingLookups;
    private bool _isLoadingSummary;
    private bool _isSaving;
    private bool _syncingSelectors;
    private bool _syncingConfirmation;
    private bool _disposed;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CustomerPaymentDto? RecordedPayment { get; private set; }

    public RecordPaymentDialog(
        CrmApiClient api,
        int? preselectedCustomerId = null,
        int? preselectedOpportunityId = null)
        : this(
            new PaymentsController(api ?? throw new ArgumentNullException(nameof(api))),
            preselectedCustomerId,
            preselectedOpportunityId)
    {
    }

    public RecordPaymentDialog(
        PaymentsController controller,
        int? preselectedCustomerId = null,
        int? preselectedOpportunityId = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _preselectedCustomerId = preselectedCustomerId;
        _preselectedOpportunityId = preselectedOpportunityId;

        Text = "Record Customer Payment";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        _shell = new ResponsiveDialogShell(this, preferredClientWidthLogical: 650, minClientWidthLogical: 480);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        _balanceCard = new CardPanel
        {
            Title = "Selected Deal Balance",
            Subtitle = "Derived strictly from Completed payments on the Accepted Offer.",
            ContentInset = Theme.Metrics.CardInset,
        };
        AddBalanceRow("Accepted Offer Amount", _lblOfferAmountValue);
        AddBalanceRow("Total Completed Paid", _lblTotalPaidValue);
        AddBalanceRow("Remaining Balance", _lblRemainingValue);
        AddBalanceRow("Deal Payment Status", _lblProgressValue);

        _cmbCustomer = CreateDropDown();
        _cmbCustomer.SelectedIndexChanged += async (_, _) =>
        {
            if (!_syncingSelectors)
            {
                await OnCustomerChangedAsync();
            }
        };

        _cmbOpportunity = CreateDropDown();
        _cmbOpportunity.SelectedIndexChanged += async (_, _) =>
        {
            if (!_syncingSelectors)
            {
                await OnOpportunityChangedAsync();
            }
        };

        _cmbOffer = CreateDropDown();
        _cmbOffer.SelectedIndexChanged += (_, _) =>
        {
            if (!_syncingSelectors)
            {
                HandleTransactionDetailChanged();
            }
        };

        _txtAmount = new TextBox
        {
            MaxLength = 30,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "e.g. 250000.00",
        };
        UiAlignment.ApplyNumeric(_txtAmount);
        _txtAmount.TextChanged += (_, _) => HandleTransactionDetailChanged();

        var utcToday = DateTime.UtcNow.Date;
        _dtpPaymentDate = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            MaxDate = utcToday,
            Value = utcToday,
        };
        _dtpPaymentDate.ValueChanged += (_, _) => HandleTransactionDetailChanged();

        _cmbPaymentType = CreateDropDown();
        foreach (var type in CustomerPaymentTypes.All)
        {
            _cmbPaymentType.Items.Add(new NamedOption(CustomerPaymentTypes.ToDisplayLabel(type), type));
        }
        SelectOptionByValue(_cmbPaymentType, CustomerPaymentTypes.DownPayment);
        _cmbPaymentType.SelectedIndexChanged += (_, _) => HandleTransactionDetailChanged();

        _cmbPaymentMethod = CreateDropDown();
        foreach (var method in CustomerPaymentMethods.All)
        {
            _cmbPaymentMethod.Items.Add(new NamedOption(CustomerPaymentMethods.ToDisplayLabel(method), method));
        }
        SelectOptionByValue(_cmbPaymentMethod, CustomerPaymentMethods.BankTransfer);
        _cmbPaymentMethod.SelectedIndexChanged += (_, _) => HandleTransactionDetailChanged();

        _txtReference = new TextBox
        {
            MaxLength = 100,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Receipt / OR / bank transfer / check number (optional)",
        };
        _txtReference.TextChanged += (_, _) => HandleTransactionDetailChanged();

        _txtNotes = new TextBox
        {
            MaxLength = 1000,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            PlaceholderText = "Optional payment notes or remarks...",
        };

        AddField("Buyer Customer *", _cmbCustomer);
        AddField("Won Opportunity *", _cmbOpportunity);
        AddField("Accepted Offer *", _cmbOffer);
        AddField("Amount (PHP) *", _txtAmount);
        AddField("Payment Date (UTC) *", _dtpPaymentDate);
        AddField("Payment Type *", _cmbPaymentType);
        AddField("Payment Method *", _cmbPaymentMethod);
        AddField("Reference Number", _txtReference);
        AddField("Notes", _txtNotes);

        _confirmBanner = new Panel
        {
            BackColor = Theme.Blend(Theme.Accent, Theme.White, 0.14f),
            Padding = new Padding(this.Px(12), this.Px(10), this.Px(12), this.Px(10)),
        };
        _lblConfirmSummary = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = Theme.TextPrimary,
        };
        _confirmBanner.Controls.Add(_lblConfirmSummary);

        _chkConfirm = new CheckBox
        {
            AutoSize = false,
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextPrimary,
            Text = "I confirm the customer, deal, and payment amount above are accurate and ready to record.",
            Checked = false,
            Enabled = false,
        };
        _chkConfirm.CheckedChanged += (_, _) =>
        {
            if (_syncingConfirmation)
            {
                return;
            }

            _confirmState.SetConfirmed(_chkConfirm.Checked);
            UpdateActionState();
        };

        _statusBanner = new Panel
        {
            Visible = false,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
        };
        _statusBanner.Controls.Add(_lblStatus);

        _btnCancel = new SecondaryButton { Text = "Cancel" };
        _btnCancel.Click += (_, _) =>
        {
            if (!_isSaving)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        _btnSave = new PrimaryButton
        {
            Text = "Record Payment",
            Glyph = Glyphs.Payments,
            Enabled = false,
        };
        _btnSave.Click += async (_, _) => await SaveAsync();

        _shell.BodyCanvas.Controls.AddRange([_headerCard, _balanceCard, _confirmBanner, _chkConfirm, _statusBanner]);
        foreach (var (caption, input) in _fieldRows)
        {
            _shell.BodyCanvas.Controls.Add(caption);
            _shell.BodyCanvas.Controls.Add(input);
        }
        _shell.FooterPanel.Controls.AddRange([_btnCancel, _btnSave]);
        _validation = new FieldValidationFeedback(_shell);
        _validation.AttachAutoClear(
            _cmbCustomer,
            _cmbOpportunity,
            _cmbOffer,
            _txtAmount,
            _dtpPaymentDate,
            _cmbPaymentType,
            _cmbPaymentMethod,
            _txtReference,
            _txtNotes,
            _chkConfirm);

        _confirmState.Reset(BuildConfirmationFingerprint());
        UpdateConfirmationSummary(relayout: false);
        LayoutControls();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AcceptButton = null;
        _confirmState.Reset(BuildConfirmationFingerprint());
        SetConfirmationChecked(false);
        UpdateConfirmationSummary(relayout: false);
        UpdateActionState();
        LayoutControls();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            await LoadEligibleDealsAsync();
        }
    }

    private static Label CreateBalanceValueLabel(UiValueKind valueKind = UiValueKind.Text)
    {
        var label = new Label
        {
            AutoSize = false,
            Text = "—",
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.White,
        };
        UiAlignment.Apply(label, valueKind);
        return label;
    }

    private static ComboBox CreateDropDown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private void AddBalanceRow(string caption, Label valueLabel)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            Text = caption,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.TopLeft,
        };
        _balanceCard.Controls.Add(keyLabel);
        _balanceCard.Controls.Add(valueLabel);
        _balanceRows.Add((keyLabel, valueLabel));
    }

    private void AddField(string caption, Control input)
    {
        var label = new Label
        {
            AutoSize = false,
            Text = caption,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.Ivory,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _fieldRows.Add((label, input));
    }

    private void RegenerateIdempotencyKey() => _currentIdempotencyKey = Guid.NewGuid().ToString("N");

    private async Task LoadEligibleDealsAsync()
    {
        _isLoadingLookups = true;
        UpdateActionState();
        ShowBanner("Loading eligible Buyer Customers and Won Sales Opportunities...", isError: false);

        try
        {
            var lookups = await _controller.LoadRecordPaymentLookupsAsync(_dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            var customerLeadIds = lookups.ActiveCustomerLeadIds;
            var allWonOpps = lookups.AllWonOpportunities;
            _eligibleOpportunities = lookups.EligibleOpportunities.ToList();
            _eligibleCustomers = lookups.EligibleCustomers.ToList();

            if (_preselectedOpportunityId.HasValue && _eligibleOpportunities.All(o => o.SalesOpportunityId != _preselectedOpportunityId.Value))
            {
                var targetedOpp = allWonOpps.FirstOrDefault(o => o.SalesOpportunityId == _preselectedOpportunityId.Value);
                if (targetedOpp is not null && !customerLeadIds.Contains(targetedOpp.LeadId))
                {
                    ClearSelectorsAndShowNotice($"Lead '{targetedOpp.LeadName}' on '{targetedOpp.OpportunityCode}' must be converted to a Customer before recording payments.");
                    return;
                }
            }

            if (_eligibleCustomers.Count == 0 || _eligibleOpportunities.Count == 0)
            {
                ClearSelectorsAndShowNotice("No eligible deals found. A payment requires an active Buyer Customer linked to a Won Sales Opportunity with an Accepted Offer.");
                return;
            }

            _syncingSelectors = true;
            try
            {
                _cmbCustomer.Items.Clear();
                foreach (var cust in _eligibleCustomers)
                {
                    _cmbCustomer.Items.Add(new CustomerOption(cust));
                }

                int selectedCustIdx = 0;
                if (_preselectedOpportunityId.HasValue)
                {
                    var preOpp = _eligibleOpportunities.FirstOrDefault(o => o.SalesOpportunityId == _preselectedOpportunityId.Value);
                    if (preOpp is not null)
                    {
                        int match = _eligibleCustomers.FindIndex(c => c.LeadId == preOpp.LeadId);
                        if (match >= 0) selectedCustIdx = match;
                    }
                }
                else if (_preselectedCustomerId.HasValue)
                {
                    int match = _eligibleCustomers.FindIndex(c => c.CustomerId == _preselectedCustomerId.Value);
                    if (match >= 0) selectedCustIdx = match;
                }

                _cmbCustomer.SelectedIndex = selectedCustIdx;
            }
            finally
            {
                _syncingSelectors = false;
            }

            HideBanner();
            await OnCustomerChangedAsync();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_controller.IsAuthenticated)
            {
                if (!IsDisposed)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }

                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(ex.Message, isError: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedLoadError("eligible deals"), isError: true);
            }
        }
        finally
        {
            _isLoadingLookups = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private void ClearSelectorsAndShowNotice(string message)
    {
        _cmbCustomer.Items.Clear();
        _cmbOpportunity.Items.Clear();
        _cmbOffer.Items.Clear();
        _currentSummary = null;
        UpdateBalanceDisplay();
        HandleTransactionDetailChanged(regenerateKey: false);
        ShowBanner(message, isError: true);
    }

    private async Task OnCustomerChangedAsync()
    {
        var selectedCustomer = (_cmbCustomer.SelectedItem as CustomerOption)?.Customer;
        _syncingSelectors = true;
        try
        {
            _cmbOpportunity.Items.Clear();
            _cmbOffer.Items.Clear();
            _currentSummary = null;

            if (selectedCustomer is not null)
            {
                var matchingOpps = _eligibleOpportunities
                    .Where(o => o.LeadId == selectedCustomer.LeadId)
                    .ToList();

                foreach (var opp in matchingOpps)
                {
                    _cmbOpportunity.Items.Add(new OpportunityOption(opp));
                }

                if (_cmbOpportunity.Items.Count > 0)
                {
                    int idx = 0;
                    if (_preselectedOpportunityId.HasValue)
                    {
                        int preIdx = matchingOpps.FindIndex(o => o.SalesOpportunityId == _preselectedOpportunityId.Value);
                        if (preIdx >= 0) idx = preIdx;
                    }

                    _cmbOpportunity.SelectedIndex = idx;
                }
            }
        }
        finally
        {
            _syncingSelectors = false;
        }

        await OnOpportunityChangedAsync();
    }

    private async Task OnOpportunityChangedAsync()
    {
        var selectedOpp = (_cmbOpportunity.SelectedItem as OpportunityOption)?.Opportunity;
        _cmbOffer.Items.Clear();
        _currentSummary = null;
        RegenerateIdempotencyKey();

        if (selectedOpp is null)
        {
            UpdateBalanceDisplay();
            UpdateActionState();
            return;
        }

        _isLoadingSummary = true;
        UpdateBalanceDisplay();
        UpdateActionState();

        try
        {
            var summary = await _controller.LoadOpportunityPaymentsAsync(selectedOpp.SalesOpportunityId, _dialogCts.Token);
            if (IsDisposed)
            {
                return;
            }

            _currentSummary = summary;
            if (summary.AcceptedOfferId.HasValue && summary.AcceptedOfferAmount.HasValue)
            {
                _cmbOffer.Items.Add(new OfferOption(summary.AcceptedOfferId.Value, summary.AcceptedOfferAmount.Value));
                _cmbOffer.SelectedIndex = 0;
            }

            UpdateBalanceDisplay();
            if (!summary.IsLeadConverted)
            {
                ShowBanner("This opportunity's Buyer Lead has not been converted to a Customer.", isError: true);
            }
            else if (!summary.AcceptedOfferId.HasValue)
            {
                ShowBanner("No active Accepted Offer was found on this Sales Opportunity.", isError: true);
            }
            else if (summary.RemainingBalance is <= 0m)
            {
                ShowBanner("This Accepted Offer is already paid in full.", isError: true);
            }
            else
            {
                HideBanner();
            }
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_controller.IsAuthenticated)
            {
                if (!IsDisposed)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }

                return;
            }

            if (!IsDisposed)
            {
                ShowBanner(ex.Message, isError: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedLoadError("the deal payment summary"), isError: true);
            }
        }
        finally
        {
            _isLoadingSummary = false;
            if (!IsDisposed)
            {
                HandleTransactionDetailChanged(regenerateKey: false);
            }
        }
    }

    private void UpdateBalanceDisplay()
    {
        if (_isLoadingSummary)
        {
            _lblOfferAmountValue.Text = "Loading...";
            _lblTotalPaidValue.Text = "Loading...";
            _lblRemainingValue.Text = "Loading...";
            _lblProgressValue.Text = "Loading...";
            return;
        }

        if (_currentSummary is null)
        {
            _lblOfferAmountValue.Text = "—";
            _lblTotalPaidValue.Text = "—";
            _lblRemainingValue.Text = "—";
            _lblProgressValue.Text = "—";
            return;
        }

        _lblOfferAmountValue.Text = _currentSummary.AcceptedOfferAmount.HasValue
            ? Formatters.CurrencyExact(_currentSummary.AcceptedOfferAmount.Value)
            : "—";
        _lblTotalPaidValue.Text = Formatters.CurrencyExact(_currentSummary.TotalCompletedAmount);
        _lblRemainingValue.Text = _currentSummary.RemainingBalance.HasValue
            ? Formatters.CurrencyExact(_currentSummary.RemainingBalance.Value)
            : "—";
        _lblProgressValue.Text = DealPaymentProgressStatuses.ToDisplayLabel(_currentSummary.PaymentProgressStatus);
    }

    private string BuildConfirmationFingerprint()
    {
        var customerId = (_cmbCustomer.SelectedItem as CustomerOption)?.Customer.CustomerId;
        var oppId = (_cmbOpportunity.SelectedItem as OpportunityOption)?.Opportunity.SalesOpportunityId;
        var offerId = (_cmbOffer.SelectedItem as OfferOption)?.OfferId;
        var paymentDate = DateOnly.FromDateTime(_dtpPaymentDate.Value.Date);
        var typeValue = (_cmbPaymentType.SelectedItem as NamedOption)?.ApiValue;
        var methodValue = (_cmbPaymentMethod.SelectedItem as NamedOption)?.ApiValue;

        return ActionConfirmationPolicy.BuildRecordPaymentFingerprint(
            customerId,
            oppId,
            offerId,
            _txtAmount.Text,
            paymentDate,
            typeValue,
            methodValue,
            _txtReference.Text);
    }

    private void SetConfirmationChecked(bool isChecked)
    {
        _syncingConfirmation = true;
        try
        {
            _chkConfirm.Checked = isChecked;
        }
        finally
        {
            _syncingConfirmation = false;
        }
    }

    private void HandleTransactionDetailChanged(bool regenerateKey = true)
    {
        if (regenerateKey && !_syncingSelectors)
        {
            RegenerateIdempotencyKey();
        }

        if (_confirmState.SyncContext(BuildConfirmationFingerprint()))
        {
            SetConfirmationChecked(false);
        }

        UpdateConfirmationSummary();
        UpdateActionState();
    }

    private void UpdateConfirmationSummary(bool relayout = true)
    {
        string customerText = (_cmbCustomer.SelectedItem as CustomerOption)?.ToString() ?? "Not selected";
        var oppOpt = _cmbOpportunity.SelectedItem as OpportunityOption;
        var offerOpt = _cmbOffer.SelectedItem as OfferOption;
        string dealText = oppOpt is not null && offerOpt is not null
            ? $"{oppOpt.Opportunity.OpportunityCode} / Offer #{offerOpt.OfferId}"
            : oppOpt is not null
                ? oppOpt.Opportunity.OpportunityCode
                : "Not selected";

        string amountText = "Enter payment amount";
        decimal? parsedAmount = null;
        if (InputValidation.TryParsePositiveMoney(_txtAmount.Text, "Payment Amount", required: true, out decimal? validAmount, out _))
        {
            parsedAmount = validAmount;
            amountText = Formatters.CurrencyExact(validAmount!.Value);
        }

        string balanceAfterText = _currentSummary?.RemainingBalance is decimal remaining
            ? parsedAmount is decimal amt
                ? amt <= remaining
                    ? Formatters.CurrencyExact(remaining - amt)
                    : $"Exceeds remaining ({Formatters.CurrencyExact(remaining)})"
                : Formatters.CurrencyExact(remaining)
            : "—";

        string typeLabel = (_cmbPaymentType.SelectedItem as NamedOption)?.Label ?? "—";
        string methodLabel = (_cmbPaymentMethod.SelectedItem as NamedOption)?.Label ?? "—";
        DateOnly paymentDate = DateOnly.FromDateTime(_dtpPaymentDate.Value.Date);

        string summaryText =
            $"Transaction Review: {customerText}  •  {dealText}\r\n" +
            $"Amount: {amountText}  •  Remaining After Payment: {balanceAfterText}  •  {paymentDate:yyyy-MM-dd} UTC ({typeLabel} / {methodLabel})\r\n" +
            "Recorded payments cannot be edited or deleted (only an Admin can Void or Refund).";

        if (string.Equals(_lblConfirmSummary.Text, summaryText, StringComparison.Ordinal))
        {
            return;
        }

        _lblConfirmSummary.Text = summaryText;
        if (relayout && !_disposed && IsHandleCreated)
        {
            int pad = this.Px(20);
            int width = Math.Max(this.Px(300), _shell.BodyCanvas.Width - pad * 2);
            var warnFont = Theme.GetFont(ThemeFont.Small, this);
            int newHeight = LeadDialogHelper.MeasureHeight(this, summaryText, warnFont, width - this.Px(28), this.Px(58), verticalPadding: 22);
            if (newHeight != _confirmBanner.Height)
            {
                LayoutControls();
            }
        }
    }

    private void UpdateActionState()
    {
        bool busy = _isLoadingLookups || _isLoadingSummary || _isSaving;
        _cmbCustomer.Enabled = !busy && _cmbCustomer.Items.Count > 0;
        _cmbOpportunity.Enabled = !busy && _cmbOpportunity.Items.Count > 0;
        _cmbOffer.Enabled = !busy && _cmbOffer.Items.Count > 0;
        _txtAmount.Enabled = !busy;
        _dtpPaymentDate.Enabled = !busy;
        _cmbPaymentType.Enabled = !busy;
        _cmbPaymentMethod.Enabled = !busy;
        _txtReference.Enabled = !busy;
        _txtNotes.Enabled = !busy;
        _btnCancel.Enabled = !_isSaving;

        bool canSubmit = !busy &&
                         _cmbCustomer.SelectedItem is CustomerOption &&
                         _cmbOpportunity.SelectedItem is OpportunityOption &&
                         _cmbOffer.SelectedItem is OfferOption &&
                         _currentSummary is { IsLeadConverted: true, RemainingBalance: > 0m };

        _chkConfirm.Enabled = canSubmit;
        _btnSave.Enabled = _confirmState.CanProceed(
            isEligible: canSubmit,
            isBusy: busy,
            requiresConfirmation: true,
            hasRequiredInputs: !string.IsNullOrWhiteSpace(_txtAmount.Text));
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _isLoadingLookups || _isLoadingSummary)
        {
            return;
        }

        _validation.Clear();
        var errors = new List<string>();

        var customerOpt = _cmbCustomer.SelectedItem as CustomerOption;
        if (customerOpt is null)
        {
            errors.Add("• Select an active Buyer Customer.");
            _validation.MarkInvalid(_cmbCustomer);
        }

        var oppOpt = _cmbOpportunity.SelectedItem as OpportunityOption;
        if (oppOpt is null)
        {
            errors.Add("• Select an eligible Won Opportunity.");
            _validation.MarkInvalid(_cmbOpportunity);
        }

        var offerOpt = _cmbOffer.SelectedItem as OfferOption;
        if (offerOpt is null)
        {
            errors.Add("• No active Accepted Offer is linked to the selected deal.");
            _validation.MarkInvalid(_cmbOffer);
        }

        var typeOpt = _cmbPaymentType.SelectedItem as NamedOption;
        if (typeOpt is null)
        {
            errors.Add("• Select a Payment Type.");
            _validation.MarkInvalid(_cmbPaymentType);
        }

        var methodOpt = _cmbPaymentMethod.SelectedItem as NamedOption;
        if (methodOpt is null)
        {
            errors.Add("• Select a Payment Method.");
            _validation.MarkInvalid(_cmbPaymentMethod);
        }

        if (_currentSummary is not null && !_currentSummary.IsLeadConverted)
        {
            errors.Add("• This opportunity's Buyer Lead has not been converted to a Customer.");
            _validation.MarkInvalid(_cmbOpportunity);
        }
        else if (_currentSummary is not null && _currentSummary.RemainingBalance is <= 0m)
        {
            errors.Add("• This Accepted Offer is already paid in full.");
            _validation.MarkInvalid(_cmbOpportunity);
        }

        decimal amount = 0m;
        if (!InputValidation.TryParsePositiveMoney(_txtAmount.Text, "Payment Amount", required: true, out decimal? parsedAmount, out string? amountError))
        {
            errors.Add($"• {amountError}");
            _validation.MarkInvalid(_txtAmount);
        }
        else
        {
            amount = parsedAmount!.Value;
            if (_currentSummary?.RemainingBalance is decimal remaining && amount > remaining)
            {
                errors.Add($"• Amount ({Formatters.CurrencyExact(amount)}) exceeds the remaining balance ({Formatters.CurrencyExact(remaining)}).");
                _validation.MarkInvalid(_txtAmount);
            }
        }

        DateOnly paymentDate = DateOnly.FromDateTime(_dtpPaymentDate.Value.Date);
        DateOnly utcToday = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!InputValidation.ValidateDateRange(
                paymentDate,
                new DateOnly(1900, 1, 1),
                utcToday,
                "Payment Date (UTC)",
                out string? dateError,
                maxDescription: "today (UTC)"))
        {
            errors.Add($"• {dateError}");
            _validation.MarkInvalid(_dtpPaymentDate);
        }

        if (!InputValidation.ValidateOptionalText(_txtReference.Text, "Reference Number", 100, out string? referenceNumber, out string? referenceError))
        {
            errors.Add($"• {referenceError}");
            _validation.MarkInvalid(_txtReference);
        }

        if (!InputValidation.ValidateOptionalText(_txtNotes.Text, "Notes", 1000, out string? notes, out string? notesError, allowMultiline: true))
        {
            errors.Add($"• {notesError}");
            _validation.MarkInvalid(_txtNotes);
        }

        if (!_chkConfirm.Checked)
        {
            errors.Add("• Confirm the transaction review checkbox before recording this payment.");
            _validation.MarkInvalid(_chkConfirm);
        }

        if (errors.Count > 0 || customerOpt is null || oppOpt is null || offerOpt is null || typeOpt is null || methodOpt is null)
        {
            ShowBanner(string.Join(Environment.NewLine, errors), isError: true);
            _validation.FocusFirstInvalid();
            return;
        }

        _isSaving = true;
        HideBanner();
        UpdateActionState();

        try
        {
            var created = await _controller.RecordPaymentAsync(
                new RecordCustomerPaymentDto
                {
                    CustomerId = customerOpt.Customer.CustomerId,
                    SalesOpportunityId = oppOpt.Opportunity.SalesOpportunityId,
                    OfferId = offerOpt.OfferId,
                    Amount = amount,
                    PaymentDate = paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    PaymentType = typeOpt.ApiValue,
                    PaymentMethod = methodOpt.ApiValue,
                    ReferenceNumber = referenceNumber,
                    IdempotencyKey = _currentIdempotencyKey,
                    Notes = notes,
                },
                _dialogCts.Token);

            if (IsDisposed)
            {
                return;
            }

            RecordedPayment = created;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
            // Closed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_controller.IsAuthenticated)
            {
                if (!IsDisposed)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }

                return;
            }

            if (!IsDisposed)
            {
                _validation.ApplyApiFieldErrors(ex, new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
                {
                    ["CustomerId"] = _cmbCustomer,
                    ["SalesOpportunityId"] = _cmbOpportunity,
                    ["OfferId"] = _cmbOffer,
                    ["Amount"] = _txtAmount,
                    ["PaymentDate"] = _dtpPaymentDate,
                    ["PaymentType"] = _cmbPaymentType,
                    ["PaymentMethod"] = _cmbPaymentMethod,
                    ["ReferenceNumber"] = _txtReference,
                    ["Notes"] = _txtNotes,
                });
                ShowBanner(ex.Message, isError: true);
            }
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                ShowBanner(InputValidation.FriendlyUnexpectedSaveError("recording the payment"), isError: true);
            }
        }
        finally
        {
            _isSaving = false;
            if (!IsDisposed)
            {
                UpdateActionState();
            }
        }
    }

    private static void SelectOptionByValue(ComboBox combo, string target)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is NamedOption opt && string.Equals(opt.ApiValue, target, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border, showAccentStrip: true, accentColor: Theme.BrandBlue);

        int pad = this.Px(20);
        int topPad = this.Px(14);
        TextDraw.Draw(
            g,
            "Record Customer Payment",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, _headerCard.Width - pad * 2, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            "Log a full or partial payment against an active Buyer Customer and Accepted Offer.",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, topPad + this.Px(30), _headerCard.Width - pad * 2, this.Px(22)),
            Theme.TextSecondary);
    }

    private void LayoutControls()
    {
        if (_disposed)
        {
            return;
        }

        int pad = this.Px(20);
        int btnH = this.Px(38);
        int footerPadY = this.Px(14);
        int footerHeight = btnH + footerPadY * 2;

        _shell.ApplyLayout(
            canvasWidth =>
            {
                int width = Math.Max(this.Px(300), canvasWidth - pad * 2);

                _headerCard.Bounds = new Rectangle(pad, pad, width, this.Px(74));
                int y = _headerCard.Bottom + this.Px(10);

                int inset = this.Px(Theme.Metrics.CardInset);
                int rowY = this.Px(Theme.Metrics.CardHeader);
                int keyW = this.Px(156);
                int valW = Math.Max(this.Px(120), width - inset * 2 - keyW - this.Px(12));
                var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
                var valFont = Theme.GetFont(ThemeFont.BodySemibold, this);

                foreach (var (keyLabel, valueLabel) in _balanceRows)
                {
                    keyLabel.Font = keyFont;
                    valueLabel.Font = valFont;
                    keyLabel.Bounds = new Rectangle(inset, rowY, keyW, this.Px(20));
                    valueLabel.Bounds = new Rectangle(inset + keyW + this.Px(12), rowY, valW, this.Px(20));
                    rowY += this.Px(24);
                }

                _balanceCard.Bounds = new Rectangle(pad, y, width, rowY - this.Px(4) + this.Px(Theme.Metrics.CardBottomInset));
                y = _balanceCard.Bottom + this.Px(12);

                int labelW = Math.Min(this.Px(168), Math.Max(this.Px(126), (int)(width * 0.31f)));
                int inputW = Math.Max(this.Px(160), width - labelW - this.Px(10));
                int ctrlH = this.Px(GridStyler.ControlHeight);
                var bodyFont = Theme.GetFont(ThemeFont.Body, this);

                foreach (var (caption, input) in _fieldRows)
                {
                    caption.Font = keyFont;
                    input.Font = bodyFont;
                    int h = ReferenceEquals(input, _txtNotes) ? this.Px(58) : ctrlH;
                    caption.Bounds = new Rectangle(pad, y + this.Px(4), labelW, this.Px(22));
                    input.Bounds = new Rectangle(pad + labelW + this.Px(10), y, inputW, h);
                    y += h + this.Px(8);
                }

                y += this.Px(4);
                _lblConfirmSummary.Font = Theme.GetFont(ThemeFont.Small, this);
                int confirmBannerH = LeadDialogHelper.MeasureHeight(this, _lblConfirmSummary.Text, _lblConfirmSummary.Font, width - this.Px(28), this.Px(58), verticalPadding: 22);
                _confirmBanner.Bounds = new Rectangle(pad, y, width, confirmBannerH);
                y = _confirmBanner.Bottom + this.Px(10);

                _chkConfirm.Font = Theme.GetFont(ThemeFont.BodySemibold, this);
                int chkH = LeadDialogHelper.MeasureHeight(this, _chkConfirm.Text, _chkConfirm.Font, width - this.Px(28), this.Px(26), verticalPadding: 6);
                _chkConfirm.Bounds = new Rectangle(pad, y, width, chkH);
                y = _chkConfirm.Bottom + this.Px(10);

                if (_statusBanner.Visible)
                {
                    _lblStatus.Font = Theme.GetFont(ThemeFont.Small, this);
                    int bannerH = LeadDialogHelper.MeasureHeight(this, _lblStatus.Text, _lblStatus.Font, width - this.Px(28), this.Px(40), verticalPadding: 18);
                    _statusBanner.Bounds = new Rectangle(pad, y, width, bannerH);
                    y = _statusBanner.Bottom + this.Px(8);
                }

                return y + pad - this.Px(4);
            },
            footerHeight,
            footerWidth =>
            {
                int width = Math.Max(this.Px(300), footerWidth - pad * 2);
                int saveW = GridStyler.MeasureButtonWidth(this, _btnSave, 160);
                int cancelW = GridStyler.MeasureButtonWidth(this, _btnCancel, 102);

                _btnSave.Bounds = new Rectangle(pad + width - saveW, footerPadY, saveW, btnH);
                _btnCancel.Bounds = new Rectangle(_btnSave.Left - this.Px(10) - cancelW, footerPadY, cancelW, btnH);
            });
    }

    private void ShowBanner(string message, bool isError)
    {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = isError ? Theme.NegativeDelta : Theme.TextSecondary;
        _statusBanner.BackColor = isError
            ? Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f)
            : Theme.Blend(Theme.Beige, Theme.White, 0.35f);
        _statusBanner.Visible = true;
        LayoutControls();
        if (isError)
        {
            _shell.ScrollControlIntoView(_statusBanner);
        }
    }

    private void HideBanner()
    {
        if (_statusBanner.Visible)
        {
            _statusBanner.Visible = false;
            LayoutControls();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !_isSaving)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_disposed)
        {
            _dialogCts.Cancel();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _dialogCts.Cancel();
            _dialogCts.Dispose();
        }

        base.Dispose(disposing);
    }
}
