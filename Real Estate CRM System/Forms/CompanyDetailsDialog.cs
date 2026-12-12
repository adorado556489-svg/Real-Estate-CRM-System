using System.ComponentModel;
using System.Globalization;
using RealEstate.desktop.Controllers;
using RealEstate.desktop.Controls;
using RealEstate.desktop.Forms.Helpers;
using RealEstate.desktop.Services;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Forms;

/// <summary>
/// SuperAdmin modal dialog showing safe MasterCRM company details, interactive tenant database
/// registration/status/connectivity management (ServerName shown exclusively here), and
/// recent PlatformAuditLogs events with before/after JSON snapshot inspection.
/// Never fetches or displays CredentialKey values, connection strings, passwords, or security stamps.
/// </summary>
public sealed class CompanyDetailsDialog : Form
{
    private enum BannerKind
    {
        Success,
        Error,
    }

    private static readonly GridColumnSpec[] DatabaseColumnSpecs =
    [
        new("DatabaseName", 160, 165f),
        new("ServerName", 152, 155f),
        new("Status", 106, 86f),
        new("Readiness", 132, 118f),
        new("ConnectionTest", 138, 122f),
        new("Created", 148, 126f),
    ];

    private static readonly GridColumnSpec[] AuditColumnSpecs =
    [
        new("Time", 152, 134f),
        new("Action", 160, 146f),
        new("Actor", 164, 148f),
        new("Description", 230, 265f),
    ];

    private readonly PlatformCompaniesController _controller;
    private readonly int _companyId;
    private readonly CancellationTokenSource _dialogCts = new();
    private readonly Dictionary<int, PlatformDatabaseConnectionTestResponseDto> _connectionTests = new();

    private readonly BufferedPanel _headerCard;
    private readonly Panel _readinessBanner;
    private readonly Label _lblReadinessBanner;
    private readonly Panel _feedbackBanner;
    private readonly Label _lblFeedback;
    private readonly SecondaryButton _btnRetry;
    private readonly BufferedPanel _scrollHost;
    private readonly CardPanel _summaryCard;
    private readonly Dictionary<string, Label> _valueLabels = new(StringComparer.Ordinal);
    private readonly List<(Label KeyLabel, Label ValueLabel)> _rows = [];
    private readonly CardPanel _databasesCard;
    private readonly BufferedPanel _dbActionBar;
    private readonly Label _lblDbActionHint;
    private readonly PrimaryButton _btnRegisterDatabase;
    private readonly SecondaryButton _btnToggleDatabaseStatus;
    private readonly SecondaryButton _btnTestConnection;
    private readonly DataGridView _databasesGrid;
    private readonly Label _lblNoDatabases;
    private readonly CardPanel _auditCard;
    private readonly DataGridView _auditGrid;
    private readonly Label _lblNoAudit;
    private readonly SecondaryButton _btnRefresh;
    private readonly PrimaryButton _btnClose;

    private PlatformCompanyDetailDto? _detail;
    private List<PlatformCompanyDetailDatabaseDto> _databases = [];
    private List<PlatformCompanyAuditEntryDto> _auditEvents = [];
    private string _headerCode = string.Empty;
    private string _headerName = string.Empty;
    private bool _headerActive;
    private string _headerDbStatus = string.Empty;
    private bool _isLoading;
    private bool _isMutating;
    private bool _isBindingDatabases;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PlatformCompanyDetailDto? CurrentDetail => _detail;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasChanges { get; private set; }

    public CompanyDetailsDialog(
        PlatformCompaniesController controller,
        PlatformCompanySummaryDto initialSummary)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        ArgumentNullException.ThrowIfNull(initialSummary);

        _companyId = initialSummary.CompanyId;
        _headerCode = initialSummary.CompanyCode;
        _headerName = initialSummary.CompanyName;
        _headerActive = initialSummary.IsActive;
        _headerDbStatus = PlatformCompaniesController.FormatDatabaseStatusLabel(initialSummary.DatabaseRegistrationStatus);

