using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dedicated role-aware Sales & Offers master-detail workspace backed by RealEstate.api
/// (/sales-opportunities and /sales-opportunities/{opportunityId}/offers).
/// </summary>
public sealed class SalesView : UserControl
{
    private enum BannerKind
    {
        Info,
        Success,
        Error,
    }

    private sealed record StageFilterOption(string Label, string? StageValue, bool OpenOnly = false)
    {
        public override string ToString() => Label;
    }

    private sealed record OfferStatusFilterOption(string Label, string? ApiStatus)
    {
        public override string ToString() => Label;
    }

    private sealed record LeadFilterOption(string Label, int? LeadId)
    {
        public override string ToString() => Label;
    }

    private sealed record PropertyFilterOption(string Label, int? PropertyId)
    {
        public override string ToString() => Label;
    }

    private sealed record AgentFilterOption(string Label, string? AgentUserId)
    {
        public override string ToString() => Label;
    }

    private readonly CrmApiClient _api;
    private readonly CancellationTokenSource _viewCts = new();
    private CancellationTokenSource? _oppLoadCts;
    private CancellationTokenSource? _offersLoadCts;

    private readonly PageTitle _pageTitle;
    private readonly PrimaryButton? _btnNewOpportunity;

    // -----------------------------------------------------------------------
    // Upper Card: Sales Opportunities
    // -----------------------------------------------------------------------
    private readonly CardPanel _oppCard;
    private readonly ComboBox _cmbStageFilter;
    private readonly ComboBox _cmbOppActiveFilter;
    private readonly ComboBox _cmbLeadFilter;
    private readonly ComboBox _cmbPropertyFilter;
    private readonly ComboBox? _cmbAgentFilter;
    private readonly TextBox _txtOppSearch;
    private readonly SecondaryButton _btnResetFilters;
    private readonly SecondaryButton _btnOppRefresh;

    private readonly BufferedPanel _oppActionPanel;
    private readonly Label _lblOppActionHint;
    private readonly SecondaryButton _btnOppDetails;
    private readonly SecondaryButton? _btnOppEdit;
    private readonly SecondaryButton? _btnOppStage;
    private readonly SecondaryButton? _btnOppLose;
    private readonly SecondaryButton? _btnOppCancel;
    private readonly SecondaryButton? _btnOppArchive;

    private readonly Panel _oppBanner;
    private readonly Label _lblOppBanner;
    private readonly SecondaryButton _btnOppRetry;

    private readonly DataGridView _oppGrid;
    private readonly Label _lblOppEmpty;
    private readonly BufferedPanel _oppFooterPanel;
    private readonly Label _lblOppFooter;

    // -----------------------------------------------------------------------
    // Lower Card: Offers (scoped to selected Sales Opportunity)
    // -----------------------------------------------------------------------
    private readonly CardPanel _offersCard;
    private readonly ComboBox _cmbOfferStatusFilter;
    private readonly ComboBox _cmbOfferActiveFilter;
    private readonly SecondaryButton _btnOfferRefresh;
    private readonly PrimaryButton? _btnNewOffer;

    private readonly BufferedPanel _offerActionPanel;
    private readonly Label _lblOfferActionHint;
    private readonly SecondaryButton _btnOfferDetails;
    private readonly SecondaryButton? _btnOfferEdit;
    private readonly SecondaryButton? _btnOfferSubmit;
    private readonly SecondaryButton? _btnOfferAccept;
    private readonly SecondaryButton? _btnOfferReject;
    private readonly SecondaryButton? _btnOfferWithdraw;
    private readonly SecondaryButton? _btnOfferExpire;
    private readonly SecondaryButton? _btnOfferArchive;

    private readonly Panel _offerBanner;
    private readonly Label _lblOfferBanner;
    private readonly SecondaryButton _btnOfferRetry;

    private readonly DataGridView _offerGrid;
    private readonly Label _lblOfferEmpty;
    private readonly BufferedPanel _offerFooterPanel;
    private readonly Label _lblOfferFooter;

    // State
    private List<SalesOpportunityDto> _opportunities = [];
    private List<OfferDto> _offers = [];
    private List<LeadDto> _leads = [];
    private List<PropertyDto> _properties = [];
    private List<AgentDirectoryItemDto> _agents = [];
    private Dictionary<string, AgentDirectoryItemDto> _agentLookup = new(StringComparer.Ordinal);

    private bool _leadsLoaded;
    private bool _propertiesLoaded;
    private bool _agentsLoaded;

    private bool _isLoadingOpps;
    private bool _isMutatingOpp;
    private bool _hasOppLoadError;
    private bool _isBindingOppGrid;

    private int? _loadedOffersForOppId;
    private bool _isLoadingOffers;
    private bool _isMutatingOffer;
    private bool _hasOfferLoadError;
    private bool _isBindingOfferGrid;

    private bool _isSyncingFilters;

    private bool IsAdmin => _api.Session.IsAdmin;
    private bool IsAgent => _api.Session.IsAgent;

