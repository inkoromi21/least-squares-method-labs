using Mnk.App.Mathematics.LinearAlgebra;
using Mnk.App.Models;

namespace Mnk.App.Mathematics;

public static class PolynomialLeastSquares
{
    public static FitResult Fit(IReadOnlyList<DataPoint>? points, int degree)
    {
        FitKind kind = degree switch
        {
            1 => FitKind.Linear,
            2 => FitKind.Quadratic,
            3 => FitKind.Cubic,
            _ => throw new ArgumentOutOfRangeException(nameof(degree), "Допустимые степени полинома: 1, 2 и 3.")
        };

        FitStatus status = DataValidator.ValidatePolynomial(points, degree);
        if (status != FitStatus.Success)
        {
            string diagnostic = status == FitStatus.InsufficientData
                ? $"Нужно не менее {degree + 1} различных X."
                : "Некорректные исходные точки.";
            return FitResult.CreateFailure(kind, status, diagnostic);
        }

        IReadOnlyList<DataPoint> observations = points!;
        status = Normalization.Create(observations, out Normalization? normalization);
        if (normalization is null)
        {
            return FitResult.CreateFailure(kind, status, "Не удалось нормализовать координаты.");
        }

        int coefficientCount = degree + 1;
        var design = new double[observations.Count, coefficientCount];
        var scaledY = new double[observations.Count];
        DataPoint first = observations[0];
        double minX = first.X;
        double maxX = first.X;
        bool constantY = true;
        for (int row = 0; row < observations.Count; row++)
        {
            DataPoint point = observations[row];
            if (!normalization.TryNormalizeX(point.X, out double t) ||
                !normalization.TryNormalizeY(point.Y, out double y) || (point.Y != 0 && y == 0))
            {
                return FitResult.CreateFailure(kind, FitStatus.NumericalLimit, "Не удалось масштабировать координаты.");
            }

            minX = Math.Min(minX, point.X);
            maxX = Math.Max(maxX, point.X);
            constantY &= point.Y == first.Y;
            scaledY[row] = y;
            design[row, 0] = 1;
            for (int column = 1; column < coefficientCount; column++)
            {
                design[row, column] = design[row, column - 1] * t;
            }
        }

        status = HouseholderQrSolver.Solve(design, scaledY, out double[] normalizedCoefficients);
        if (status != FitStatus.Success)
        {
            string diagnostic = status == FitStatus.RankDeficient
                ? "Недостаточный численный ранг."
                : "Не удалось решить задачу МНК.";
            return FitResult.CreateFailure(kind, status, diagnostic);
        }

        if (constantY)
        {
            // After QR confirms full rank, the constant solution is exact.
            Array.Clear(normalizedCoefficients);
            normalizedCoefficients[0] = scaledY[0];
        }

        var polynomial = new Polynomial(normalization, normalizedCoefficients);
        if (!polynomial.TryConvertToOriginalCoordinates(coefficientCount, out double[] original) ||
            !polynomial.IsReliableEquation(original, observations, minX, maxX))
        {
            return FitResult.CreateFailure(kind, FitStatus.NumericalLimit, "Не удалось надёжно представить уравнение в исходных координатах.");
        }

        double scaledSquaredError = 0;
        for (int row = 0; row < observations.Count; row++)
        {
            double prediction = polynomial.EvaluateNormalized(design[row, 1]);
            if (!double.IsFinite(prediction * normalization.YScale))
            {
                return FitResult.CreateFailure(kind, FitStatus.NumericalLimit, "Значение полинома выходит за числовой диапазон.");
            }

            double residual = scaledY[row] - prediction;
            scaledSquaredError = Math.FusedMultiplyAdd(residual, residual, scaledSquaredError);
        }

        if (!double.IsFinite(scaledSquaredError))
        {
            return FitResult.CreateFailure(kind, FitStatus.NumericalLimit, "Не удалось вычислить отклонения.");
        }

        return FitResult.CreateSuccess(kind, original, scaledSquaredError, normalization.YScale, polynomial.EvaluateAt);
    }
}

