using System.Numerics;
using Mnk.App.Mathematics.Optimization;
using Mnk.App.Models;

namespace Mnk.App.Mathematics;

public static class ExponentialLeastSquares
{
    private const double MinBeta = -128;
    private const double MaxBeta = 128;
    private const double GridStep = 0.5;
    private const int MaxRefinements = 32;
    private const double SseRelativeTolerance = 16 * 2.220446049250313e-16;

    public static FitResult Fit(IReadOnlyList<DataPoint>? points)
    {
        FitStatus status = DataValidator.Validate(points);
        if (status != FitStatus.Success)
        {
            return Failure(status, status == FitStatus.InsufficientData
                ? "Нет точек для аппроксимации."
                : "Некорректные исходные точки.");
        }

        IReadOnlyList<DataPoint> observations = points!;
        DataPoint first = observations[0];
        bool constantX = true;
        bool constantY = true;
        double minY = first.Y;
        double maxY = first.Y;
        foreach (DataPoint point in observations)
        {
            constantX &= point.X == first.X;
            constantY &= point.Y == first.Y;
            minY = Math.Min(minY, point.Y);
            maxY = Math.Max(maxY, point.Y);
        }

        if (minY == 0 && maxY == 0)
        {
            return FitResult.CreateNonUniqueZeroExponential(0, 1);
        }

        if (minY < 0 && maxY > 0 && AllGroupSumsAreZero(observations))
        {
            double yScale = Math.Max(-minY, maxY);
            double squaredError = 0;
            double correction = 0;
            foreach (DataPoint point in observations)
            {
                double v = point.Y / yScale;
                double term = v * v - correction;
                double next = squaredError + term;
                correction = (next - squaredError) - term;
                squaredError = next;
            }

            return FitResult.CreateNonUniqueZeroExponential(squaredError, yScale);
        }

        if (constantX)
        {
            return Failure(FitStatus.NonUniqueSolution, "При одинаковых X коэффициенты неоднозначны.");
        }

        if (constantY)
        {
            return FitResult.CreateSuccess(FitKind.Exponential, new[] { first.Y, 0.0 }, 0, Math.Abs(first.Y));
        }

        status = ExponentialObjective.Create(observations, out ExponentialObjective? objective);
        return objective is null
            ? Failure(status, "Не удалось нормализовать координаты.")
            : Search(objective);
    }

    private static FitResult Search(ExponentialObjective objective)
    {
        var grid = new ExponentialObjective.Evaluation[(int)((MaxBeta - MinBeta) / GridStep) + 1];
        for (int i = 0; i < grid.Length; i++)
        {
            grid[i] = objective.Evaluate(MinBeta + i * GridStep);
            if (!grid[i].IsValid)
            {
                return Failure(FitStatus.NumericalLimit, "Не удалось вычислить целевую функцию.");
            }
        }

        ExponentialObjective.Evaluation negativeLimit = objective.EvaluateLimit(towardPositiveInfinity: false);
        ExponentialObjective.Evaluation positiveLimit = objective.EvaluateLimit(towardPositiveInfinity: true);
        if (!negativeLimit.IsValid || !positiveLimit.IsValid)
        {
            return Failure(FitStatus.NumericalLimit, "Не удалось вычислить предельные значения.");
        }

        double edgeSse = Math.Min(grid[0].ScaledSum, grid[^1].ScaledSum);
        double limitSse = Math.Min(negativeLimit.ScaledSum, positiveLimit.ScaledSum);
        List<Bracket> brackets = FindBrackets(grid);
        if (brackets.Count == 0)
        {
            double gridMinimum = grid.Min(sample => sample.ScaledSum);
            return IsClearlyLower(gridMinimum, Math.Min(edgeSse, limitSse))
                ? Failure(FitStatus.NoConvergence, "Сетка не выделила интервал конечного минимума.")
                : Failure(FitStatus.SearchLimit, "Конечный минимум внутри диапазона поиска не подтверждён.");
        }

        brackets.Sort(static (left, right) => left.Seed.ScaledSum.CompareTo(right.Seed.ScaledSum));
        ExponentialObjective.Evaluation best = brackets[0].Seed;
        foreach (Bracket bracket in brackets.Take(MaxRefinements))
        {
            ScalarMinimumResult result = ScalarMinimizer.Minimize(
                beta => objective.Evaluate(beta).ScaledSum, bracket.Lower, bracket.Upper);
            if (result.Status != ScalarMinimumStatus.Converged)
            {
                return result.Status == ScalarMinimumStatus.IterationLimit
                    ? Failure(FitStatus.NoConvergence, "Не удалось уточнить минимум за отведённое число итераций.")
                    : Failure(FitStatus.NumericalLimit, "Не удалось численно уточнить минимум.");
            }

            ExponentialObjective.Evaluation refined = objective.Evaluate(result.Argument);
            if (!refined.IsValid)
            {
                return Failure(FitStatus.NumericalLimit, "Не удалось вычислить уточнённую оценку.");
            }

            best = BetterOf(best, BetterOf(bracket.Seed, refined));
        }

        if (brackets.Count > MaxRefinements)
        {
            return Failure(FitStatus.SearchLimit, "Достигнут лимит уточнений. Остались неисследованные интервалы.");
        }

        if (!IsClearlyLower(best.ScaledSum, edgeSse))
        {
            return Failure(FitStatus.SearchLimit, "Минимум внутри диапазона не отделяется от его границы.");
        }

        if (!IsClearlyLower(best.ScaledSum, limitSse))
        {
            return Failure(FitStatus.SearchLimit, "Предельная ошибка меньше найденной или неотличима от неё.");
        }

        if (best.C == 0)
        {
            return Failure(FitStatus.NumericalLimit, "Амплитуда не определяется с доступной точностью.");
        }

        var model = new ExponentialModel(objective.Scaling, best);
        if (!model.TryGetCoefficients(out double a, out double b))
        {
            return Failure(FitStatus.NumericalLimit, "Коэффициенты экспоненты не представимы с достаточной точностью.");
        }

        return FitResult.CreateSuccess(FitKind.Exponential, new[] { a, b },
            best.ScaledSum, objective.Scaling.YScale, model.EvaluateAt);
    }

