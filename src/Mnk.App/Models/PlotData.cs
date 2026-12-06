using System.Collections.Immutable;

namespace Mnk.App.Models;

public sealed record PlotData(PlotSeries Observations, IReadOnlyDictionary<FitKind, PlotSeries> Curves);

public sealed record PlotSeries(double[] X, double[] Y);

public sealed record PlotSnapshot(
    long DataVersion,
    ImmutableArray<DataPoint> Points,
    ImmutableArray<FitResult> Fits,
    PlotVisibility Visibility);

public readonly record struct PlotVisibility(bool Linear, bool Quadratic, bool Cubic, bool Exponential)
{
    public static PlotVisibility AllVisible => new(true, true, true, true);

    public bool this[FitKind kind] => kind switch
    {
        FitKind.Linear => Linear,
        FitKind.Quadratic => Quadratic,
        FitKind.Cubic => Cubic,
        FitKind.Exponential => Exponential,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal PlotVisibility Toggle(FitKind kind) => kind switch
    {
        FitKind.Linear => this with { Linear = !Linear },
        FitKind.Quadratic => this with { Quadratic = !Quadratic },
        FitKind.Cubic => this with { Cubic = !Cubic },
        FitKind.Exponential => this with { Exponential = !Exponential },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
