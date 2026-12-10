using DiskCleaner.Core;

namespace DiskCleaner.Core.Tests;

public class GoldenLayoutTests
{
    private static readonly LayoutRect Bounds = new(0, 0, 1618.0339887, 1000);

    public static TheoryData<double[]> WeightSets => new()
    {
        new double[] { 100 },
        new double[] { 618, 236, 90, 34, 13, 5, 2, 1, 1 },
        new double[] { 50, 50 },
        new double[] { 900, 50, 30, 10, 5, 3, 1, 1 },
        Enumerable.Range(1, 300).Select(i => 1000.0 / i).ToArray(),
        Enumerable.Repeat(7.0, 64).ToArray(),
        new double[] { 10, 0, 5, 0 },
    };

    [Theory]
    [MemberData(nameof(WeightSets))]
    public void Areas_are_proportional_to_weights(double[] weights)
    {
        var result = GoldenLayout.Compute(weights, Bounds);
        Assert.Equal(weights.Length, result.Cells.Count);
        double total = weights.Sum();
        foreach (var cell in result.Cells)
        {
            double expected = Bounds.Area * weights[cell.Index] / total;
            Assert.True(Math.Abs(expected - cell.Rect.Area) <= 1e-9 * Bounds.Area, $"{expected} != {cell.Rect.Area}");
        }
        Assert.Equal(Enumerable.Range(0, weights.Length), result.Cells.Select(c => c.Index).OrderBy(i => i));
    }

    [Theory]
    [MemberData(nameof(WeightSets))]
    public void Cells_stay_inside_bounds_and_do_not_overlap(double[] weights)
    {
        var cells = GoldenLayout.Compute(weights, Bounds).Cells.Where(c => c.Rect.Area > 0).ToList();
        const double eps = 1e-6;
        foreach (var c in cells)
        {
            Assert.True(c.Rect.X >= Bounds.X - eps && c.Rect.Y >= Bounds.Y - eps);
            Assert.True(c.Rect.Right <= Bounds.Right + eps && c.Rect.Bottom <= Bounds.Bottom + eps);
        }
        for (int i = 0; i < cells.Count; i++)
        for (int j = i + 1; j < cells.Count; j++)
        {
            var a = cells[i].Rect;
            var b = cells[j].Rect;
            double ox = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
            double oy = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
            Assert.False(ox > eps && oy > eps, $"Ячейки {cells[i].Index} и {cells[j].Index} пересекаются");
        }
    }

    [Fact]
    public void Fibonacci_like_sizes_produce_golden_squares_spiralling_clockwise()
    {
        // Каждый следующий элемент в φ раз меньше: каждый виток — квадрат, как в золотом прямоугольнике.
        var weights = Enumerable.Range(0, 8).Select(i => Math.Pow(GoldenLayout.InversePhi, 2 * i)).ToArray();
        var result = GoldenLayout.Compute(weights, Bounds);

        Assert.Equal(
            new[] { SpiralSide.Left, SpiralSide.Top, SpiralSide.Right, SpiralSide.Bottom, SpiralSide.Left },
            result.Turns.Take(5).Select(t => t.Side));

        foreach (var turn in result.Turns.Take(5))
        {
            Assert.Equal(1, turn.Count);
            Assert.Equal(1.0, turn.Rect.Width / turn.Rect.Height, 1);
        }
    }

    [Fact]
    public void Spiral_arcs_are_continuous()
    {
        var weights = new double[] { 618, 236, 90, 34, 13, 5, 2, 1 };
        var turns = GoldenLayout.Compute(weights, Bounds).Turns;
        for (int i = 1; i < turns.Count; i++)
        {
            var prev = GoldenLayout.GetArc(turns[i - 1]);
            var next = GoldenLayout.GetArc(turns[i]);
            Assert.Equal(prev.EndX, next.StartX, 6);
            Assert.Equal(prev.EndY, next.StartY, 6);
        }
    }

    [Fact]
    public void Each_turn_takes_about_the_golden_share()
    {
        var weights = Enumerable.Range(1, 200).Select(i => 1000.0 / i).ToArray();
        var turns = GoldenLayout.Compute(weights, Bounds).Turns;
        double remaining = Bounds.Area;
        foreach (var turn in turns.Take(turns.Count - 1))
        {
            Assert.InRange(turn.Rect.Area / remaining, 0.5, 0.75);
            remaining -= turn.Rect.Area;
        }
    }

    [Fact]
    public void FitGoldenRect_keeps_ratio_and_centers()
    {
        var r = GoldenLayout.FitGoldenRect(new LayoutRect(0, 0, 2000, 1000));
        Assert.Equal(GoldenLayout.Phi, r.Width / r.Height, 6);
        Assert.Equal(1000, r.Height, 6);
        Assert.Equal((2000 - r.Width) / 2, r.X, 6);
    }

    [Fact]
    public void Empty_input_gives_empty_layout()
    {
        Assert.Empty(GoldenLayout.Compute(Array.Empty<double>(), Bounds).Cells);
        Assert.Empty(GoldenLayout.Compute(new double[] { 0, 0 }, Bounds).Turns);
    }
}
