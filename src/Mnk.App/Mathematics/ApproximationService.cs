using Mnk.App.Models;

namespace Mnk.App.Mathematics;

public static class ApproximationService
{
    public static IReadOnlyList<FitResult> FitAll(IReadOnlyList<DataPoint>? points) =>
        Array.AsReadOnly(new[]
        {
            PolynomialLeastSquares.Fit(points, 1),
            PolynomialLeastSquares.Fit(points, 2),
            PolynomialLeastSquares.Fit(points, 3),
            ExponentialLeastSquares.Fit(points)
        });
}
