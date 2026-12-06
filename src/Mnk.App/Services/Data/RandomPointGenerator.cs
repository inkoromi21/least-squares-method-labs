using Mnk.App.Models;

namespace Mnk.App.Services.Data;

public sealed class RandomPointGenerator
{
    private readonly Random random;

    public RandomPointGenerator(Random? random = null)
    {
        this.random = random ?? Random.Shared;
    }

    public InputValidationResult Generate(
        PointGenerationOptions? options, out IReadOnlyList<DataPoint> points)
    {
        points = Array.Empty<DataPoint>();
        if (options is null)
        {
            return InputValidationResult.Failure("Укажите параметры генерации.");
        }

        if (options.Count is < 1 or > DataLimits.MaxPointCount)
        {
            return InputValidationResult.Failure(
                $"Количество точек должно быть от 1 до {DataLimits.MaxPointCount}.");
        }

        if (!IsValidRange(options.MinX, options.MaxX))
        {
            return InputValidationResult.Failure(
                "Границы X должны быть конечными, нижняя граница должна быть не больше верхней.");
        }

        if (!IsValidRange(options.MinY, options.MaxY))
        {
            return InputValidationResult.Failure(
                "Границы Y должны быть конечными, нижняя граница должна быть не больше верхней.");
        }

        var generated = new DataPoint[options.Count];
        for (int i = 0; i < generated.Length; i++)
        {
            double x = NextCoordinate(options.MinX, options.MaxX);
            double y = NextCoordinate(options.MinY, options.MaxY);
            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                return InputValidationResult.Failure("Не удалось сгенерировать конечную координату.", i + 1);
            }

            generated[i] = new DataPoint(x, y);
        }

        points = Array.AsReadOnly(generated);
        return InputValidationResult.Success;
    }

    private static bool IsValidRange(double min, double max) =>
        double.IsFinite(min) && double.IsFinite(max) && min <= max;

    private double NextCoordinate(double min, double max)
    {
        double fraction = random.NextDouble();
        if (!(fraction >= 0.0 && fraction < 1.0))
        {
            return double.NaN;
        }

        if (min == max || fraction == 0.0)
        {
            return min;
        }

        double value;
        if (min < 0.0 && max > 0.0)
        {
            // The interval width can overflow. The weighted terms have opposite signs.
            value = Math.FusedMultiplyAdd(fraction, max, (1.0 - fraction) * min);
        }
        else
        {
            // Same-sign bounds have a finite width. Interpolate from the nearer endpoint.
            double width = max - min;
            value = fraction <= 0.5
                ? Math.FusedMultiplyAdd(fraction, width, min)
                : Math.FusedMultiplyAdd(fraction - 1.0, width, max);
        }

        return double.IsFinite(value) ? Math.Clamp(value, min, max) : value;
    }
}
