using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mnk.App.Controls.Plotting;
using Mnk.App.Models;
using Mnk.App.Services.Plotting;
using Mnk.App.ViewModels;

namespace Mnk.App.Controls;

public partial class ApproximationPlot : UserControl
{
    private readonly ScottPlotPresenter presenter;
    private MainViewModel? model;
    private bool released;

    public ApproximationPlot()
    {
        InitializeComponent();
        presenter = new ScottPlotPresenter(PlotControl);
        PlotControl.PreviewMouseWheel += OnPlotMouseWheel;
        PlotControl.Menu?.Clear();
        PlotControl.Menu?.Add("Сброс масштаба", _ => OnGraphViewResetRequested(this, EventArgs.Empty));
        Loaded += (_, _) =>
        {
            PlotControl.Plot.ScaleFactor = PlotControl.DetectDisplayScale();
            Attach(DataContext as MainViewModel);
        };
        Unloaded += (_, _) => Detach();
        DataContextChanged += (_, args) =>
        {
            if (IsLoaded)
            {
                Attach(args.NewValue as MainViewModel);
            }
        };
    }

    private void OnPlotMouseWheel(object sender, MouseWheelEventArgs args)
    {
        double zoom = Math.Pow(1.15, args.Delta / 120.0);
        PlotControl.Plot.Axes.Zoom(zoom, zoom);
        PlotControl.Refresh();
        args.Handled = true;
    }

    internal void Release()
    {
        if (released)
        {
            return;
        }

        released = true;
        Detach();
        PlotControl.Visibility = Visibility.Hidden;
        if ((object)PlotControl is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else
        {
            PlotControl.Plot.Dispose();
        }
    }

    private void Attach(MainViewModel? next)
    {
        if (released)
        {
            return;
        }

        Detach();
        model = next;
        if (model is not null)
        {
            model.PropertyChanged += OnModelChanged;
            model.CurveVisibilityChanged += OnCurveVisibilityChanged;
            model.GraphViewResetRequested += OnGraphViewResetRequested;
        }

        UpdateData();
    }

    private void Detach()
    {
        if (model is not null)
        {
            model.PropertyChanged -= OnModelChanged;
            model.CurveVisibilityChanged -= OnCurveVisibilityChanged;
            model.GraphViewResetRequested -= OnGraphViewResetRequested;
            model = null;
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (ReferenceEquals(sender, model) && args.PropertyName == nameof(MainViewModel.GraphSnapshot))
        {
            UpdateData();
        }
    }

    private void UpdateData()
    {
        Dispatcher.VerifyAccess();
        if (model is not { } current)
        {
            var empty = new PlotData(new PlotSeries([], []), new Dictionary<FitKind, PlotSeries>());
            ShowPlotState(presenter.ReplaceData(empty, PlotVisibility.AllVisible));
            return;
        }

        PlotSnapshot snapshot = current.GraphSnapshot;
        PlotData data = PlotDataBuilder.Build(snapshot);
        if (ReferenceEquals(current, model) && snapshot.DataVersion == current.DataVersion
            && snapshot.Fits == current.GraphSnapshot.Fits)
        {
            ShowPlotState(presenter.ReplaceData(data, current.GraphSnapshot.Visibility));
        }
    }

    private void OnCurveVisibilityChanged(FitKind kind, bool visible) =>
        ShowPlotState(presenter.SetVisibility(kind, visible));

    private void OnGraphViewResetRequested(object? sender, EventArgs args) =>
        ShowPlotState(presenter.ResetView());

    private void ShowPlotState(bool canRender)
    {
        PlotControl.Visibility = canRender ? Visibility.Visible : Visibility.Hidden;
        string? message = !canRender ? "Координаты невозможно отобразить при текущем масштабе."
            : model?.GraphSnapshot.Points.IsEmpty != false ? "Добавьте исходные точки." : null;
        PlotMessage.Text = message ?? string.Empty;
        PlotMessage.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
