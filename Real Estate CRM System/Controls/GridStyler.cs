using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Column sizing descriptor (logical px at 96 DPI) for responsive DataGridView layouts.</summary>
internal readonly record struct GridColumnSpec(string Name, int LogicalMinWidth, float FillWeight);

/// <summary>
/// Applies the Corporate Navy, Slate &amp; Royal Blue styling, spacing, hover feedback,
/// badge painting, tooltips, and responsive column sizing to WinForms DataGridViews.
/// </summary>
internal static class GridStyler
{
    public const int ToolbarGap = 10;
    public const int ToolbarRowGap = 8;
    public const int SectionGap = 12;
    public const int ControlHeight = 32;
    public const int ToolbarButtonHeight = 34;
    public const int ActionButtonHeight = 32;
    public const int ActionStripPadX = 12;
    public const int ActionStripPadY = 10;
    public const int ActionButtonGap = 8;
    public const int FooterHeight = 32;
    public const int PaginationHeight = 42;
    public const int HeaderHeight = 44;
    public const int RowHeight = 48;

    private static readonly PropertyInfo? DoubleBufferedProperty =
        typeof(DataGridView).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly ConditionalWeakTable<DataGridView, GridBehaviorState> States = new();
    private static readonly ConditionalWeakTable<ComboBox, ComboBoxDropDownState> ComboStates = new();

    public static void Apply(DataGridView grid, Control owner)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(owner);

        var state = States.GetOrCreateValue(grid);
        state.Owner = owner;

        int dpi = owner.DeviceDpi > 0 ? owner.DeviceDpi : 96;
        int headerHeight = owner.Px(HeaderHeight);
        int rowHeight = owner.Px(RowHeight);

