using System.ComponentModel;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Recent-properties table. Sizes to its rows (no scrollbars), with thumbnail placeholders,
/// agent avatars, status badges, a right-aligned price column and a "More actions" column.
/// Headers and cells share the same padding so headers line up with thumbnails, avatars and prices.
/// Columns are created when data is bound, so the Designer never serializes them.
/// </summary>
public sealed class PropertyTable : DataGridView
{
    private const string PropertyColumn = "Property";
    private const string TypeColumn = "Type";
    private const string PriceColumn = "Price";
    private const string AgentColumn = "Agent";
    private const string StatusColumn = "Status";
    private const string ActionsColumn = "Actions";
    private const string MoreActionsText = "More actions";
    private const int ActionsWidth = 48;

    private int _hoverRow = -1;

    public PropertyTable()
    {
        DoubleBuffered = true;

        BackgroundColor = Theme.White;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        GridColor = Theme.Divider;

        RowHeadersVisible = false;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToResizeColumns = false;
        AllowUserToOrderColumns = false;
        ReadOnly = true;
        MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        ScrollBars = ScrollBars.None;
        StandardTab = true;
        ShowCellToolTips = true;

        EnableHeadersVisualStyles = false;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        AccessibleName = "Recent properties";
        ApplyDpiStyles();
    }

    /// <summary>Header plus all rows; use as the control height so no scrollbar is needed.</summary>
    public int NaturalHeight =>
        ColumnHeadersHeight + Rows.GetRowsHeight(DataGridViewElementStates.Visible) + 1;

    /// <summary>Width (px) at which every column, including Type, fits without truncating its values.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RequiredWidth { get; private set; }

    public void SetProperties(IEnumerable<PropertySummary>? properties)
    {
        EnsureColumns();
        Rows.Clear();

        foreach (var property in properties ?? [])
        {
            int index = Rows.Add(property.Name, property.Type, Formatters.Currency(property.Price),
                property.Agent, property.Status, MoreActionsText);
            var row = Rows[index];
            row.Tag = property;
            row.Height = RowTemplate.Height;
            row.Cells[ActionsColumn].ToolTipText = MoreActionsText;
        }

        UpdateMinimumWidths();
        UpdateCompactMode();
        UpdateTooltips();
    }

    private void EnsureColumns()
    {
        if (Columns.Count > 0)
        {
            return;
        }

        // Proportional widths: Property 34%, Type 16%, Price 14%, Agent 18%, Status 14%, fixed action column.
        AddColumn(PropertyColumn, "Property", 34);
        AddColumn(TypeColumn, "Type", 16);
        var priceCol = AddColumn(PriceColumn, "Price", 14);
        GridStyler.AlignRight(priceCol);
        AddColumn(AgentColumn, "Agent", 18);
        AddColumn(StatusColumn, "Status", 14);

        var actions = AddColumn(ActionsColumn, "Actions", 4);
        actions.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        actions.Width = this.Px(ActionsWidth);
    }

