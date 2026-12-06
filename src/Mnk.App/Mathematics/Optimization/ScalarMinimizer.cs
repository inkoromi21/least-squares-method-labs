namespace Mnk.App.Mathematics.Optimization;

public static class ScalarMinimizer
{
    public const double DefaultAbsoluteTolerance = 1e-10;
    public const double DefaultRelativeTolerance = 1e-10;
    public const int DefaultMaxIterations = 128;
    private const double GoldenFraction = 0.3819660112501051; // (3 - sqrt(5)) / 2

    public static ScalarMinimumResult Minimize(
        Func<double, double>? objective,
        double lowerBound,
        double upperBound,
        double absoluteTolerance = DefaultAbsoluteTolerance,
        double relativeTolerance = DefaultRelativeTolerance,
        int maxIterations = DefaultMaxIterations)
    {
        if (objective is null
            || !double.IsFinite(lowerBound) || !double.IsFinite(upperBound) || lowerBound >= upperBound
            || !double.IsFinite(absoluteTolerance) || absoluteTolerance < 0
            || !double.IsFinite(relativeTolerance) || relativeTolerance < 0
            || maxIterations <= 0)
        {
            return new(double.NaN, double.NaN, 0, 0, ScalarMinimumStatus.InvalidInput);
        }

        double firstInterior = Math.BitIncrement(lowerBound);
        if (firstInterior >= upperBound)
        {
            return new(double.NaN, double.NaN, 0, 0, ScalarMinimumStatus.PrecisionLimit);
        }

        double argument = Math.Clamp(Interpolate(lowerBound, upperBound, GoldenFraction),
            firstInterior, Math.BitDecrement(upperBound));
        double value = objective(argument);
        if (!double.IsFinite(value))
        {
            return new(double.NaN, double.NaN, 0, 1, ScalarMinimumStatus.NonFiniteValue);
        }

        var best = new Sample(argument, value);
        Sample second = best;
        Sample third = best;
        double previousMovement = 0;
        double lastStep = 0;
        int iterations = 0;

        while (true)
        {
            double x = best.Argument;
            double tolerance = Math.FusedMultiplyAdd(relativeTolerance, Math.Abs(x), absoluteTolerance);
            double leftDistance = x - lowerBound;
            double rightDistance = upperBound - x;
            double radius = 2 * tolerance;
            // Compare half distances if doubling the tolerance overflows.
            bool withinTolerance = double.IsFinite(radius)
                ? Math.Max(leftDistance, rightDistance) <= radius
                : Math.Max(x * 0.5 - lowerBound * 0.5, upperBound * 0.5 - x * 0.5) <= tolerance;
            if (withinTolerance)
            {
                return new(x, best.Value, iterations, 1L + iterations, ScalarMinimumStatus.Converged);
            }

            if (iterations == maxIterations)
            {
                return new(x, best.Value, iterations, 1L + iterations, ScalarMinimumStatus.IterationLimit);
            }

            bool towardUpper = rightDistance > leftDistance;
            double step = ParabolicStep(best, second, third);
            double proposal = x + step;
            if (Math.Abs(step) < 0.5 * Math.Abs(previousMovement)
                && proposal != x && IsInterior(proposal, lowerBound, upperBound)
                && proposal - lowerBound >= tolerance && upperBound - proposal >= tolerance)
            {
                previousMovement = lastStep;
                towardUpper = proposal > x;
            }
            else
            {
                double fartherBound = towardUpper ? upperBound : lowerBound;
                previousMovement = fartherBound - x;
                proposal = Interpolate(x, fartherBound, GoldenFraction);
            }

            double candidate = FindInteriorTrial(x, proposal, towardUpper, lowerBound, upperBound, tolerance);
            if (double.IsNaN(candidate))
            {
                return new(x, best.Value, iterations, 1L + iterations, ScalarMinimumStatus.PrecisionLimit);
            }

            lastStep = candidate - x;
            iterations++;
            double candidateValue = objective(candidate);
            if (!double.IsFinite(candidateValue))
            {
                return new(x, best.Value, iterations, 1L + iterations, ScalarMinimumStatus.NonFiniteValue);
            }

            var sample = new Sample(candidate, candidateValue);
            if (candidateValue <= best.Value)
            {
                if (candidate < x)
                {
                    upperBound = x;
                }
                else
                {
                    lowerBound = x;
                }

                third = second;
                second = best;
                best = sample;
            }
            else
            {
                if (candidate < x)
                {
                    lowerBound = candidate;
                }
                else
                {
                    upperBound = candidate;
                }

                if (candidateValue <= second.Value || second.Argument == x)
                {
                    third = second;
                    second = sample;
                }
                else if (candidateValue <= third.Value || third.Argument == x || third.Argument == second.Argument)
                {
                    third = sample;
                }
            }
        }
    }

    private static double ParabolicStep(Sample best, Sample second, Sample third)
    {
        if (best.Argument == second.Argument || best.Argument == third.Argument || second.Argument == third.Argument)
        {
            return double.NaN;
        }

        double toSecond = best.Argument - second.Argument;
        double toThird = best.Argument - third.Argument;
        double r = toSecond * (best.Value - third.Value);
        double q = toThird * (best.Value - second.Value);
        double numerator = toThird * q - toSecond * r;
        double denominator = 2 * (r - q);
        bool samplesOnSameSide = (toSecond > 0) == (toThird > 0);
        // The denominator has the sign of curvature times (x - w)(x - v)(v - w).
        bool positiveDenominatorForConvex = samplesOnSameSide == (third.Argument > second.Argument);
        // A nonpositive curvature or an unrepresentable parabola falls back to the golden step.
        if (!double.IsFinite(numerator) || !double.IsFinite(denominator)
            || denominator == 0 || (denominator > 0) != positiveDenominatorForConvex)
        {
            return double.NaN;
        }

        return numerator / denominator;
    }

    private static double FindInteriorTrial(
        double x, double proposal, bool towardUpper, double lowerBound, double upperBound, double tolerance)
    {
        if (Math.Abs(proposal - x) >= tolerance && proposal != x && IsInterior(proposal, lowerBound, upperBound))
        {
            return proposal;
        }

        double adjusted = towardUpper ? x + tolerance : x - tolerance;
        if (adjusted != x && IsInterior(adjusted, lowerBound, upperBound))
        {
            return adjusted;
        }

        if (proposal != x && IsInterior(proposal, lowerBound, upperBound))
        {
            return proposal;
        }

        double above = Math.BitIncrement(x);
        double below = Math.BitDecrement(x);
        double preferred = towardUpper ? above : below;
        double alternative = towardUpper ? below : above;
        if (IsInterior(preferred, lowerBound, upperBound))
        {
            return preferred;
        }

        return IsInterior(alternative, lowerBound, upperBound) ? alternative : double.NaN;
    }

    private static double Interpolate(double from, double to, double fraction)
    {
        double distance = to - from;
        return double.IsFinite(distance)
            ? Math.FusedMultiplyAdd(fraction, distance, from)
            : Math.FusedMultiplyAdd(1 - fraction, from, fraction * to);
    }

    private static bool IsInterior(double x, double lowerBound, double upperBound) =>
        x > lowerBound && x < upperBound;

    private readonly record struct Sample(double Argument, double Value);
}

public enum ScalarMinimumStatus
{
    InvalidInput,
    Converged,
    NonFiniteValue,
    IterationLimit,
    PrecisionLimit
}

public readonly record struct ScalarMinimumResult(
    double Argument,
    double Value,
    int Iterations,
    long FunctionEvaluations,
    ScalarMinimumStatus Status);
