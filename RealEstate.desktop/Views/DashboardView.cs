using RealEstate.desktop.Common;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Data;
using RealEstate.desktop.Navigation;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Views;

/// <summary>
/// Dashboard: greeting title, KPI cards, recent properties, sales overview, recent lead
/// activities and upcoming viewings. Layout is responsive and uses <see cref="SampleData"/> only.
/// </summary>
public sealed class DashboardView : UserControl
{
    private readonly BufferedPanel _canvas = new();
    private readonly PageTitle _title = new();
    private readonly PrimaryButton _addProperty = new() { Text = "Add Property", Glyph = Glyphs.Add };
    private readonly BufferedTableLayoutPanel _kpiTable = new();
    private readonly List<KpiCard> _kpiCards = [];

    private readonly CardPanel _propertiesCard = new()
    {
        Title = "Recent Properties",
        Subtitle = "Latest listings added to the portfolio",
        ActionText = "View all",
        ContentInset = 8,
    };

    private readonly CardPanel _salesCard = new()
    {
        Title = "Sales Overview",
        Subtitle = "Closed sales, last 6 months",
    };

    private readonly CardPanel _leadsCard = new()
    {
        Title = "Recent Lead Activities",
        Subtitle = "Latest buyer and seller interactions",
        ActionText = "View all",
        ContentInset = 12,
    };

    private readonly CardPanel _viewingsCard = new()
    {
        Title = "Upcoming Viewing Appointments",
        Subtitle = "Scheduled property viewings",
        ActionText = "View calendar",
        ContentInset = 12,
    };

    private readonly PropertyTable _propertyTable = new() { Dock = DockStyle.Fill, TabIndex = 0 };
    private readonly SalesBarChart _salesChart = new() { Dock = DockStyle.Fill };
    private readonly List<ActivityRow> _leadRows = [];
    private readonly List<AppointmentRow> _appointmentRows = [];

    private int _kpiColumns;
    private bool _layingOut;

    public DashboardView()
    {
        SuspendLayout();

        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Ivory;
        AutoScroll = true;
        DoubleBuffered = true;
        AccessibleName = "Dashboard";

        _canvas.Dock = DockStyle.Top;
        _canvas.BackColor = Theme.Ivory;
        _canvas.Layout += (_, _) => LayoutCanvas();

        BuildTitle();
        BuildKpis();
        BuildPropertiesCard();
        BuildSalesCard();
        BuildLeadsCard();
        BuildViewingsCard();

        // Tab order: title action, KPI cards, table, then the remaining cards.
        _addProperty.TabIndex = 0;
        _kpiTable.TabIndex = 1;
        _propertiesCard.TabIndex = 2;
        _salesCard.TabIndex = 3;
        _leadsCard.TabIndex = 4;
        _viewingsCard.TabIndex = 5;

        _canvas.Controls.AddRange([_title, _addProperty, _kpiTable, _propertiesCard, _salesCard, _leadsCard, _viewingsCard]);
        Controls.Add(_canvas);

        ResumeLayout(false);
    }

    /// <summary>Raised when a dashboard element asks to open another page.</summary>
    public event EventHandler<AppPage>? NavigationRequested;

    private void Navigate(AppPage page) => NavigationRequested?.Invoke(this, page);

    private void BuildTitle()
    {
        string firstName = AppInfo.UserDisplayName.Split(' ')[0];
        _title.Title = $"{GetGreeting()}, {firstName}.";
        _title.Subtitle = Formatters.LongDay(DateTime.Today);
        _addProperty.Click += (_, _) => Navigate(AppPage.Properties);
    }

    private void BuildKpis()
    {
        _kpiTable.BackColor = Theme.Ivory;
        _kpiTable.Margin = Padding.Empty;
        _kpiTable.AccessibleName = "Key metrics";

        int tabIndex = 0;
        foreach (var metric in SampleData.GetMetrics())
        {
            var card = new KpiCard
            {
                Title = metric.Title,
                Value = metric.Value,
                DeltaText = metric.DeltaText,
                DeltaPeriod = metric.DeltaPeriod,
                DeltaDirection = metric.Direction,
                Glyph = metric.Glyph,
                Dock = DockStyle.Fill,
                TabIndex = tabIndex++,
            };
            card.Click += (_, _) => Navigate(metric.TargetPage);
            _kpiCards.Add(card);
        }

        SetKpiColumns(4);
    }

    private void BuildPropertiesCard()
    {
        _propertiesCard.ActionTabIndex = 1;
        _propertiesCard.ActionClicked += (_, _) => Navigate(AppPage.Properties);
        _propertyTable.SetProperties(SampleData.GetRecentProperties());
        _propertiesCard.Controls.Add(_propertyTable);
    }

    private void BuildSalesCard()
    {
        _salesChart.SetData(SampleData.GetMonthlySales());
        _salesCard.Controls.Add(_salesChart);
    }

    private void BuildLeadsCard()
    {
        var now = DateTime.Now;
        var leads = SampleData.GetRecentLeadActivities();
        for (int i = 0; i < leads.Count; i++)
        {
            var lead = leads[i];
            var row = new ActivityRow { Dock = DockStyle.Top, ShowDivider = i < leads.Count - 1 };
            row.Bind(lead.ClientName, $"{lead.Action}  ·  {lead.PropertyName}", lead.OccurredAt, lead.Stage, now);
            _leadRows.Add(row);
        }

        // Docked-top controls stack from the last added, so add in reverse to keep list order.
        for (int i = _leadRows.Count - 1; i >= 0; i--)
        {
            _leadsCard.Controls.Add(_leadRows[i]);
        }

        _leadsCard.ActionTabIndex = 0;
        _leadsCard.ActionClicked += (_, _) => Navigate(AppPage.Leads);
    }

