using System.Globalization;
using System.Text;
using Mnk.App.Models;

namespace Mnk.App.Services.Formatting;

public static class EquationFormatter
{
    public const int MinDecimalPlaces = 0;
    public const int MaxDecimalPlaces = 15;

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly string[] PolynomialFactors = ["", "·x", "·x²", "·x³"];

    public static string Format(FitResult fit, int decimalPlaces)
    {
        ArgumentNullException.ThrowIfNull(fit);
        ArgumentOutOfRangeException.ThrowIfLessThan(decimalPlaces, MinDecimalPlaces);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimalPlaces, MaxDecimalPlaces);
        if (!fit.HasModel)
        {
            throw new ArgumentException("Для уравнения требуется рассчитанная модель.", nameof(fit));
        }

        IReadOnlyList<double> coefficients = fit.Coefficients;
        if (fit.Kind == FitKind.Exponential)
        {
            string a = FormatSigned(coefficients[0], decimalPlaces);
            string b = FormatSigned(coefficients[1], decimalPlaces);
            return $"y = {a}·e^({b}·x)";
        }

        var equation = new StringBuilder("y = ");
        bool hasTerm = false;
        for (int degree = 0; degree < coefficients.Count; degree++)
        {
            double coefficient = coefficients[degree];
            if (coefficient == 0)
            {
                continue;
            }

            if (hasTerm)
            {
                equation.Append(coefficient < 0 ? " - " : " + ");
            }
            else if (coefficient < 0)
            {
                equation.Append('-');
            }

            equation.Append(FormatMagnitude(Math.Abs(coefficient), decimalPlaces));
            equation.Append(PolynomialFactors[degree]);
            hasTerm = true;
        }

        if (!hasTerm)
        {
            equation.Append(FormatMagnitude(0, decimalPlaces));
        }

        return equation.ToString();
    }

    private static string FormatSigned(double value, int decimalPlaces)
    {
        string magnitude = FormatMagnitude(Math.Abs(value), decimalPlaces);
        return value < 0 ? "-" + magnitude : magnitude;
    }

    private static string FormatMagnitude(double value, int decimalPlaces)
    {
        string fixedText = value.ToString($"F{decimalPlaces}", Russian);
        if (value >= 1e15 || (value != 0 && fixedText.All(character => character is '0' or ',')))
        {
            return value.ToString($"E{decimalPlaces}", Russian);
        }

        return fixedText;
    }
}
