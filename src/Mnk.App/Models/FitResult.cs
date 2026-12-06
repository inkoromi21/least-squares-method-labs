using Mnk.App.Mathematics;

namespace Mnk.App.Models;

public sealed class FitResult
{
    private readonly Func<double, double>? evaluate;

    private FitResult(
        FitKind kind,
        FitStatus status,
        IReadOnlyList<double> coefficients,
        (double ScaledSum, double Scale)? squaredError,
        string? diagnostic,
        Func<double, double>? evaluate = null)
    {
        Kind = kind;
        Status = status;
        Coefficients = coefficients;
        SquaredError = squaredError;
        Diagnostic = diagnostic;
        this.evaluate = evaluate;
    }

    public FitKind Kind { get; }
    public FitStatus Status { get; }
    public IReadOnlyList<double> Coefficients { get; }
    public bool HasModel => Coefficients.Count != 0;
    public string? Diagnostic { get; }
    internal (double ScaledSum, double Scale)? SquaredError { get; }

    public static FitResult CreateSuccess(
        FitKind kind,
        IReadOnlyList<double> coefficients,
        double scaledSquaredError,
        double residualScale = 1.0) =>
        CreateSuccess(kind, coefficients, scaledSquaredError, residualScale, null);

    internal static FitResult CreateSuccess(
        FitKind kind,
        IReadOnlyList<double> coefficients,
        double scaledSquaredError,
        double residualScale,
        Func<double, double>? evaluate) =>
        CreateModel(kind, FitStatus.Success, coefficients, scaledSquaredError, residualScale, null, evaluate);

    internal static FitResult CreateNonUniqueZeroExponential(double scaledSquaredError, double residualScale) =>
        CreateModel(FitKind.Exponential, FitStatus.NonUniqueSolution, new[] { 0.0, 0.0 },
            scaledSquaredError, residualScale, "Для нулевой функции коэффициент b неоднозначен.", null);

    private static FitResult CreateModel(
        FitKind kind,
        FitStatus status,
        IReadOnlyList<double> coefficients,
        double scaledSquaredError,
        double residualScale,
        string? diagnostic,
        Func<double, double>? evaluate)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        int coefficientCount = kind switch
        {
            FitKind.Linear or FitKind.Exponential => 2,
            FitKind.Quadratic => 3,
            FitKind.Cubic => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        double[] snapshot = coefficients.ToArray();
        if (snapshot.Length != coefficientCount || snapshot.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("Требуются конечные коэффициенты выбранной модели.", nameof(coefficients));
        }

        if (!double.IsFinite(scaledSquaredError) || scaledSquaredError < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaledSquaredError));
        }

        if (!double.IsFinite(residualScale) || residualScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(residualScale));
        }

        return new FitResult(
            kind, status, Array.AsReadOnly(snapshot), (scaledSquaredError, residualScale), diagnostic, evaluate);
    }

    public static FitResult CreateFailure(FitKind kind, FitStatus status, string diagnostic)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (status == FitStatus.Success || !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(diagnostic);
        return new FitResult(kind, status, Array.Empty<double>(), null, diagnostic);
    }

    public bool TryEvaluate(double x, out double value)
    {
        value = double.NaN;
        if (!HasModel || !double.IsFinite(x))
        {
            return false;
        }

        double evaluated = evaluate?.Invoke(x) ?? (Kind == FitKind.Exponential
            ? EvaluateExponential(x)
            : Polynomial.Evaluate(Coefficients, x));
        if (!double.IsFinite(evaluated))
        {
            return false;
        }

        value = evaluated;
        return true;
    }

    private double EvaluateExponential(double x)
    {
        double a = Coefficients[0];
        if (a == 0)
        {
            return a;
        }

        double exponent = Coefficients[1] * x;
        double factor = Math.Exp(exponent);
        if (double.IsNormal(factor))
        {
            return a * factor;
        }

        // exp(b*x) can leave the normal range while a*exp(b*x) is still representable.
        return Math.CopySign(Math.Exp(Math.Log(Math.Abs(a)) + exponent), a);
    }
}

public enum FitKind
{
    Linear,
    Quadratic,
    Cubic,
    Exponential
}

public enum FitStatus
{
    Success,
    InsufficientData,
    InvalidData,
    RankDeficient,
    NumericalLimit,
    SearchLimit,
    NoConvergence,
    NonUniqueSolution
}