    private void BuildViewingsCard()
    {
        var appointments = SampleData.GetUpcomingAppointments();
        for (int i = 0; i < appointments.Count; i++)
        {
            var appointment = appointments[i];
            var row = new AppointmentRow
            {
                Dock = DockStyle.Top,
                ShowDivider = i < appointments.Count - 1,
                TabIndex = i,
            };
            row.Bind(appointment.Start, appointment.ClientName, appointment.PropertyName, appointment.AgentName, emphasize: i == 0);
            row.Click += (_, _) => Navigate(AppPage.Appointments);
            _appointmentRows.Add(row);
        }

        for (int i = _appointmentRows.Count - 1; i >= 0; i--)
        {
            _viewingsCard.Controls.Add(_appointmentRows[i]);
        }

        _viewingsCard.ActionTabIndex = appointments.Count;
        _viewingsCard.ActionClicked += (_, _) => Navigate(AppPage.Appointments);
    }

    private void SetKpiColumns(int columns)
    {
        if (_kpiColumns == columns || _kpiCards.Count == 0)
        {
            return;
        }

        _kpiColumns = columns;
        int rows = (_kpiCards.Count + columns - 1) / columns;

        _kpiTable.SuspendLayout();
        _kpiTable.Controls.Clear();
        _kpiTable.ColumnStyles.Clear();
        _kpiTable.RowStyles.Clear();
        _kpiTable.ColumnCount = columns;
        _kpiTable.RowCount = rows;

        for (int c = 0; c < columns; c++)
        {
            _kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        }

        for (int r = 0; r < rows; r++)
        {
            _kpiTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
        }

        for (int i = 0; i < _kpiCards.Count; i++)
        {
            _kpiTable.Controls.Add(_kpiCards[i], i % columns, i / columns);
        }

        _kpiTable.ResumeLayout(true);
    }

    private void LayoutCanvas()
    {
        if (_layingOut)
        {
            return;
        }

        _layingOut = true;
        try
        {
            int pad = this.Px(Theme.Spacing.Page);
            int gap = this.Px(Theme.Spacing.Large);
            int half = gap / 2;
            int width = Math.Max(_canvas.ClientSize.Width - pad * 2, this.Px(560));
            int x = pad;
            int y = this.Px(24);

            // Title row
            int titleHeight = this.Px(64);
            int buttonWidth = this.Px(156);
            _title.Bounds = new Rectangle(x, y, Math.Max(0, width - buttonWidth - gap), titleHeight);
            _addProperty.Bounds = new Rectangle(x + width - buttonWidth, y + this.Px(12), buttonWidth, this.Px(40));
            y += titleHeight + this.Px(16);

            // KPI cards: 4 columns, or 2 columns when narrow
            bool compact = width < this.Px(Theme.Metrics.CompactBreakpoint);
            SetKpiColumns(compact ? 2 : 4);
            int kpiRows = (_kpiCards.Count + _kpiColumns - 1) / Math.Max(1, _kpiColumns);
            int kpiHeight = this.Px(128);
            foreach (var card in _kpiCards)
            {
                card.Margin = new Padding(half);
            }

            _kpiTable.Bounds = new Rectangle(x - half, y - half, width + gap, kpiRows * (kpiHeight + gap));
            y += kpiRows * (kpiHeight + gap);

            // Recent properties + sales overview: side by side only when the table has room for all columns.
            int leftWidth = (int)((width - gap) * 0.62f);
            bool stackTable = compact || leftWidth - this.Px(16) < this.Px(PropertyTable.MinimumComfortableWidth);
            int headerHeight = this.Px(Theme.Metrics.CardHeader);
            int bottomInset = this.Px(Theme.Metrics.CardBottomInset);
            int propertiesHeight = headerHeight + _propertyTable.NaturalHeight + bottomInset;

            if (stackTable)
            {
                _propertiesCard.Bounds = new Rectangle(x, y, width, propertiesHeight);
                y += propertiesHeight + gap;
                int chartHeight = this.Px(340);
                _salesCard.Bounds = new Rectangle(x, y, width, chartHeight);
                y += chartHeight + gap;
            }
            else
            {
                _propertiesCard.Bounds = new Rectangle(x, y, leftWidth, propertiesHeight);
                _salesCard.Bounds = new Rectangle(x + leftWidth + gap, y, width - leftWidth - gap, propertiesHeight);
                y += propertiesHeight + gap;
            }

            // Lead activities + viewings
            int rowHeight = this.Px(Theme.Metrics.ListRowHeight);
            foreach (var row in _leadRows)
            {
                row.Height = rowHeight;
            }

            foreach (var row in _appointmentRows)
            {
                row.Height = rowHeight;
            }

            int listHeight = headerHeight + Math.Max(_leadRows.Count, _appointmentRows.Count) * rowHeight + bottomInset;
            int halfWidth = (width - gap) / 2;
            _leadsCard.Bounds = new Rectangle(x, y, halfWidth, listHeight);
            _viewingsCard.Bounds = new Rectangle(x + halfWidth + gap, y, width - halfWidth - gap, listHeight);
            y += listHeight + this.Px(Theme.Spacing.Page);

            if (_canvas.Height != y)
            {
                _canvas.Height = y;
            }
        }
        finally
        {
            _layingOut = false;
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _canvas.PerformLayout();
    }

    private static string GetGreeting() => DateTime.Now.Hour switch
    {
        < 12 => "Good morning",
        < 18 => "Good afternoon",
        _ => "Good evening",
    };
}