internal sealed class Polynomial
{
    private const double EquationTolerance = 1e-8;

    private readonly Normalization normalization;
    private readonly double[] coefficients;
    private readonly int xExponent;
    private readonly int yExponent;
    private readonly double yMantissa;

    public Polynomial(Normalization normalization, double[] coefficients)
    {
        this.normalization = normalization;
        xExponent = Math.ILogB(Math.Max(Math.Abs(normalization.Center), normalization.XScale));
        yExponent = Math.ILogB(normalization.YScale);
        yMantissa = Math.ScaleB(normalization.YScale, -yExponent);
        int length = coefficients.Length;
        while (length > 1 && coefficients[length - 1] == 0)
        {
            length--;
        }

        this.coefficients = coefficients[..length];
    }

    public double EvaluateNormalized(double t) => Evaluate(coefficients, t);

    public double EvaluateAt(double x)
    {
        if (coefficients.Length == 1)
        {
            return coefficients[0] * normalization.YScale;
        }

        return normalization.TryNormalizeX(x, out double t)
            ? EvaluateNormalized(t) * normalization.YScale
            : double.NaN;
    }

    public static double Evaluate(IReadOnlyList<double> coefficients, double x)
    {
        double value = coefficients[^1];
        for (int i = coefficients.Count - 2; i >= 0; i--)
        {
            value = Math.FusedMultiplyAdd(value, x, coefficients[i]);
        }

        return value;
    }

    public bool TryConvertToOriginalCoordinates(int coefficientCount, out double[] original)
    {
        original = new double[coefficientCount];
        double scaledCenter = Math.ScaleB(normalization.Center, -xExponent);
        double scaledWidth = Math.ScaleB(normalization.XScale, -xExponent);
        double stretch = 1 / scaledWidth;
        double shift = -scaledCenter / scaledWidth;

        // Compose p with t = stretch*z + shift, where z = x * 2^(-xExponent).
        var composed = new double[coefficients.Length];
        composed[0] = coefficients[^1];
        for (int i = coefficients.Length - 2; i >= 0; i--)
        {
            int currentDegree = coefficients.Length - 1 - i;
            for (int j = currentDegree; j >= 1; j--)
            {
                composed[j] = Math.FusedMultiplyAdd(composed[j], shift, composed[j - 1] * stretch);
            }

            composed[0] = Math.FusedMultiplyAdd(composed[0], shift, coefficients[i]);
        }

        for (int i = 0; i < composed.Length; i++)
        {
            original[i] = Math.ScaleB(composed[i] * yMantissa, yExponent - i * xExponent);
            if (!double.IsFinite(original[i]))
            {
                return false;
            }
        }

        return true;
    }

    public bool IsReliableEquation(double[] original, IReadOnlyList<DataPoint> points, double minX, double maxX)
    {
        var comparison = new double[original.Length];
        for (int i = 0; i < comparison.Length; i++)
        {
            comparison[i] = Math.ScaleB(original[i], i * xExponent - yExponent);
        }

        bool AgreesAt(double x)
        {
            if (!normalization.TryNormalizeX(x, out double t))
            {
                return false;
            }

            double expected = EvaluateNormalized(t) * yMantissa;
            double actual = Evaluate(comparison, Math.ScaleB(x, -xExponent));
            double tolerance = EquationTolerance * Math.Max(yMantissa, Math.Abs(expected));
            return double.IsFinite(expected) && double.IsFinite(actual) && Math.Abs(actual - expected) <= tolerance;
        }

        foreach (DataPoint point in points)
        {
            if (!AgreesAt(point.X))
            {
                return false;
            }
        }

        // Sample the interval between observations as well as the observations themselves.
        for (int i = 1; i <= 3; i++)
        {
            double fraction = i / 4.0;
            double x = Math.FusedMultiplyAdd(minX, 1 - fraction, maxX * fraction);
            if (!AgreesAt(Math.Clamp(x, minX, maxX)))
            {
                return false;
            }
        }

        return true;
    }
}