    private static List<Bracket> FindBrackets(ExponentialObjective.Evaluation[] grid)
    {
        var brackets = new List<Bracket>();
        int first = 0;
        while (first < grid.Length)
        {
            int last = first;
            ExponentialObjective.Evaluation seed = grid[first];
            while (last + 1 < grid.Length
                && !IsClearlyLower(grid[first].ScaledSum, grid[last + 1].ScaledSum)
                && !IsClearlyLower(grid[last + 1].ScaledSum, grid[first].ScaledSum))
            {
                last++;
                seed = BetterOf(seed, grid[last]);
            }

            if (first > 0 && last + 1 < grid.Length
                && IsClearlyLower(seed.ScaledSum, grid[first - 1].ScaledSum)
                && IsClearlyLower(seed.ScaledSum, grid[last + 1].ScaledSum))
            {
                brackets.Add(new Bracket(grid[first - 1].Beta, grid[last + 1].Beta, seed));
            }

            first = last + 1;
        }

        return brackets;
    }

    private static bool IsClearlyLower(double value, double other) =>
        other - value > SseRelativeTolerance * Math.Max(value, other);

    private static ExponentialObjective.Evaluation BetterOf(
        ExponentialObjective.Evaluation left, ExponentialObjective.Evaluation right) =>
        right.ScaledSum < left.ScaledSum
            || (right.ScaledSum == left.ScaledSum && Math.Abs(right.Beta) < Math.Abs(left.Beta))
            ? right
            : left;

    private static bool AllGroupSumsAreZero(IReadOnlyList<DataPoint> points)
    {
        // Every finite double is an integer multiple of 2^-1074.
        // Sum those integers exactly to distinguish cancellation from underflow or rounding.
        const long HiddenBit = 1L << 52;
        var sums = new Dictionary<double, BigInteger>();
        foreach (DataPoint point in points)
        {
            if (point.Y == 0)
            {
                continue;
            }

            long bits = BitConverter.DoubleToInt64Bits(point.Y);
            int exponent = (int)((bits >> 52) & 0x7ff);
            long significand = bits & (HiddenBit - 1);
            if (exponent != 0)
            {
                significand += HiddenBit;
            }

            BigInteger magnitude = new BigInteger(significand) << Math.Max(0, exponent - 1);
            sums[point.X] = sums.GetValueOrDefault(point.X) + (point.Y < 0 ? -magnitude : magnitude);
        }

        return sums.Values.All(sum => sum.IsZero);
    }