        if (!state.StyleApplied || state.LastAppliedDpi != dpi)
        {
            DoubleBufferedProperty?.SetValue(grid, true, null);

            grid.BackgroundColor = Theme.White;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Theme.GridLine;
            grid.EnableHeadersVisualStyles = false;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToResizeColumns = true;
            grid.MultiSelect = false;
            grid.ReadOnly = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoGenerateColumns = false;
            grid.ScrollBars = ScrollBars.Both;
            grid.ShowCellToolTips = true;

            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.GridHeaderBg,
                ForeColor = Theme.TextSecondary,
                SelectionBackColor = Theme.GridHeaderBg,
                SelectionForeColor = Theme.TextSecondary,
                Font = Theme.GetFont(ThemeFont.SmallSemibold, owner),
                Padding = new Padding(owner.Px(10), owner.Px(4), owner.Px(10), owner.Px(4)),
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                WrapMode = DataGridViewTriState.False,
            };

            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.White,
                ForeColor = Theme.TextPrimary,
                SelectionBackColor = Theme.SkyTint,
                SelectionForeColor = Theme.TextPrimary,
                Font = Theme.GetFont(ThemeFont.Body, owner),
                Padding = new Padding(owner.Px(10), owner.Px(6), owner.Px(10), owner.Px(6)),
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                WrapMode = DataGridViewTriState.True,
            };

            grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Theme.RowAlt,
                ForeColor = Theme.TextPrimary,
                SelectionBackColor = Theme.SkyTint,
                SelectionForeColor = Theme.TextPrimary,
            };

            state.StyleApplied = true;
            state.LastAppliedDpi = dpi;
        }

        if (grid.ColumnHeadersHeight != headerHeight)
        {
            grid.ColumnHeadersHeight = headerHeight;
        }

        if (grid.RowTemplate.MinimumHeight != rowHeight)
        {
            grid.RowTemplate.MinimumHeight = rowHeight;
        }

        if (grid.RowTemplate.Height < rowHeight)
        {
            grid.RowTemplate.Height = rowHeight;
        }

        for (int i = 0; i < grid.Rows.Count; i++)
        {
            var row = grid.Rows[i];
            if (row.MinimumHeight != rowHeight)
            {
                row.MinimumHeight = rowHeight;
            }
        }

        if (!state.HandlersAttached)
        {
            AttachHandlers(grid, state);
            state.HandlersAttached = true;
        }
    }

    public static void AlignLeft(DataGridViewColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
    }

    public static void AlignRight(DataGridViewColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
    }

    public static void ApplyColumnAlignment(DataGridViewColumn column, RealEstate.desktop.Styling.UiValueKind kind)
    {
        if (RealEstate.desktop.Styling.UiAlignmentRules.IsRightAligned(kind))
        {
            AlignRight(column);
        }
        else
        {
            AlignLeft(column);
        }
    }

    public static void EnableScrollForwarding(DataGridView grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var state = States.GetOrCreateValue(grid);
        state.ScrollForwardingEnabled = true;
    }

    public static void ApplyResponsiveColumns(DataGridView grid, Control owner, IReadOnlyList<GridColumnSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(specs);

        var state = States.GetOrCreateValue(grid);
        state.Owner = owner;
        state.ColumnSpecs = specs;

        if (state.IsApplyingColumns || grid.Columns.Count == 0)
        {
            return;
        }

        int vScrollWidth = 0;
        foreach (Control child in grid.Controls)
        {
            if (child is VScrollBar { Visible: true } vScroll)
            {
                vScrollWidth = vScroll.Width;
                break;
            }
        }

        int availableWidth = grid.ClientSize.Width - vScrollWidth - 2;
        if (availableWidth <= 0)
        {
            return;
        }

        var visibleCols = new List<(DataGridViewColumn Column, int MinWidth, float FillWeight)>(specs.Count);
        int totalMinWidth = 0;
        var headerFont = grid.ColumnHeadersDefaultCellStyle?.Font ?? Theme.GetFont(ThemeFont.SmallSemibold, owner);

        for (int i = 0; i < specs.Count; i++)
        {
            var spec = specs[i];
            var col = grid.Columns[spec.Name];
            if (col is null || !col.Visible)
            {
                continue;
            }

            int sortGlyphPad = col.SortMode == DataGridViewColumnSortMode.NotSortable ? 0 : owner.Px(18);
            int headerMinWidth = string.IsNullOrWhiteSpace(col.HeaderText)
                ? 0
                : TextDraw.Measure(col.HeaderText, headerFont).Width + owner.Px(22) + sortGlyphPad;

            int minWidth = Math.Max(Math.Max(owner.Px(spec.LogicalMinWidth), headerMinWidth), 24);
            visibleCols.Add((col, minWidth, Math.Max(1f, spec.FillWeight)));
            totalMinWidth += minWidth;
        }

        if (visibleCols.Count == 0)
        {
            return;
        }

        bool useFill = availableWidth >= totalMinWidth;
        var targetMode = useFill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None;

        bool needsAnyChange = grid.AutoSizeColumnsMode != DataGridViewAutoSizeColumnsMode.None;
        if (!needsAnyChange)
        {
            for (int i = 0; i < visibleCols.Count; i++)
            {
                var (col, minWidth, fillWeight) = visibleCols[i];
                if (col.AutoSizeMode != targetMode ||
                    col.MinimumWidth != minWidth ||
                    (useFill ? Math.Abs(col.FillWeight - fillWeight) > 0.01f : col.Width != minWidth))
                {
                    needsAnyChange = true;
                    break;
                }
            }
        }

        if (!needsAnyChange)
        {
            return;
        }

        state.IsApplyingColumns = true;
        try
        {
            if (grid.AutoSizeColumnsMode != DataGridViewAutoSizeColumnsMode.None)
            {
                grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            }

            for (int i = 0; i < visibleCols.Count; i++)
            {
                var (col, minWidth, fillWeight) = visibleCols[i];

                if (useFill)
                {
                    if (col.MinimumWidth != minWidth)
                    {
                        col.MinimumWidth = minWidth;
                    }

                    if (Math.Abs(col.FillWeight - fillWeight) > 0.01f)
                    {
                        col.FillWeight = fillWeight;
                    }

                    if (col.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
                    {
                        col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                    }
                }
                else
                {
                    if (col.AutoSizeMode != DataGridViewAutoSizeColumnMode.None)
                    {
                        col.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                    }

                    if (col.MinimumWidth != minWidth)
                    {
                        col.MinimumWidth = minWidth;
                    }

                    if (col.Width != minWidth)
                    {
                        col.Width = minWidth;
                    }
                }
            }
        }
        catch (InvalidOperationException)
        {
            ScheduleResponsiveColumns(grid, state);
        }
        finally
        {
            state.IsApplyingColumns = false;
        }
    }

    private static void ScheduleResponsiveColumns(DataGridView grid, GridBehaviorState state)
    {
        if (grid.IsDisposed || state.PendingColumnSync || state.ColumnSpecs is null || state.Owner is null)
        {
            return;
        }

        if (!grid.IsHandleCreated)
        {
            return;
        }

        state.PendingColumnSync = true;
        grid.BeginInvoke(() =>
        {
            state.PendingColumnSync = false;
            if (!grid.IsDisposed && state.ColumnSpecs is not null && state.Owner is not null)
            {
                ApplyResponsiveColumns(grid, state.Owner, state.ColumnSpecs);
            }
        });
    }

    public static void PaintBadgeCell(DataGridView grid, Control owner, DataGridViewCellPaintingEventArgs e, string? label)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics is null)
        {
            return;
        }

        if (LoyaltyTierEmblem.TryParseTier(label, out _))
        {
            PaintLoyaltyTierCell(grid, owner, e, label);
            return;
        }

        e.Paint(
            e.CellBounds,
            DataGridViewPaintParts.Background |
            DataGridViewPaintParts.SelectionBackground |
            DataGridViewPaintParts.Border);

        var state = e.Graphics.Save();
        e.Graphics.SetClip(e.CellBounds, CombineMode.Intersect);
        GraphicsQuality.Apply(e.Graphics);

        int padX = owner.Px(10);
        int maxWidth = Math.Max(owner.Px(28), e.CellBounds.Width - padX * 2);
        string text = string.IsNullOrWhiteSpace(label) ? "—" : label;

        Badge.Draw(
            e.Graphics,
            owner,
            text,
            e.CellBounds.X + padX,
            e.CellBounds.Y + e.CellBounds.Height / 2,
            alignRight: false,
            maxWidth: maxWidth);

        e.Graphics.Restore(state);
        e.Handled = true;
    }

    public static void PaintLoyaltyTierCell(DataGridView grid, Control owner, DataGridViewCellPaintingEventArgs e, string? tierLabel)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics is null)
        {
            return;
        }

        e.Paint(
            e.CellBounds,
            DataGridViewPaintParts.Background |
            DataGridViewPaintParts.SelectionBackground |
            DataGridViewPaintParts.Border);

        var state = e.Graphics.Save();
        e.Graphics.SetClip(e.CellBounds, CombineMode.Intersect);
        GraphicsQuality.Apply(e.Graphics);

        int padX = owner.Px(8);
        int maxWidth = Math.Max(owner.Px(32), e.CellBounds.Width - padX * 2);
        int centerY = e.CellBounds.Y + e.CellBounds.Height / 2;

        if (LoyaltyTierEmblem.TryParseTier(tierLabel, out var tier))
        {
            LoyaltyTierEmblem.Draw(
                e.Graphics,
                owner,
                tier,
                e.CellBounds.X + padX,
                centerY,
                LoyaltyEmblemSize.Compact,
                alignRight: false,
                maxWidth: maxWidth);
        }
        else
        {
            string fallback = string.IsNullOrWhiteSpace(tierLabel) ? "—" : tierLabel;
            Badge.Draw(
                e.Graphics,
                owner,
                fallback,
                e.CellBounds.X + padX,
                centerY,
                alignRight: false,
                maxWidth: maxWidth);
        }

        e.Graphics.Restore(state);
        e.Handled = true;
    }

    public static void PaintActionStrip(Graphics g, Control panel)
    {
        g.Clear(panel.Parent?.BackColor ?? Theme.White);
        if (panel.Width <= 2 || panel.Height <= 2)
        {
            return;
        }

        GraphicsQuality.Apply(g);
        float radius = panel.PxF(Theme.Radius.Control);
        var bounds = new RectangleF(0.5f, 0.5f, panel.Width - 1.5f, panel.Height - 1.5f);
        using var path = Shapes.RoundedRect(bounds, radius);
        using (var fill = new SolidBrush(Theme.SurfaceSubtle))
        {
            g.FillPath(fill, path);
        }

        using var border = new Pen(Theme.Divider, 1f);
        g.DrawPath(border, path);
    }

    public static void PaintTopDivider(Graphics g, Control panel)
    {
        if (panel.Width <= 0)
        {
            return;
        }

        using var pen = new Pen(Theme.Divider, 1f);
        g.DrawLine(pen, 0, 0, panel.Width, 0);
    }

    public static int MeasureButtonWidth(Control owner, Control button, int minLogicalWidth = 78)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(button);

        var font = Theme.GetFont(ThemeFont.BodySemibold, owner);
        int textWidth = TextDraw.Measure(button.Text, font).Width;
        bool hasGlyph = button is SecondaryButton { Glyph.Length: > 0 } ||
                        button is PrimaryButton { Glyph.Length: > 0 };
        int glyphWidth = hasGlyph ? owner.Px(22) : 0;
        return Math.Max(owner.Px(minLogicalWidth), textWidth + glyphWidth + owner.Px(28));
    }

    public static int LayoutActionStrip(
        Control owner,
        BufferedPanel panel,
        Label hintLabel,
        IReadOnlyList<Control> buttons,
        int left,
        int top,
        int width,
        int minInlineHintLogicalWidth = 180,
        int detailsLogicalMinWidth = 106,
        int defaultButtonLogicalMinWidth = 78,
        Control? primaryAddButton = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(hintLabel);
        ArgumentNullException.ThrowIfNull(buttons);

        int padX = owner.Px(ActionStripPadX);
        int padY = owner.Px(ActionStripPadY);
        int btnH = owner.Px(ActionButtonHeight);
        int gap = owner.Px(ActionButtonGap);

        hintLabel.AutoEllipsis = true;

        var widths = new int[buttons.Count];
        int totalBtnW = 0;
        for (int i = 0; i < buttons.Count; i++)
        {
            var btn = buttons[i];
            int minW = btn == primaryAddButton
                ? 132
                : string.Equals(btn.Text, "View Details", StringComparison.Ordinal)
                    ? detailsLogicalMinWidth
                    : defaultButtonLogicalMinWidth;
            int w = MeasureButtonWidth(owner, btn, minW);
            widths[i] = w;
            totalBtnW += w + (i > 0 ? gap : 0);
        }

        int innerW = Math.Max(owner.Px(240), width - padX * 2);
        var hintFont = hintLabel.Font ?? Theme.GetFont(ThemeFont.Small, owner);
        int measuredHintW = string.IsNullOrWhiteSpace(hintLabel.Text)
            ? 0
            : TextDraw.Measure(hintLabel.Text, hintFont).Width + owner.Px(12);
        int neededInlineHintW = Math.Max(owner.Px(minInlineHintLogicalWidth), measuredHintW);

        int panelH;
        if (innerW - totalBtnW - gap >= neededInlineHintW)
        {
            panelH = btnH + padY * 2;
            int cursorX = width - padX;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                int w = widths[i];
                buttons[i].Bounds = new Rectangle(cursorX - w, padY, w, btnH);
                cursorX -= w + gap;
            }

            hintLabel.Bounds = new Rectangle(padX, padY, Math.Max(owner.Px(minInlineHintLogicalWidth), cursorX - padX - gap), btnH);
        }
        else
        {
            int hintH = Forms.LeadDialogHelper.MeasureHeight(owner, hintLabel.Text, hintFont, innerW, owner.Px(20), verticalPadding: 2);
            hintLabel.Bounds = new Rectangle(padX, padY, innerW, hintH);

            int curX = padX;
            int curY = padY + hintH + owner.Px(8);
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

    public static void ConfigureAutoDropDownWidth(ComboBox? combo, Control owner, int maxLogicalWidth = 460)
    {
        if (combo is null || owner is null)
        {
            return;
        }

        var state = ComboStates.GetOrCreateValue(combo);
        state.Owner = owner;
        state.MaxLogicalWidth = Math.Max(180, maxLogicalWidth);

        if (state.Attached)
        {
            return;
        }

        state.Attached = true;
        combo.DropDown += (_, _) =>
        {
            if (combo.IsDisposed || state.Owner.IsDisposed)
            {
                return;
            }

            var font = combo.Font ?? Theme.GetFont(ThemeFont.Body, state.Owner);
            int widest = combo.Width;
            int extra = SystemInformation.VerticalScrollBarWidth + state.Owner.Px(18);
            foreach (object? item in combo.Items)
            {
                string? text = combo.GetItemText(item);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    int w = TextDraw.Measure(text, font).Width + extra;
                    if (w > widest)
                    {
                        widest = w;
                    }
                }
            }

            int maxPx = state.Owner.Px(state.MaxLogicalWidth);
            int target = Math.Max(combo.Width, Math.Min(widest, Math.Max(combo.Width, maxPx)));
            if (combo.DropDownWidth != target)
            {
                combo.DropDownWidth = target;
            }
        };
    }

    public static int MeasureWrappedHeight(
        Control owner,
        string? text,
        Font font,
        int width,
        int minHeight,
        int verticalPaddingLogical = 6)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(font);

        if (string.IsNullOrWhiteSpace(text) || width <= 0)
        {
            return minHeight;
        }

        var measured = TextDraw.MeasureWrapped(text, font, Math.Max(owner.Px(40), width));
        return Math.Max(minHeight, measured.Height + owner.Px(verticalPaddingLogical));
    }

    public static int LayoutKeyValueRows(
        Control owner,
        IReadOnlyList<(Label KeyLabel, Label ValueLabel)> rows,
        int cardWidth,
        int insetLogical = Theme.Metrics.CardInset,
        int headerLogical = Theme.Metrics.CardHeader,
        int bottomPadLogical = Theme.Metrics.CardBottomInset,
        int keyColLogicalWidth = 165,
        int rowGapLogical = 8)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(rows);

        int inset = owner.Px(insetLogical);
        int y = owner.Px(headerLogical);
        int bottomPad = owner.Px(bottomPadLogical);
        int innerW = Math.Max(owner.Px(200), cardWidth - inset * 2);

        int colGap = owner.Px(14);
        int maxKeyW = Math.Max(owner.Px(90), innerW / 2 - colGap);
        int keyColW = Math.Min(owner.Px(keyColLogicalWidth), maxKeyW);
        int valColW = Math.Max(owner.Px(110), innerW - keyColW - colGap);

        var keyFont = Theme.GetFont(ThemeFont.SmallSemibold, owner);
        var valFont = Theme.GetFont(ThemeFont.Body, owner);
        int rowGap = owner.Px(rowGapLogical);
        int minRowH = owner.Px(22);

        foreach (var (keyLabel, valueLabel) in rows)
        {
            keyLabel.Font = keyFont;
            keyLabel.UseMnemonic = false;
            valueLabel.Font = valFont;
            valueLabel.UseMnemonic = false;

            int keyH = MeasureWrappedHeight(owner, keyLabel.Text, keyFont, keyColW, minRowH, verticalPaddingLogical: 4);
            int valH = MeasureWrappedHeight(owner, valueLabel.Text, valFont, valColW, minRowH, verticalPaddingLogical: 4);
            int rowH = Math.Max(keyH, valH);

            keyLabel.Bounds = new Rectangle(inset, y, keyColW, rowH);
            valueLabel.Bounds = new Rectangle(inset + keyColW + colGap, y, valColW, rowH);
            y += rowH + rowGap;
        }

        return rows.Count > 0 ? y - rowGap + bottomPad : y + bottomPad;
    }

    public static int LayoutDialogFooter(
        Control owner,
        IReadOnlyList<Control> leftButtons,
        IReadOnlyList<Control> rightButtons,
        int left,
        int clientBottomY,
        int width,
        int buttonLogicalHeight = 38,
        int buttonGapLogical = 8,
        int rowGapLogical = 8,
        int minLogicalWidth = 86)
    {
        ArgumentNullException.ThrowIfNull(owner);

        int btnH = owner.Px(buttonLogicalHeight);
        int gap = owner.Px(buttonGapLogical);
        int rowGap = owner.Px(rowGapLogical);

        var leftList = leftButtons.Where(b => b.Visible).ToList();
        var rightList = rightButtons.Where(b => b.Visible).ToList();

        int[] leftWidths = leftList.Select(b => MeasureButtonWidth(owner, b, minLogicalWidth)).ToArray();
        int[] rightWidths = rightList.Select(b => MeasureButtonWidth(owner, b, minLogicalWidth)).ToArray();

        int totalLeftW = leftWidths.Sum() + Math.Max(0, leftWidths.Length - 1) * gap;
        int totalRightW = rightWidths.Sum() + Math.Max(0, rightWidths.Length - 1) * gap;
        int separator = (leftList.Count > 0 && rightList.Count > 0) ? gap : 0;

        if (totalLeftW + separator + totalRightW <= width)
        {
            int y = clientBottomY - btnH;
            int x = left;
            for (int i = 0; i < leftList.Count; i++)
            {
                leftList[i].Bounds = new Rectangle(x, y, leftWidths[i], btnH);
                x += leftWidths[i] + gap;
            }

            int rx = left + width;
            for (int i = rightList.Count - 1; i >= 0; i--)
            {
                rx -= rightWidths[i];
                rightList[i].Bounds = new Rectangle(rx, y, rightWidths[i], btnH);
                rx -= gap;
            }

            return btnH;
        }

        // Two clean rows when narrow or scaled at high DPI: secondary/left row above primary/right row.
        int bottomRowY = clientBottomY - btnH;
        int rxWrapped = left + width;
        int rightRowBottom = bottomRowY;
        for (int i = rightList.Count - 1; i >= 0; i--)
        {
            if (rxWrapped < left + width && rxWrapped - rightWidths[i] < left)
            {
                bottomRowY -= btnH + rowGap;
                rxWrapped = left + width;
            }

            rxWrapped -= rightWidths[i];
            rightList[i].Bounds = new Rectangle(rxWrapped, bottomRowY, rightWidths[i], btnH);
            rxWrapped -= gap;
        }

        int topRowY = leftList.Count > 0 ? bottomRowY - rowGap - btnH : bottomRowY;
        if (leftList.Count > 0)
        {
            int x = left;
            for (int i = 0; i < leftList.Count; i++)
            {
                if (x > left && x + leftWidths[i] > left + width)
                {
                    x = left;
                    topRowY += btnH + rowGap;
                }

                leftList[i].Bounds = new Rectangle(x, topRowY, leftWidths[i], btnH);
                x += leftWidths[i] + gap;
            }
        }

        return (rightRowBottom + btnH) - topRowY;
    }

    private static void AttachHandlers(DataGridView grid, GridBehaviorState state)
    {
        grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex == -1 && e.ColumnIndex >= 0 && e.Graphics is not null)
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.All);
                using var pen = new Pen(Theme.Border, 1f);
                e.Graphics.DrawLine(
                    pen,
                    e.CellBounds.Left,
                    e.CellBounds.Bottom - 1,
                    e.CellBounds.Right,
                    e.CellBounds.Bottom - 1);
                e.Handled = true;
            }
        };

        grid.CellMouseEnter += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < grid.Rows.Count)
            {
                SetHoveredRow(grid, state, e.RowIndex);
            }
            else
            {
                ClearHover(grid, state);
            }
        };

        grid.CellMouseLeave += (_, e) =>
        {
            if (e.RowIndex < 0)
            {
                ClearHover(grid, state);
            }
        };

        grid.MouseLeave += (_, _) => ClearHover(grid, state);

        grid.RowsRemoved += (_, _) =>
        {
            if (grid.Rows.Count == 0)
            {
                state.HoveredRowIndex = -1;
            }
            else
            {
                ClearHover(grid, state);
            }
        };

        grid.Sorted += (_, _) => ClearHover(grid, state);

        grid.CellToolTipTextNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count ||
                e.ColumnIndex < 0 || e.ColumnIndex >= grid.Columns.Count ||
                !string.IsNullOrEmpty(e.ToolTipText))
            {
                return;
            }

            string? text = grid.Rows[e.RowIndex].Cells[e.ColumnIndex].FormattedValue?.ToString();
            if (string.IsNullOrWhiteSpace(text) || text == "—")
            {
                return;
            }

            var owner = state.Owner ?? grid;
            var col = grid.Columns[e.ColumnIndex];
            int availTextWidth = Math.Max(0, col.Width - owner.Px(20));
            var font = grid.DefaultCellStyle.Font ?? Theme.GetFont(ThemeFont.Body, owner);
            var measured = TextRenderer.MeasureText(
                text,
                font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            if (text.IndexOfAny(['\r', '\n']) >= 0 || measured.Width > availTextWidth)
            {
                e.ToolTipText = text;
            }
        };

        grid.SizeChanged += (_, _) => ScheduleResponsiveColumns(grid, state);

        foreach (Control child in grid.Controls)
        {
            if (child is VScrollBar vScroll)
            {
                vScroll.VisibleChanged += (_, _) => ScheduleResponsiveColumns(grid, state);
                break;
            }
        }

        grid.MouseWheel += (_, e) =>
        {
            if (!state.ScrollForwardingEnabled || e.Delta == 0)
            {
                return;
            }

            bool canGridScroll = e.Delta > 0
                ? grid.FirstDisplayedScrollingRowIndex > 0
                : grid.RowCount > 0 &&
                  grid.FirstDisplayedScrollingRowIndex + grid.DisplayedRowCount(false) < grid.RowCount;

            if (canGridScroll)
            {
                return;
            }

            Control? parent = grid.Parent;
            while (parent is not null)
            {
                if (parent is IScrollHost host)
                {
                    host.ScrollByWheel(e.Delta);
                    if (e is HandledMouseEventArgs handled)
                    {
                        handled.Handled = true;
                    }
                    break;
                }

                parent = parent.Parent;
            }
        };
    }

    private static void SetHoveredRow(DataGridView grid, GridBehaviorState state, int rowIndex)
    {
        if (state.HoveredRowIndex == rowIndex)
        {
            return;
        }

        ClearHover(grid, state);
        if (rowIndex >= 0 && rowIndex < grid.Rows.Count)
        {
            grid.Rows[rowIndex].DefaultCellStyle.BackColor = Theme.RowHover;
            state.HoveredRowIndex = rowIndex;
        }
    }

    private static void ClearHover(DataGridView grid, GridBehaviorState state)
    {
        int prev = state.HoveredRowIndex;
        state.HoveredRowIndex = -1;
        if (prev >= 0 && prev < grid.Rows.Count)
        {
            grid.Rows[prev].DefaultCellStyle.BackColor = Color.Empty;
        }
    }

    private sealed class ComboBoxDropDownState
    {
        public Control Owner { get; set; } = null!;
        public int MaxLogicalWidth { get; set; } = 460;
        public bool Attached { get; set; }
    }

    private sealed class GridBehaviorState
    {
        public Control? Owner { get; set; }
        public bool StyleApplied { get; set; }
        public int LastAppliedDpi { get; set; }
        public int HoveredRowIndex { get; set; } = -1;
        public IReadOnlyList<GridColumnSpec>? ColumnSpecs { get; set; }
        public bool IsApplyingColumns { get; set; }
        public bool PendingColumnSync { get; set; }
        public bool ScrollForwardingEnabled { get; set; }
        public bool HandlersAttached { get; set; }
    }
}
