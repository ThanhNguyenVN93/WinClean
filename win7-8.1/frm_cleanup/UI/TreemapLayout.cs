using frm_cleanup.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace frm_cleanup.UI;

/// <summary>Squarified treemap layout (Bruls/Huizing/van Wijk), giống thuật toán WinDirStat/TreeSize dùng để vẽ ô theo dung lượng.</summary>
public static class TreemapLayout
{
    public static List<(DiskNode Node, RectangleF Rect)> Layout(IReadOnlyList<DiskNode> nodes, RectangleF bounds)
    {
        var result = new List<(DiskNode, RectangleF)>();
        var items = nodes.Where(n => n.SizeBytes > 0).OrderByDescending(n => n.SizeBytes).ToList();
        if (items.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0) return result;

        var remaining = new List<DiskNode>(items);
        double total = items.Sum(n => (double)n.SizeBytes);
        double scale = (bounds.Width * bounds.Height) / total;
        var remainingSizes = remaining.Select(n => n.SizeBytes * scale).ToList();

        var currentRow = new List<DiskNode>();
        var currentRowSizes = new List<double>();
        var rect = bounds;

        while (remaining.Count > 0)
        {
            double shortSide = Math.Min(rect.Width, rect.Height);
            if (shortSide <= 0)
            {
                // Float rounding collapsed remaining rect to 0 — stop cleanly instead of dividing by zero.
                break;
            }
            var candidateSizes = new List<double>(currentRowSizes) { remainingSizes[0] };

            if (currentRow.Count == 0 || Worst(candidateSizes, shortSide) <= Worst(currentRowSizes, shortSide))
            {
                currentRow.Add(remaining[0]);
                currentRowSizes.Add(remainingSizes[0]);
                remaining.RemoveAt(0);
                remainingSizes.RemoveAt(0);
            }
            else
            {
                rect = LayoutRow(currentRow, currentRowSizes, rect, result);
                currentRow.Clear();
                currentRowSizes.Clear();
            }
        }
        if (currentRow.Count > 0)
            LayoutRow(currentRow, currentRowSizes, rect, result);

        return result;
    }

    private static double Worst(List<double> sizes, double shortSide)
    {
        if (sizes.Count == 0) return double.MaxValue;
        double sum = sizes.Sum();
        double maxSize = sizes.Max();
        double minSize = sizes.Min();
        if (sum <= 0) return double.MaxValue;
        double sideSq = shortSide * shortSide;
        return Math.Max(sideSq * maxSize / (sum * sum), sum * sum / (sideSq * minSize));
    }

    private static RectangleF LayoutRow(List<DiskNode> row, List<double> sizes, RectangleF bounds, List<(DiskNode, RectangleF)> result)
    {
        double rowTotal = sizes.Sum();
        if (rowTotal <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return bounds;

        bool horizontal = bounds.Width >= bounds.Height;
        float stripSpan = horizontal ? bounds.Height : bounds.Width;
        float rowThickness = (float)(rowTotal / stripSpan);
        if (rowThickness <= 0) return bounds;
        rowThickness = Math.Min(rowThickness, horizontal ? bounds.Width : bounds.Height);

        // When horizontal == true, we slice a vertical column on the left (width = rowThickness),
        // so cells inside this strip stack vertically along Y; vice versa for horizontal == false.
        float offset = horizontal ? bounds.Top : bounds.Left;
        for (int i = 0; i < row.Count; i++)
        {
            float length = (float)(sizes[i] / rowThickness);
            RectangleF cell = horizontal
                ? new RectangleF(bounds.Left, offset, rowThickness, length)
                : new RectangleF(offset, bounds.Top, length, rowThickness);
            result.Add((row[i], cell));
            offset += length;
        }

        return horizontal
            ? new RectangleF(bounds.Left + rowThickness, bounds.Top, Math.Max(0f, bounds.Width - rowThickness), bounds.Height)
            : new RectangleF(bounds.Left, bounds.Top + rowThickness, bounds.Width, Math.Max(0f, bounds.Height - rowThickness));
    }
}