    public SalesView(CrmApiClient api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));

        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;

        _pageTitle = new PageTitle { Title = "Sales & Offers" };
        UpdateSubtitle();

        if (IsAgent)
        {
            _btnNewOpportunity = new PrimaryButton
            {
                Text = "New Opportunity",
                Glyph = Glyphs.Add,
            };
            _btnNewOpportunity.Click += async (_, _) => await AddOpportunityAsync();
        }

        // ===================================================================
        // Upper Card: Sales Opportunities
        // ===================================================================
        _oppCard = new CardPanel
        {
            Title = IsAdmin ? "Company Sales Opportunities" : "My Sales Opportunities",
            Subtitle = IsAdmin
                ? "Read-only company pipeline oversight. Select any opportunity to inspect its offers; double-click for details."
                : "Manage your Buyer sales pipeline. Select an opportunity to manage offers or transition stages.",
        };

        _cmbStageFilter = CreateDropdown();
        _cmbStageFilter.Items.AddRange(
        [
            new StageFilterOption("All Stages", null),
            new StageFilterOption("Open Stages Only", null, OpenOnly: true),
            new StageFilterOption("Prospecting", SalesOpportunityStages.Prospecting),
            new StageFilterOption("Qualified", SalesOpportunityStages.Qualified),
            new StageFilterOption("Viewing", SalesOpportunityStages.Viewing),
            new StageFilterOption("Negotiation", SalesOpportunityStages.Negotiation),
            new StageFilterOption("On Hold", SalesOpportunityStages.OnHold),
            new StageFilterOption("Won", SalesOpportunityStages.Won),
            new StageFilterOption("Lost", SalesOpportunityStages.Lost),
            new StageFilterOption("Cancelled", SalesOpportunityStages.Cancelled),
        ]);
        _cmbStageFilter.SelectedIndex = 0;
        _cmbStageFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbOppActiveFilter = CreateDropdown();
        _cmbOppActiveFilter.Items.AddRange(["Active Only", "Archived Only"]);
        _cmbOppActiveFilter.SelectedIndex = 0;
        _cmbOppActiveFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbLeadFilter = CreateDropdown();
        PopulateLeadFilterOptions();
        _cmbLeadFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        _cmbPropertyFilter = CreateDropdown();
        PopulatePropertyFilterOptions();
        _cmbPropertyFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOpportunitiesAsync();
        };

        if (IsAdmin)
        {
            _cmbAgentFilter = CreateDropdown();
            PopulateAgentFilterOptions();
            _cmbAgentFilter.SelectedIndexChanged += async (_, _) =>
            {
                if (!_isSyncingFilters) await LoadOpportunitiesAsync();
            };
        }

        _txtOppSearch = new TextBox
        {
            PlaceholderText = "Filter loaded opportunities by code, title, lead, property, or notes...",
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
        };
        _txtOppSearch.TextChanged += (_, _) => BindOpportunitiesGrid();

        _btnResetFilters = new SecondaryButton { Text = "Reset" };
        _btnResetFilters.Click += async (_, _) => await ResetAllFiltersAsync();

        _btnOppRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh };
        _btnOppRefresh.Click += async (_, _) => await RefreshAllAsync();

        _oppActionPanel = CreateBorderedStrip();
        _lblOppActionHint = CreateHintLabel();
        _btnOppDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnOppDetails.Click += (_, _) => ViewSelectedOpportunityDetails();

        _oppActionPanel.Controls.Add(_lblOppActionHint);
        _oppActionPanel.Controls.Add(_btnOppDetails);

        if (IsAgent)
        {
            _btnOppEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnOppEdit.Click += async (_, _) => await EditSelectedOpportunityAsync();

            _btnOppStage = new SecondaryButton { Text = "Move Stage", Enabled = false };
            _btnOppStage.Click += async (_, _) => await ChangeSelectedOpportunityStageAsync();

            _btnOppLose = new SecondaryButton { Text = "Mark Lost", Danger = true, Enabled = false };
            _btnOppLose.Click += async (_, _) => await TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind.Lose);

            _btnOppCancel = new SecondaryButton { Text = "Cancel", Danger = true, Enabled = false };
            _btnOppCancel.Click += async (_, _) => await TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind.Cancel);

            _btnOppArchive = new SecondaryButton { Text = "Archive", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnOppArchive.Click += async (_, _) => await ArchiveSelectedOpportunityAsync();

            _oppActionPanel.Controls.AddRange(
            [
                _btnOppEdit,
                _btnOppStage,
                _btnOppLose,
                _btnOppCancel,
                _btnOppArchive,
            ]);
        }

        (_oppBanner, _lblOppBanner, _btnOppRetry) = CreateBannerControls(async (_, _) => await RefreshAllAsync());

        _oppGrid = new DataGridView();
        GridStyler.Apply(_oppGrid, this);
        BuildOpportunityColumns();
        _oppGrid.SelectionChanged += async (_, _) =>
        {
            if (!_isBindingOppGrid)
            {
                await OnSelectedOpportunityChangedAsync();
            }
        };
        _oppGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0) ViewSelectedOpportunityDetails();
        };
        _oppGrid.CellPainting += OnOpportunityGridCellPainting;

        _lblOppEmpty = CreateEmptyLabel();
        _oppFooterPanel = new BufferedPanel { BackColor = Theme.White };
        _lblOppFooter = CreateFooterLabel();
        _oppFooterPanel.Controls.Add(_lblOppFooter);

        _oppCard.Controls.AddRange(
        [
            _cmbStageFilter,
            _cmbOppActiveFilter,
            _cmbLeadFilter,
            _cmbPropertyFilter,
        ]);
        if (_cmbAgentFilter is not null) _oppCard.Controls.Add(_cmbAgentFilter);

        _oppCard.Controls.AddRange(
        [
            _txtOppSearch,
            _btnResetFilters,
            _btnOppRefresh,
            _oppActionPanel,
            _oppBanner,
            _oppGrid,
            _lblOppEmpty,
            _oppFooterPanel,
        ]);

        // ===================================================================
        // Lower Card: Offers
        // ===================================================================
        _offersCard = new CardPanel
        {
            Title = "Offers",
            Subtitle = "Select a Sales Opportunity above to inspect and manage its offers.",
        };

        _cmbOfferStatusFilter = CreateDropdown();
        _cmbOfferStatusFilter.Items.AddRange(
        [
            new OfferStatusFilterOption("All Statuses", null),
            new OfferStatusFilterOption("Draft", OfferStatuses.Draft),
            new OfferStatusFilterOption("Submitted", OfferStatuses.Submitted),
            new OfferStatusFilterOption("Accepted", OfferStatuses.Accepted),
            new OfferStatusFilterOption("Rejected", OfferStatuses.Rejected),
            new OfferStatusFilterOption("Withdrawn", OfferStatuses.Withdrawn),
            new OfferStatusFilterOption("Expired", OfferStatuses.Expired),
        ]);
        _cmbOfferStatusFilter.SelectedIndex = 0;
        _cmbOfferStatusFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOffersForSelectedAsync();
        };

        _cmbOfferActiveFilter = CreateDropdown();
        _cmbOfferActiveFilter.Items.AddRange(["Active Only", "Archived Only"]);
        _cmbOfferActiveFilter.SelectedIndex = 0;
        _cmbOfferActiveFilter.SelectedIndexChanged += async (_, _) =>
        {
            if (!_isSyncingFilters) await LoadOffersForSelectedAsync();
        };

        _btnOfferRefresh = new SecondaryButton { Text = "Refresh", Glyph = Glyphs.Refresh, Enabled = false };
        _btnOfferRefresh.Click += async (_, _) => await LoadOffersForSelectedAsync();

        if (IsAgent)
        {
            _btnNewOffer = new PrimaryButton { Text = "New Offer", Glyph = Glyphs.Add, Enabled = false };
            _btnNewOffer.Click += async (_, _) => await AddOfferAsync();
        }

        _offerActionPanel = CreateBorderedStrip();
        _lblOfferActionHint = CreateHintLabel();
        _btnOfferDetails = new SecondaryButton { Text = "View Details", Enabled = false };
        _btnOfferDetails.Click += (_, _) => ViewSelectedOfferDetails();

        _offerActionPanel.Controls.Add(_lblOfferActionHint);
        _offerActionPanel.Controls.Add(_btnOfferDetails);

        if (IsAgent)
        {
            _btnOfferEdit = new SecondaryButton { Text = "Edit", Glyph = Glyphs.Edit, Enabled = false };
            _btnOfferEdit.Click += async (_, _) => await EditSelectedOfferAsync();

            _btnOfferSubmit = new SecondaryButton { Text = "Submit", Enabled = false };
            _btnOfferSubmit.Click += async (_, _) => await SubmitSelectedOfferAsync();

            _btnOfferAccept = new SecondaryButton { Text = "Accept", Enabled = false };
            _btnOfferAccept.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Accept);

            _btnOfferReject = new SecondaryButton { Text = "Reject", Danger = true, Enabled = false };
            _btnOfferReject.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Reject);

            _btnOfferWithdraw = new SecondaryButton { Text = "Withdraw", Danger = true, Enabled = false };
            _btnOfferWithdraw.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Withdraw);

            _btnOfferExpire = new SecondaryButton { Text = "Expire", Enabled = false };
            _btnOfferExpire.Click += async (_, _) => await TransitionSelectedOfferAsync(OfferTransitionKind.Expire);

            _btnOfferArchive = new SecondaryButton { Text = "Archive", Glyph = Glyphs.Delete, Danger = true, Enabled = false };
            _btnOfferArchive.Click += async (_, _) => await ArchiveSelectedOfferAsync();

            _offerActionPanel.Controls.AddRange(
            [
                _btnOfferEdit,
                _btnOfferSubmit,
                _btnOfferAccept,
                _btnOfferReject,
                _btnOfferWithdraw,
                _btnOfferExpire,
                _btnOfferArchive,
            ]);
        }

        (_offerBanner, _lblOfferBanner, _btnOfferRetry) = CreateBannerControls(async (_, _) => await LoadOffersForSelectedAsync());

        _offerGrid = new DataGridView();
        GridStyler.Apply(_offerGrid, this);
        BuildOfferColumns();
        _offerGrid.SelectionChanged += (_, _) =>
        {
            if (!_isBindingOfferGrid)
            {
                UpdateOfferActionState();
                SyncOfferActionPanelHeightIfNeeded();
            }
        };
        _offerGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0) ViewSelectedOfferDetails();
        };
        _offerGrid.CellPainting += OnOfferGridCellPainting;

        _lblOfferEmpty = CreateEmptyLabel();
        _offerFooterPanel = new BufferedPanel { BackColor = Theme.White };
        _lblOfferFooter = CreateFooterLabel();
        _offerFooterPanel.Controls.Add(_lblOfferFooter);

        _offersCard.Controls.AddRange(
        [
            _cmbOfferStatusFilter,
            _cmbOfferActiveFilter,
            _btnOfferRefresh,
        ]);
        if (_btnNewOffer is not null) _offersCard.Controls.Add(_btnNewOffer);

        _offersCard.Controls.AddRange(
        [
            _offerActionPanel,
            _offerBanner,
            _offerGrid,
            _lblOfferEmpty,
            _offerFooterPanel,
        ]);

        Controls.Add(_pageTitle);
        if (_btnNewOpportunity is not null) Controls.Add(_btnNewOpportunity);
        Controls.Add(_oppCard);
        Controls.Add(_offersCard);

        UpdateOpportunityActionState();
        UpdateOfferActionState();
        UpdateOfferEmptyAndFooter(0);
    }

    // =======================================================================
    // Control Factories & Grid Columns
    // =======================================================================
    private static ComboBox CreateDropdown() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = Theme.White,
        ForeColor = Theme.TextPrimary,
    };

    private BufferedPanel CreateBorderedStrip()
    {
        var panel = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            Padding = new Padding(this.Px(10), this.Px(7), this.Px(10), this.Px(7)),
        };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, panel.Width - 1), Math.Max(0, panel.Height - 1));
        };
        return panel;
    }

    private static Label CreateHintLabel() => new()
    {
        AutoSize = false,
        BackColor = Theme.Ivory,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Label CreateEmptyLabel() => new()
    {
        Visible = false,
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleCenter,
    };

    private static Label CreateFooterLabel() => new()
    {
        AutoSize = false,
        BackColor = Theme.White,
        ForeColor = Theme.TextSecondary,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static (Panel Banner, Label Label, SecondaryButton Retry) CreateBannerControls(EventHandler onRetry)
    {
        var banner = new Panel
        {
            Visible = false,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f),
        };
        var label = new Label
        {
            AutoSize = false,
            ForeColor = Theme.NegativeDelta,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        var retry = new SecondaryButton { Text = "Retry", Visible = false };
        retry.Click += onRetry;
        banner.Controls.Add(label);
        banner.Controls.Add(retry);
        return (banner, label, retry);
    }

    private void BuildOpportunityColumns()
    {
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Code", HeaderText = "Code", MinimumWidth = 96, FillWeight = 78, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Opportunity", MinimumWidth = 150, FillWeight = 138, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Lead", HeaderText = "Buyer Lead", MinimumWidth = 125, FillWeight = 104, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Property", HeaderText = "Property", MinimumWidth = 150, FillWeight = 128, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Stage", HeaderText = "Stage", MinimumWidth = 108, FillWeight = 86, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "Est. / Won Value", MinimumWidth = 115, FillWeight = 96, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Agent", HeaderText = "Assigned Agent", MinimumWidth = 120, FillWeight = 98, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _oppGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "CloseDate", HeaderText = "Target / Closed", MinimumWidth = 110, FillWeight = 90, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private void BuildOfferColumns()
    {
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Offer Amount", MinimumWidth = 120, FillWeight = 95, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", MinimumWidth = 105, FillWeight = 82, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Financing", HeaderText = "Financing", MinimumWidth = 115, FillWeight = 92, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expiration", HeaderText = "Expires (UTC Date)", MinimumWidth = 115, FillWeight = 95, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Closing", HeaderText = "Proposed Close", MinimumWidth = 115, FillWeight = 95, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Submitted", HeaderText = "Submitted / Responded", MinimumWidth = 145, FillWeight = 118, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _offerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Notes", HeaderText = "Terms / Decision Notes", MinimumWidth = 155, FillWeight = 135, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
    }

    private void OnOpportunityGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        => PaintBadgeColumn(_oppGrid, "Stage", e);

    private void OnOfferGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        => PaintBadgeColumn(_offerGrid, "Status", e);

    private void PaintBadgeColumn(DataGridView grid, string columnName, DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics is null || e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Name != columnName)
        {
            return;
        }

        e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);

        string label = e.Value as string ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(label))
        {
            int centerY = e.CellBounds.Top + e.CellBounds.Height / 2;
            Badge.Draw(e.Graphics, this, label, e.CellBounds.Left + this.Px(8), centerY, alignRight: false);
        }

        e.Handled = true;
    }

    // =======================================================================
    // Lifecycle & Responsive Layout
    // =======================================================================
    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            var oppsTask = LoadOpportunitiesAsync();
            var lookupsTask = LoadSupportingLookupsAsync();
            await Task.WhenAll(oppsTask, lookupsTask);
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(Theme.Spacing.Page);
        int gapCards = this.Px(Theme.Spacing.Medium);
        int width = Math.Max(this.Px(540), ClientSize.Width - pad * 2);

        if (_btnNewOpportunity is not null)
        {
            int addW = this.Px(168);
            _pageTitle.Bounds = new Rectangle(pad, pad, Math.Max(this.Px(200), width - addW - this.Px(16)), this.Px(60));
            _btnNewOpportunity.Bounds = new Rectangle(pad + width - addW, pad + this.Px(6), addW, this.Px(40));
        }
        else
        {
            _pageTitle.Bounds = new Rectangle(pad, pad, width, this.Px(60));
        }

        int topStart = _pageTitle.Bottom + this.Px(12);
        int totalCardsH = Math.Max(this.Px(480), ClientSize.Height - topStart - pad);
        int oppH = Math.Max(this.Px(250), (totalCardsH - gapCards) * 52 / 100);
        int offersH = Math.Max(this.Px(220), totalCardsH - gapCards - oppH);

        _oppCard.Bounds = new Rectangle(pad, topStart, width, oppH);
        _offersCard.Bounds = new Rectangle(pad, _oppCard.Bottom + gapCards, width, offersH);

        LayoutOpportunitiesCard();
        LayoutOffersCard();
    }

    private void LayoutOpportunitiesCard()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbStageFilter.Font = bodyFont;
        _cmbOppActiveFilter.Font = bodyFont;
        _cmbLeadFilter.Font = bodyFont;
        _cmbPropertyFilter.Font = bodyFont;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Font = bodyFont;
        _txtOppSearch.Font = bodyFont;
        _lblOppActionHint.Font = smallFont;
        _lblOppBanner.Font = bannerFont;
        _lblOppEmpty.Font = bodyFont;
        _lblOppFooter.Font = smallFont;

        GridStyler.Apply(_oppGrid, this);

        var area = _oppCard.DisplayRectangle;
        int gap = this.Px(6);
        int nextY = LayoutOpportunityFilters(area.Left, area.Top, area.Width, gap);

        var buttons = new List<Control> { _btnOppDetails };
        if (_btnOppArchive is not null) buttons.Insert(0, _btnOppArchive);
        if (_btnOppCancel is not null) buttons.Insert(0, _btnOppCancel);
        if (_btnOppLose is not null) buttons.Insert(0, _btnOppLose);
        if (_btnOppStage is not null) buttons.Insert(0, _btnOppStage);
        if (_btnOppEdit is not null) buttons.Insert(0, _btnOppEdit);

        int actionH = LayoutActionBar(_oppActionPanel, _lblOppActionHint, buttons, area.Left, nextY, area.Width);
        nextY += actionH + this.Px(8);

        if (_oppBanner.Visible)
        {
            nextY = LayoutBanner(_oppBanner, _lblOppBanner, _btnOppRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(24);
        int gridH = Math.Max(this.Px(72), area.Bottom - nextY - footerH - this.Px(6));
        _oppGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);

        _oppFooterPanel.Bounds = new Rectangle(area.Left, _oppGrid.Bottom + this.Px(6), area.Width, footerH);
        _lblOppFooter.Bounds = new Rectangle(0, 0, area.Width, footerH);

        PositionEmptyOverlay(_oppGrid, _lblOppEmpty);
    }

    private int LayoutOpportunityFilters(int left, int top, int width, int gap)
    {
        int rowH = this.Px(30);
        int btnH = this.Px(32);

        int stageW = this.Px(148);
        int activeW = this.Px(120);
        int leadW = this.Px(168);
        int propW = this.Px(172);
        int agentW = _cmbAgentFilter is not null ? this.Px(162) : 0;
        int resetW = this.Px(74);
        int refreshW = this.Px(90);

        Control[] dropdowns = _cmbAgentFilter is not null
            ? [_cmbStageFilter, _cmbOppActiveFilter, _cmbLeadFilter, _cmbPropertyFilter, _cmbAgentFilter]
            : [_cmbStageFilter, _cmbOppActiveFilter, _cmbLeadFilter, _cmbPropertyFilter];

        int[] widths = _cmbAgentFilter is not null
            ? [stageW, activeW, leadW, propW, agentW]
            : [stageW, activeW, leadW, propW];

        int curX = left;
        int curY = top;
        for (int i = 0; i < dropdowns.Length; i++)
        {
            int w = widths[i];
            if (curX > left && curX + w > left + width)
            {
                curX = left;
                curY += rowH + gap;
            }

            dropdowns[i].Bounds = new Rectangle(curX, curY + this.Px(1), Math.Min(w, width), rowH);
            curX += w + gap;
        }

        int buttonsW = resetW + gap + refreshW;
        int minSearchW = this.Px(200);
        int searchY;

        if (curX > left && left + width - curX - buttonsW - gap >= minSearchW)
        {
            searchY = curY;
            _btnOppRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnOppRefresh.Left - gap - resetW, searchY, resetW, btnH);
            _txtOppSearch.Bounds = new Rectangle(curX, searchY + this.Px(1), Math.Max(minSearchW, _btnResetFilters.Left - gap - curX), rowH);
        }
        else
        {
            searchY = curY + rowH + gap;
            _btnOppRefresh.Bounds = new Rectangle(left + width - refreshW, searchY, refreshW, btnH);
            _btnResetFilters.Bounds = new Rectangle(_btnOppRefresh.Left - gap - resetW, searchY, resetW, btnH);
            _txtOppSearch.Bounds = new Rectangle(left, searchY + this.Px(1), Math.Max(this.Px(140), _btnResetFilters.Left - gap - left), rowH);
        }

        return searchY + btnH + this.Px(8);
    }

    private void LayoutOffersCard()
    {
        var bodyFont = Theme.GetFont(ThemeFont.Body, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var bannerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        _cmbOfferStatusFilter.Font = bodyFont;
        _cmbOfferActiveFilter.Font = bodyFont;
        _lblOfferActionHint.Font = smallFont;
        _lblOfferBanner.Font = bannerFont;
        _lblOfferEmpty.Font = bodyFont;
        _lblOfferFooter.Font = smallFont;

        GridStyler.Apply(_offerGrid, this);

        var area = _offersCard.DisplayRectangle;
        int gap = this.Px(6);
        int rowH = this.Px(30);
        int btnH = this.Px(32);

        int statusW = this.Px(140);
        int activeW = this.Px(124);
        int refreshW = this.Px(90);
        int addW = _btnNewOffer is not null ? this.Px(122) : 0;

        _cmbOfferStatusFilter.Bounds = new Rectangle(area.Left, area.Top + this.Px(1), statusW, rowH);
        _cmbOfferActiveFilter.Bounds = new Rectangle(_cmbOfferStatusFilter.Right + gap, area.Top + this.Px(1), activeW, rowH);

        if (_btnNewOffer is not null)
        {
            _btnNewOffer.Bounds = new Rectangle(area.Right - addW, area.Top, addW, btnH);
            _btnOfferRefresh.Bounds = new Rectangle(_btnNewOffer.Left - gap - refreshW, area.Top, refreshW, btnH);
        }
        else
        {
            _btnOfferRefresh.Bounds = new Rectangle(area.Right - refreshW, area.Top, refreshW, btnH);
        }

        int nextY = area.Top + btnH + this.Px(8);

        var buttons = new List<Control> { _btnOfferDetails };
        if (_btnOfferArchive is not null) buttons.Insert(0, _btnOfferArchive);
        if (_btnOfferExpire is not null) buttons.Insert(0, _btnOfferExpire);
        if (_btnOfferWithdraw is not null) buttons.Insert(0, _btnOfferWithdraw);
        if (_btnOfferReject is not null) buttons.Insert(0, _btnOfferReject);
        if (_btnOfferAccept is not null) buttons.Insert(0, _btnOfferAccept);
        if (_btnOfferSubmit is not null) buttons.Insert(0, _btnOfferSubmit);
        if (_btnOfferEdit is not null) buttons.Insert(0, _btnOfferEdit);

        int actionH = LayoutActionBar(_offerActionPanel, _lblOfferActionHint, buttons, area.Left, nextY, area.Width);
        nextY += actionH + this.Px(8);

        if (_offerBanner.Visible)
        {
            nextY = LayoutBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, area.Left, nextY, area.Width, gap);
        }

        int footerH = this.Px(24);
        int gridH = Math.Max(this.Px(70), area.Bottom - nextY - footerH - this.Px(6));
        _offerGrid.Bounds = new Rectangle(area.Left, nextY, area.Width, gridH);

        _offerFooterPanel.Bounds = new Rectangle(area.Left, _offerGrid.Bottom + this.Px(6), area.Width, footerH);
        _lblOfferFooter.Bounds = new Rectangle(0, 0, area.Width, footerH);

        PositionEmptyOverlay(_offerGrid, _lblOfferEmpty);
    }

    private int LayoutActionBar(BufferedPanel panel, Label hintLabel, List<Control> buttons, int left, int top, int width)
    {
        int padX = this.Px(10);
        int padY = this.Px(7);
        int btnH = this.Px(28);
        int gap = this.Px(6);

        var btnFont = Theme.GetFont(ThemeFont.BodySemibold, this);
        var widths = new List<int>(buttons.Count);
        int totalBtnW = 0;

        for (int i = 0; i < buttons.Count; i++)
        {
            var btn = buttons[i];
            int w = btn.Text == "View Details"
                ? this.Px(110)
                : Math.Max(this.Px(70), TextDraw.Measure(btn.Text, btnFont).Width + this.Px(24));
            widths.Add(w);
            totalBtnW += w + (i > 0 ? gap : 0);
        }

        int minHintW = this.Px(180);
        int innerW = Math.Max(this.Px(240), width - padX * 2);
        int panelH;

        if (innerW - totalBtnW - gap >= minHintW)
        {
            panelH = btnH + padY * 2;
            int cursorX = width - padX;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                int w = widths[i];
                buttons[i].Bounds = new Rectangle(cursorX - w, padY, w, btnH);
                cursorX -= w + gap;
            }

            hintLabel.Bounds = new Rectangle(padX, padY, Math.Max(minHintW, cursorX - padX), btnH);
        }
        else
        {
            int hintH = LeadDialogHelper.MeasureHeight(this, hintLabel.Text, hintLabel.Font, innerW, this.Px(20), verticalPadding: 2);
            hintLabel.Bounds = new Rectangle(padX, padY, innerW, hintH);

            int curX = padX;
            int curY = padY + hintH + this.Px(6);
            for (int i = 0; i < buttons.Count; i++)
            {
                int w = widths[i];
                if (curX > padX && curX + w > width - padX)
                {
                    curX = padX;
                    curY += btnH + gap;
                }

                buttons[i].Bounds = new Rectangle(curX, curY, w, btnH);
                curX += w + gap;
            }

            panelH = curY + btnH + padY;
        }

        panel.Bounds = new Rectangle(left, top, width, panelH);
        return panelH;
    }

    private void SyncOppActionPanelHeightIfNeeded()
    {
        var area = _oppCard.DisplayRectangle;
        if (area.Width <= 0) return;

        var buttons = new List<Control> { _btnOppDetails };
        if (_btnOppArchive is not null) buttons.Insert(0, _btnOppArchive);
        if (_btnOppCancel is not null) buttons.Insert(0, _btnOppCancel);
        if (_btnOppLose is not null) buttons.Insert(0, _btnOppLose);
        if (_btnOppStage is not null) buttons.Insert(0, _btnOppStage);
        if (_btnOppEdit is not null) buttons.Insert(0, _btnOppEdit);

        if (LayoutActionBar(_oppActionPanel, _lblOppActionHint, buttons, area.Left, _oppActionPanel.Top, area.Width) != _oppActionPanel.Height)
        {
            LayoutOpportunitiesCard();
        }
    }

    private void SyncOfferActionPanelHeightIfNeeded()
    {
        var area = _offersCard.DisplayRectangle;
        if (area.Width <= 0) return;

        var buttons = new List<Control> { _btnOfferDetails };
        if (_btnOfferArchive is not null) buttons.Insert(0, _btnOfferArchive);
        if (_btnOfferExpire is not null) buttons.Insert(0, _btnOfferExpire);
        if (_btnOfferWithdraw is not null) buttons.Insert(0, _btnOfferWithdraw);
        if (_btnOfferReject is not null) buttons.Insert(0, _btnOfferReject);
        if (_btnOfferAccept is not null) buttons.Insert(0, _btnOfferAccept);
        if (_btnOfferSubmit is not null) buttons.Insert(0, _btnOfferSubmit);
        if (_btnOfferEdit is not null) buttons.Insert(0, _btnOfferEdit);

        if (LayoutActionBar(_offerActionPanel, _lblOfferActionHint, buttons, area.Left, _offerActionPanel.Top, area.Width) != _offerActionPanel.Height)
        {
            LayoutOffersCard();
        }
    }

    private int LayoutBanner(Panel banner, Label label, SecondaryButton retryBtn, int left, int top, int width, int gap)
    {
        int retryW = retryBtn.Visible ? this.Px(82) : 0;
        int textW = Math.Max(this.Px(140), width - this.Px(20) - (retryW > 0 ? retryW + gap : 0));
        int h = LeadDialogHelper.MeasureHeight(this, label.Text, label.Font, textW, this.Px(34), verticalPadding: 12);

        banner.Bounds = new Rectangle(left, top, width, h);
        if (retryBtn.Visible)
        {
            int retryH = this.Px(26);
            retryBtn.Bounds = new Rectangle(banner.Width - this.Px(10) - retryW, (banner.Height - retryH) / 2, retryW, retryH);
            label.Bounds = new Rectangle(this.Px(10), this.Px(2), textW, banner.Height - this.Px(4));
        }
        else
        {
            label.Bounds = new Rectangle(this.Px(10), this.Px(2), banner.Width - this.Px(20), banner.Height - this.Px(4));
        }

        return banner.Bottom + this.Px(6);
    }

    private void PositionEmptyOverlay(DataGridView grid, Label emptyLabel)
    {
        int emptyTop = grid.Top + grid.ColumnHeadersHeight + this.Px(6);
        int emptyH = Math.Max(this.Px(34), grid.Bottom - emptyTop - this.Px(6));
        emptyLabel.Bounds = new Rectangle(grid.Left + this.Px(12), emptyTop, Math.Max(this.Px(100), grid.Width - this.Px(24)), emptyH);
        if (emptyLabel.Visible)
        {
            emptyLabel.BringToFront();
        }
    }

    private void UpdateSubtitle()
    {
        var company = _api.Session.Company;
        string companyText = company is not null && !string.IsNullOrWhiteSpace(company.CompanyName)
            ? company.CompanyName
            : "Active Company";

        int? dbId = _api.Session.ActiveCompanyDatabaseId;
        var dbSummary = dbId.HasValue
            ? _api.Session.TenantDatabases.FirstOrDefault(db => db.CompanyDatabaseId == dbId.Value)
            : null;

        string dbText = dbSummary is not null && !string.IsNullOrWhiteSpace(dbSummary.CompanyName)
            ? dbSummary.CompanyName
            : dbId.HasValue
                ? $"Database {dbId.Value}"
                : "Tenant Database";

        string scope = IsAdmin
            ? "Company-wide sales pipeline and offer oversight (read-only)"
            : "Manage your Buyer sales opportunities and deal offers";

        _pageTitle.Subtitle = $"{companyText} • {dbText} — {scope}";
    }

    // =======================================================================
    // Filters & Supporting Lookups
    // =======================================================================
    private async Task ResetAllFiltersAsync()
    {
        _isSyncingFilters = true;
        try
        {
            _cmbStageFilter.SelectedIndex = 0;
            _cmbOppActiveFilter.SelectedIndex = 0;
            if (_cmbLeadFilter.Items.Count > 0) _cmbLeadFilter.SelectedIndex = 0;
            if (_cmbPropertyFilter.Items.Count > 0) _cmbPropertyFilter.SelectedIndex = 0;
            if (_cmbAgentFilter is not null && _cmbAgentFilter.Items.Count > 0) _cmbAgentFilter.SelectedIndex = 0;
            _txtOppSearch.Text = string.Empty;

            _cmbOfferStatusFilter.SelectedIndex = 0;
            _cmbOfferActiveFilter.SelectedIndex = 0;
        }
        finally
        {
            _isSyncingFilters = false;
        }

        await LoadOpportunitiesAsync();
    }

    private async Task RefreshAllAsync()
    {
        var oppsTask = LoadOpportunitiesAsync();
        var lookupsTask = LoadSupportingLookupsAsync();
        await Task.WhenAll(oppsTask, lookupsTask);
    }

    private async Task LoadSupportingLookupsAsync()
    {
        try
        {
            var leadsTask = TrySafeAsync(() => _api.GetLeadsAsync(_viewCts.Token));
            var propsTask = TrySafeAsync(() => _api.GetPropertiesAsync(cancellationToken: _viewCts.Token));
            var agentsTask = TrySafeAsync(() => _api.GetAgentsAsync(includeInactive: IsAdmin, search: null, _viewCts.Token));
            await Task.WhenAll(leadsTask, propsTask, agentsTask);

            if (IsDisposed) return;

            if (leadsTask.Result is not null)
            {
                _leads = leadsTask.Result;
                _leadsLoaded = true;
                PopulateLeadFilterOptions();
            }

            if (propsTask.Result is not null)
            {
                _properties = propsTask.Result;
                _propertiesLoaded = true;
                PopulatePropertyFilterOptions();
            }

            if (agentsTask.Result is not null)
            {
                _agents = agentsTask.Result;
                _agentLookup = _agents
                    .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                    .GroupBy(a => a.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                _agentsLoaded = true;
                PopulateAgentFilterOptions();

                if (_opportunities.Count > 0)
                {
                    BindOpportunitiesGrid();
                }
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed.
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            // Handled via UserSession.NotifyUnauthorized.
        }
    }

    private async Task<T?> TrySafeAsync<T>(Func<Task<T>> operation) where T : class
    {
        try
        {
            return await operation();
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiClientException ex) when (ex.IsUnauthorized && !_api.Session.IsAuthenticated)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private void PopulateLeadFilterOptions()
    {
        var prev = _cmbLeadFilter.SelectedItem as LeadFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbLeadFilter.Items.Clear();
            _cmbLeadFilter.Items.Add(new LeadFilterOption("All Buyer Leads", null));

            foreach (var lead in _leads.Where(l => LeadTypes.IsBuyer(l.LeadType)))
            {
                _cmbLeadFilter.Items.Add(new LeadFilterOption(
                    $"{lead.LeadCode} — {lead.FullName} ({lead.Status})",
                    lead.LeadId));
            }

            int idx = 0;
            if (prev?.LeadId is int prevId)
            {
                for (int i = 0; i < _cmbLeadFilter.Items.Count; i++)
                {
                    if (_cmbLeadFilter.Items[i] is LeadFilterOption opt && opt.LeadId == prevId)
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbLeadFilter.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void PopulatePropertyFilterOptions()
    {
        var prev = _cmbPropertyFilter.SelectedItem as PropertyFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbPropertyFilter.Items.Clear();
            _cmbPropertyFilter.Items.Add(new PropertyFilterOption("All Properties", null));

            foreach (var prop in _properties)
            {
                _cmbPropertyFilter.Items.Add(new PropertyFilterOption(
                    $"{prop.PropertyCode} — {prop.PropertyName}",
                    prop.PropertyId));
            }

            int idx = 0;
            if (prev?.PropertyId is int prevId)
            {
                for (int i = 0; i < _cmbPropertyFilter.Items.Count; i++)
                {
                    if (_cmbPropertyFilter.Items[i] is PropertyFilterOption opt && opt.PropertyId == prevId)
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbPropertyFilter.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void PopulateAgentFilterOptions()
    {
        if (_cmbAgentFilter is null) return;

        var prev = _cmbAgentFilter.SelectedItem as AgentFilterOption;
        _isSyncingFilters = true;
        try
        {
            _cmbAgentFilter.Items.Clear();
            _cmbAgentFilter.Items.Add(new AgentFilterOption("All Agents", null));

            foreach (var agent in _agents)
            {
                string label = LeadDialogHelper.FormatAgentNameAndEmail(agent);
                if (!agent.IsActive) label = $"{label} (Inactive)";
                _cmbAgentFilter.Items.Add(new AgentFilterOption(label, agent.Id));
            }

            int idx = 0;
            if (!string.IsNullOrWhiteSpace(prev?.AgentUserId))
            {
                for (int i = 0; i < _cmbAgentFilter.Items.Count; i++)
                {
                    if (_cmbAgentFilter.Items[i] is AgentFilterOption opt &&
                        string.Equals(opt.AgentUserId, prev.AgentUserId, StringComparison.Ordinal))
                    {
                        idx = i;
                        break;
                    }
                }
            }

            _cmbAgentFilter.SelectedIndex = idx;
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    // =======================================================================
    // Loading & Binding — Sales Opportunities
    // =======================================================================
    private SalesOpportunityQuery BuildOpportunityQuery()
    {
        var stageOpt = _cmbStageFilter.SelectedItem as StageFilterOption;
        return new SalesOpportunityQuery
        {
            Stage = stageOpt?.StageValue,
            OpenOnly = stageOpt?.OpenOnly ?? false,
            IsActive = _cmbOppActiveFilter.SelectedIndex == 0,
            LeadId = (_cmbLeadFilter.SelectedItem as LeadFilterOption)?.LeadId,
            PropertyId = (_cmbPropertyFilter.SelectedItem as PropertyFilterOption)?.PropertyId,
            AssignedAgentUserId = IsAdmin ? (_cmbAgentFilter?.SelectedItem as AgentFilterOption)?.AgentUserId : null,
        };
    }

    public async Task LoadOpportunitiesAsync(
        int? selectOppIdAfterLoad = null,
        int? selectOfferIdAfterLoad = null,
        bool clearSelection = false)
    {
        if (IsDisposed) return;

        _oppLoadCts?.Cancel();
        _oppLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _oppLoadCts = cts;

        _isLoadingOpps = true;
        _hasOppLoadError = false;
        UpdateOpportunityActionState();
        UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);

        try
        {
            var items = await _api.GetSalesOpportunitiesAsync(BuildOpportunityQuery(), cts.Token);
            if (IsDisposed || cts.IsCancellationRequested) return;

            _opportunities = items;
            _hasOppLoadError = false;
            HideBanner(_oppBanner, _btnOppRetry, LayoutOpportunitiesCard);
            BindOpportunitiesGrid(selectOppIdAfterLoad, clearSelection);
            await SyncOffersPanelToSelectedOpportunityAsync(selectOfferIdAfterLoad, forceReload: true);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer filter request or disposal.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _opportunities = [];
                _hasOppLoadError = true;
                BindOpportunitiesGrid(clearSelection: true);
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, ex.Message, BannerKind.Error, showRetry: true);
                await SyncOffersPanelToSelectedOpportunityAsync(forceReload: false);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _opportunities = [];
                _hasOppLoadError = true;
                BindOpportunitiesGrid(clearSelection: true);
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, $"Unexpected error loading sales opportunities: {ex.Message}", BannerKind.Error, showRetry: true);
                await SyncOffersPanelToSelectedOpportunityAsync(forceReload: false);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingOpps = false;
                if (!IsDisposed)
                {
                    UpdateOpportunityActionState();
                    UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);
                }
            }
        }
    }

    private void BindOpportunitiesGrid(int? selectOppIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectOppIdAfterLoad ?? GetSelectedOpportunity()?.SalesOpportunityId);
        string query = _txtOppSearch.Text.Trim();

        IEnumerable<SalesOpportunityDto> filtered = _opportunities;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(item => MatchesOpportunitySearch(item, query));
        }

        var list = filtered.ToList();

        _isBindingOppGrid = true;
        try
        {
            _oppGrid.SuspendLayout();
            _oppGrid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                string titleText = item.IsActive ? item.Title : $"{item.Title} [Archived]";
                string leadText = string.IsNullOrWhiteSpace(item.LeadName) ? $"Lead #{item.LeadId}" : item.LeadName;
                string propText = string.IsNullOrWhiteSpace(item.PropertyCode)
                    ? $"Property #{item.PropertyId}"
                    : $"{item.PropertyCode} — {item.PropertyName}";
                string stageLabel = SalesOpportunityStages.ToDisplayLabel(item.Stage);
                string valueText = item.ClosedAmount.HasValue
                    ? $"{SalesOpportunityDetailsDialog.FormatCurrencyExact(item.ClosedAmount)} (Closed)"
                    : SalesOpportunityDetailsDialog.FormatCurrencyExact(item.EstimatedValue);
                string agentText = LeadDialogHelper.ResolveAgentDisplay(
                    item.AssignedAgentUserId,
                    _agentLookup,
                    _api.Session.User,
                    unassignedText: "Unassigned",
                    fallbackText: "Company Agent");
                string dateText = item.ClosedAt.HasValue
                    ? AppointmentDetailsDialog.NormalizeUtc(item.ClosedAt.Value).ToLocalTime().ToString("MMM d, yyyy", Formatters.Culture)
                    : SalesOpportunityDetailsDialog.FormatDateOnly(item.ExpectedCloseDate);

                int idx = _oppGrid.Rows.Add(
                    item.OpportunityCode,
                    titleText,
                    leadText,
                    propText,
                    stageLabel,
                    valueText,
                    agentText,
                    dateText);

                _oppGrid.Rows[idx].Tag = item;
                if (targetId.HasValue && item.SalesOpportunityId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _oppGrid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
            {
                _oppGrid.Rows[rowToSelect].Selected = true;
                _oppGrid.CurrentCell = _oppGrid.Rows[rowToSelect].Cells[0];
            }
            else if (!clearSelection && list.Count > 0 && !targetId.HasValue)
            {
                _oppGrid.Rows[0].Selected = true;
                _oppGrid.CurrentCell = _oppGrid.Rows[0].Cells[0];
            }

            _oppGrid.ResumeLayout();
        }
        finally
        {
            _isBindingOppGrid = false;
        }

        UpdateOpportunityActionState();
        SyncOppActionPanelHeightIfNeeded();
        UpdateOppEmptyAndFooter(list.Count);
    }

    private bool MatchesOpportunitySearch(SalesOpportunityDto item, string query)
    {
        string agentText = LeadDialogHelper.ResolveAgentDisplay(
            item.AssignedAgentUserId,
            _agentLookup,
            _api.Session.User,
            unassignedText: "Unassigned",
            fallbackText: "Company Agent");

        return item.OpportunityCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.LeadName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.PropertyCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.PropertyName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               agentText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               SalesOpportunityStages.ToDisplayLabel(item.Stage).Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(item.Notes) && item.Notes.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    // =======================================================================
    // Loading & Binding — Offers for Selected Opportunity
    // =======================================================================
    private async Task OnSelectedOpportunityChangedAsync()
    {
        UpdateOpportunityActionState();
        SyncOppActionPanelHeightIfNeeded();

        var selected = GetSelectedOpportunity();
        if (selected?.SalesOpportunityId != _loadedOffersForOppId)
        {
            await SyncOffersPanelToSelectedOpportunityAsync(forceReload: false);
        }
    }

    private async Task SyncOffersPanelToSelectedOpportunityAsync(int? selectOfferIdAfterLoad = null, bool forceReload = false)
    {
        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null)
        {
            _offersLoadCts?.Cancel();
            _loadedOffersForOppId = null;
            _offers = [];
            _hasOfferLoadError = false;
            _offersCard.Title = "Offers";
            _offersCard.Subtitle = "Select a Sales Opportunity above to inspect and manage its offers.";
            HideBanner(_offerBanner, _btnOfferRetry, LayoutOffersCard);
            BindOffersGrid(clearSelection: true);
            UpdateOpportunityActionState();
            return;
        }

        string propText = string.IsNullOrWhiteSpace(selectedOpp.PropertyCode)
            ? $"Property #{selectedOpp.PropertyId}"
            : $"{selectedOpp.PropertyCode} — {selectedOpp.PropertyName}";
        string archivedSuffix = selectedOpp.IsActive ? string.Empty : " • Archived";

        _offersCard.Title = $"Offers — {selectedOpp.OpportunityCode}";
        _offersCard.Subtitle = $"{selectedOpp.Title} • Buyer: {selectedOpp.LeadName} • Property: {propText} ({SalesOpportunityStages.ToDisplayLabel(selectedOpp.Stage)}{archivedSuffix})";

        if (forceReload || _loadedOffersForOppId != selectedOpp.SalesOpportunityId)
        {
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad);
        }
    }

    public async Task LoadOffersForSelectedAsync(int? selectOfferIdAfterLoad = null, bool clearSelection = false)
    {
        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null || IsDisposed)
        {
            return;
        }

        int opportunityId = selectedOpp.SalesOpportunityId;

        _offersLoadCts?.Cancel();
        _offersLoadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_viewCts.Token);
        _offersLoadCts = cts;

        _isLoadingOffers = true;
        _hasOfferLoadError = false;
        UpdateOfferActionState();
        UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);

        var query = new OfferQuery
        {
            Status = (_cmbOfferStatusFilter.SelectedItem as OfferStatusFilterOption)?.ApiStatus,
            IsActive = _cmbOfferActiveFilter.SelectedIndex == 0,
        };

        try
        {
            var offers = await _api.GetOffersAsync(opportunityId, query, cts.Token);
            if (IsDisposed || cts.IsCancellationRequested) return;

            _loadedOffersForOppId = opportunityId;
            _offers = offers;
            _hasOfferLoadError = false;
            HideBanner(_offerBanner, _btnOfferRetry, LayoutOffersCard);
            BindOffersGrid(selectOfferIdAfterLoad, clearSelection);
            UpdateOpportunityActionState();
        }
        catch (OperationCanceledException)
        {
            // Superseded by opportunity selection change or filter change.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;

            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _loadedOffersForOppId = opportunityId;
                _offers = [];
                _hasOfferLoadError = true;
                BindOffersGrid(clearSelection: true);
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !cts.IsCancellationRequested)
            {
                _loadedOffersForOppId = opportunityId;
                _offers = [];
                _hasOfferLoadError = true;
                BindOffersGrid(clearSelection: true);
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, $"Unexpected error loading offers: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _isLoadingOffers = false;
                if (!IsDisposed)
                {
                    UpdateOfferActionState();
                    UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);
                }
            }
        }
    }

    private void BindOffersGrid(int? selectOfferIdAfterLoad = null, bool clearSelection = false)
    {
        int? targetId = clearSelection ? null : (selectOfferIdAfterLoad ?? GetSelectedOffer()?.OfferId);

        _isBindingOfferGrid = true;
        try
        {
            _offerGrid.SuspendLayout();
            _offerGrid.Rows.Clear();

            int rowToSelect = -1;
            for (int i = 0; i < _offers.Count; i++)
            {
                var offer = _offers[i];
                string amountText = SalesOpportunityDetailsDialog.FormatCurrencyExact(offer.OfferAmount);
                if (!offer.IsActive) amountText = $"{amountText} [Archived]";

                string submittedOrResponded = offer.RespondedAt.HasValue
                    ? $"Responded {LeadDialogHelper.FormatTimestamp(offer.RespondedAt)}"
                    : offer.SubmittedAt.HasValue
                        ? $"Submitted {LeadDialogHelper.FormatTimestamp(offer.SubmittedAt)}"
                        : offer.WithdrawnAt.HasValue
                            ? $"Withdrawn {LeadDialogHelper.FormatTimestamp(offer.WithdrawnAt)}"
                            : "Not yet submitted";

                string notes = FormatOfferNotesSummary(offer);

                int idx = _offerGrid.Rows.Add(
                    amountText,
                    offer.Status,
                    string.IsNullOrWhiteSpace(offer.FinancingType) ? "—" : offer.FinancingType,
                    SalesOpportunityDetailsDialog.FormatDateOnly(offer.ExpirationDate),
                    SalesOpportunityDetailsDialog.FormatDateOnly(offer.ProposedClosingDate),
                    submittedOrResponded,
                    notes);

                _offerGrid.Rows[idx].Tag = offer;
                if (targetId.HasValue && offer.OfferId == targetId.Value)
                {
                    rowToSelect = idx;
                }
            }

            _offerGrid.ClearSelection();
            if (!clearSelection && rowToSelect >= 0)
            {
                _offerGrid.Rows[rowToSelect].Selected = true;
                _offerGrid.CurrentCell = _offerGrid.Rows[rowToSelect].Cells[0];
            }

            _offerGrid.ResumeLayout();
        }
        finally
        {
            _isBindingOfferGrid = false;
        }

        UpdateOfferActionState();
        SyncOfferActionPanelHeightIfNeeded();
        UpdateOfferEmptyAndFooter(_offers.Count);
    }

    private static string FormatOfferNotesSummary(OfferDto offer)
    {
        if (!string.IsNullOrWhiteSpace(offer.WithdrawalReason))
        {
            return $"Withdrawn: {offer.WithdrawalReason}";
        }

        if (!string.IsNullOrWhiteSpace(offer.DecisionNotes))
        {
            return $"Decision: {offer.DecisionNotes}";
        }

        return string.IsNullOrWhiteSpace(offer.TermsAndConditions) ? "—" : offer.TermsAndConditions!;
    }

    // =======================================================================
    // Empty, Footer & Action State Updates
    // =======================================================================
    private void UpdateOppEmptyAndFooter(int visibleCount)
    {
        if (_isLoadingOpps)
        {
            _lblOppFooter.Text = "Loading sales opportunities from API...";
        }
        else if (_hasOppLoadError)
        {
            _lblOppFooter.Text = "Unable to load sales opportunities.";
        }
        else
        {
            string searchNote = visibleCount != _opportunities.Count ? $" ({visibleCount} matching search)" : string.Empty;
            _lblOppFooter.Text = $"Showing {_opportunities.Count} sales opportunity(ies){searchNote}";
        }

        if (_oppGrid.Rows.Count > 0)
        {
            _lblOppEmpty.Visible = false;
            return;
        }

        if (_isLoadingOpps)
        {
            _lblOppEmpty.Text = "Loading sales opportunities...";
        }
        else if (_hasOppLoadError)
        {
            _lblOppEmpty.Text = "Unable to load sales opportunities. Use Retry above to try again.";
        }
        else if (_opportunities.Count == 0)
        {
            bool hasFilters = _cmbStageFilter.SelectedIndex > 0 ||
                              _cmbOppActiveFilter.SelectedIndex > 0 ||
                              _cmbLeadFilter.SelectedIndex > 0 ||
                              _cmbPropertyFilter.SelectedIndex > 0 ||
                              (_cmbAgentFilter?.SelectedIndex > 0);

            _lblOppEmpty.Text = hasFilters
                ? "No sales opportunities match the selected filters."
                : IsAgent
                    ? "No sales opportunities assigned to you yet. Click 'New Opportunity' to create one."
                    : "No sales opportunities found in this tenant database.";
        }
        else
        {
            _lblOppEmpty.Text = "No loaded sales opportunities match your search text.";
        }

        _lblOppEmpty.Visible = true;
        _lblOppEmpty.BringToFront();
    }

    private void UpdateOfferEmptyAndFooter(int visibleCount)
    {
        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null)
        {
            _lblOfferFooter.Text = "No sales opportunity selected";
            _lblOfferEmpty.Text = "Select a Sales Opportunity above to view its offers.";
            _lblOfferEmpty.Visible = true;
            _lblOfferEmpty.BringToFront();
            return;
        }

        if (_isLoadingOffers)
        {
            _lblOfferFooter.Text = $"Loading offers for {selectedOpp.OpportunityCode}...";
        }
        else if (_hasOfferLoadError)
        {
            _lblOfferFooter.Text = $"Unable to load offers for {selectedOpp.OpportunityCode}.";
        }
        else
        {
            _lblOfferFooter.Text = $"{visibleCount} offer(s) loaded for {selectedOpp.OpportunityCode}";
        }

        if (_offerGrid.Rows.Count > 0)
        {
            _lblOfferEmpty.Visible = false;
            return;
        }

        if (_isLoadingOffers)
        {
            _lblOfferEmpty.Text = "Loading offers...";
        }
        else if (_hasOfferLoadError)
        {
            _lblOfferEmpty.Text = "Unable to load offers. Use Retry above to try again.";
        }
        else
        {
            bool hasFilters = _cmbOfferStatusFilter.SelectedIndex > 0 || _cmbOfferActiveFilter.SelectedIndex > 0;
            _lblOfferEmpty.Text = hasFilters
                ? $"No offers match the selected offer filters for {selectedOpp.OpportunityCode}."
                : IsAgent && selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage)
                    ? $"No offers recorded yet for {selectedOpp.OpportunityCode}. Click 'New Offer' to draft an offer."
                    : $"No offers found for {selectedOpp.OpportunityCode}.";
        }

        _lblOfferEmpty.Visible = true;
        _lblOfferEmpty.BringToFront();
    }

    private SalesOpportunityDto? GetSelectedOpportunity() =>
        _oppGrid.SelectedRows.Count > 0 ? _oppGrid.SelectedRows[0].Tag as SalesOpportunityDto : null;

    private OfferDto? GetSelectedOffer() =>
        _offerGrid.SelectedRows.Count > 0 ? _offerGrid.SelectedRows[0].Tag as OfferDto : null;

    private void UpdateOpportunityActionState()
    {
        var selected = GetSelectedOpportunity();
        bool hasSelection = selected is not null;
        bool busy = _isLoadingOpps || _isMutatingOpp || _isMutatingOffer;

        _cmbStageFilter.Enabled = !busy;
        _cmbOppActiveFilter.Enabled = !busy;
        _cmbLeadFilter.Enabled = !busy;
        _cmbPropertyFilter.Enabled = !busy;
        if (_cmbAgentFilter is not null) _cmbAgentFilter.Enabled = !busy;
        _btnResetFilters.Enabled = !busy;
        _btnOppRefresh.Enabled = !busy;
        _btnOppRetry.Enabled = !busy;
        _btnOppDetails.Enabled = !busy && hasSelection;

        if (_btnNewOpportunity is not null)
        {
            _btnNewOpportunity.Enabled = !busy && IsAgent;
        }

        if (IsAgent)
        {
            bool isOpenActive = selected is not null && selected.IsActive && SalesOpportunityStages.IsOpen(selected.Stage);
            bool canArchive = selected is not null && selected.IsActive && !SalesOpportunityStages.IsWon(selected.Stage);

            if (_btnOppEdit is not null) _btnOppEdit.Enabled = !busy && isOpenActive;
            if (_btnOppStage is not null) _btnOppStage.Enabled = !busy && isOpenActive;
            if (_btnOppLose is not null) _btnOppLose.Enabled = !busy && isOpenActive;
            if (_btnOppCancel is not null) _btnOppCancel.Enabled = !busy && isOpenActive;
            if (_btnOppArchive is not null) _btnOppArchive.Enabled = !busy && canArchive;
        }

        _lblOppActionHint.Text = BuildOpportunityActionHint(selected);
    }

    private string BuildOpportunityActionHint(SalesOpportunityDto? selected)
    {
        if (selected is null)
        {
            return IsAdmin
                ? "Administrator view is read-only. Select an opportunity to inspect details and offers."
                : "Select a sales opportunity to inspect details, update stages, or manage offers.";
        }

        if (!IsAgent)
        {
            return $"Administrator read-only view • {selected.OpportunityCode} ({SalesOpportunityStages.ToDisplayLabel(selected.Stage)}).";
        }

        if (!selected.IsActive)
        {
            return $"Opportunity '{selected.OpportunityCode}' is archived and read-only.";
        }

        if (SalesOpportunityStages.IsWon(selected.Stage))
        {
            return $"Opportunity '{selected.OpportunityCode}' is Won ({SalesOpportunityDetailsDialog.FormatCurrencyExact(selected.ClosedAmount)}). Terminal Won opportunities are read-only.";
        }

        if (SalesOpportunityStages.IsTerminal(selected.Stage))
        {
            return $"Opportunity '{selected.OpportunityCode}' is {SalesOpportunityStages.ToDisplayLabel(selected.Stage)}. Edits/stage changes are locked; Archive remains allowed unless an Accepted/Submitted offer blocks it.";
        }

        if (_loadedOffersForOppId == selected.SalesOpportunityId && _offers.Any(o => o.IsActive && OfferStatuses.IsSubmitted(o.Status)))
        {
            return $"{selected.OpportunityCode} ({SalesOpportunityStages.ToDisplayLabel(selected.Stage)}) has a pending Submitted offer — resolve the offer below before Lost/Archive.";
        }

        return $"{selected.OpportunityCode} — {SalesOpportunityStages.ToDisplayLabel(selected.Stage)} • Buyer: {selected.LeadName}.";
    }

    private void UpdateOfferActionState()
    {
        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        bool hasOpp = selectedOpp is not null;
        bool hasOffer = selectedOffer is not null;
        bool busy = _isLoadingOffers || _isMutatingOffer || _isMutatingOpp;

        _cmbOfferStatusFilter.Enabled = hasOpp && !busy;
        _cmbOfferActiveFilter.Enabled = hasOpp && !busy;
        _btnOfferRefresh.Enabled = hasOpp && !busy;
        _btnOfferRetry.Enabled = hasOpp && !busy;
        _btnOfferDetails.Enabled = hasOpp && hasOffer && !busy;

        bool parentOpenActive = selectedOpp is not null && selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage);
        if (_btnNewOffer is not null)
        {
            _btnNewOffer.Enabled = !busy && IsAgent && parentOpenActive;
        }

        if (IsAgent)
        {
            bool offerActive = selectedOffer is not null && selectedOffer.IsActive;
            bool isDraft = offerActive && OfferStatuses.IsDraft(selectedOffer!.Status);
            bool isSubmitted = offerActive && OfferStatuses.IsSubmitted(selectedOffer!.Status);

            var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
            bool pastUtcExpiration = hasOffer && selectedOffer!.ExpirationDate.HasValue && selectedOffer.ExpirationDate.Value < todayUtc;
            bool canExpireSubmitted = isSubmitted && (!selectedOffer!.ExpirationDate.HasValue || pastUtcExpiration);
            bool canArchiveOffer = selectedOpp is not null &&
                                   selectedOpp.IsActive &&
                                   !SalesOpportunityStages.IsWon(selectedOpp.Stage) &&
                                   offerActive &&
                                   OfferStatuses.CanArchive(selectedOffer!.Status);

            if (_btnOfferEdit is not null) _btnOfferEdit.Enabled = !busy && parentOpenActive && isDraft;
            if (_btnOfferSubmit is not null) _btnOfferSubmit.Enabled = !busy && parentOpenActive && isDraft;
            if (_btnOfferAccept is not null) _btnOfferAccept.Enabled = !busy && parentOpenActive && isSubmitted && !pastUtcExpiration;
            if (_btnOfferReject is not null) _btnOfferReject.Enabled = !busy && parentOpenActive && isSubmitted;
            if (_btnOfferWithdraw is not null) _btnOfferWithdraw.Enabled = !busy && parentOpenActive && offerActive && OfferStatuses.CanWithdraw(selectedOffer!.Status);
            if (_btnOfferExpire is not null) _btnOfferExpire.Enabled = !busy && parentOpenActive && canExpireSubmitted;
            if (_btnOfferArchive is not null) _btnOfferArchive.Enabled = !busy && canArchiveOffer;
        }

        _lblOfferActionHint.Text = BuildOfferActionHint(selectedOpp, selectedOffer);
    }

    private string BuildOfferActionHint(SalesOpportunityDto? selectedOpp, OfferDto? selectedOffer)
    {
        if (selectedOpp is null)
        {
            return "Select a sales opportunity above to view offers.";
        }

        if (selectedOffer is null)
        {
            if (!IsAgent)
            {
                return $"Administrator view is read-only. Select an offer under {selectedOpp.OpportunityCode} to inspect details.";
            }

            return selectedOpp.IsActive && SalesOpportunityStages.IsOpen(selectedOpp.Stage)
                ? $"Select an offer under {selectedOpp.OpportunityCode} or click 'New Offer' to create a Draft."
                : $"{selectedOpp.OpportunityCode} is read-only for new offers.";
        }

        if (!IsAgent)
        {
            return $"Administrator read-only view • Offer #{selectedOffer.OfferId} ({selectedOffer.Status}).";
        }

        if (!selectedOpp.IsActive || !SalesOpportunityStages.IsOpen(selectedOpp.Stage))
        {
            bool archivedTerminalAllowed = selectedOpp.IsActive && !SalesOpportunityStages.IsWon(selectedOpp.Stage) &&
                                           selectedOffer.IsActive && OfferStatuses.CanArchive(selectedOffer.Status);
            return archivedTerminalAllowed
                ? $"Parent {selectedOpp.OpportunityCode} is {SalesOpportunityStages.ToDisplayLabel(selectedOpp.Stage)} — offer transitions are locked; Archive remains allowed."
                : $"Parent {selectedOpp.OpportunityCode} is read-only for offer actions.";
        }

        if (!selectedOffer.IsActive)
        {
            return $"Offer #{selectedOffer.OfferId} is archived and read-only.";
        }

        var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        if (OfferStatuses.IsSubmitted(selectedOffer.Status) &&
            selectedOffer.ExpirationDate.HasValue &&
            selectedOffer.ExpirationDate.Value < todayUtc)
        {
            return $"Offer #{selectedOffer.OfferId} passed ExpirationDate ({selectedOffer.ExpirationDate.Value:yyyy-MM-dd} UTC) — Accept disabled; Expire or Withdraw available.";
        }

        return OfferStatuses.IsDraft(selectedOffer.Status)
            ? $"Offer #{selectedOffer.OfferId} (Draft) — edit terms, Submit (advances stage to Negotiation), Withdraw, or Archive."
            : OfferStatuses.IsSubmitted(selectedOffer.Status)
                ? $"Offer #{selectedOffer.OfferId} (Submitted) — Accept (marks Won), Reject, Withdraw, or Expire when past ExpirationDate."
                : $"Offer #{selectedOffer.OfferId} ({selectedOffer.Status}) — terminal status; View Details or Archive.";
    }

    // =======================================================================
    // Sales Opportunity Actions
    // =======================================================================
    private void ViewSelectedOpportunityDetails()
    {
        var selected = GetSelectedOpportunity();
        if (selected is null || IsDisposed) return;

        using var dialog = new SalesOpportunityDetailsDialog(_api, selected, _agentsLoaded ? _agentLookup : null);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated && dialog.CurrentItem.SalesOpportunityId == selected.SalesOpportunityId)
        {
            int idx = _opportunities.FindIndex(x => x.SalesOpportunityId == selected.SalesOpportunityId);
            if (idx >= 0)
            {
                _opportunities[idx] = dialog.CurrentItem;
                BindOpportunitiesGrid(selectOppIdAfterLoad: selected.SalesOpportunityId);
            }
        }
    }

    private async Task AddOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        IReadOnlyList<LeadDto>? leadsArg = _leadsLoaded ? _leads : null;
        IReadOnlyList<PropertyDto>? propsArg = _propertiesLoaded ? _properties : null;
        int? preLeadId = (_cmbLeadFilter.SelectedItem as LeadFilterOption)?.LeadId;
        int? prePropId = (_cmbPropertyFilter.SelectedItem as PropertyFilterOption)?.PropertyId;

        using var dialog = new SalesOpportunityEditorDialog(_api, leadsArg, propsArg, preLeadId, prePropId);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: saved?.SalesOpportunityId);
            if (!_hasOppLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Created sales opportunity '{saved.OpportunityCode}' in {saved.Stage} stage.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new SalesOpportunityEditorDialog(_api, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: saved?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_hasOppLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Updated sales opportunity '{saved.OpportunityCode}'.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task ChangeSelectedOpportunityStageAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new OpportunityStageDialog(_api, selected);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: updated?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_hasOppLoadError && updated is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Moved '{updated.OpportunityCode}' to {SalesOpportunityStages.ToDisplayLabel(updated.Stage)} stage.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task TransitionSelectedOpportunityOutcomeAsync(OpportunityOutcomeKind kind)
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || !SalesOpportunityStages.IsOpen(selected.Stage)) return;

        using var dialog = new OpportunityOutcomeDialog(_api, selected, kind);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOpportunity;
            await LoadOpportunitiesAsync(selectOppIdAfterLoad: updated?.SalesOpportunityId ?? selected.SalesOpportunityId);
            if (!_hasOppLoadError && updated is not null && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                    $"Opportunity '{updated.OpportunityCode}' marked as {SalesOpportunityStages.ToDisplayLabel(updated.Stage)} (any active Draft offers withdrawn).",
                    BannerKind.Success,
                    showRetry: false);
            }
        }
    }

    private async Task ArchiveSelectedOpportunityAsync()
    {
        if (!IsAgent || _isLoadingOpps || _isMutatingOpp || IsDisposed) return;

        var selected = GetSelectedOpportunity();
        if (selected is null || !selected.IsActive || SalesOpportunityStages.IsWon(selected.Stage)) return;

        var confirm = MessageBox.Show(
            FindForm(),
            $"Archive sales opportunity '{selected.OpportunityCode} — {selected.Title}'?\n\nNote: Archiving soft-deletes the opportunity and automatically withdraws any active Draft offers. Archiving is blocked if an Accepted or Submitted offer exists.",
            "Confirm Archive Sales Opportunity",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectOppMutationAsync(
            $"Archiving opportunity '{selected.OpportunityCode}'...",
            async () =>
            {
                var archived = await _api.ArchiveSalesOpportunityAsync(selected.SalesOpportunityId, _viewCts.Token);
                return archived;
            },
            archived => $"Archived sales opportunity '{archived.OpportunityCode}'.",
            keepSelectedId: _cmbOppActiveFilter.SelectedIndex == 1);
    }

    private async Task ExecuteDirectOppMutationAsync(
        string progressMessage,
        Func<Task<SalesOpportunityDto>> operation,
        Func<SalesOpportunityDto, string> successMessage,
        bool keepSelectedId)
    {
        _isMutatingOpp = true;
        UpdateOpportunityActionState();
        UpdateOfferActionState();
        ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await operation();
            if (IsDisposed) return;

            _isMutatingOpp = false;
            await LoadOpportunitiesAsync(
                selectOppIdAfterLoad: keepSelectedId ? result.SalesOpportunityId : null,
                clearSelection: !keepSelectedId && _opportunities.Count <= 1);
            if (!_hasOppLoadError && !IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, successMessage(result), BannerKind.Success, showRetry: false);
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;
            if (!IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard, $"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingOpp = false;
            if (!IsDisposed)
            {
                UpdateOpportunityActionState();
                UpdateOfferActionState();
                UpdateOppEmptyAndFooter(_oppGrid.Rows.Count);
            }
        }
    }

    // =======================================================================
    // Offer Actions
    // =======================================================================
    private void ViewSelectedOfferDetails()
    {
        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || IsDisposed) return;

        using var dialog = new OfferDetailsDialog(_api, selectedOpp, selectedOffer, _agentsLoaded ? _agentLookup : null);
        dialog.ShowDialog(FindForm());

        if (!IsDisposed && _api.Session.IsAuthenticated && dialog.CurrentOffer.OfferId == selectedOffer.OfferId)
        {
            int idx = _offers.FindIndex(o => o.OfferId == selectedOffer.OfferId);
            if (idx >= 0)
            {
                _offers[idx] = dialog.CurrentOffer;
                BindOffersGrid(selectOfferIdAfterLoad: selectedOffer.OfferId);
            }
        }
    }

    private async Task AddOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        if (selectedOpp is null || !selectedOpp.IsActive || !SalesOpportunityStages.IsOpen(selectedOpp.Stage)) return;

        using var dialog = new OfferEditorDialog(_api, selectedOpp);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOffer;
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: saved?.OfferId);
            if (!_hasOfferLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                    $"Created Draft offer #{saved.OfferId} for {SalesOpportunityDetailsDialog.FormatCurrencyExact(saved.OfferAmount)}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task EditSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.IsDraft(selectedOffer.Status))
        {
            return;
        }

        using var dialog = new OfferEditorDialog(_api, selectedOpp, selectedOffer);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var saved = dialog.SavedOffer;
            await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: saved?.OfferId ?? selectedOffer.OfferId);
            if (!_hasOfferLoadError && saved is not null && !IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                    $"Updated Draft offer #{saved.OfferId}.", BannerKind.Success, showRetry: false);
            }
        }
    }

    private async Task SubmitSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.IsDraft(selectedOffer.Status))
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Submit Offer #{selectedOffer.OfferId} ({SalesOpportunityDetailsDialog.FormatCurrencyExact(selectedOffer.OfferAmount)}) for '{selectedOpp.OpportunityCode}'?\n\nNote: Submitting moves the offer to Submitted (only one active Submitted offer is allowed per opportunity) and automatically advances non-Negotiation opportunities to Negotiation.",
            "Confirm Submit Offer",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectOfferMutationAsync(
            $"Submitting offer #{selectedOffer.OfferId}...",
            () => _api.SubmitOfferAsync(selectedOpp.SalesOpportunityId, selectedOffer.OfferId, _viewCts.Token),
            submitted => $"Submitted offer #{submitted.OfferId}. Parent opportunity refreshed.",
            reloadParentOpportunity: true,
            oppId: selectedOpp.SalesOpportunityId,
            selectOfferAfter: true);
    }

    private async Task TransitionSelectedOfferAsync(OfferTransitionKind kind)
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            !SalesOpportunityStages.IsOpen(selectedOpp.Stage) || !selectedOffer.IsActive)
        {
            return;
        }

        using var dialog = new OfferTransitionDialog(_api, selectedOpp, selectedOffer, kind);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK && !IsDisposed)
        {
            var updated = dialog.UpdatedOffer;
            int oppId = selectedOpp.SalesOpportunityId;
            int? targetOfferId = updated?.OfferId ?? selectedOffer.OfferId;

            if (kind == OfferTransitionKind.Accept)
            {
                await LoadOpportunitiesAsync(selectOppIdAfterLoad: oppId, selectOfferIdAfterLoad: targetOfferId);
                if (!_hasOppLoadError && updated is not null && !IsDisposed)
                {
                    ShowBanner(_oppBanner, _lblOppBanner, _btnOppRetry, LayoutOpportunitiesCard,
                        $"Offer #{updated.OfferId} accepted — opportunity '{selectedOpp.OpportunityCode}' is now Won.",
                        BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: targetOfferId);
                if (!_hasOfferLoadError && updated is not null && !IsDisposed)
                {
                    ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard,
                        $"Offer #{updated.OfferId} marked as {updated.Status}.",
                        BannerKind.Success, showRetry: false);
                }
            }
        }
    }

    private async Task ArchiveSelectedOfferAsync()
    {
        if (!IsAgent || _isLoadingOffers || _isMutatingOffer || IsDisposed) return;

        var selectedOpp = GetSelectedOpportunity();
        var selectedOffer = GetSelectedOffer();
        if (selectedOpp is null || selectedOffer is null || !selectedOpp.IsActive ||
            SalesOpportunityStages.IsWon(selectedOpp.Stage) || !selectedOffer.IsActive || !OfferStatuses.CanArchive(selectedOffer.Status))
        {
            return;
        }

        var confirm = MessageBox.Show(
            FindForm(),
            $"Archive Offer #{selectedOffer.OfferId} ({SalesOpportunityDetailsDialog.FormatCurrencyExact(selectedOffer.OfferAmount)}, {selectedOffer.Status})?",
            "Confirm Archive Offer",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes || IsDisposed) return;

        await ExecuteDirectOfferMutationAsync(
            $"Archiving offer #{selectedOffer.OfferId}...",
            () => _api.ArchiveOfferAsync(selectedOpp.SalesOpportunityId, selectedOffer.OfferId, _viewCts.Token),
            archived => $"Archived offer #{archived.OfferId}.",
            reloadParentOpportunity: false,
            oppId: selectedOpp.SalesOpportunityId,
            selectOfferAfter: _cmbOfferActiveFilter.SelectedIndex == 1);
    }

    private async Task ExecuteDirectOfferMutationAsync(
        string progressMessage,
        Func<Task<OfferDto>> operation,
        Func<OfferDto, string> successMessage,
        bool reloadParentOpportunity,
        int oppId,
        bool selectOfferAfter)
    {
        _isMutatingOffer = true;
        UpdateOpportunityActionState();
        UpdateOfferActionState();
        ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, progressMessage, BannerKind.Info, showRetry: false);

        try
        {
            var result = await operation();
            if (IsDisposed) return;

            _isMutatingOffer = false;
            int? targetOfferId = selectOfferAfter ? result.OfferId : null;

            if (reloadParentOpportunity)
            {
                await LoadOpportunitiesAsync(selectOppIdAfterLoad: oppId, selectOfferIdAfterLoad: targetOfferId);
                if (!_hasOppLoadError && !_hasOfferLoadError && !IsDisposed)
                {
                    ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, successMessage(result), BannerKind.Success, showRetry: false);
                }
            }
            else
            {
                await LoadOffersForSelectedAsync(selectOfferIdAfterLoad: targetOfferId, clearSelection: !selectOfferAfter);
                if (!_hasOfferLoadError && !IsDisposed)
                {
                    ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, successMessage(result), BannerKind.Success, showRetry: false);
                }
            }
        }
        catch (OperationCanceledException) when (_viewCts.IsCancellationRequested)
        {
            // View disposed.
        }
        catch (ApiClientException ex)
        {
            if (ex.IsUnauthorized && !_api.Session.IsAuthenticated) return;
            if (!IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, ex.Message, BannerKind.Error, showRetry: true);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                ShowBanner(_offerBanner, _lblOfferBanner, _btnOfferRetry, LayoutOffersCard, $"Unexpected error: {ex.Message}", BannerKind.Error, showRetry: true);
            }
        }
        finally
        {
            _isMutatingOffer = false;
            if (!IsDisposed)
            {
                UpdateOpportunityActionState();
                UpdateOfferActionState();
                UpdateOfferEmptyAndFooter(_offerGrid.Rows.Count);
            }
        }
    }

    // =======================================================================
    // Banner Helpers & Disposal
    // =======================================================================
    private static void ShowBanner(
        Panel banner,
        Label label,
        SecondaryButton retryBtn,
        Action relayoutCard,
        string message,
        BannerKind kind,
        bool showRetry)
    {
        label.Text = message;
        retryBtn.Visible = showRetry && kind == BannerKind.Error;

        switch (kind)
        {
            case BannerKind.Success:
                banner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.PositiveDelta;
                break;
            case BannerKind.Info:
                banner.BackColor = Theme.Blend(Theme.Beige, Theme.White, 0.35f);
                label.ForeColor = Theme.TextSecondary;
                break;
            default:
                banner.BackColor = Theme.Blend(Theme.NegativeDelta, Theme.White, 0.10f);
                label.ForeColor = Theme.NegativeDelta;
                break;
        }

        banner.Visible = true;
        relayoutCard();
    }

    private static void HideBanner(Panel banner, SecondaryButton retryBtn, Action relayoutCard)
    {
        if (banner.Visible)
        {
            banner.Visible = false;
            retryBtn.Visible = false;
            relayoutCard();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _oppLoadCts?.Cancel();
            _oppLoadCts?.Dispose();
            _offersLoadCts?.Cancel();
            _offersLoadCts?.Dispose();
            _viewCts.Cancel();
            _viewCts.Dispose();
        }

        base.Dispose(disposing);
    }
}
