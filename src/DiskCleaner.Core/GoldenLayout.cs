namespace DiskCleaner.Core;

public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double Area => Width * Height;
    public bool IsLandscape => Width >= Height;

    public LayoutRect Deflate(double left, double top, double right, double bottom)
    {
        double w = Math.Max(0, Width - left - right);
        double h = Math.Max(0, Height - top - bottom);
        return new LayoutRect(X + left, Y + top, w, h);
    }

    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>С какой стороны оставшегося прямоугольника отрезан виток спирали.</summary>
public enum SpiralSide
{
    Left,
    Top,
    Right,
    Bottom,
}

/// <param name="Index">Индекс элемента во входном списке весов.</param>
public readonly record struct LayoutCell(int Index, LayoutRect Rect);

/// <summary>Один виток спирали: прямоугольник группы и сторона, с которой он отрезан.</summary>
public readonly record struct SpiralTurn(LayoutRect Rect, SpiralSide Side, int FirstIndex, int Count);

/// <summary>Четверть эллипса, вписанная в виток: из таких дуг складывается золотая спираль.</summary>
public readonly record struct SpiralArc(double StartX, double StartY, double EndX, double EndY, double RadiusX, double RadiusY);

public sealed class GoldenLayoutResult
{
    public static readonly GoldenLayoutResult Empty = new(new List<LayoutCell>(), new List<SpiralTurn>());

    public GoldenLayoutResult(List<LayoutCell> cells, List<SpiralTurn> turns)
    {
        Cells = cells;
        Turns = turns;
    }

    public IReadOnlyList<LayoutCell> Cells { get; }
    public IReadOnlyList<SpiralTurn> Turns { get; }
}

/// <summary>
/// Раскладка «золотое сечение».
///
/// Элементы (по убыванию размера) собираются в группы так, чтобы каждая группа занимала
/// как можно ближе к 1/φ ≈ 61,8 % оставшейся площади. Каждая группа отрезается от оставшегося
/// прямоугольника по кругу — слева, сверху, справа, снизу, — как квадраты в золотом прямоугольнике,
/// поэтому витки закручиваются в золотую спираль. Если элемент один в группе, он занимает весь
/// виток; несколько элементов внутри витка раскладываются плотной «квадратной» сеткой (squarified).
/// Площадь каждой ячейки строго пропорциональна размеру элемента.
/// </summary>
public static class GoldenLayout
{
    public static readonly double Phi = (1 + Math.Sqrt(5)) / 2;
    public static readonly double InversePhi = 1 / Phi;

