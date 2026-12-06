using System.Collections.ObjectModel;
using Mnk.App.Models;

namespace Mnk.App.Services.Plotting;

public static class PlotDataBuilder
{
    public const int CurveSampleCount = 1001;
    private const double ExtrapolationFraction = 0.1;

    public static PlotData Build(PlotSnapshot snapshot)
    {
        DataPoint[] points = snapshot.Points
            .Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y))
            .ToArray();
        var observations = new PlotSeries(points.Select(point => point.X).ToArray(),
            points.Select(point => point.Y).ToArray());
        var curves = new Dictionary<FitKind, PlotSeries>();

        if (points.Length != 0 && !snapshot.Fits.IsEmpty)
        {
            double[] x = SampleX(observations.X.Min(), observations.X.Max());
            foreach (FitResult fit in snapshot.Fits)
            {
                if (!fit.HasModel)
                {
                    continue;
                }

                var y = new double[x.Length];
                bool hasFiniteValue = false;
                for (int index = 0; index < x.Length; index++)
                {
                    if (fit.TryEvaluate(x[index], out double value))
                    {
                        y[index] = value;
                        hasFiniteValue = true;
                    }
                    else
                    {
                        y[index] = double.NaN;
                    }
                }

                if (hasFiniteValue)
                {
                    curves[fit.Kind] = new PlotSeries(x, y);
                }
            }
        }

        return new PlotData(observations, new ReadOnlyDictionary<FitKind, PlotSeries>(curves));
    }

    private static double[] SampleX(double min, double max)
    {
        if (min == max)
        {
            return [min];
        }

        double padding = max * ExtrapolationFraction - min * ExtrapolationFraction;
        double extendedMin = min - padding;
        double extendedMax = max + padding;
        min = double.IsFinite(extendedMin) ? extendedMin : min;
        max = double.IsFinite(extendedMax) ? extendedMax : max;

        var x = new double[CurveSampleCount];
        x[0] = min;
        x[^1] = max;
        double span = max - min;
        for (int index = 1; index < x.Length - 1; index++)
        {
            double fraction = (double)index / (x.Length - 1);
            // Opposite-sign endpoints can have an infinite difference even though both are finite.
            double value = double.IsFinite(span)
                ? Math.FusedMultiplyAdd(fraction, span, min)
                : (1 - fraction) * min + fraction * max;
            x[index] = Math.Clamp(value, x[index - 1], max);
        }

        return x;
    }
}
