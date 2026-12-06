using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using Mnk.App.Mathematics;
using Mnk.App.Models;
using Mnk.App.Services.Data;
using Mnk.App.Services.Formatting;

namespace Mnk.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly PointCollectionService points = new();
    private readonly Func<bool>? commitPointEdit;
    private readonly Func<PointGenerationOptions?>? requestGeneration;
    private readonly Func<bool>? confirmReplacement;
    private readonly RelayCommand calculateCommand;
    private readonly RelayCommand deletePointCommand;
    private readonly RelayCommand importExcelCommand;
    private readonly RelayCommand importGoogleSheetsCommand;
    private ObservableCollection<PointRowViewModel> rowItems = new();
    private PointRowViewModel[] selectedRows = [];
    private bool removingSelection;
    private CancellationTokenSource? activeImport;
    private InputValidationResult? inputError;
    private ImportError? importError;
    private bool isCalculating;
    private string decimalPlacesText = "3";

    public MainViewModel(
        Func<bool>? commitPointEdit = null,
        Func<PointGenerationOptions?>? requestGeneration = null,
        Func<CancellationToken, Task<ImportResult?>>? importExcel = null,
        Func<CancellationToken, Task<ImportResult?>>? importGoogleSheets = null,
        Func<bool>? confirmReplacement = null)
    {
        this.commitPointEdit = commitPointEdit;
        this.requestGeneration = requestGeneration;
        this.confirmReplacement = confirmReplacement;
        rowItems.Add(CreateRow(points.Rows[0], 0));
        Rows = new ReadOnlyObservableCollection<PointRowViewModel>(rowItems);

        calculateCommand = new RelayCommand(async () => await CalculateAsync(), () => !IsCalculating);
        deletePointCommand = new RelayCommand(DeleteSelectedPoints, () => selectedRows.Any(row => !IsEditorRow(row)));
        ClearCommand = new RelayCommand(Clear);
        GeneratePointsCommand = new RelayCommand(GeneratePoints, () => requestGeneration is not null);
        importExcelCommand = CreateImportCommand(importExcel);
        importGoogleSheetsCommand = CreateImportCommand(importGoogleSheets);
        ToggleLinearCommand = CreateVisibilityCommand(FitKind.Linear);
        ToggleQuadraticCommand = CreateVisibilityCommand(FitKind.Quadratic);
        ToggleCubicCommand = CreateVisibilityCommand(FitKind.Cubic);
        ToggleExponentialCommand = CreateVisibilityCommand(FitKind.Exponential);
        ResetGraphViewCommand = new RelayCommand(() => GraphViewResetRequested?.Invoke(this, EventArgs.Empty));

        ((INotifyCollectionChanged)points.Rows).CollectionChanged += OnRowsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<FitKind, bool>? CurveVisibilityChanged;
    public event EventHandler? GraphViewResetRequested;

    public ReadOnlyObservableCollection<PointRowViewModel> Rows { get; private set; }
    public int FilledPointCount => GraphSnapshot.Points.Length + InvalidRows.Count;
    public IReadOnlyList<PointRowViewModel> InvalidRows { get; private set; } = Array.Empty<PointRowViewModel>();
    public IReadOnlyList<FitResultViewModel> Results { get; private set; } = Array.Empty<FitResultViewModel>();
    public FitResultViewModel? LinearResult => Results.Count == 0 ? null : Results[0];
    public FitResultViewModel? QuadraticResult => Results.Count == 0 ? null : Results[1];
    public FitResultViewModel? CubicResult => Results.Count == 0 ? null : Results[2];
    public FitResultViewModel? ExponentialResult => Results.Count == 0 ? null : Results[3];
    public PlotSnapshot GraphSnapshot { get; private set; } =
        new(0, ImmutableArray<DataPoint>.Empty, ImmutableArray<FitResult>.Empty, PlotVisibility.AllVisible);
    public long DataVersion => GraphSnapshot.DataVersion;

    public bool IsLinearVisible => GraphSnapshot.Visibility.Linear;
    public bool IsQuadraticVisible => GraphSnapshot.Visibility.Quadratic;
    public bool IsCubicVisible => GraphSnapshot.Visibility.Cubic;
    public bool IsExponentialVisible => GraphSnapshot.Visibility.Exponential;
    public bool IsCalculating => isCalculating;
    public bool IsImporting => activeImport is not null;

    public InputValidationResult? InputError
    {
        get => inputError;
        private set => Set(ref inputError, value);
    }

    public ImportError? ImportError
    {
        get => importError;
        private set => Set(ref importError, value);
    }

    public void SetSelectedRows(IEnumerable<PointRowViewModel> selection)
    {
        selectedRows = selection.ToArray();
        deletePointCommand.NotifyCanExecuteChanged();
    }

    public int DecimalPlaces { get; private set; } = 3;

    public string DecimalPlacesText
    {
        get => decimalPlacesText;
        set
        {
            if (!Set(ref decimalPlacesText, value ?? string.Empty))
            {
                return;
            }

            if (TryReadDecimalPlaces(out int precision) && precision != DecimalPlaces)
            {
                DecimalPlaces = precision;
                foreach (FitResultViewModel result in Results)
                {
                    result.FormatEquation(precision);
                }

                OnPropertyChanged(nameof(DecimalPlaces));
            }

            OnPropertyChanged(nameof(PrecisionError));
        }
    }

    public string? PrecisionError => TryReadDecimalPlaces(out _)
        ? null
        : $"Введите целое число от {EquationFormatter.MinDecimalPlaces} до {EquationFormatter.MaxDecimalPlaces}.";

    public ICommand CalculateCommand => calculateCommand;
    public ICommand ClearCommand { get; }
    public ICommand DeletePointCommand => deletePointCommand;
    public ICommand GeneratePointsCommand { get; }
    public ICommand ImportExcelCommand => importExcelCommand;
    public ICommand ImportGoogleSheetsCommand => importGoogleSheetsCommand;
    public ICommand ToggleLinearCommand { get; }
    public ICommand ToggleQuadraticCommand { get; }
    public ICommand ToggleCubicCommand { get; }
    public ICommand ToggleExponentialCommand { get; }
    public ICommand ResetGraphViewCommand { get; }

    public void AppendClipboardText(string? text)
    {
        if (FinishPointEdit())
        {
            SetInputResult(points.AppendClipboardText(text));
        }
    }

    private async Task CalculateAsync()
    {
        SetCalculating(true);
        long? version = null;
        IReadOnlyList<FitResult>? completed = null;
        bool failed = false;
        try
        {
            if (!TryPrepareCalculation(out IReadOnlyList<DataPoint> snapshot))
            {
                return;
            }

            version = DataVersion;
            completed = await Task.Run(() => ApproximationService.FitAll(snapshot)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Trace.TraceError("Ошибка расчёта МНК: {0}", exception);
            failed = true;
        }
        finally
        {
            if (dispatcher.CheckAccess())
            {
                CompleteCalculation(version, completed, failed);
            }
            else
            {
                await dispatcher.InvokeAsync(() => CompleteCalculation(version, completed, failed));
            }
        }
    }

    private bool TryPrepareCalculation(out IReadOnlyList<DataPoint> snapshot)
    {
        snapshot = Array.Empty<DataPoint>();
        InputError = null;
        if (!FinishPointEdit())
        {
            return false;
        }

        if (InvalidRows.Count != 0)
        {
            PointRowViewModel first = InvalidRows[0];
            InputError = InputValidationResult.Failure(first.XError ?? first.YError!, first.RowNumber,
                first.XError is null ? nameof(PointRowViewModel.Y) : nameof(PointRowViewModel.X));
            return false;
        }

        if (FilledPointCount == 0)
        {
            InputError = InputValidationResult.Failure("Добавьте хотя бы одну точку.");
            return false;
        }

        if (!TryReadDecimalPlaces(out _))
        {
            return false;
        }

        InputValidationResult validation = points.CreateSnapshot(out snapshot);
        SetInputResult(validation);
        return validation.IsValid;
    }

    private void CompleteCalculation(long? version, IReadOnlyList<FitResult>? completed, bool failed)
    {
        try
        {
            if (version is not null && version != DataVersion)
            {
                return;
            }

            if (failed)
            {
                InputError = InputValidationResult.Failure("Не удалось выполнить расчёт.");
            }
            else if (completed is not null)
            {
                PlotVisibility visibility = GraphSnapshot.Visibility;
                Results = Array.AsReadOnly(completed.Select(fit =>
                    new FitResultViewModel(fit, DecimalPlaces, visibility[fit.Kind])).ToArray());
                GraphSnapshot = GraphSnapshot with { Fits = completed.Where(fit => fit.HasModel).ToImmutableArray() };
                NotifyResultsChanged();
                OnPropertyChanged(nameof(GraphSnapshot));
            }
        }
        finally
        {
            SetCalculating(false);
        }
    }

    private bool IsEditorRow(PointRowViewModel row) => ReferenceEquals(rowItems[^1], row);

    internal void DiscardEmptyRow(PointRowViewModel row)
    {
        if (!row.IsFilled)
        {
            points.RemoveRow(rowItems.IndexOf(row));
        }
    }

    private void DeleteSelectedPoints()
    {
        if (!FinishPointEdit())
        {
            return;
        }

        var selection = selectedRows.ToHashSet();
        int[] indices = rowItems.Select((row, index) => (row, index))
            .Where(item => selection.Contains(item.row) && !IsEditorRow(item.row))
            .Select(item => item.index)
            .Reverse()
            .ToArray();
        if (indices.Length <= 1)
        {
            if (indices.Length == 1)
            {
                points.RemoveRow(indices[0]);
            }
            return;
        }

        removingSelection = true;
        try
        {
            foreach (int index in indices)
            {
                points.RemoveRow(index);
            }
        }
        finally
        {
            removingSelection = false;
            RebuildRows();
            UpdatePointState();
        }
    }

    private void GeneratePoints()
    {
        if (!FinishPointEdit())
        {
            return;
        }

        long version = DataVersion;
        if (requestGeneration?.Invoke() is not { } options || version != DataVersion)
        {
            return;
        }

        InputValidationResult validation = new RandomPointGenerator().Generate(options, out var generated);
        if (!validation.IsValid)
        {
            SetInputResult(validation);
        }
        else if (ConfirmReplacement() && version == DataVersion)
        {
            SetInputResult(points.ReplaceAll(generated));
        }
    }

    private RelayCommand CreateImportCommand(Func<CancellationToken, Task<ImportResult?>>? import) =>
        import is null
            ? new RelayCommand(() => { }, () => false)
            : new RelayCommand(async () => await ImportAsync(import), () => !IsImporting);

    private async Task ImportAsync(Func<CancellationToken, Task<ImportResult?>> import)
    {
        if (!FinishPointEdit())
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        long version = DataVersion;
        activeImport = operation;
        ImportError = null;
        NotifyImportStateChanged();

        ImportResult? result = null;
        ImportError? error = null;
        try
        {
            result = await import(operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Trace.TraceError("Ошибка импорта точек: {0}", exception);
            error = new ImportError("Не удалось импортировать точки.");
        }
        finally
        {
            if (dispatcher.CheckAccess())
            {
                CompleteImport(operation, version, result, error);
            }
            else
            {
                await dispatcher.InvokeAsync(() => CompleteImport(operation, version, result, error));
            }
        }
    }

    private void CompleteImport(CancellationTokenSource operation, long version, ImportResult? result, ImportError? error)
    {
        if (!ReferenceEquals(activeImport, operation))
        {
            return;
        }

        try
        {
            if (version != DataVersion || operation.IsCancellationRequested)
            {
                return;
            }

            if (result is { IsSuccess: true })
            {
                if (!ConfirmReplacement() || version != DataVersion
                    || !ReferenceEquals(activeImport, operation) || operation.IsCancellationRequested)
                {
                    return;
                }

                InputValidationResult validation = points.ReplaceAll(result.Points);
                if (!validation.IsValid)
                {
                    error = new ImportError(validation.ErrorMessage!, validation.RowNumber, validation.ColumnName);
                }
            }

            ImportError = error ?? result?.Error;
        }
        finally
        {
            if (ReferenceEquals(activeImport, operation))
            {
                activeImport = null;
                NotifyImportStateChanged();
            }
        }
    }

    private bool ConfirmReplacement() => FilledPointCount == 0 || confirmReplacement?.Invoke() != false;

    private void Clear()
    {
        CancellationTokenSource? operation = activeImport;
        activeImport = null;
        ImportError = null;
        points.Clear();
        if (!TryReadDecimalPlaces(out _))
        {
            DecimalPlacesText = DecimalPlaces.ToString(CultureInfo.InvariantCulture);
        }

        SetVisibility(PlotVisibility.AllVisible);
        GraphViewResetRequested?.Invoke(this, EventArgs.Empty);
        if (operation is not null)
        {
            NotifyImportStateChanged();
            operation.Cancel();
        }
    }

    private bool FinishPointEdit()
    {
        if (commitPointEdit?.Invoke() != false)
        {
            return true;
        }

        InputError = InputValidationResult.Failure("Завершите редактирование строки таблицы.");
        return false;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (removingSelection)
        {
            return;
        }

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add:
                int added = args.NewStartingIndex;
                rowItems.Add(CreateRow(points.Rows[added], added));
                break;
            case NotifyCollectionChangedAction.Remove:
                int removed = args.OldStartingIndex;
                PointRowViewModel row = rowItems[removed];
                DetachRow(row);
                rowItems.RemoveAt(removed);
                SetSelectedRows(selectedRows.Where(item => item != row));

                for (int index = removed; index < rowItems.Count; index++)
                {
                    rowItems[index].Renumber(index + 1);
                }
                break;
            default:
                RebuildRows();
                break;
        }

        UpdatePointState();
        deletePointCommand.NotifyCanExecuteChanged();
    }

    private void RebuildRows()
    {
        foreach (PointRowViewModel previous in rowItems)
        {
            DetachRow(previous);
        }

        rowItems = new ObservableCollection<PointRowViewModel>(points.Rows.Select(CreateRow));
        Rows = new ReadOnlyObservableCollection<PointRowViewModel>(rowItems);
        SetSelectedRows(Array.Empty<PointRowViewModel>());
        OnPropertyChanged(nameof(Rows));
    }

    private PointRowViewModel CreateRow(PointRow source, int index)
    {
        var row = new PointRowViewModel(source, index + 1);
        row.PropertyChanged += OnRowEdited;
        return row;
    }

    private void DetachRow(PointRowViewModel row)
    {
        row.PropertyChanged -= OnRowEdited;
        row.Detach();
    }

    private void OnRowEdited(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PointRowViewModel.X) or nameof(PointRowViewModel.Y))
        {
            if (!points.AppendEditorRowIfNeeded())
            {
                UpdatePointState();
            }
        }
    }

    private void UpdatePointState()
    {
        var validPoints = ImmutableArray.CreateBuilder<DataPoint>();
        var invalidRows = new List<PointRowViewModel>();
        foreach (PointRowViewModel row in rowItems)
        {
            if (row.ValidPoint is { } point)
            {
                validPoints.Add(point);
            }
            else if (row.IsFilled)
            {
                invalidRows.Add(row);
            }
        }

        GraphSnapshot = new PlotSnapshot(DataVersion + 1, validPoints.ToImmutable(),
            ImmutableArray<FitResult>.Empty, GraphSnapshot.Visibility);
        Results = Array.Empty<FitResultViewModel>();
        InvalidRows = invalidRows.AsReadOnly();
        InputError = null;
        ImportError = null;
        OnPropertyChanged(nameof(DataVersion));
        OnPropertyChanged(nameof(InvalidRows));
        OnPropertyChanged(nameof(FilledPointCount));
        NotifyResultsChanged();
        OnPropertyChanged(nameof(GraphSnapshot));
    }

    private void NotifyResultsChanged()
    {
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(LinearResult));
        OnPropertyChanged(nameof(QuadraticResult));
        OnPropertyChanged(nameof(CubicResult));
        OnPropertyChanged(nameof(ExponentialResult));
    }

    private ICommand CreateVisibilityCommand(FitKind kind) =>
        new RelayCommand(() => SetVisibility(GraphSnapshot.Visibility.Toggle(kind)));

    private void SetVisibility(PlotVisibility visibility)
    {
        PlotVisibility previous = GraphSnapshot.Visibility;
        if (visibility == previous)
        {
            return;
        }

        GraphSnapshot = GraphSnapshot with { Visibility = visibility };
        foreach (FitResultViewModel result in Results)
        {
            result.SetVisibility(visibility[result.Kind]);
        }

        NotifyVisibilityChange(FitKind.Linear, nameof(IsLinearVisible));
        NotifyVisibilityChange(FitKind.Quadratic, nameof(IsQuadraticVisible));
        NotifyVisibilityChange(FitKind.Cubic, nameof(IsCubicVisible));
        NotifyVisibilityChange(FitKind.Exponential, nameof(IsExponentialVisible));

        void NotifyVisibilityChange(FitKind kind, string propertyName)
        {
            if (previous[kind] != visibility[kind])
            {
                OnPropertyChanged(propertyName);
                CurveVisibilityChanged?.Invoke(kind, visibility[kind]);
            }
        }
    }

    private bool TryReadDecimalPlaces(out int value) =>
        int.TryParse(DecimalPlacesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
        && value is >= EquationFormatter.MinDecimalPlaces and <= EquationFormatter.MaxDecimalPlaces;

    private void SetInputResult(InputValidationResult result) => InputError = result.IsValid ? null : result;

    private void SetCalculating(bool value)
    {
        if (Set(ref isCalculating, value, nameof(IsCalculating)))
        {
            calculateCommand.NotifyCanExecuteChanged();
        }
    }

    private void NotifyImportStateChanged()
    {
        OnPropertyChanged(nameof(IsImporting));
        importExcelCommand.NotifyCanExecuteChanged();
        importGoogleSheetsCommand.NotifyCanExecuteChanged();
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