    private DataGridViewTextBoxColumn AddColumn(string name, string header, float weight)
    {
        var column = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = Theme.Track(header.ToUpperInvariant()),
            FillWeight = weight,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            Resizable = DataGridViewTriState.False,
        };
        Columns.Add(column);
        return column;
    }

    private void ApplyDpiStyles()
    {
        var tableFont = Theme.GetFont(ThemeFont.Table, this);
        Font = tableFont;
        ColumnHeadersHeight = this.Px(40);
        RowTemplate.Height = this.Px(Theme.Metrics.TableRowHeight);

        var padding = new Padding(this.Px(12), 0, this.Px(12), 0);
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.White,
            ForeColor = Theme.TextSecondary,
            SelectionBackColor = Theme.White,
            SelectionForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, this),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = padding,
            WrapMode = DataGridViewTriState.False,
        };

        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.AccentSelection,
            SelectionForeColor = Theme.TextPrimary,
            Font = tableFont,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = padding,
            WrapMode = DataGridViewTriState.False,
        };

        foreach (DataGridViewRow row in Rows)
        {
            row.Height = RowTemplate.Height;
        }

        if (FindColumn(ActionsColumn) is { } actions)
        {
            actions.Width = this.Px(ActionsWidth);
        }

        UpdateMinimumWidths();
        UpdateCompactMode();
        UpdateTooltips();
    }

    private int CellPadding => this.Px(12) * 2;

    /// <summary>Type, price, agent and status columns never go below the width of their longest value.</summary>
    private void UpdateMinimumWidths()
    {
        if (Columns.Count == 0)
        {
            RequiredWidth = 0;
            return;
        }

        var tableFont = Theme.GetFont(ThemeFont.Table, this);
        var headerFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        int slack = this.Px(4);
        int HeaderW(string name) => FindColumn(name) is { } col
            ? TextDraw.Measure(col.HeaderText, headerFont).Width
            : 0;

        int propWidth = Math.Max(this.Px(160), HeaderW(PropertyColumn));
        int typeWidth = Math.Max(this.Px(60), HeaderW(TypeColumn));
        int priceWidth = Math.Max(this.Px(60), HeaderW(PriceColumn));
        int agentWidth = Math.Max(this.Px(60), HeaderW(AgentColumn));
        int statusWidth = Math.Max(this.Px(60), HeaderW(StatusColumn));

        foreach (DataGridViewRow row in Rows)
        {
            if (row.Tag is not PropertySummary property)
            {
                continue;
            }

            typeWidth = Math.Max(typeWidth, TextDraw.Measure(property.Type, tableFont).Width);
            priceWidth = Math.Max(priceWidth, TextDraw.Measure(Formatters.Currency(property.Price), tableFont).Width);
            agentWidth = Math.Max(agentWidth, TextDraw.Measure(property.Agent, tableFont).Width);
            statusWidth = Math.Max(statusWidth, Badge.MeasureWidth(this, property.Status));
        }

        int avatarSpace = this.Px(24 + 8);
        SetMinimumWidth(PropertyColumn, propWidth + CellPadding + slack);
        SetMinimumWidth(TypeColumn, typeWidth + CellPadding + slack);
        SetMinimumWidth(PriceColumn, priceWidth + CellPadding + slack);
        SetMinimumWidth(AgentColumn, Math.Max(avatarSpace + agentWidth, HeaderW(AgentColumn)) + CellPadding + slack);
        SetMinimumWidth(StatusColumn, statusWidth + CellPadding + slack);

        RequiredWidth = Columns.Cast<DataGridViewColumn>()
            .Sum(c => c.Name == ActionsColumn ? c.Width : c.MinimumWidth) + this.Px(2);
    }

    private int BadgeWidth(string status, Font badgeFont) =>
        this.Px(8 + 6 + 6 + 10) + TextDraw.Measure(status, badgeFont).Width;

    private void SetMinimumWidth(string name, int width)
    {
        if (FindColumn(name) is { } column)
        {
            column.MinimumWidth = Math.Max(2, width);
        }
    }

    private DataGridViewColumn? FindColumn(string name) => Columns.Contains(name) ? Columns[name] : null;

    private bool IsTypeVisible => FindColumn(TypeColumn)?.Visible == true;

    /// <summary>Hides Type only when the table is narrower than every column's minimum; the type then moves under the name.</summary>
    private void UpdateCompactMode()
    {
        if (FindColumn(TypeColumn) is { } type && RequiredWidth > 0)
        {
            bool showType = Width >= RequiredWidth;
            if (type.Visible != showType)
            {
                type.Visible = showType;
            }
        }
    }

    private string SecondaryLine(PropertySummary property) => IsTypeVisible
        ? $"{property.Code}  ·  {property.Location}"
        : $"{property.Type}  ·  {property.Location}";

    /// <summary>Tooltips are set only for cells whose text is actually truncated.</summary>
    private void UpdateTooltips()
    {
        if (Columns.Count == 0)
        {
            return;
        }

        var tableFont = Theme.GetFont(ThemeFont.Table, this);
        var nameFont = Theme.GetFont(ThemeFont.TableSemibold, this);
        var smallFont = Theme.GetFont(ThemeFont.Small, this);
        var badgeFont = Theme.GetFont(ThemeFont.SmallSemibold, this);

        int Available(string column, int reserved) =>
            FindColumn(column) is { Visible: true } c ? c.Width - CellPadding - reserved : int.MaxValue;

        foreach (DataGridViewRow row in Rows)
        {
            if (row.Tag is not PropertySummary property)
            {
                continue;
            }

            string secondary = SecondaryLine(property);
            int propertySpace = Available(PropertyColumn, this.Px(48 + 12));
            bool propertyTruncated = TextDraw.Measure(property.Name, nameFont).Width > propertySpace ||
                                     TextDraw.Measure(secondary, smallFont).Width > propertySpace;
            row.Cells[PropertyColumn].ToolTipText = propertyTruncated ? $"{property.Name}\n{secondary}" : string.Empty;

            row.Cells[TypeColumn].ToolTipText =
                TextDraw.Measure(property.Type, tableFont).Width > Available(TypeColumn, 0) ? property.Type : string.Empty;

            string price = Formatters.Currency(property.Price);
            row.Cells[PriceColumn].ToolTipText =
                TextDraw.Measure(price, tableFont).Width > Available(PriceColumn, 0) ? price : string.Empty;

            row.Cells[AgentColumn].ToolTipText =
                TextDraw.Measure(property.Agent, tableFont).Width > Available(AgentColumn, this.Px(32)) ? property.Agent : string.Empty;

            row.Cells[StatusColumn].ToolTipText =
                BadgeWidth(property.Status, badgeFont) > Available(StatusColumn, 0) ? property.Status : string.Empty;
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateCompactMode();
        UpdateTooltips();
    }

    protected override void OnColumnWidthChanged(DataGridViewColumnEventArgs e)
    {
        base.OnColumnWidthChanged(e);
        UpdateTooltips();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyDpiStyles();
        Invalidate();
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        if (CurrentCell is null && Rows.Count > 0)
        {
            CurrentCell = Rows[0].Cells[PropertyColumn];
        }

        Invalidate();
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Invalidate();
    }

    protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
    {
        base.OnCellMouseEnter(e);
        SetHoverRow(e.RowIndex);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHoverRow(-1);
    }

    private void SetHoverRow(int rowIndex)
    {
        if (rowIndex == _hoverRow)
        {
            return;
        }

        int previous = _hoverRow;
        _hoverRow = rowIndex;
        if (previous >= 0 && previous < Rows.Count)
        {
            InvalidateRow(previous);
        }

        if (_hoverRow >= 0 && _hoverRow < Rows.Count)
        {
            InvalidateRow(_hoverRow);
        }
    }

    /// <summary>Forwards the mouse wheel to the scrolling page because the table has no scrollbars.</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        for (Control? parent = Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IScrollHost host)
            {
                host.ScrollByWheel(e.Delta);
                if (e is HandledMouseEventArgs handled)
                {
                    handled.Handled = true;
                }

                return;
            }
        }

        base.OnMouseWheel(e);
    }

    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        base.OnCellFormatting(e);
        if (e.RowIndex < 0 || e.CellStyle is null)
        {
            return;
        }

        // Selection is only shown while the table has focus; hover gives a soft beige tint.
        Color rest = e.RowIndex == _hoverRow ? Theme.RowHover : Theme.White;
        e.CellStyle.BackColor = rest;
        e.CellStyle.SelectionBackColor = ContainsFocus ? Theme.AccentSelection : rest;
        e.CellStyle.SelectionForeColor = Theme.TextPrimary;
    }

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.Handled || e.Graphics is null || e.ColumnIndex < 0)
        {
            return;
        }

        var g = e.Graphics;
        var cell = e.CellBounds;
        int padLeft = e.CellStyle?.Padding.Left ?? 0;
        int padRight = e.CellStyle?.Padding.Right ?? 0;
        var content = new Rectangle(cell.X + padLeft, cell.Y, Math.Max(0, cell.Width - padLeft - padRight), cell.Height);
        string column = Columns[e.ColumnIndex].Name;

        if (e.RowIndex == -1)
        {
            // Headers are drawn with the same padding as the cells so their edges line up exactly.
            e.PaintBackground(cell, false);
            if (column != ActionsColumn)
            {
                TextDraw.Draw(g, Columns[e.ColumnIndex].HeaderText, Theme.GetFont(ThemeFont.SmallSemibold, this), content,
                    Theme.TextSecondary, column == PriceColumn ? TextDraw.RightMiddle : TextDraw.LeftMiddle);
            }

            e.Handled = true;
            return;
        }

        if (e.RowIndex < 0 || e.RowIndex >= Rows.Count)
        {
            return;
        }

        var row = Rows[e.RowIndex];
        int centerY = cell.Y + cell.Height / 2;

        switch (column)
        {
            case PropertyColumn when row.Tag is PropertySummary property:
            {
                e.PaintBackground(cell, true);
                var state = g.Save();
                GraphicsQuality.Apply(g);

                if (row.Selected && ContainsFocus)
                {
                    using var accent = new SolidBrush(Theme.Accent);
                    g.FillRectangle(accent, cell.X, cell.Y, this.Px(3), cell.Height - 1);
                }

                var thumb = new Rectangle(content.X, centerY - this.Px(18), this.Px(48), this.Px(36));
                Shapes.FillRounded(g, thumb, this.PxF(Theme.Radius.Control), Theme.Beige);
                TextDraw.Draw(g, Glyphs.Properties, Theme.GetFont(ThemeFont.IconSmall, this), thumb, Theme.Taupe, TextDraw.CenterMiddle);

                int textLeft = thumb.Right + this.Px(12);
                int textWidth = Math.Max(0, content.Right - textLeft);
                TextDraw.Draw(g, property.Name, Theme.GetFont(ThemeFont.TableSemibold, this),
                    new Rectangle(textLeft, cell.Y + this.Px(8), textWidth, this.Px(21)), Theme.TextPrimary);
                TextDraw.Draw(g, SecondaryLine(property), Theme.GetFont(ThemeFont.Small, this),
                    new Rectangle(textLeft, cell.Y + this.Px(29), textWidth, this.Px(19)), Theme.TextSecondary);

                g.Restore(state);
                e.Handled = true;
                break;
            }

            case TypeColumn:
            case PriceColumn:
            {
                e.PaintBackground(cell, true);
                TextDraw.Draw(g, e.FormattedValue?.ToString(), Theme.GetFont(ThemeFont.Table, this), content,
                    Theme.TextPrimary, column == PriceColumn ? TextDraw.RightMiddle : TextDraw.LeftMiddle);
                e.Handled = true;
                break;
            }

            case AgentColumn:
            {
                e.PaintBackground(cell, true);
                string agent = e.FormattedValue?.ToString() ?? string.Empty;
                int size = this.Px(24);
                var avatar = new Rectangle(content.X, centerY - size / 2, size, size);
                Avatar.Draw(g, avatar, Formatters.Initials(agent), Theme.GetFont(ThemeFont.Micro, this), Theme.AvatarBack, Theme.TextPrimary);

                int textLeft = avatar.Right + this.Px(8);
                TextDraw.Draw(g, agent, Theme.GetFont(ThemeFont.Table, this),
                    new Rectangle(textLeft, cell.Y, Math.Max(0, content.Right - textLeft), cell.Height), Theme.TextPrimary);
                e.Handled = true;
                break;
            }

            case StatusColumn:
            {
                e.PaintBackground(cell, true);
                string status = e.FormattedValue?.ToString() ?? string.Empty;
                if (status.Length > 0)
                {
                    var clip = g.Clip;
                    g.SetClip(cell);
                    Badge.Draw(g, this, status, content.X, centerY, alignRight: false, maxWidth: content.Width);
                    g.Clip = clip;
                }

                e.Handled = true;
                break;
            }

            case ActionsColumn:
            {
                e.PaintBackground(cell, true);
                TextDraw.Draw(g, Glyphs.More, Theme.GetFont(ThemeFont.Icon, this), cell,
                    e.RowIndex == _hoverRow ? Theme.TextPrimary : Theme.TextSecondary, TextDraw.CenterMiddle);
                e.Handled = true;
                break;
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ColumnHeadersVisible)
        {
            using var pen = new Pen(Theme.Border);
            int y = ColumnHeadersHeight - 1;
            e.Graphics.DrawLine(pen, 0, y, Width, y);
        }
    }
}