    /// <summary>Наибольший золотой прямоугольник (стороны 1 : φ), вписанный по центру в область.</summary>
    public static LayoutRect FitGoldenRect(LayoutRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return bounds with { Width = 0, Height = 0 };
        double w, h;
        if (bounds.IsLandscape)
        {
            w = Math.Min(bounds.Width, bounds.Height * Phi);
            h = w / Phi;
        }
        else
        {
            h = Math.Min(bounds.Height, bounds.Width * Phi);
            w = h / Phi;
        }
        return new LayoutRect(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    /// <param name="weights">Размеры элементов; лучше всего — отсортированные по убыванию.</param>
    /// <param name="bounds">Область раскладки.</param>
    /// <param name="maxTurns">Сколько витков спирали строить, прежде чем уложить остаток сеткой.</param>
    /// <param name="minTurnSide">Витки меньше этого размера (в единицах области) не строятся.</param>
    public static GoldenLayoutResult Compute(
        IReadOnlyList<double> weights,
        LayoutRect bounds,
        int maxTurns = 14,
        double minTurnSide = 0)
    {
        int n = weights.Count;
        if (n == 0 || bounds.Width <= 0 || bounds.Height <= 0)
            return GoldenLayoutResult.Empty;

        // Суффиксные суммы: сколько «весит» всё, начиная с i-го элемента.
        var suffix = new double[n + 1];
        for (int i = n - 1; i >= 0; i--)
            suffix[i] = suffix[i + 1] + Math.Max(0, weights[i]);
        if (suffix[0] <= 0)
            return GoldenLayoutResult.Empty;

        var cells = new List<LayoutCell>(n);
        var turns = new List<SpiralTurn>();
        var rect = bounds;
        var side = bounds.IsLandscape ? SpiralSide.Left : SpiralSide.Top;
        int start = 0;

        while (start < n)
        {
            double remaining = suffix[start];
            if (remaining <= 0)
            {
                // Остались только пустые элементы — у них нулевая площадь.
                for (int i = start; i < n; i++)
                    cells.Add(new LayoutCell(i, rect with { Width = 0, Height = 0 }));
                break;
            }

            int end = ChooseGroupEnd(weights, suffix, start);
            bool last = end >= n
                || turns.Count >= maxTurns
                || Math.Min(rect.Width, rect.Height) < minTurnSide;
            if (last)
                end = n;

            double share = (remaining - suffix[end]) / remaining;
            var (group, rest) = Cut(rect, side, share);
            if (last)
                group = rect;

            turns.Add(new SpiralTurn(group, side, start, end - start));
            Squarify(weights, start, end, group, cells);

            if (last)
                break;
            rect = rest;
            start = end;
            side = (SpiralSide)(((int)side + 1) % 4);
        }

        return new GoldenLayoutResult(cells, turns);
    }

    /// <summary>
    /// Конец группы (не включительно), при котором её доля в оставшемся ближе всего к 1/φ.
    /// В группе всегда хотя бы один элемент.
    /// </summary>
    private static int ChooseGroupEnd(IReadOnlyList<double> weights, double[] suffix, int start)
    {
        double remaining = suffix[start];
        int bestEnd = start + 1;
        double bestDiff = double.MaxValue;
        double cumulative = 0;
        for (int i = start; i < weights.Count; i++)
        {
            cumulative += Math.Max(0, weights[i]);
            double diff = Math.Abs(cumulative / remaining - InversePhi);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestEnd = i + 1;
            }
            if (cumulative / remaining >= InversePhi)
                break;
        }
        return bestEnd;
    }

    private static (LayoutRect Group, LayoutRect Remainder) Cut(LayoutRect r, SpiralSide side, double share)
    {
        share = Math.Clamp(share, 0, 1);
        switch (side)
        {
            case SpiralSide.Left:
            {
                double w = r.Width * share;
                return (r with { Width = w }, r with { X = r.X + w, Width = r.Width - w });
            }
            case SpiralSide.Right:
            {
                double w = r.Width * share;
                return (r with { X = r.Right - w, Width = w }, r with { Width = r.Width - w });
            }
            case SpiralSide.Top:
            {
                double h = r.Height * share;
                return (r with { Height = h }, r with { Y = r.Y + h, Height = r.Height - h });
            }
            default:
            {
                double h = r.Height * share;
                return (r with { Y = r.Bottom - h, Height = h }, r with { Height = r.Height - h });
            }
        }
    }

    /// <summary>
    /// Дуга золотой спирали внутри витка. Спираль закручивается по часовой стрелке;
    /// конец дуги одного витка совпадает с началом дуги следующего.
    /// </summary>
    public static SpiralArc GetArc(SpiralTurn turn)
    {
        var r = turn.Rect;
        return turn.Side switch
        {
            SpiralSide.Left => new SpiralArc(r.X, r.Bottom, r.Right, r.Y, r.Width, r.Height),
            SpiralSide.Top => new SpiralArc(r.X, r.Y, r.Right, r.Bottom, r.Width, r.Height),
            SpiralSide.Right => new SpiralArc(r.Right, r.Y, r.X, r.Bottom, r.Width, r.Height),
            _ => new SpiralArc(r.Right, r.Bottom, r.X, r.Y, r.Width, r.Height),
        };
    }

    /// <summary>Squarified treemap (Bruls, Huizing, van Wijk) для элементов [start, end).</summary>
    public static void Squarify(IReadOnlyList<double> weights, int start, int end, LayoutRect bounds, List<LayoutCell> output)
    {
        double total = 0;
        for (int i = start; i < end; i++)
            total += Math.Max(0, weights[i]);
        if (end - start == 1 || total <= 0 || bounds.Area <= 0)
        {
            for (int i = start; i < end; i++)
                output.Add(new LayoutCell(i, total > 0 && weights[i] > 0 ? bounds : bounds with { Width = 0, Height = 0 }));
            return;
        }

        double scale = bounds.Area / total;
        var rect = bounds;
        int rowStart = start;
        while (rowStart < end)
        {
            double shortSide = Math.Min(rect.Width, rect.Height);
            int rowEnd = rowStart + 1;
            double rowSum = Math.Max(0, weights[rowStart]) * scale;
            double worst = Worst(rowSum, Math.Max(0, weights[rowStart]) * scale, Math.Max(0, weights[rowStart]) * scale, shortSide);
            double rowMin = Math.Max(0, weights[rowStart]) * scale, rowMax = rowMin;

            while (rowEnd < end)
            {
                double a = Math.Max(0, weights[rowEnd]) * scale;
                double newSum = rowSum + a;
                double newWorst = Worst(newSum, Math.Min(rowMin, a), Math.Max(rowMax, a), shortSide);
                if (newWorst > worst)
                    break;
                rowSum = newSum;
                rowMin = Math.Min(rowMin, a);
                rowMax = Math.Max(rowMax, a);
                worst = newWorst;
                rowEnd++;
            }

            bool lastRow = rowEnd >= end;
            rect = LayoutRow(weights, rowStart, rowEnd, rowSum, scale, rect, lastRow, output);
            rowStart = rowEnd;
        }
    }

    private static double Worst(double sum, double min, double max, double side)
    {
        if (sum <= 0 || min <= 0 || side <= 0)
            return double.MaxValue;
        double s2 = side * side, sum2 = sum * sum;
        return Math.Max(s2 * max / sum2, sum2 / (s2 * min));
    }

    private static LayoutRect LayoutRow(
        IReadOnlyList<double> weights, int start, int end, double rowArea, double scale,
        LayoutRect rect, bool fillRemainder, List<LayoutCell> output)
    {
        if (rect.IsLandscape)
        {
            // Ряд — вертикальная колонка у левого края.
            double w = fillRemainder ? rect.Width : (rect.Height > 0 ? rowArea / rect.Height : 0);
            double y = rect.Y;
            for (int i = start; i < end; i++)
            {
                double h = rowArea > 0 ? rect.Height * Math.Max(0, weights[i]) * scale / rowArea : 0;
                if (i == end - 1)
                    h = rect.Bottom - y;
                output.Add(new LayoutCell(i, new LayoutRect(rect.X, y, w, h)));
                y += h;
            }
            return rect with { X = rect.X + w, Width = Math.Max(0, rect.Width - w) };
        }
        else
        {
            double h = fillRemainder ? rect.Height : (rect.Width > 0 ? rowArea / rect.Width : 0);
            double x = rect.X;
            for (int i = start; i < end; i++)
            {
                double w = rowArea > 0 ? rect.Width * Math.Max(0, weights[i]) * scale / rowArea : 0;
                if (i == end - 1)
                    w = rect.Right - x;
                output.Add(new LayoutCell(i, new LayoutRect(x, rect.Y, w, h)));
                x += w;
            }
            return rect with { Y = rect.Y + h, Height = Math.Max(0, rect.Height - h) };
        }
    }
}