    private static FitResult Failure(FitStatus status, string diagnostic) =>
        FitResult.CreateFailure(FitKind.Exponential, status, diagnostic);

    private readonly record struct Bracket(double Lower, double Upper, ExponentialObjective.Evaluation Seed);
}

public sealed class ExponentialObjective
{
    private readonly Sample[] samples;
    private readonly Sample minX;
    private readonly Sample maxX;

    private ExponentialObjective(
        Normalization normalization, Sample[] samples, Sample minX, Sample maxX, bool allYAreZero)
    {
        Scaling = normalization;
        this.samples = samples;
        this.minX = minX;
        this.maxX = maxX;
        AllYAreZero = allYAreZero;
    }

    public Normalization Scaling { get; }
    public bool HasConstantX => minX.X == maxX.X;
    public bool AllYAreZero { get; }

    public static FitStatus Create(IReadOnlyList<DataPoint>? points, out ExponentialObjective? objective)
    {
        objective = null;
        FitStatus status = Normalization.Create(points, out Normalization? normalization);
        if (normalization is null)
        {
            return status;
        }

        IReadOnlyList<DataPoint> validPoints = points!;
        var samples = new Sample[validPoints.Count];
        Sample minX = default;
        Sample maxX = default;
        bool allYAreZero = true;
        for (int i = 0; i < samples.Length; i++)
        {
            DataPoint point = validPoints[i];
            if (!normalization.TryNormalizeX(point.X, out double t)
                || !normalization.TryNormalizeY(point.Y, out double v)
                || (v == 0 && point.Y != 0))
            {
                return FitStatus.NumericalLimit;
            }

            var sample = new Sample(point.X, t, v);
            samples[i] = sample;
            if (i == 0 || sample.X < minX.X)
            {
                minX = sample;
            }

            if (i == 0 || sample.X > maxX.X)
            {
                maxX = sample;
            }

            allYAreZero &= point.Y == 0;
        }

        objective = new ExponentialObjective(normalization, samples, minX, maxX, allYAreZero);
        return FitStatus.Success;
    }

    public Evaluation Evaluate(double beta)
    {
        if (!double.IsFinite(beta))
        {
            return Failure(FitStatus.InvalidData, beta);
        }

        Sample anchor = beta < 0 ? minX : maxX;
        double exponentShift = beta * anchor.T;
        return double.IsFinite(exponentShift)
            ? EvaluateCore(beta, anchor, exponentShift)
            : Failure(FitStatus.NumericalLimit, beta);
    }

    public Evaluation EvaluateLimit(bool towardPositiveInfinity)
    {
        return towardPositiveInfinity
            ? EvaluateCore(double.PositiveInfinity, maxX, null)
            : EvaluateCore(double.NegativeInfinity, minX, null);
    }

    private Evaluation EvaluateCore(double beta, Sample anchor, double? exponentShift)
    {
        var numerator = new CompensatedSum();
        var denominator = new CompensatedSum();
        foreach (Sample sample in samples)
        {
            double z = GetBasisValue(sample, anchor, beta);
            numerator.Add(sample.V * z);
            denominator.Add(z * z);
        }

        double sumOfSquares = denominator.Value;
        double c = numerator.Value / sumOfSquares;
        if (!double.IsFinite(sumOfSquares) || sumOfSquares <= 0 || !double.IsFinite(c))
        {
            return Failure(FitStatus.NumericalLimit, beta);
        }

        var squaredError = new CompensatedSum();
        foreach (Sample sample in samples)
        {
            double z = GetBasisValue(sample, anchor, beta);
            double residual = Math.FusedMultiplyAdd(-c, z, sample.V);
            squaredError.Add(residual * residual);
        }

        double scaledSum = squaredError.Value;
        if (!double.IsFinite(scaledSum) || scaledSum < 0)
        {
            return Failure(FitStatus.NumericalLimit, beta);
        }

        return new Evaluation(FitStatus.Success, beta, scaledSum, c, exponentShift, anchor.X);
    }

