using Mnk.App.Models;

namespace Mnk.App.Mathematics;

public static class DataValidator
{
    public static FitStatus Validate(IReadOnlyList<DataPoint>? points)
    {
        if (points is null)
        {
            return FitStatus.InvalidData;
        }

        if (points.Count == 0)
        {
            return FitStatus.InsufficientData;
        }

        foreach (DataPoint point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            {
                return FitStatus.InvalidData;
            }
        }

        return FitStatus.Success;
    }

    public static FitStatus ValidatePolynomial(IReadOnlyList<DataPoint>? points, int degree)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(degree);
        FitStatus status = Validate(points);
        if (status != FitStatus.Success)
        {
            return status;
        }

        IReadOnlyList<DataPoint> validPoints = points!;
        if (validPoints.Count <= degree)
        {
            return FitStatus.InsufficientData;
        }

        var distinctX = new HashSet<double>();
        foreach (DataPoint point in validPoints)
        {
            distinctX.Add(point.X);
            if (distinctX.Count > degree)
            {
                return FitStatus.Success;
            }
        }

        return FitStatus.InsufficientData;
    }
}

public sealed class Normalization
{
    private Normalization(double center, double xScale, double yScale)
    {
        Center = center;
        XScale = xScale;
        YScale = yScale;
    }

    public double Center { get; }
    public double XScale { get; }
    public double YScale { get; }

    public static FitStatus Create(IReadOnlyList<DataPoint>? points, out Normalization? normalization)
    {
        normalization = null;
        FitStatus status = DataValidator.Validate(points);
        if (status != FitStatus.Success)
        {
            return status;
        }

        IReadOnlyList<DataPoint> validPoints = points!;
        double minX = validPoints[0].X;
        double maxX = minX;
        double maxAbsY = 0;
        foreach (DataPoint point in validPoints)
        {
            minX = Math.Min(minX, point.X);
            maxX = Math.Max(maxX, point.X);
            maxAbsY = Math.Max(maxAbsY, Math.Abs(point.Y));
        }

        // A sum across zero and a difference on one side of zero are both bounded.
        double center = minX < 0 && maxX > 0
            ? (minX + maxX) / 2.0
            : minX + (maxX - minX) / 2.0;
        double xScale = Math.Max(center - minX, maxX - center);
        if (!double.IsFinite(center) || !double.IsFinite(xScale) || !double.IsFinite(maxAbsY))
        {
            return FitStatus.NumericalLimit;
        }

        normalization = new Normalization(center, xScale == 0 ? 1 : xScale, maxAbsY == 0 ? 1 : maxAbsY);
        return FitStatus.Success;
    }

    public bool TryNormalizeX(double x, out double normalized)
    {
        normalized = double.NaN;
        if (!double.IsFinite(x))
        {
            return false;
        }

        double offset = x - Center;
        double value = double.IsFinite(offset) ? offset / XScale : x / XScale - Center / XScale;
        if (!double.IsFinite(value))
        {
            return false;
        }

        normalized = value;
        return true;
    }

    public bool TryNormalizeY(double y, out double normalized)
    {
        double value = y / YScale;
        normalized = double.IsFinite(value) ? value : double.NaN;
        return double.IsFinite(value);
    }
}