        Text = $"Company Details — {initialSummary.CompanyCode}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Ivory;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        ResponsiveDialogLayout.AttachResponsiveSizing(
            this,
            preferredLogicalWidth: 880,
            preferredLogicalHeight: 760,
            minLogicalWidth: 700,
            minLogicalHeight: 580);

        _headerCard = new BufferedPanel { BackColor = Theme.Ivory };
        _headerCard.Paint += OnPaintHeaderCard;

        var warningColors = Theme.GetBadgeColors("pending");
        _readinessBanner = new Panel
        {
            Visible = false,
            BackColor = warningColors.Back,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblReadinessBanner = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = warningColors.Fore,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _readinessBanner.Controls.Add(_lblReadinessBanner);

        _feedbackBanner = new Panel
        {
            Visible = false,
            BackColor = Theme.ErrorFill,
            Padding = new Padding(this.Px(12), this.Px(8), this.Px(12), this.Px(8)),
        };
        _lblFeedback = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Theme.ErrorText,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _btnRetry = new SecondaryButton
        {
            Text = "Retry",
            Dock = DockStyle.Right,
            Width = this.Px(84),
        };
        _btnRetry.Click += async (_, _) => await LoadDetailAsync();
        _feedbackBanner.Controls.Add(_lblFeedback);
        _feedbackBanner.Controls.Add(_btnRetry);

        _scrollHost = new BufferedPanel
        {
            BackColor = Theme.Ivory,
            AutoScroll = true,
        };

        _summaryCard = new CardPanel
        {
            Title = "Company Registration Overview",
            Subtitle = "MasterCRM registration status, user counts, device count, and activation readiness.",
            ContentInset = Theme.Metrics.CardInset,
        };
        BuildSummaryRows();

        _databasesCard = new CardPanel
        {
            Title = "Registered Tenant Databases",
            Subtitle = "Safe topology metadata only — ServerName shown here only; CredentialKey and SQL secrets are never exposed.",
            ContentInset = Theme.Metrics.CardInset,
        };

        _dbActionBar = new BufferedPanel
        {
            Dock = DockStyle.Top,
            Height = this.Px(44),
            BackColor = Theme.SurfaceSubtle,
            Padding = new Padding(this.Px(10), this.Px(6), this.Px(10), this.Px(6)),
        };
        _dbActionBar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Divider);
            e.Graphics.DrawLine(pen, 0, _dbActionBar.Height - 1, _dbActionBar.Width, _dbActionBar.Height - 1);
        };

        _lblDbActionHint = new Label
        {
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.Small, this),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "Loading database registrations...",
        };

        _btnRegisterDatabase = new PrimaryButton
        {
            Text = "Register DB",
            Glyph = Glyphs.Add,
            Enabled = false,
        };
        _btnRegisterDatabase.Click += async (_, _) => await RegisterDatabaseAsync();

        _btnToggleDatabaseStatus = new SecondaryButton
        {
            Text = "Disable DB",
            Enabled = false,
        };
        _btnToggleDatabaseStatus.Click += async (_, _) => await ToggleSelectedDatabaseStatusAsync();

        _btnTestConnection = new SecondaryButton
        {
            Text = "Test Connection",
            Glyph = Glyphs.Plug,
            Enabled = false,
        };
        _btnTestConnection.Click += async (_, _) => await TestSelectedDatabaseConnectionAsync();

        _dbActionBar.Controls.AddRange(
        [
            _lblDbActionHint,
            _btnRegisterDatabase,
            _btnToggleDatabaseStatus,
            _btnTestConnection,
        ]);
        _dbActionBar.Layout += (_, _) => LayoutDbActionBar();

        _databasesGrid = new DataGridView { Dock = DockStyle.Fill };
        GridStyler.Apply(_databasesGrid, this);
        BuildDatabaseColumns();
        _databasesGrid.SelectionChanged += (_, _) =>
        {
            if (!_isBindingDatabases)
            {
                UpdateDatabaseActionState();
            }
        };
        _databasesGrid.CellPainting += (_, e) => PaintStatusCell(_databasesGrid, e, "Status", "Readiness", "ConnectionTest");
        _databasesGrid.Resize += (_, _) => GridStyler.ApplyResponsiveColumns(_databasesGrid, this, DatabaseColumnSpecs);

        _lblNoDatabases = new Label
        {
            Dock = DockStyle.Fill,
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.Body, this),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No tenant databases are currently registered for this company. Click 'Register DB' to add one.",
        };
        _databasesCard.Controls.Add(_databasesGrid);
        _databasesCard.Controls.Add(_lblNoDatabases);
        _databasesCard.Controls.Add(_dbActionBar);

        _auditCard = new CardPanel
        {
            Title = "Recent Platform Audit Trail",
            Subtitle = "Append-only MasterCRM lifecycle audit events (up to 20). Double-click any row to inspect Old/New snapshots.",
            ActionText = "Inspect Selected",
            ContentInset = Theme.Metrics.CardInset,
        };
        _auditCard.ActionClicked += (_, _) => OpenSelectedAuditDetails();
        _auditGrid = new DataGridView { Dock = DockStyle.Fill };
        GridStyler.Apply(_auditGrid, this);
        BuildAuditColumns();
        _auditGrid.CellDoubleClick += (_, args) =>
        {
            if (args.RowIndex >= 0)
            {
                OpenSelectedAuditDetails();
            }
        };
        _auditGrid.Resize += (_, _) => GridStyler.ApplyResponsiveColumns(_auditGrid, this, AuditColumnSpecs);

        _lblNoAudit = new Label
        {
            Dock = DockStyle.Fill,
            Visible = false,
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.Body, this),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "No platform lifecycle audit entries recorded yet.",
        };
        _auditCard.Controls.Add(_auditGrid);
        _auditCard.Controls.Add(_lblNoAudit);

        _scrollHost.Controls.Add(_summaryCard);
        _scrollHost.Controls.Add(_databasesCard);
        _scrollHost.Controls.Add(_auditCard);

        _btnRefresh = new SecondaryButton
        {
            Text = "Refresh",
            Glyph = Glyphs.Refresh,
        };
        _btnRefresh.Click += async (_, _) => await LoadDetailAsync();

        _btnClose = new PrimaryButton { Text = "Close" };
        _btnClose.Click += (_, _) =>
        {
            DialogResult = HasChanges ? DialogResult.OK : DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(
        [
            _headerCard,
            _readinessBanner,
            _feedbackBanner,
            _scrollHost,
            _btnRefresh,
            _btnClose,
        ]);

        ApplySummarySeed(initialSummary);
        Resize += (_, _) => LayoutDialog();
        Shown += async (_, _) => await LoadDetailAsync();
        LayoutDialog();
    }

    private void BuildSummaryRows()
    {
        AddRow("CompanyCode", "Company Code");
        AddRow("CompanyName", "Company Name");
        AddRow("Status", "Company Status");
        AddRow("DbReadiness", "Database Readiness");
        AddRow("Users", "Company Users");
        AddRow("Roles", "Role Breakdown (Admins / Agents)");
        AddRow("Devices", "Registered Devices", UiValueKind.Numeric);
        AddRow("Created", "Registered At (Local)");
    }

    private void AddRow(string key, string caption, UiValueKind kind = UiValueKind.Text)
    {
        var keyLabel = new Label
        {
            AutoSize = false,
            Text = caption,
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        var valueLabel = new Label
        {
            AutoSize = false,
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            Font = Theme.GetFont(ThemeFont.Body, this),
            TextAlign = ContentAlignment.MiddleLeft,
            Tag = kind,
        };

        _rows.Add((keyLabel, valueLabel));
        _valueLabels[key] = valueLabel;
        _summaryCard.Controls.Add(keyLabel);
        _summaryCard.Controls.Add(valueLabel);
    }

    private void BuildDatabaseColumns()
    {
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "DatabaseName", HeaderText = "Database Name" });
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ServerName", HeaderText = "Server Name" });
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status" });
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Readiness", HeaderText = "Readiness" });
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ConnectionTest", HeaderText = "Connection Test" });
        _databasesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Created", HeaderText = "Created (Local)" });
        GridStyler.ApplyResponsiveColumns(_databasesGrid, this, DatabaseColumnSpecs);
    }

    private void LayoutDbActionBar()
    {
        if (_dbActionBar.Width <= 0)
        {
            return;
        }

        int padX = this.Px(10);
        int gap = this.Px(8);
        int btnH = this.Px(30);
        int top = (_dbActionBar.Height - btnH) / 2;

        int testW = GridStyler.MeasureButtonWidth(this, _btnTestConnection, 142);
        int toggleW = GridStyler.MeasureButtonWidth(this, _btnToggleDatabaseStatus, 122);
        int regW = GridStyler.MeasureButtonWidth(this, _btnRegisterDatabase, 122);

        int right = _dbActionBar.Width - padX;
        _btnTestConnection.Bounds = new Rectangle(right - testW, top, testW, btnH);
        right = _btnTestConnection.Left - gap;

        _btnToggleDatabaseStatus.Bounds = new Rectangle(right - toggleW, top, toggleW, btnH);
        right = _btnToggleDatabaseStatus.Left - gap;

        _btnRegisterDatabase.Bounds = new Rectangle(right - regW, top, regW, btnH);

        int hintW = Math.Max(this.Px(80), _btnRegisterDatabase.Left - padX - gap);
        _lblDbActionHint.Bounds = new Rectangle(padX, 0, hintW, _dbActionBar.Height);
    }

    private void BuildAuditColumns()
    {
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = "Timestamp (Local)" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Action", HeaderText = "Action" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Actor", HeaderText = "Actor" });
        _auditGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description" });
        GridStyler.ApplyResponsiveColumns(_auditGrid, this, AuditColumnSpecs);
    }

    private void PaintStatusCell(DataGridView grid, DataGridViewCellPaintingEventArgs e, params string[] columnNames)
    {
        if (e.Graphics is null || e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        string colName = grid.Columns[e.ColumnIndex].Name;
        if (!columnNames.Contains(colName, StringComparer.Ordinal))
        {
            return;
        }

        string label = e.Value as string ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(label))
        {
            GridStyler.PaintBadgeCell(grid, this, e, label);
        }
    }

    private void ApplySummarySeed(PlatformCompanySummaryDto summary)
    {
        _valueLabels["CompanyCode"].Text = summary.CompanyCode;
        _valueLabels["CompanyName"].Text = summary.CompanyName;
        _valueLabels["Status"].Text = summary.IsActive ? "Active" : "Inactive";
        _valueLabels["DbReadiness"].Text =
            $"{PlatformCompaniesController.FormatDatabaseStatusLabel(summary.DatabaseRegistrationStatus)} ({summary.ValidActiveDatabaseCount}/{summary.TotalDatabaseCount} ready)";
        _valueLabels["Users"].Text = $"{summary.ActiveUserCount} active of {summary.UserCount} total";
        _valueLabels["Roles"].Text = "Loading...";
        _valueLabels["Devices"].Text = "Loading...";
        _valueLabels["Created"].Text = FormatLocalTimestamp(summary.CreatedAt);

        UpdateReadinessBanner(summary.IsActive, summary.ActivationBlockedReason);
    }

    private void ApplyDetail(PlatformCompanyDetailDto detail, int? selectDatabaseId = null)
    {
        _detail = detail;
        _databases = detail.Databases.ToList();
        _auditEvents = detail.RecentAuditEvents.ToList();
        _headerCode = detail.CompanyCode;
        _headerName = detail.CompanyName;
        _headerActive = detail.IsActive;
        _headerDbStatus = PlatformCompaniesController.FormatDatabaseStatusLabel(detail.DatabaseRegistrationStatus);
        Text = $"Company Details — {detail.CompanyCode}";

        _valueLabels["CompanyCode"].Text = detail.CompanyCode;
        _valueLabels["CompanyName"].Text = detail.CompanyName;
        _valueLabels["Status"].Text = detail.IsActive ? "Active" : "Inactive";
        _valueLabels["DbReadiness"].Text =
            $"{PlatformCompaniesController.FormatDatabaseStatusLabel(detail.DatabaseRegistrationStatus)} ({detail.ValidActiveDatabaseCount}/{detail.TotalDatabaseCount} ready)";
        _valueLabels["Users"].Text = $"{detail.ActiveUserCount} active of {detail.UserCount} total";
        _valueLabels["Roles"].Text = $"{detail.AdminCount} Admin(s), {detail.AgentCount} Agent(s)";
        _valueLabels["Devices"].Text = detail.DeviceCount.ToString(CultureInfo.InvariantCulture);
        _valueLabels["Created"].Text = FormatLocalTimestamp(detail.CreatedAt);

        UpdateReadinessBanner(detail.IsActive, detail.ActivationBlockedReason);

        int? preservedDbId = selectDatabaseId ?? GetSelectedDatabase()?.CompanyDatabaseId;
        BindDatabasesGrid(preservedDbId);

        _auditGrid.Rows.Clear();
        foreach (var entry in _auditEvents)
        {
            string actor = PlatformCompaniesController.FormatActorDisplay(entry.ActorDisplayName, entry.ActorEmail);

            _auditGrid.Rows.Add(
                FormatLocalTimestamp(entry.CreatedAtUtc),
                PlatformCompaniesController.FormatAuditActionLabel(entry.Action),
                actor,
                entry.Description);
        }

        bool hasAudit = _auditEvents.Count > 0;
        _auditGrid.Visible = hasAudit;
        _lblNoAudit.Visible = !hasAudit;
        GridStyler.ApplyResponsiveColumns(_auditGrid, this, AuditColumnSpecs);

        _headerCard.Invalidate();
        UpdateDatabaseActionState();
        LayoutDialog();
    }

    private void BindDatabasesGrid(int? selectDatabaseId = null)
    {
        _isBindingDatabases = true;
        try
        {
            _databasesGrid.Rows.Clear();
            foreach (var db in _databases)
            {
                string status = db.IsActive ? "Active" : "Inactive";
                string readiness = db.IsValidForActivation
                    ? "Valid & Ready"
                    : !db.IsActive
                        ? "Inactive"
                        : !db.IsRuntimeConfigured
                            ? "Blocked"
                            : "Incomplete";

                string connectionTestText = _connectionTests.TryGetValue(db.CompanyDatabaseId, out var testResult)
                    ? (testResult.ConfigurationValid && testResult.DatabaseConnected ? "Connected" : "Failed")
                    : "Not tested";

                _databasesGrid.Rows.Add(
                    string.IsNullOrWhiteSpace(db.DatabaseName) ? "(unspecified)" : db.DatabaseName,
                    string.IsNullOrWhiteSpace(db.ServerName) ? "(unspecified)" : db.ServerName,
                    status,
                    readiness,
                    connectionTestText,
                    FormatLocalTimestamp(db.CreatedAt));
            }

            bool hasDbs = _databases.Count > 0;
            _databasesGrid.Visible = hasDbs;
            _lblNoDatabases.Visible = !hasDbs;
            GridStyler.ApplyResponsiveColumns(_databasesGrid, this, DatabaseColumnSpecs);

            if (hasDbs && _databasesGrid.Rows.Count > 0)
            {
                int targetIndex = 0;
                if (selectDatabaseId.HasValue)
                {
                    int found = _databases.FindIndex(d => d.CompanyDatabaseId == selectDatabaseId.Value);
                    if (found >= 0)
                    {
                        targetIndex = found;
                    }
                }

                _databasesGrid.ClearSelection();
                _databasesGrid.Rows[targetIndex].Selected = true;
                _databasesGrid.CurrentCell = _databasesGrid.Rows[targetIndex].Cells[0];
            }
        }
        finally
        {
            _isBindingDatabases = false;
        }
    }

    private PlatformCompanyDetailDatabaseDto? GetSelectedDatabase()
    {
        if (_databasesGrid.CurrentRow is null ||
            _databasesGrid.CurrentRow.Index < 0 ||
            _databasesGrid.CurrentRow.Index >= _databases.Count)
        {
            return null;
        }

        return _databases[_databasesGrid.CurrentRow.Index];
    }

    private void UpdateDatabaseActionState()
    {
        var state = _controller.EvaluateDatabaseActions(_detail, GetSelectedDatabase(), _isLoading || _isMutating);

        _btnRegisterDatabase.Enabled = state.CanRegisterDatabase;
        _btnToggleDatabaseStatus.Enabled = state.CanToggleStatus;
        _btnToggleDatabaseStatus.Text = state.ToggleButtonText;
        _btnTestConnection.Enabled = state.CanTestConnection;
        _btnRefresh.Enabled = !(_isLoading || _isMutating);
        _lblDbActionHint.Text = state.ActionHint;
    }

    private async Task RegisterDatabaseAsync()
    {
        if (_isLoading || _isMutating || IsDisposed || _detail is null)
        {
            return;
        }

        using var dialog = new RegisterTenantDatabaseDialog(
            _controller,
            _detail.CompanyId,
            _detail.CompanyCode,
            _detail.CompanyName);

        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.UpdatedCompanyDetail is not { } updated || IsDisposed)
        {
            return;
        }

        HasChanges = true;
        int? newestDbId = updated.Databases.OrderByDescending(d => d.CompanyDatabaseId).FirstOrDefault()?.CompanyDatabaseId;
        ApplyDetail(updated, selectDatabaseId: newestDbId);
        ShowFeedbackBanner(
            $"Registered new tenant database for '{updated.CompanyCode}'. Use 'Test Connection' if you wish to verify SQL connectivity.",
            BannerKind.Success,
            showRetry: false);
    }

    private async Task ToggleSelectedDatabaseStatusAsync()
    {
        if (_isLoading || _isMutating || IsDisposed || _detail is null)
        {
            return;
        }

        var selectedDb = GetSelectedDatabase();
        if (selectedDb is null)
        {
            return;
        }

        bool targetIsActive = !selectedDb.IsActive;
        string actionTitle = targetIsActive ? "Enable Tenant Database" : "Disable Tenant Database";
        string impactNote = targetIsActive
            ? "Enabling this database makes it eligible for company activation and tenant session routing, provided server-side runtime credentials exist."
            : (_detail.IsActive && selectedDb.IsValidForActivation && _detail.ValidActiveDatabaseCount <= 1
                ? "WARNING: This company is currently Active and this appears to be its last active valid tenant database. The server enforces a safeguard (HTTP 409) blocking this change until the company is deactivated."
                : "Disabling this database removes it from active tenant routing without automatically deactivating the company.");

        using var confirm = new WorkflowConfirmationDialog(new WorkflowConfirmationRequest
        {
            WindowTitle = $"Confirm {actionTitle}",
            HeaderTitle = $"{actionTitle}: {selectedDb.DatabaseName}",
            HeaderSubtitle = $"Company {_detail.CompanyCode} ({_detail.CompanyName})",
            BadgeText = targetIsActive ? "Enable" : "Disable",
            SummaryTitle = "Tenant Database Status Change",
            SummarySubtitle = "Review the selected registration details:",
            Rows =
            [
                ("Database Name", string.IsNullOrWhiteSpace(selectedDb.DatabaseName) ? "(unspecified)" : selectedDb.DatabaseName, UiValueKind.Text),
                ("Server Name", string.IsNullOrWhiteSpace(selectedDb.ServerName) ? "(unspecified)" : selectedDb.ServerName, UiValueKind.Text),
                ("Current Status", selectedDb.IsActive ? "Active" : "Inactive", UiValueKind.Text),
                ("Target Status", targetIsActive ? "Active" : "Inactive", UiValueKind.Text),
            ],
            ImpactMessage = impactNote,
            ConfirmButtonText = targetIsActive ? "Yes, Enable Database" : "Yes, Disable Database",
            CancelButtonText = "Cancel",
            Severity = targetIsActive ? WorkflowConfirmationSeverity.Standard : WorkflowConfirmationSeverity.Warning,
            DangerConfirmButton = !targetIsActive,
        });

        if (confirm.ShowDialog(this) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        _isMutating = true;
        UpdateDatabaseActionState();
        HideFeedbackBanner();

        try
        {
            var result = await _controller.UpdateCompanyDatabaseStatusAsync(
                _detail.CompanyId,
                selectedDb.CompanyDatabaseId,
                targetIsActive,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Detail is not null)
            {
                HasChanges = true;
                ApplyDetail(result.Detail, selectDatabaseId: selectedDb.CompanyDatabaseId);
                ShowFeedbackBanner(
                    result.SuccessMessage ?? $"Updated database status for '{selectedDb.DatabaseName}'.",
                    BannerKind.Success,
                    showRetry: false);
                return;
            }

            ShowFeedbackBanner(
                result.ErrorMessage ?? "Unable to update tenant database status.",
                BannerKind.Error,
                showRetry: false);
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateDatabaseActionState();
            }
        }
    }

    private async Task TestSelectedDatabaseConnectionAsync()
    {
        if (_isLoading || _isMutating || IsDisposed || _detail is null)
        {
            return;
        }

        var selectedDb = GetSelectedDatabase();
        if (selectedDb is null)
        {
            return;
        }

        _isMutating = true;
        UpdateDatabaseActionState();
        HideFeedbackBanner();

        try
        {
            var result = await _controller.TestDatabaseConnectionAsync(
                _detail.CompanyId,
                selectedDb.CompanyDatabaseId,
                _dialogCts.Token);

            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Result is not null)
            {
                var payload = result.Result;
                _connectionTests[selectedDb.CompanyDatabaseId] = payload;
                BindDatabasesGrid(selectDatabaseId: selectedDb.CompanyDatabaseId);

                bool connected = payload.ConfigurationValid && payload.DatabaseConnected;
                string prefix = connected ? "Connection Verified" : "Connection Check Failed";
                ShowFeedbackBanner(
                    $"{prefix} ({selectedDb.DatabaseName}): {payload.Message}",
                    connected ? BannerKind.Success : BannerKind.Error,
                    showRetry: false);
                return;
            }

            ShowFeedbackBanner(
                result.ErrorMessage ?? "Unable to test tenant database connectivity.",
                BannerKind.Error,
                showRetry: false);
        }
        finally
        {
            _isMutating = false;
            if (!IsDisposed)
            {
                UpdateDatabaseActionState();
            }
        }
    }

    private void OpenSelectedAuditDetails()
    {
        if (_auditGrid.CurrentRow is null ||
            _auditGrid.CurrentRow.Index < 0 ||
            _auditGrid.CurrentRow.Index >= _auditEvents.Count ||
            IsDisposed)
        {
            return;
        }

        var selectedAudit = _auditEvents[_auditGrid.CurrentRow.Index];
        using var dialog = new PlatformAuditLogDetailsDialog(
            selectedAudit,
            companyText: $"{_headerCode} — {_headerName}");
        dialog.ShowDialog(this);
    }

    private void ShowFeedbackBanner(string message, BannerKind kind, bool showRetry)
    {
        _lblFeedback.Text = string.IsNullOrWhiteSpace(message) ? "Ready." : message;
        _btnRetry.Visible = showRetry;

        if (kind == BannerKind.Success)
        {
            _feedbackBanner.BackColor = Theme.Blend(Theme.PositiveDelta, Theme.White, 0.12f);
            _lblFeedback.ForeColor = Theme.PositiveDelta;
        }
        else
        {
            _feedbackBanner.BackColor = Theme.ErrorFill;
            _lblFeedback.ForeColor = Theme.ErrorText;
        }

        _feedbackBanner.Visible = true;
        LayoutDialog();
    }

    private void HideFeedbackBanner()
    {
        if (!_feedbackBanner.Visible)
        {
            return;
        }

        _feedbackBanner.Visible = false;
        _btnRetry.Visible = false;
        _lblFeedback.Text = string.Empty;
        LayoutDialog();
    }

    private void UpdateReadinessBanner(bool isActive, string? blockedReason)
    {
        if (!isActive && !string.IsNullOrWhiteSpace(blockedReason))
        {
            _lblReadinessBanner.Text = $"Activation Blocked: {blockedReason}";
            _readinessBanner.Visible = true;
        }
        else
        {
            _readinessBanner.Visible = false;
            _lblReadinessBanner.Text = string.Empty;
        }
    }

    private async Task LoadDetailAsync()
    {
        if (_isLoading || _isMutating || IsDisposed)
        {
            return;
        }

        _isLoading = true;
        UpdateDatabaseActionState();
        _btnRefresh.Text = "Refreshing...";
        HideFeedbackBanner();

        try
        {
            var result = await _controller.GetCompanyDetailAsync(_companyId, _dialogCts.Token);
            if (IsDisposed || result.WasCanceled)
            {
                return;
            }

            if (result.Succeeded && result.Detail is not null)
            {
                ApplyDetail(result.Detail);
                return;
            }

            ShowFeedbackBanner(result.ErrorMessage ?? "Unable to load company details.", BannerKind.Error, showRetry: true);
        }
        finally
        {
            _isLoading = false;
            if (!IsDisposed)
            {
                _btnRefresh.Text = "Refresh";
                UpdateDatabaseActionState();
            }
        }
    }

    private void OnPaintHeaderCard(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        Surface.PaintCard(g, _headerCard, Theme.Border);

        int pad = this.Px(20);
        int topPad = this.Px(14);

        var statusRect = Badge.Draw(
            g,
            _headerCard,
            _headerActive ? "Active" : "Inactive",
            _headerCard.Width - pad,
            topPad + this.Px(12),
            alignRight: true);

        var dbBadgeRect = Badge.Draw(
            g,
            _headerCard,
            _headerDbStatus,
            statusRect.Left - this.Px(8),
            topPad + this.Px(12),
            alignRight: true);

        int textWidth = Math.Max(this.Px(120), dbBadgeRect.Left - pad - this.Px(12));
        TextDraw.Draw(
            g,
            $"{_headerCode} — {_headerName}",
            Theme.GetFont(ThemeFont.CardTitle, this),
            new Rectangle(pad, topPad, textWidth, this.Px(26)),
            Theme.TextPrimary);

        TextDraw.Draw(
            g,
            $"Company ID #{_companyId} • Safe MasterCRM Details",
            Theme.GetFont(ThemeFont.Small, this),
            new Rectangle(pad, topPad + this.Px(28), textWidth, this.Px(20)),
            Theme.TextSecondary);
    }

    private void LayoutDialog()
    {
        if (IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        int pad = this.Px(20);
        int gap = this.Px(12);
        int contentWidth = Math.Max(this.Px(320), ClientSize.Width - pad * 2);

        int y = pad;
        _headerCard.Bounds = new Rectangle(pad, y, contentWidth, this.Px(74));
        y = _headerCard.Bottom + gap;

        if (_readinessBanner.Visible)
        {
            int bannerH = GridStyler.MeasureWrappedHeight(this, _lblReadinessBanner.Text, _lblReadinessBanner.Font, Math.Max(this.Px(160), contentWidth - this.Px(24)), 38, 12);
            _readinessBanner.Bounds = new Rectangle(pad, y, contentWidth, bannerH);
            y = _readinessBanner.Bottom + gap;
        }

        if (_feedbackBanner.Visible)
        {
            int retryW = _btnRetry.Visible ? GridStyler.MeasureButtonWidth(this, _btnRetry, 84) + this.Px(12) : 0;
            int bannerH = GridStyler.MeasureWrappedHeight(this, _lblFeedback.Text, _lblFeedback.Font, Math.Max(this.Px(160), contentWidth - this.Px(24) - retryW), 44, 12);
            _feedbackBanner.Bounds = new Rectangle(pad, y, contentWidth, bannerH);
            y = _feedbackBanner.Bottom + gap;
        }

        int footerH = GridStyler.LayoutDialogFooter(
            this,
            [],
            [_btnRefresh, _btnClose],
            pad,
            ClientSize.Height - pad,
            contentWidth,
            buttonLogicalHeight: 36,
            buttonGapLogical: 10,
            minLogicalWidth: 96);
        int footerTop = ClientSize.Height - pad - footerH;

        int scrollHeight = Math.Max(this.Px(180), footerTop - gap - y);
        _scrollHost.Bounds = new Rectangle(pad, y, contentWidth, scrollHeight);

        int cardW = Math.Max(this.Px(300), _scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - this.Px(4));
        int summaryH = GridStyler.LayoutKeyValueRows(this, _rows, cardW, keyColLogicalWidth: 210, rowGapLogical: 6);
        _summaryCard.Bounds = new Rectangle(0, 0, cardW, summaryH);

        int dbCardH = this.Px(280);
        _databasesCard.Bounds = new Rectangle(0, _summaryCard.Bottom + gap, cardW, dbCardH);
        LayoutDbActionBar();

        int auditCardH = this.Px(250);
        _auditCard.Bounds = new Rectangle(0, _databasesCard.Bottom + gap, cardW, auditCardH);
        _scrollHost.AutoScrollMinSize = new Size(0, _auditCard.Bottom + this.Px(8));
    }

    private static string FormatLocalTimestamp(DateTime utcValue)
    {
        if (utcValue == default)
        {
            return "—";
        }

        DateTime utc = utcValue.Kind == DateTimeKind.Utc
            ? utcValue
            : DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _dialogCts.Cancel();
        _dialogCts.Dispose();
        base.OnFormClosed(e);
    }
}
