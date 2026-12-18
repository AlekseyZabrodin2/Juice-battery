using System.Windows;
using System.Windows.Controls;

namespace Juice.UI.Wpf.Settings;

/// <summary>
/// Header panel for a two-row <see cref="TabControl"/>. The first <see cref="FirstRowCount"/> tabs form the top row,
/// the rest form the bottom row. The row that holds the selected tab is moved to the bottom, next to the content,
/// so the rows swap places when a tab is selected (the same behaviour as classic multi-row tabs).
/// </summary>
public sealed class TabRowsPanel : Panel
{
    public static readonly DependencyProperty FirstRowCountProperty = DependencyProperty.Register(
        nameof(FirstRowCount),
        typeof(int),
        typeof(TabRowsPanel),
        new FrameworkPropertyMetadata(
            3,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Number of tabs placed in the top row. The remaining tabs go to the second row.</summary>
    public int FirstRowCount
    {
        get => (int)GetValue(FirstRowCountProperty);
        set => SetValue(FirstRowCountProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var rows = GetRows();
        double totalHeight = 0;
        double widestRow = 0;

        foreach (var row in rows)
        {
            double rowWidth = 0;
            double rowHeight = 0;
            foreach (var child in row)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                rowWidth += child.DesiredSize.Width;
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            widestRow = Math.Max(widestRow, rowWidth);
            totalHeight += rowHeight;
        }

        var width = double.IsInfinity(availableSize.Width) ? widestRow : availableSize.Width;
        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rows = GetRows();
        var order = Enumerable.Range(0, rows.Count).ToList();

        // The row with the selected tab goes last, i.e. right above the content.
        var selectedRow = rows.FindIndex(row => row.Any(child => child is TabItem { IsSelected: true }));
        if (selectedRow >= 0)
        {
            order.Remove(selectedRow);
            order.Add(selectedRow);
        }

        double y = 0;
        foreach (var index in order)
        {
            var row = rows[index];
            var rowHeight = row.Max(child => child.DesiredSize.Height);

            double x = 0;
            foreach (var child in row)
            {
                var width = child.DesiredSize.Width;
                child.Arrange(new Rect(x, y, width, rowHeight));
                x += width;
            }

            y += rowHeight;
        }

        return finalSize;
    }

    private List<List<UIElement>> GetRows()
    {
        var children = InternalChildren.Cast<UIElement>().ToList();
        var split = Math.Clamp(FirstRowCount, 0, children.Count);

        var rows = new List<List<UIElement>>();
        if (split > 0)
        {
            rows.Add(children.Take(split).ToList());
        }

        if (children.Count > split)
        {
            rows.Add(children.Skip(split).ToList());
        }

        return rows;
    }
}
