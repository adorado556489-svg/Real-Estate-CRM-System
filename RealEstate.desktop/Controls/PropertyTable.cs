using RealEstate.desktop.Common;
using RealEstate.desktop.Models;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>
/// Recent-properties table. Sizes to its rows (no scrollbars), with thumbnail placeholders,
/// agent avatars, status badges, a right-aligned price column and a "More actions" column.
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
    private const int CompactWidth = 820;

    /// <summary>Narrowest width at which all columns fit without truncating prices or badges.</summary>
    public const int MinimumComfortableWidth = 700;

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
    }

    private void EnsureColumns()
    {
        if (Columns.Count > 0)
        {
            return;
        }

        AddColumn(PropertyColumn, "Property", 38);
        AddColumn(TypeColumn, "Type", 16);

        var price = AddColumn(PriceColumn, "Price", 18);
        price.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        price.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;

        AddColumn(AgentColumn, "Agent", 20);
        AddColumn(StatusColumn, "Status", 18);

        var actions = AddColumn(ActionsColumn, "Actions", 1);
        actions.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        actions.Width = this.Px(48);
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
            actions.Width = this.Px(48);
        }

        UpdateMinimumWidths();
        UpdateCompactMode();
    }

    /// <summary>Prices and status badges must never truncate: size their columns to the widest value.</summary>
    private void UpdateMinimumWidths()
    {
        if (Columns.Count == 0)
        {
            return;
        }

        int padding = this.Px(24) + this.Px(4);
        var tableFont = Theme.GetFont(ThemeFont.Table, this);
        var badgeFont = Theme.GetFont(ThemeFont.SmallSemibold, this);
        int priceWidth = this.Px(90);
        int statusWidth = this.Px(90);

        foreach (DataGridViewRow row in Rows)
        {
            if (row.Tag is not PropertySummary property)
            {
                continue;
            }

            priceWidth = Math.Max(priceWidth, TextDraw.Measure(Formatters.Currency(property.Price), tableFont).Width);
            int badgeWidth = this.Px(8 + 6 + 6 + 10) + TextDraw.Measure(property.Status, badgeFont).Width;
            statusWidth = Math.Max(statusWidth, badgeWidth);
        }

        SetMinimumWidth(PropertyColumn, this.Px(220));
        SetMinimumWidth(TypeColumn, this.Px(100));
        SetMinimumWidth(PriceColumn, priceWidth + padding);
        SetMinimumWidth(AgentColumn, this.Px(140));
        SetMinimumWidth(StatusColumn, statusWidth + padding);
    }

    private void SetMinimumWidth(string name, int width)
    {
        if (FindColumn(name) is { } column)
        {
            column.MinimumWidth = Math.Max(2, width);
        }
    }

    private DataGridViewColumn? FindColumn(string name) => Columns.Contains(name) ? Columns[name] : null;

    /// <summary>Hides the Type column on narrow widths; the type then appears under the property name.</summary>
    private void UpdateCompactMode()
    {
        if (FindColumn(TypeColumn) is { } type)
        {
            bool showType = Width >= this.Px(CompactWidth);
            if (type.Visible != showType)
            {
                type.Visible = showType;
            }
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateCompactMode();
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
            if (parent is ScrollableControl { AutoScroll: true } scrollable)
            {
                var position = scrollable.AutoScrollPosition;
                scrollable.AutoScrollPosition = new Point(-position.X, -position.Y - e.Delta);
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

        string column = Columns[e.ColumnIndex].Name;

        if (e.RowIndex == -1)
        {
            if (column == ActionsColumn)
            {
                e.PaintBackground(e.CellBounds, false);
                e.Handled = true;
            }

            return;
        }

        if (e.RowIndex < 0 || e.RowIndex >= Rows.Count)
        {
            return;
        }

        var row = Rows[e.RowIndex];
        var g = e.Graphics;
        var cell = e.CellBounds;
        int padLeft = e.CellStyle?.Padding.Left ?? 0;
        int padRight = e.CellStyle?.Padding.Right ?? 0;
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

                var thumb = new Rectangle(cell.X + padLeft, centerY - this.Px(18), this.Px(48), this.Px(36));
                Shapes.FillRounded(g, thumb, this.PxF(Theme.Radius.Control), Theme.Beige);
                TextDraw.Draw(g, Glyphs.Properties, Theme.GetFont(ThemeFont.IconSmall, this), thumb, Theme.Taupe, TextDraw.CenterMiddle);

                int textLeft = thumb.Right + this.Px(12);
                int textWidth = Math.Max(0, cell.Right - padRight - textLeft);
                string secondary = FindColumn(TypeColumn)?.Visible == true
                    ? $"{property.Code}  ·  {property.Location}"
                    : $"{property.Type}  ·  {property.Location}";

                TextDraw.Draw(g, property.Name, Theme.GetFont(ThemeFont.TableSemibold, this),
                    new Rectangle(textLeft, cell.Y + this.Px(8), textWidth, this.Px(21)), Theme.TextPrimary);
                TextDraw.Draw(g, secondary, Theme.GetFont(ThemeFont.Small, this),
                    new Rectangle(textLeft, cell.Y + this.Px(29), textWidth, this.Px(19)), Theme.TextSecondary);

                g.Restore(state);
                e.Handled = true;
                break;
            }

            case AgentColumn:
            {
                e.PaintBackground(cell, true);
                string agent = e.FormattedValue?.ToString() ?? string.Empty;
                int size = this.Px(24);
                var avatar = new Rectangle(cell.X + padLeft, centerY - size / 2, size, size);
                Avatar.Draw(g, avatar, Formatters.Initials(agent), Theme.GetFont(ThemeFont.Micro, this), Theme.AvatarBack, Theme.TextPrimary);

                int textLeft = avatar.Right + this.Px(8);
                TextDraw.Draw(g, agent, Theme.GetFont(ThemeFont.Table, this),
                    new Rectangle(textLeft, cell.Y, Math.Max(0, cell.Right - padRight - textLeft), cell.Height), Theme.TextPrimary);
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
                    Badge.Draw(g, this, status, cell.X + padLeft, centerY, alignRight: false);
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