    private double GetBasisValue(Sample sample, Sample anchor, double beta)
    {
        if (sample.X == anchor.X || beta == 0)
        {
            return 1;
        }

        if (double.IsInfinity(beta))
        {
            return 0;
        }

        // Compute t - tAnchor via the original gap when possible to preserve nearby X values.
        double distance = Math.Abs(sample.X - anchor.X);
        double gap = double.IsFinite(distance)
            ? distance / Scaling.XScale
            : Math.Abs(sample.T - anchor.T);
        // A negative overflow here gives the correctly saturated exp value of zero.
        return Math.Exp(-Math.Abs(beta) * gap);
    }

    private static Evaluation Failure(FitStatus status, double beta) =>
        new(status, beta, double.NaN, double.NaN, null, double.NaN);

    public sealed record Evaluation(
        FitStatus Status,
        double Beta,
        double ScaledSum,
        double C,
        double? ExponentShift,
        double AnchorX)
    {
        public bool IsValid => Status == FitStatus.Success;
    }

    private readonly record struct Sample(double X, double T, double V);

    private struct CompensatedSum
    {
        private double sum;
        private double correction;

        public readonly double Value => sum + correction;

        public void Add(double value)
        {
            double next = sum + value;
            correction += Math.Abs(sum) >= Math.Abs(value)
                ? (sum - next) + value
                : (value - next) + sum;
            sum = next;
        }
    }
}

internal sealed class ExponentialModel
{
    private const double EquationTolerance = 1e-8;

    private readonly double beta;
    private readonly double anchorX;
    private readonly double xScale;
    private readonly double amplitudeAtAnchor;
    private readonly double logAmplitudeAtAnchor;
    private readonly double c;

    internal ExponentialModel(Normalization scaling, ExponentialObjective.Evaluation evaluation)
    {
        beta = evaluation.Beta;
        anchorX = evaluation.AnchorX;
        xScale = scaling.XScale;
        c = evaluation.C;
        amplitudeAtAnchor = scaling.YScale * c;
        logAmplitudeAtAnchor = Math.Log(scaling.YScale) + Math.Log(Math.Abs(c));
    }

    internal bool TryGetCoefficients(out double a, out double b)
    {
        a = EvaluateAt(0);
        b = beta / xScale;
        if (a == 0 || !double.IsFinite(a) || !double.IsFinite(b)
            || (beta != 0 && b == 0) || amplitudeAtAnchor == 0 || !double.IsFinite(amplitudeAtAnchor))
        {
            return false;
        }

        double restoredBeta = b * xScale;
        double restoredLogAtAnchor = Math.FusedMultiplyAdd(b, anchorX, Math.Log(Math.Abs(a)));
        return Math.Abs(restoredBeta - beta) <= EquationTolerance * Math.Min(1, Math.Abs(beta))
            && Math.Abs(restoredLogAtAnchor - logAmplitudeAtAnchor) <= EquationTolerance;
    }

    internal double EvaluateAt(double x)
    {
        double exponent = GetExponent(x);
        if (exponent == 0)
        {
            return amplitudeAtAnchor;
        }

        double factor = Math.Exp(exponent);
        if (double.IsNormal(amplitudeAtAnchor) && double.IsNormal(factor))
        {
            return amplitudeAtAnchor * factor;
        }

        return Math.CopySign(Math.Exp(logAmplitudeAtAnchor + exponent), c);
    }

    private double GetExponent(double x)
    {
        if (beta == 0 || x == anchorX)
        {
            return 0;
        }

        // beta * (x - anchorX) / xScale is equivalent to beta * t - M.
        double offset = x - anchorX;
        if (!double.IsFinite(offset))
        {
            return ScaleExponent(x * 0.5 - anchorX * 0.5, 1);
        }

        double normalizedOffset = offset / xScale;
        return double.IsNormal(normalizedOffset)
            ? beta * normalizedOffset
            : ScaleExponent(offset, 0);
    }

    private double ScaleExponent(double offset, int extraOffsetPower)
    {
        // Keep the product with beta representable even when offset / xScale is not.
        int betaPower = Math.ILogB(Math.Abs(beta));
        int scalePower = Math.ILogB(xScale);
        int offsetPower = Math.ILogB(Math.Abs(offset));
        double betaMantissa = Math.ScaleB(beta, -betaPower);
        double offsetMantissa = Math.ScaleB(offset, -offsetPower);
        double scaleMantissa = Math.ScaleB(xScale, -scalePower);
        return Math.ScaleB(betaMantissa * offsetMantissa / scaleMantissa,
            betaPower + offsetPower + extraOffsetPower - scalePower);
    }
}
