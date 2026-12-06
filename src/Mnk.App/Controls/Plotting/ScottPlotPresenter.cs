using System.Globalization;
using System.Windows.Media;
using System.Windows;
using Mnk.App.Models;
using Mnk.App.Resources;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using ScottPlot.WPF;
using ScottPlot;
using Color = ScottPlot.Color;

namespace Mnk.App.Controls.Plotting;

internal sealed class ScottPlotPresenter
{
    private const double Margin = 0.05;
    private const double AxisHeadroom = double.MaxValue / 16;
    private const double MinimumSpan = 1e-280;
    private const double MaximumRelativeDistance = float.MaxValue / 1e6;
    private readonly WpfPlot control;
    private readonly ScottPlotStyle style;
    private readonly Dictionary<FitKind, (Scatter Scatter, AxisLimits Bounds)> curves = new();
    private (Scatter Scatter, AxisLimits Bounds)? observations;

    public ScottPlotPresenter(WpfPlot control)
    {
        this.control = control;
        style = new ScottPlotStyle(control);
        control.Plot.Axes.Margins(Margin, Margin);
        style.Apply(control.Plot);
    }

    public bool ReplaceData(PlotData data, PlotVisibility visibility)
    {
        control.Plot.Clear();
        observations = null;
        curves.Clear();
        if (data.Observations.X.Length != 0 || data.Curves.Count != 0)
        {
            style.AddZeroAxes(control.Plot);
        }

        foreach (var (kind, series) in data.Curves)
        {
            var curve = AddSeries(series, style.GetCurveColor(kind));
            style.ApplyCurve(curve.Scatter);
            curve.Scatter.IsVisible = visibility[kind];
            curves.Add(kind, curve);
        }

        if (data.Observations.X.Length != 0)
        {
            var points = AddSeries(data.Observations, style.ObservationColor);
            style.ApplyObservations(points.Scatter);
            observations = points;
        }

        return Render(autoScale: true);
    }

    public bool SetVisibility(FitKind kind, bool visible)
    {
        if (curves.TryGetValue(kind, out var curve))
        {
            curve.Scatter.IsVisible = visible;
        }

        return Render(autoScale: false);
    }

    public bool ResetView() => Render(autoScale: true);

    private (Scatter Scatter, AxisLimits Bounds) AddSeries(
        PlotSeries series, Color color)
    {
        double minX = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;
        for (int index = 0; index < series.X.Length; index++)
        {
            double y = series.Y[index];
            if (double.IsFinite(y))
            {
                minX = Math.Min(minX, series.X[index]);
                maxX = Math.Max(maxX, series.X[index]);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        }

        Scatter scatter = control.Plot.Add.Scatter(series.X, series.Y, color);
        return (scatter, new AxisLimits(minX, maxX, minY, maxY));
    }

    private bool Render(bool autoScale)
    {
        var visible = curves.Values.Where(series => series.Scatter.IsVisible).ToList();
        if (observations is { } points)
        {
            visible.Add(points);
        }

        AxisManager axes = control.Plot.Axes;
        if (visible.Count == 0)
        {
            if (autoScale)
            {
                axes.SetLimits(-10, 10, -10, 10);
            }
        }
        else
        {
            var bounds = new AxisLimits(
                visible.Min(series => series.Bounds.Left), visible.Max(series => series.Bounds.Right),
                visible.Min(series => series.Bounds.Bottom), visible.Max(series => series.Bounds.Top));
            if (!CanScale(bounds.Left, bounds.Right) || !CanScale(bounds.Bottom, bounds.Top))
            {
                return false;
            }

            if (autoScale)
            {
                axes.AutoScale(visible.Select(series => (IPlottable)series.Scatter));
                AxisLimits limits = axes.GetLimits();
                var (left, right) = KeepUsableRange(bounds.Left, bounds.Right, limits.Left, limits.Right);
                var (bottom, top) = KeepUsableRange(bounds.Bottom, bounds.Top, limits.Bottom, limits.Top);
                axes.SetLimits(left, right, bottom, top);
            }
            else
            {
                AxisLimits limits = axes.GetLimits();
                if (!FitsCurrentScale(bounds.Left, bounds.Right, limits.Left, limits.Right)
                    || !FitsCurrentScale(bounds.Bottom, bounds.Top, limits.Bottom, limits.Top))
                {
                    return false;
                }
            }
        }

        control.Refresh();
        return true;
    }

    private static bool CanScale(double min, double max) =>
        min <= max && Math.Abs(min) <= AxisHeadroom && Math.Abs(max) <= AxisHeadroom;

    private static (double Min, double Max) KeepUsableRange(
        double min, double max, double automaticMin, double automaticMax)
    {
        double magnitude = Math.Max(Math.Abs(min), Math.Abs(max));
        double minSpan = Math.Max(magnitude * 1e-12, MinimumSpan);
        if (automaticMin < min && automaticMax > max && automaticMax - automaticMin >= minSpan
            && CanScale(automaticMin, automaticMax))
        {
            return (automaticMin, automaticMax);
        }

        double padding = min == max
            ? Math.Max(magnitude == 0 ? 1 : magnitude * Margin, minSpan)
            : Math.Max((max - min) * Margin, minSpan);

        return (min - padding, max + padding);
    }

    private static bool FitsCurrentScale(double min, double max, double axisMin, double axisMax)
    {
        double span = axisMax - axisMin;
        double distance = Math.Max(Math.Abs(min - axisMin), Math.Abs(max - axisMax));
        return span > 0 && double.IsFinite(span) && distance / span <= MaximumRelativeDistance;
    }
}

internal sealed class ScottPlotStyle(FrameworkElement resources)
{
    private const string FontName = "Segoe UI";
    private static readonly CultureInfo TickCulture = CultureInfo.GetCultureInfo("ru-RU");

