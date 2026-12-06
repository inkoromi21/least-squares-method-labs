using System.Windows.Media;
using Mnk.App.Models;

namespace Mnk.App.Resources;

public static class PlotColors
{
    public static Color Grid { get; } = Color.FromRgb(0xE1, 0xE3, 0xE5);
    public static Color ZeroAxis { get; } = Color.FromRgb(0x88, 0x8F, 0x95);
    public static Color AxisText { get; } = Color.FromRgb(0x6D, 0x74, 0x7A);
    public static Color Observations { get; } = Color.FromRgb(0x35, 0x41, 0x4D);
    public static Color Linear { get; } = Color.FromRgb(0x09, 0x6B, 0xD9);
    public static Color Quadratic { get; } = Color.FromRgb(0xE2, 0x9A, 0x37);
    public static Color Cubic { get; } = Color.FromRgb(0x31, 0x9B, 0x78);
    public static Color Exponential { get; } = Color.FromRgb(0x94, 0x62, 0xCB);

    public static Color ForFit(FitKind kind) => kind switch
    {
        FitKind.Linear => Linear,
        FitKind.Quadratic => Quadratic,
        FitKind.Cubic => Cubic,
        FitKind.Exponential => Exponential,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
