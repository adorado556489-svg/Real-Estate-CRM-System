using RealEstate.desktop.Controls;
using RealEstate.desktop.Models;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

public sealed partial class CustomerDetailsDialog
{
    private static readonly GridColumnSpec[] EligibleBenefitColumnSpecs =
    [
        new("BenefitCode", 108, 88f),
        new("Tier", 146, 106f),
        new("Title", 185, 148f),
        new("Category", 136, 110f),
        new("Remaining", 104, 86f),
        new("Eligibility", 112, 92f),
        new("Reason", 205, 162f),
    ];

    private static readonly GridColumnSpec[] EligiblePromotionColumnSpecs =
    [
        new("PromotionCode", 112, 90f),
        new("Title", 185, 148f),
        new("Audience", 138, 112f),
        new("Window", 172, 138f),
        new("Remaining", 104, 86f),
        new("Eligibility", 112, 92f),
        new("Reason", 205, 162f),
    ];

    private static readonly GridColumnSpec[] CustomerRedemptionColumnSpecs =
    [
        new("RedemptionCode", 122, 98f),
        new("SourceType", 120, 96f),
        new("OfferTitle", 185, 148f),
        new("TierSnapshot", 146, 106f),
        new("Status", 104, 84f),
        new("Recorded", 160, 130f),
        new("Notes", 180, 145f),
    ];

    private static readonly GridColumnSpec[] LoyaltyHistoryColumnSpecs =
    [
        new("ChangedAt", 156, 128f),
        new("FromTier", 146, 106f),
        new("ToTier", 146, 106f),
        new("Purchases", 90, 74f),
        new("VerifiedValue", 142, 114f),
        new("Trigger", 142, 114f),
        new("ChangedBy", 136, 110f),
        new("Notes", 170, 136f),
    ];

    private BufferedPanel _loyaltyHost = null!;
    private CardPanel _loyaltySummaryCard = null!;
    private Label _lblLoyaltyNotice = null!;
    private SecondaryButton? _btnLoyaltyRecalculate;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _loyaltySummaryRows = [];

    private CardPanel _referralSummaryCard = null!;
    private readonly List<(Label KeyLabel, Label ValueLabel)> _referralSummaryRows = [];

    private CardPanel _eligibleBenefitsCard = null!;
    private Label _lblBenefitOfferHint = null!;
    private PrimaryButton _btnRedeemBenefit = null!;
    private DataGridView _eligibleBenefitsGrid = null!;
    private Label _lblEligibleBenefitsEmpty = null!;

    private CardPanel _eligiblePromotionsCard = null!;
    private Label _lblPromoOfferHint = null!;
    private PrimaryButton _btnRedeemPromotion = null!;
    private DataGridView _eligiblePromotionsGrid = null!;
    private Label _lblEligiblePromotionsEmpty = null!;

    private CardPanel _redemptionsCard = null!;
    private Label _lblRedemptionsSummary = null!;
    private SecondaryButton _btnFulfillRedemption = null!;
    private SecondaryButton? _btnVoidRedemption;
    private DataGridView _redemptionsGrid = null!;
    private Label _lblRedemptionsEmpty = null!;

    private CardPanel _loyaltyHistoryCard = null!;
    private DataGridView _loyaltyHistoryGrid = null!;
    private Label _lblLoyaltyHistoryEmpty = null!;

    private void InitializeLoyaltyTab()
    {
        _loyaltyHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
            Visible = false,
        };