    private readonly Color surface = ReadColor(resources, "SurfaceBrush", System.Windows.Media.Colors.White);
    private readonly Color grid = ReadColor(resources, "PlotGridBrush", PlotColors.Grid);
    private readonly Color zeroAxis = ReadColor(resources, "PlotZeroAxisBrush", PlotColors.ZeroAxis);
    private readonly Color axisText = ReadColor(resources, "PlotAxisTextBrush", PlotColors.AxisText);

    public Color ObservationColor { get; } = ReadColor(resources, "ObservationsPlotBrush", PlotColors.Observations);

    public Color GetCurveColor(FitKind kind) =>
        ReadColor(resources, $"{kind}PlotBrush", PlotColors.ForFit(kind));

    public void Apply(Plot plot)
    {
        plot.FigureBackground.Color = surface;
        plot.DataBackground.Color = surface;
        plot.Grid.MajorLineColor = grid;
        plot.Grid.MajorLineWidth = 0.8f;
        plot.Grid.MinorLineWidth = 0;
        plot.Grid.IsBeneathPlottables = true;
        plot.HideLegend();

        ConfigureAxis(plot.Axes.Bottom, minimumSize: 33);
        ConfigureAxis(plot.Axes.Left, minimumSize: 42);
        ConfigureAxis(plot.Axes.Top, minimumSize: 24);
        ConfigureAxis(plot.Axes.Right, minimumSize: 24);

        plot.Axes.Bottom.TickGenerator = CreateTicks(minimumSpacing: 62);
        plot.Axes.Left.TickGenerator = CreateTicks(minimumSpacing: 44);
        plot.XLabel("x");
        plot.YLabel("y");
        plot.Axes.Left.Label.Rotation = 0;
    }

    public void AddZeroAxes(Plot plot)
    {
        var vertical = plot.Add.VerticalLine(0);
        vertical.LineWidth = 1.13f;
        vertical.Color = zeroAxis;
        vertical.EnableAutoscale = false;
        var horizontal = plot.Add.HorizontalLine(0);
        horizontal.LineWidth = 1.13f;
        horizontal.Color = zeroAxis;
        horizontal.EnableAutoscale = false;
    }

    public void ApplyObservations(Scatter scatter)
    {
        scatter.LineWidth = 0;
        scatter.MarkerSize = 6;
        scatter.MarkerShape = MarkerShape.FilledCircle;
        scatter.MarkerStyle.OutlineColor = surface;
        scatter.MarkerStyle.OutlineWidth = 1;
    }

    public void ApplyCurve(Scatter scatter)
    {
        scatter.LineWidth = 2;
        scatter.LinePattern = LinePattern.Solid;
        scatter.MarkerSize = 0;
    }

    private void ConfigureAxis(IAxis axis, float minimumSize)
    {
        axis.MinimumSize = minimumSize;
        axis.FrameLineStyle.Color = grid;
        axis.FrameLineStyle.Width = 0.8f;
        axis.MajorTickStyle.Length = 0;
        axis.MinorTickStyle.Length = 0;
        axis.TickLabelStyle.ForeColor = axisText;
        axis.TickLabelStyle.FontName = FontName;
        axis.TickLabelStyle.FontSize = 13.33f;
        axis.TickLabelStyle.Bold = false;
        axis.Label.ForeColor = axisText;
        axis.Label.FontName = FontName;
        axis.Label.FontSize = 14.67f;
        axis.Label.Bold = false;
    }

    private static NumericAutomatic CreateTicks(float minimumSpacing) => new()
    {
        MinimumTickSpacing = minimumSpacing,
        LabelFormatter = value => value == 0 ? "0" : value.ToString("G", TickCulture).Replace('-', '−'),
    };

    private static Color ReadColor(FrameworkElement resources, string key, System.Windows.Media.Color fallback)
    {
        System.Windows.Media.Color color = resources.TryFindResource(key) is SolidColorBrush brush
            ? brush.Color
            : fallback;

        return new Color(color.R, color.G, color.B, color.A);
    }
}
