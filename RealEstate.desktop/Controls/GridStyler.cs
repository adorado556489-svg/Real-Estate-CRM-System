using RealEstate.desktop.Styling;

namespace RealEstate.desktop.Controls;

/// <summary>Applies the Editorial Warm Beige &amp; Terracotta styling to WinForms DataGridViews.</summary>
internal static class GridStyler
{
    public static void Apply(DataGridView grid, Control owner)
    {
        grid.BackgroundColor = Theme.White;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = Theme.Divider;
        grid.EnableHeadersVisualStyles = false;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.MultiSelect = false;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoGenerateColumns = false;

        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = owner.Px(40);
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Ivory,
            ForeColor = Theme.TextSecondary,
            SelectionBackColor = Theme.Ivory,
            SelectionForeColor = Theme.TextSecondary,
            Font = Theme.GetFont(ThemeFont.SmallSemibold, owner),
            Padding = new Padding(owner.Px(8), 0, owner.Px(8), 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
        };

        grid.RowTemplate.Height = owner.Px(46);
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.White,
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.AccentTint,
            SelectionForeColor = Theme.TextPrimary,
            Font = Theme.GetFont(ThemeFont.Table, owner),
            Padding = new Padding(owner.Px(8), 0, owner.Px(8), 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
        };

        grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Blend(Theme.Ivory, Theme.White, 0.45f),
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.AccentTint,
            SelectionForeColor = Theme.TextPrimary,
        };
    }
}