        _loyaltySummaryCard = new CardPanel
        {
            Title = "Loyalty Tier & Qualification",
            Subtitle = "Backend-evaluated customer tier, cumulative qualifying purchases, and next-tier progress.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _loyaltySummaryCard.Paint += OnPaintLoyaltySummaryCard;
        _lblLoyaltyNotice = new Label
        {
            AutoSize = false,
            BackColor = Theme.SurfaceSubtle,
            ForeColor = Theme.TextPrimary,
            Padding = new Padding(this.Px(10), this.Px(6), this.Px(10), this.Px(6)),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Open this tab to load live customer loyalty qualification details.",
        };
        _loyaltySummaryCard.Controls.Add(_lblLoyaltyNotice);

        if (_loyaltyController.CanRecalculate)
        {
            _btnLoyaltyRecalculate = new SecondaryButton
            {
                Text = "Recalculate Loyalty",
                Glyph = Glyphs.Refresh,
            };
            _btnLoyaltyRecalculate.Click += async (_, _) => await RecalculateSingleCustomerLoyaltyAsync();
            _loyaltySummaryCard.Controls.Add(_btnLoyaltyRecalculate);
        }

        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "LoyaltyTier", "Current Tier");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "LoyaltyEligibility", "Qualification Status");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "CompletedPurchases", "Completed Purchases");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "VerifiedValue", "Verified Transaction Value");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "NextTier", "Next Tier Progress");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "QualifiedAt", "Qualified At");
        AddLoyaltyRow(_loyaltySummaryCard, _loyaltySummaryRows, "LastEvaluatedAt", "Last Evaluated");

        _referralSummaryCard = new CardPanel
        {
            Title = "Referral Attribution & Network",
            Subtitle = "Originating customer referrer and referrals attributed to this customer.",
            ContentInset = Theme.Metrics.CardInset,
        };
        AddLoyaltyRow(_referralSummaryCard, _referralSummaryRows, "ReferralReferredBy", "Referred By");
        AddLoyaltyRow(_referralSummaryCard, _referralSummaryRows, "ReferralNotes", "Referral Notes");
        AddLoyaltyRow(_referralSummaryCard, _referralSummaryRows, "ReferralTotalLeads", "Total Referred Leads");
        AddLoyaltyRow(_referralSummaryCard, _referralSummaryRows, "ReferralActiveLeads", "Active Referred Leads");
        AddLoyaltyRow(_referralSummaryCard, _referralSummaryRows, "ReferralConverted", "Converted Referrals");

        _eligibleBenefitsCard = new CardPanel
        {
            Title = "Eligible Loyalty Benefits",
            Subtitle = "Server-evaluated tier benefits. Only offers marked Eligible by the backend can be redeemed.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _lblBenefitOfferHint = CreateHintLabel("Select an Eligible benefit to record a redemption.");
        _btnRedeemBenefit = new PrimaryButton { Text = "Redeem Benefit", Enabled = false };
        _btnRedeemBenefit.Click += async (_, _) => await RedeemSelectedBenefitAsync();
        _eligibleBenefitsGrid = CreateLoyaltyGrid(OnEligibleOffersGridCellPainting);
        _eligibleBenefitsGrid.Columns.AddRange(
            new DataGridViewTextBoxColumn { Name = "BenefitCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Tier", HeaderText = "Tier", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Benefit", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Remaining", HeaderText = "Remaining", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Eligibility", HeaderText = "Eligibility", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Reason", HeaderText = "Ineligibility Reason", SortMode = DataGridViewColumnSortMode.NotSortable });
        _eligibleBenefitsGrid.SelectionChanged += (_, _) => UpdateLoyaltyActionButtons();
        _lblEligibleBenefitsEmpty = CreateEmptyLabel("No active loyalty benefits available.");
        _eligibleBenefitsCard.Controls.AddRange([_lblBenefitOfferHint, _btnRedeemBenefit, _eligibleBenefitsGrid, _lblEligibleBenefitsEmpty]);

        _eligiblePromotionsCard = new CardPanel
        {
            Title = "Eligible Promotions",
            Subtitle = "Server-evaluated active campaigns. Profile-independent offers remain available even if loyalty recalculation is pending.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _lblPromoOfferHint = CreateHintLabel("Select an Eligible promotion to record a redemption.");
        _btnRedeemPromotion = new PrimaryButton { Text = "Redeem Promotion", Enabled = false };
        _btnRedeemPromotion.Click += async (_, _) => await RedeemSelectedPromotionAsync();
        _eligiblePromotionsGrid = CreateLoyaltyGrid(OnEligibleOffersGridCellPainting);
        _eligiblePromotionsGrid.Columns.AddRange(
            new DataGridViewTextBoxColumn { Name = "PromotionCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Promotion", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Audience", HeaderText = "Target Audience", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Window", HeaderText = "Window", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Remaining", HeaderText = "Remaining", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Eligibility", HeaderText = "Eligibility", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Reason", HeaderText = "Ineligibility Reason", SortMode = DataGridViewColumnSortMode.NotSortable });
        _eligiblePromotionsGrid.SelectionChanged += (_, _) => UpdateLoyaltyActionButtons();
        _lblEligiblePromotionsEmpty = CreateEmptyLabel("No active promotions available.");
        _eligiblePromotionsCard.Controls.AddRange([_lblPromoOfferHint, _btnRedeemPromotion, _eligiblePromotionsGrid, _lblEligiblePromotionsEmpty]);

        _redemptionsCard = new CardPanel
        {
            Title = "Benefit & Promotion Redemptions",
            Subtitle = "Recorded, fulfilled, and voided customer redemptions.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _lblRedemptionsSummary = CreateHintLabel("Select a Recorded redemption to fulfill or void.");
        _btnFulfillRedemption = new SecondaryButton { Text = "Fulfill Selected", Enabled = false };
        _btnFulfillRedemption.Click += async (_, _) => await FulfillSelectedCustomerRedemptionAsync();
        _redemptionsCard.Controls.AddRange([_lblRedemptionsSummary, _btnFulfillRedemption]);

        if (_loyaltyController.CanVoidRedemptions)
        {
            _btnVoidRedemption = new SecondaryButton { Text = "Void Selected", Enabled = false, Danger = true };
            _btnVoidRedemption.Click += async (_, _) => await VoidSelectedCustomerRedemptionAsync();
            _redemptionsCard.Controls.Add(_btnVoidRedemption);
        }

        _redemptionsGrid = CreateLoyaltyGrid(OnCustomerRedemptionsCellPainting);
        _redemptionsGrid.Columns.AddRange(
            new DataGridViewTextBoxColumn { Name = "RedemptionCode", HeaderText = "Code", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "SourceType", HeaderText = "Source", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "OfferTitle", HeaderText = "Benefit / Promotion", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "TierSnapshot", HeaderText = "Tier", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Recorded", HeaderText = "Recorded", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes / Void Reason", SortMode = DataGridViewColumnSortMode.NotSortable });
        _redemptionsGrid.SelectionChanged += (_, _) => UpdateLoyaltyActionButtons();
        _lblRedemptionsEmpty = CreateEmptyLabel("No benefit or promotion redemptions recorded yet.");
        _redemptionsCard.Controls.AddRange([_redemptionsGrid, _lblRedemptionsEmpty]);

        _loyaltyHistoryCard = new CardPanel
        {
            Title = "Loyalty Tier History",
            Subtitle = "Append-only record of tier evaluations and changes.",
            ContentInset = Theme.Metrics.CardInset,
        };
        _loyaltyHistoryGrid = CreateLoyaltyGrid(OnLoyaltyHistoryCellPainting);
        _loyaltyHistoryGrid.Columns.AddRange(
            new DataGridViewTextBoxColumn { Name = "ChangedAt", HeaderText = "Changed At", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "FromTier", HeaderText = "From Tier", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "ToTier", HeaderText = "To Tier", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Purchases", HeaderText = "Purchases", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "VerifiedValue", HeaderText = "Verified Value", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Trigger", HeaderText = "Trigger", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "ChangedBy", HeaderText = "Changed By", SortMode = DataGridViewColumnSortMode.NotSortable },
            new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Notes", SortMode = DataGridViewColumnSortMode.NotSortable });
        _lblLoyaltyHistoryEmpty = CreateEmptyLabel("No loyalty tier history entries recorded yet.");
        _loyaltyHistoryCard.Controls.AddRange([_loyaltyHistoryGrid, _lblLoyaltyHistoryEmpty]);

        _loyaltyHost.Controls.AddRange(
        [
            _loyaltySummaryCard,
            _referralSummaryCard,
            _eligibleBenefitsCard,
            _eligiblePromotionsCard,
            _redemptionsCard,
            _loyaltyHistoryCard,
        ]);
        Controls.Add(_loyaltyHost);
    }

    private void OnPaintLoyaltySummaryCard(object? sender, PaintEventArgs e)
    {
        var detail = _loyaltyBundle?.Detail;
        if (detail is null || _loyaltySummaryCard.Width <= 0)
        {
            return;
        }

        int rightEdge = _loyaltySummaryCard.Width - this.Px(Theme.Metrics.CardInset);
        if (!string.Equals(detail.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.OrdinalIgnoreCase) &&
            LoyaltyTierEmblem.TryParseTier(detail.CurrentTierCode, out var tier))
        {
            LoyaltyTierEmblem.Draw(
                e.Graphics,
                _loyaltySummaryCard,
                tier,
                rightEdge,
                this.Px(34),
                LoyaltyEmblemSize.Prominent,
                alignRight: true);
            return;
        }

        string tierBadge = string.Equals(detail.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.OrdinalIgnoreCase)
            ? "N/A (Seller)"
            : LoyaltyPresentationHelper.FormatLabel(detail.CurrentTierCode);

        Badge.Draw(
            e.Graphics,
            _loyaltySummaryCard,
            tierBadge,
            rightEdge,
            this.Px(28),
            alignRight: true);
    }

    private void AddLoyaltyRow(CardPanel card, List<(Label KeyLabel, Label ValueLabel)> bucket, string key, string caption) =>
        AddRow(card, bucket, key, caption);

    private DataGridView CreateLoyaltyGrid(DataGridViewCellPaintingEventHandler? painter)
    {
        var grid = new DataGridView();
        GridStyler.Apply(grid, this);
        GridStyler.EnableScrollForwarding(grid);
        if (painter is not null)
        {
            grid.CellPainting += painter;
        }
        return grid;
    }

    private Label CreateHintLabel(string text) => new()
    {
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
        Text = text,
    };

    private Label CreateEmptyLabel(string text) => new()
    {
        Visible = false,
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleCenter,
        Text = text,
    };

    private void OnEligibleOffersGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || sender is not DataGridView grid) return;
        string colName = grid.Columns[e.ColumnIndex].Name;
        if (colName == "Tier")
        {
            GridStyler.PaintLoyaltyTierCell(grid, this, e, e.Value as string);
        }
        else if (colName == "Eligibility")
        {
            GridStyler.PaintBadgeCell(grid, this, e, e.Value as string);
        }
    }

    private void OnCustomerRedemptionsCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
        string colName = _redemptionsGrid.Columns[e.ColumnIndex].Name;
        if (colName == "TierSnapshot")
        {
            GridStyler.PaintLoyaltyTierCell(_redemptionsGrid, this, e, e.Value as string);
        }
        else if (colName == "Status")
        {
            GridStyler.PaintBadgeCell(_redemptionsGrid, this, e, e.Value as string);
        }
    }

    private void OnLoyaltyHistoryCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
        string colName = _loyaltyHistoryGrid.Columns[e.ColumnIndex].Name;
        if (colName is "FromTier" or "ToTier")
        {
            GridStyler.PaintLoyaltyTierCell(_loyaltyHistoryGrid, this, e, e.Value as string);
        }
    }

    private async Task RefreshLoyaltyTabAsync()
    {
        if (_isLoadingLoyalty || IsDisposed)
        {
            return;
        }

        _isLoadingLoyalty = true;
        UpdateLoyaltyActionButtons();
        _lblLoyaltyNotice.Text = "Loading customer loyalty qualification, eligible offers, redemptions, and referrals...";

        try
        {
            _loyaltyBundle = await _loyaltyController.LoadCustomerLoyaltyBundleAsync(_customer.CustomerId, _dialogCts.Token);
            if (IsDisposed) return;
            _loyaltyLoadedOnce = true;
            BindLoyaltyTab();
            LayoutDialog();
        }
        catch (OperationCanceledException) when (_dialogCts.IsCancellationRequested)
        {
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
                _lblLoyaltyNotice.Text = LoyaltyPresentationHelper.FormatApiError(ex, "loading loyalty details");
            }
        }
        finally
        {
            _isLoadingLoyalty = false;
            if (!IsDisposed)
            {
                UpdateLoyaltyActionButtons();
            }
        }
    }

    private void BindLoyaltyTab()
    {
        var detail = _loyaltyBundle?.Detail;
        var offers = _loyaltyBundle?.EligibleOffers;
        var redemptions = _loyaltyBundle?.Redemptions;
        var referrals = _loyaltyBundle?.Referrals;

        if (detail is not null)
        {
            _btnTabLoyalty.Text = $"Loyalty & Rewards ({LoyaltyPresentationHelper.FormatLabel(detail.CurrentTierCode)})";
            _valueLabels["LoyaltyTier"].Text = string.Equals(detail.EligibilityStatus, LoyaltyEligibilityStatuses.NotApplicable, StringComparison.OrdinalIgnoreCase)
                ? "N/A (Seller)"
                : $"{detail.CurrentTierName} ({detail.CurrentTierCode})";
            _valueLabels["LoyaltyEligibility"].Text = offers is not null
                ? LoyaltyPresentationHelper.FormatLabel(offers.OverallEligibilityState)
                : LoyaltyPresentationHelper.FormatLabel(detail.EligibilityStatus);
            _valueLabels["CompletedPurchases"].Text = detail.CompletedPurchasesCount.ToString();
            _valueLabels["VerifiedValue"].Text = LoyaltyPresentationHelper.FormatCurrency(detail.VerifiedTransactionValue);
            _valueLabels["NextTier"].Text = LoyaltyPresentationHelper.FormatNextTierSummary(detail);
            _valueLabels["QualifiedAt"].Text = LoyaltyPresentationHelper.FormatTimestamp(detail.QualifiedAt);
            _valueLabels["LastEvaluatedAt"].Text = LoyaltyPresentationHelper.FormatTimestamp(detail.LastEvaluatedAt);

            _lblLoyaltyNotice.Text = (offers?.OverallEligibilityState) switch
            {
                OfferOverallEligibilityStates.NotApplicable =>
                    "This customer is a Seller. Loyalty tier qualification and buyer promotions apply only to active Buyer customers.",
                OfferOverallEligibilityStates.InactiveCustomer =>
                    "This customer or originating lead is inactive. All loyalty benefits and promotions are locked.",
                OfferOverallEligibilityStates.PendingRecalculation =>
                    "A loyalty recalculation is currently pending. Profile-dependent tier offers are paused until recalculation finishes; eligible profile-independent promotions remain usable.",
                OfferOverallEligibilityStates.ProfileNotEvaluated =>
                    "This customer's loyalty profile has not been evaluated yet. Tier benefits are unavailable until evaluation runs; eligible profile-independent promotions remain usable.",
                _ => $"Customer qualifies under tier '{detail.CurrentTierName}' based on verified completed purchases.",
            };
        }
        else
        {
            _lblLoyaltyNotice.Text = _loyaltyBundle?.DetailError ?? "Loyalty qualification details could not be loaded.";
        }

        if (referrals is not null)
        {
            _valueLabels["ReferralReferredBy"].Text = referrals.ReferredBy is not null
                ? $"{referrals.ReferredBy.FullName} ({referrals.ReferredBy.CustomerCode} — {referrals.ReferredBy.Status})"
                : "None";
            _valueLabels["ReferralNotes"].Text = string.IsNullOrWhiteSpace(referrals.ReferralNotes) ? "—" : referrals.ReferralNotes!;
            _valueLabels["ReferralTotalLeads"].Text = referrals.TotalReferredLeadsCount.ToString();
            _valueLabels["ReferralActiveLeads"].Text = referrals.ActiveReferredLeadsCount.ToString();
            _valueLabels["ReferralConverted"].Text = referrals.ConvertedReferralsCount.ToString();
        }
        else if (!string.IsNullOrWhiteSpace(_loyaltyBundle?.ReferralsError))
        {
            _valueLabels["ReferralReferredBy"].Text = _loyaltyBundle.ReferralsError!;
        }

        _eligibleBenefitsGrid.Rows.Clear();
        if (offers is not null)
        {
            foreach (var b in offers.Benefits)
            {
                string rem = b.RemainingCustomerRedemptions.HasValue
                    ? $"{b.RemainingCustomerRedemptions.Value} left"
                    : "Unlimited";
                int idx = _eligibleBenefitsGrid.Rows.Add(
                    b.BenefitCode,
                    b.TierCode,
                    b.Title,
                    LoyaltyPresentationHelper.FormatLabel(b.Category),
                    rem,
                    b.IsEligible ? "Eligible" : "Ineligible",
                    string.IsNullOrWhiteSpace(b.IneligibilityReason) ? "—" : b.IneligibilityReason!);
                _eligibleBenefitsGrid.Rows[idx].Tag = b;
            }
        }
        _lblEligibleBenefitsEmpty.Text = _loyaltyBundle?.EligibleOffersError ?? "No active loyalty benefits available.";
        _lblEligibleBenefitsEmpty.Visible = _eligibleBenefitsGrid.Rows.Count == 0;
        if (_lblEligibleBenefitsEmpty.Visible) _lblEligibleBenefitsEmpty.BringToFront();

        _eligiblePromotionsGrid.Rows.Clear();
        if (offers is not null)
        {
            foreach (var p in offers.Promotions)
            {
                string audience = string.Equals(p.TargetAudience, PromotionTargetAudiences.SpecificLoyaltyTiers, StringComparison.OrdinalIgnoreCase) && p.AllowedTierCodes.Count > 0
                    ? $"Tiers: {string.Join(", ", p.AllowedTierCodes)}"
                    : LoyaltyPresentationHelper.FormatLabel(p.TargetAudience);
                string rem = p.RemainingCustomerRedemptions.HasValue
                    ? $"{p.RemainingCustomerRedemptions.Value} / cust"
                    : p.RemainingGlobalRedemptions.HasValue
                        ? $"{p.RemainingGlobalRedemptions.Value} global"
                        : "Unlimited";
                int idx = _eligiblePromotionsGrid.Rows.Add(
                    p.PromotionCode,
                    p.Title,
                    audience,
                    $"{LoyaltyPresentationHelper.FormatTimestamp(p.StartAtUtc)} – {LoyaltyPresentationHelper.FormatTimestamp(p.EndAtUtc)}",
                    rem,
                    p.IsEligible ? "Eligible" : "Ineligible",
                    string.IsNullOrWhiteSpace(p.IneligibilityReason) ? "—" : p.IneligibilityReason!);
                _eligiblePromotionsGrid.Rows[idx].Tag = p;
            }
        }
        _lblEligiblePromotionsEmpty.Text = _loyaltyBundle?.EligibleOffersError ?? "No active promotions available.";
        _lblEligiblePromotionsEmpty.Visible = _eligiblePromotionsGrid.Rows.Count == 0;
        if (_lblEligiblePromotionsEmpty.Visible) _lblEligiblePromotionsEmpty.BringToFront();

        _redemptionsGrid.Rows.Clear();
        if (redemptions is not null)
        {
            foreach (var r in redemptions.Items)
            {
                string notesText = !string.IsNullOrWhiteSpace(r.VoidReason)
                    ? $"Voided: {r.VoidReason}"
                    : string.IsNullOrWhiteSpace(r.Notes) ? "—" : r.Notes!;
                int idx = _redemptionsGrid.Rows.Add(
                    r.RedemptionCode,
                    LoyaltyPresentationHelper.FormatLabel(r.SourceType),
                    r.BenefitOrPromotionTitleSnapshot,
                    r.TierCodeSnapshot,
                    r.Status,
                    LoyaltyPresentationHelper.FormatTimestamp(r.RecordedAtUtc),
                    notesText);
                _redemptionsGrid.Rows[idx].Tag = r;
            }
        }
        _lblRedemptionsEmpty.Text = _loyaltyBundle?.RedemptionsError ?? "No benefit or promotion redemptions recorded yet.";
        _lblRedemptionsEmpty.Visible = _redemptionsGrid.Rows.Count == 0;
        if (_lblRedemptionsEmpty.Visible) _lblRedemptionsEmpty.BringToFront();

        _loyaltyHistoryGrid.Rows.Clear();
        if (detail is not null)
        {
            foreach (var h in detail.History)
            {
                int idx = _loyaltyHistoryGrid.Rows.Add(
                    LoyaltyPresentationHelper.FormatTimestamp(h.ChangedAt),
                    h.FromTierCode,
                    h.ToTierCode,
                    h.CompletedPurchasesCount,
                    LoyaltyPresentationHelper.FormatCurrency(h.VerifiedTransactionValue),
                    LoyaltyPresentationHelper.FormatLabel(h.TriggerSource),
                    h.ChangedByDisplayName ?? h.ChangedByUserId ?? "System",
                    string.IsNullOrWhiteSpace(h.Notes) ? "—" : h.Notes!);
                _loyaltyHistoryGrid.Rows[idx].Tag = h;
            }
        }
        _lblLoyaltyHistoryEmpty.Visible = _loyaltyHistoryGrid.Rows.Count == 0;
        if (_lblLoyaltyHistoryEmpty.Visible) _lblLoyaltyHistoryEmpty.BringToFront();

        UpdateLoyaltyActionButtons();
        _loyaltySummaryCard.Invalidate();
    }

    private void UpdateLoyaltyActionButtons()
    {
        if (_eligibleBenefitsGrid is null) return;

        bool busy = _isLoading || _isLoadingLoyalty;
        if (_btnLoyaltyRecalculate is not null)
        {
            _btnLoyaltyRecalculate.Enabled = !busy && _loyaltyController.CanRecalculate;
        }

        var selectedBenefit = _eligibleBenefitsGrid.SelectedRows.Count > 0
            ? _eligibleBenefitsGrid.SelectedRows[0].Tag as EligibleLoyaltyBenefitDto
            : null;
        _btnRedeemBenefit.Enabled = !busy && selectedBenefit is { IsEligible: true };
        _lblBenefitOfferHint.Text = selectedBenefit is null
            ? "Select an Eligible benefit to record a redemption."
            : selectedBenefit.IsEligible
                ? $"Eligible to redeem: {selectedBenefit.Title}."
                : selectedBenefit.IneligibilityReason ?? "Not currently eligible for redemption.";

        var selectedPromo = _eligiblePromotionsGrid.SelectedRows.Count > 0
            ? _eligiblePromotionsGrid.SelectedRows[0].Tag as EligiblePromotionDto
            : null;
        _btnRedeemPromotion.Enabled = !busy && selectedPromo is { IsEligible: true };
        _lblPromoOfferHint.Text = selectedPromo is null
            ? "Select an Eligible promotion to record a redemption."
            : selectedPromo.IsEligible
                ? $"Eligible to redeem: {selectedPromo.Title}."
                : selectedPromo.IneligibilityReason ?? "Not currently eligible for redemption.";

        var selectedRedemption = _redemptionsGrid.SelectedRows.Count > 0
            ? _redemptionsGrid.SelectedRows[0].Tag as CustomerBenefitRedemptionDto
            : null;
        _btnFulfillRedemption.Enabled = !busy && LoyaltyPresentationHelper.CanFulfillRedemption(selectedRedemption?.Status, _loyaltyController.CanAccessTenantLoyalty);
        if (_btnVoidRedemption is not null)
        {
            _btnVoidRedemption.Enabled = !busy && LoyaltyPresentationHelper.CanVoidRedemption(selectedRedemption?.Status, _loyaltyController.IsAdmin);
        }
    }

    private async Task RecalculateSingleCustomerLoyaltyAsync()
    {
        if (_isLoadingLoyalty || !_loyaltyController.CanRecalculate) return;

        try
        {
            _isLoadingLoyalty = true;
            UpdateLoyaltyActionButtons();
            await _loyaltyController.RecalculateCustomerAsync(_customer.CustomerId, _dialogCts.Token);
            _isLoadingLoyalty = false;
            await RefreshLoyaltyTabAsync();
            ShowStatusBanner("Customer loyalty tier recalculated.", isError: false, showRetry: false);
        }
        catch (ApiClientException ex)
        {
            _isLoadingLoyalty = false;
            ShowStatusBanner(LoyaltyPresentationHelper.FormatApiError(ex, "recalculating customer loyalty"), isError: true, showRetry: false);
        }
    }

    private async Task RedeemSelectedBenefitAsync()
    {
        if (_eligibleBenefitsGrid.SelectedRows.Count == 0 ||
            _eligibleBenefitsGrid.SelectedRows[0].Tag is not EligibleLoyaltyBenefitDto benefit ||
            !benefit.IsEligible)
        {
            return;
        }

        using var dialog = new RecordRedemptionDialog(
            _loyaltyController,
            _customer.CustomerId,
            $"{_customer.FullName} ({_customer.CustomerCode})",
            benefitId: benefit.LoyaltyTierBenefitId,
            promotionId: null,
            offerTitle: $"{benefit.BenefitCode} — {benefit.Title}",
            offerSubtitle: $"Tier Benefit ({benefit.TierName}) • {LoyaltyPresentationHelper.FormatLabel(benefit.Category)}");

        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.RecordedResponse is not null)
        {
            await RefreshLoyaltyTabAsync();
            string msg = dialog.RecordedResponse.IsIdempotentReplay
                ? $"Returned existing redemption {dialog.RecordedResponse.Redemption.RedemptionCode}."
                : $"Recorded redemption {dialog.RecordedResponse.Redemption.RedemptionCode}.";
            ShowStatusBanner(msg, isError: false, showRetry: false);
        }
    }

    private async Task RedeemSelectedPromotionAsync()
    {
        if (_eligiblePromotionsGrid.SelectedRows.Count == 0 ||
            _eligiblePromotionsGrid.SelectedRows[0].Tag is not EligiblePromotionDto promo ||
            !promo.IsEligible)
        {
            return;
        }

        using var dialog = new RecordRedemptionDialog(
            _loyaltyController,
            _customer.CustomerId,
            $"{_customer.FullName} ({_customer.CustomerCode})",
            benefitId: null,
            promotionId: promo.PromotionId,
            offerTitle: $"{promo.PromotionCode} — {promo.Title}",
            offerSubtitle: $"Promotion • {LoyaltyPresentationHelper.FormatLabel(promo.TargetAudience)}");

        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.RecordedResponse is not null)
        {
            await RefreshLoyaltyTabAsync();
            string msg = dialog.RecordedResponse.IsIdempotentReplay
                ? $"Returned existing redemption {dialog.RecordedResponse.Redemption.RedemptionCode}."
                : $"Recorded redemption {dialog.RecordedResponse.Redemption.RedemptionCode}.";
            ShowStatusBanner(msg, isError: false, showRetry: false);
        }
    }

    private async Task FulfillSelectedCustomerRedemptionAsync()
    {
        if (_redemptionsGrid.SelectedRows.Count == 0 ||
            _redemptionsGrid.SelectedRows[0].Tag is not CustomerBenefitRedemptionDto redemption ||
            !LoyaltyPresentationHelper.CanFulfillRedemption(redemption.Status, _loyaltyController.CanAccessTenantLoyalty))
        {
            return;
        }

        using var dialog = new FulfillRedemptionDialog(_loyaltyController, redemption);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.UpdatedRedemption is not null)
        {
            await RefreshLoyaltyTabAsync();
            ShowStatusBanner($"Redemption {dialog.UpdatedRedemption.RedemptionCode} fulfilled.", isError: false, showRetry: false);
        }
    }

    private async Task VoidSelectedCustomerRedemptionAsync()
    {
        if (!_loyaltyController.CanVoidRedemptions ||
            _redemptionsGrid.SelectedRows.Count == 0 ||
            _redemptionsGrid.SelectedRows[0].Tag is not CustomerBenefitRedemptionDto redemption ||
            !LoyaltyPresentationHelper.CanVoidRedemption(redemption.Status, _loyaltyController.IsAdmin))
        {
            return;
        }

        using var dialog = new VoidRedemptionDialog(_loyaltyController, redemption);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.UpdatedRedemption is not null)
        {
            await RefreshLoyaltyTabAsync();
            ShowStatusBanner($"Redemption {dialog.UpdatedRedemption.RedemptionCode} voided.", isError: false, showRetry: false);
        }
    }

    private void LayoutLoyaltyHost()
    {
        if (_loyaltyHost is null || !_loyaltyHost.Visible)
        {
            return;
        }

        int cardGap = this.Px(12);
        int cardWidth = Math.Max(this.Px(320), _loyaltyHost.ClientSize.Width);

        int ComputeTotal(int w, out int sumH, out int refH, out int benH, out int proH, out int redH, out int histH)
        {
            sumH = LayoutLoyaltySummaryCard(w);
            refH = LayoutCardRows(_referralSummaryRows, w);
            benH = LayoutOfferCard(w, _eligibleBenefitsCard, _lblBenefitOfferHint, _btnRedeemBenefit, null, _eligibleBenefitsGrid, _lblEligibleBenefitsEmpty, EligibleBenefitColumnSpecs);
            proH = LayoutOfferCard(w, _eligiblePromotionsCard, _lblPromoOfferHint, _btnRedeemPromotion, null, _eligiblePromotionsGrid, _lblEligiblePromotionsEmpty, EligiblePromotionColumnSpecs);
            redH = LayoutOfferCard(w, _redemptionsCard, _lblRedemptionsSummary, _btnFulfillRedemption, _btnVoidRedemption, _redemptionsGrid, _lblRedemptionsEmpty, CustomerRedemptionColumnSpecs);
            histH = LayoutHistoryCard(w);
            return sumH + refH + benH + proH + redH + histH + cardGap * 5;
        }

        int totalH = ComputeTotal(cardWidth, out int sH, out int rfH, out int bH, out int pH, out int rdH, out int hH);
        if (totalH > _loyaltyHost.ClientSize.Height)
        {
            int adjusted = Math.Max(this.Px(320), _loyaltyHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
            if (adjusted != cardWidth)
            {
                cardWidth = adjusted;
                totalH = ComputeTotal(cardWidth, out sH, out rfH, out bH, out pH, out rdH, out hH);
            }
        }

        _loyaltySummaryCard.Bounds = new Rectangle(0, 0, cardWidth, sH);
        _referralSummaryCard.Bounds = new Rectangle(0, _loyaltySummaryCard.Bottom + cardGap, cardWidth, rfH);
        _eligibleBenefitsCard.Bounds = new Rectangle(0, _referralSummaryCard.Bottom + cardGap, cardWidth, bH);
        _eligiblePromotionsCard.Bounds = new Rectangle(0, _eligibleBenefitsCard.Bottom + cardGap, cardWidth, pH);
        _redemptionsCard.Bounds = new Rectangle(0, _eligiblePromotionsCard.Bottom + cardGap, cardWidth, rdH);
        _loyaltyHistoryCard.Bounds = new Rectangle(0, _redemptionsCard.Bottom + cardGap, cardWidth, hH);

        LayoutLoyaltySummaryCard(cardWidth);
        LayoutOfferCard(cardWidth, _eligibleBenefitsCard, _lblBenefitOfferHint, _btnRedeemBenefit, null, _eligibleBenefitsGrid, _lblEligibleBenefitsEmpty, EligibleBenefitColumnSpecs);
        LayoutOfferCard(cardWidth, _eligiblePromotionsCard, _lblPromoOfferHint, _btnRedeemPromotion, null, _eligiblePromotionsGrid, _lblEligiblePromotionsEmpty, EligiblePromotionColumnSpecs);
        LayoutOfferCard(cardWidth, _redemptionsCard, _lblRedemptionsSummary, _btnFulfillRedemption, _btnVoidRedemption, _redemptionsGrid, _lblRedemptionsEmpty, CustomerRedemptionColumnSpecs);
        LayoutHistoryCard(cardWidth);

        _loyaltyHost.AutoScrollMinSize = new Size(0, totalH + this.Px(6));
    }

    private int LayoutLoyaltySummaryCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int innerW = Math.Max(this.Px(220), cardWidth - inset * 2);
        int topY = this.Px(Theme.Metrics.CardHeader);

        _lblLoyaltyNotice.Font = Theme.GetFont(ThemeFont.Small, this);
        int btnW = _btnLoyaltyRecalculate is not null ? GridStyler.MeasureButtonWidth(this, _btnLoyaltyRecalculate, 168) : 0;
        int noticeW = _btnLoyaltyRecalculate is not null ? Math.Max(this.Px(140), innerW - btnW - this.Px(10)) : innerW;
        int noticeH = LeadDialogHelper.MeasureHeight(this, _lblLoyaltyNotice.Text, _lblLoyaltyNotice.Font, noticeW - this.Px(16), this.Px(36));

        _lblLoyaltyNotice.Bounds = new Rectangle(inset, topY, noticeW, noticeH);
        if (_btnLoyaltyRecalculate is not null)
        {
            int btnH = this.Px(34);
            _btnLoyaltyRecalculate.Bounds = new Rectangle(inset + innerW - btnW, topY + Math.Max(0, (noticeH - btnH) / 2), btnW, btnH);
        }

        int rowsTop = _lblLoyaltyNotice.Bottom + this.Px(12);
        int keyW = this.Px(155);
        int valW = Math.Max(this.Px(140), innerW - keyW - this.Px(12));
        var labelFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        var valueFont = Theme.GetFont(ThemeFont.Body, this);
        int y = rowsTop;
        foreach (var (keyLabel, valLabel) in _loyaltySummaryRows)
        {
            keyLabel.Font = labelFont;
            valLabel.Font = valueFont;
            int rowH = LeadDialogHelper.MeasureHeight(this, valLabel.Text, valueFont, valW, this.Px(24), verticalPadding: 4);
            keyLabel.Bounds = new Rectangle(inset, y, keyW, rowH);
            valLabel.Bounds = new Rectangle(inset + keyW + this.Px(12), y, valW, rowH);
            y += rowH + this.Px(8);
        }

        return y + this.Px(Theme.Metrics.CardBottomInset);
    }

    private int LayoutOfferCard(
        int cardWidth,
        CardPanel card,
        Label hintLabel,
        Control primaryBtn,
        Control? secondaryBtn,
        DataGridView grid,
        Label emptyLabel,
        GridColumnSpec[] specs)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int innerW = Math.Max(this.Px(220), cardWidth - inset * 2);
        int y = this.Px(Theme.Metrics.CardHeader);

        hintLabel.Font = Theme.GetFont(ThemeFont.Small, this);
        GridStyler.Apply(grid, this);
        emptyLabel.Font = Theme.GetFont(ThemeFont.Body, this);

        int btnH = this.Px(34);
        int pW = GridStyler.MeasureButtonWidth(this, primaryBtn, 148);
        int sW = secondaryBtn is not null ? GridStyler.MeasureButtonWidth(this, secondaryBtn, 128) : 0;
        int btnsUsed = pW + (secondaryBtn is not null ? sW + this.Px(8) : 0);

        hintLabel.Bounds = new Rectangle(inset, y, Math.Max(this.Px(120), innerW - btnsUsed - this.Px(10)), btnH);
        if (secondaryBtn is not null)
        {
            secondaryBtn.Bounds = new Rectangle(inset + innerW - sW, y, sW, btnH);
            primaryBtn.Bounds = new Rectangle(secondaryBtn.Left - this.Px(8) - pW, y, pW, btnH);
        }
        else
        {
            primaryBtn.Bounds = new Rectangle(inset + innerW - pW, y, pW, btnH);
        }

        int gridTop = primaryBtn.Bottom + this.Px(10);
        int rows = Math.Max(1, Math.Min(4, grid.Rows.Count));
        int gridH = Math.Max(this.Px(140), grid.ColumnHeadersHeight + rows * grid.RowTemplate.Height + this.Px(16));
        grid.Bounds = new Rectangle(inset, gridTop, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(grid, this, specs);

        emptyLabel.Bounds = new Rectangle(
            grid.Left + this.Px(10),
            grid.Top + grid.ColumnHeadersHeight + this.Px(6),
            Math.Max(this.Px(100), grid.Width - this.Px(20)),
            Math.Max(this.Px(36), grid.Height - grid.ColumnHeadersHeight - this.Px(12)));
        if (emptyLabel.Visible) emptyLabel.BringToFront();

        return grid.Bottom + this.Px(Theme.Metrics.CardBottomInset);
    }

    private int LayoutHistoryCard(int cardWidth)
    {
        int inset = this.Px(Theme.Metrics.CardInset);
        int innerW = Math.Max(this.Px(220), cardWidth - inset * 2);
        int gridTop = this.Px(Theme.Metrics.CardHeader);

        GridStyler.Apply(_loyaltyHistoryGrid, this);
        _lblLoyaltyHistoryEmpty.Font = Theme.GetFont(ThemeFont.Body, this);

        int rows = Math.Max(1, Math.Min(5, _loyaltyHistoryGrid.Rows.Count));
        int gridH = Math.Max(this.Px(140), _loyaltyHistoryGrid.ColumnHeadersHeight + rows * _loyaltyHistoryGrid.RowTemplate.Height + this.Px(16));
        _loyaltyHistoryGrid.Bounds = new Rectangle(inset, gridTop, innerW, gridH);
        GridStyler.ApplyResponsiveColumns(_loyaltyHistoryGrid, this, LoyaltyHistoryColumnSpecs);

        _lblLoyaltyHistoryEmpty.Bounds = new Rectangle(
            _loyaltyHistoryGrid.Left + this.Px(10),
            _loyaltyHistoryGrid.Top + _loyaltyHistoryGrid.ColumnHeadersHeight + this.Px(6),
            Math.Max(this.Px(100), _loyaltyHistoryGrid.Width - this.Px(20)),
            Math.Max(this.Px(36), _loyaltyHistoryGrid.Height - _loyaltyHistoryGrid.ColumnHeadersHeight - this.Px(12)));
        if (_lblLoyaltyHistoryEmpty.Visible) _lblLoyaltyHistoryEmpty.BringToFront();

        return _loyaltyHistoryGrid.Bottom + this.Px(Theme.Metrics.CardBottomInset);
    }
}
