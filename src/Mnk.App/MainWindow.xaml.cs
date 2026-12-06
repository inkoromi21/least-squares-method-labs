using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Mnk.App.Models;
using Mnk.App.Services.Data;
using Mnk.App.Services.Import;
using Mnk.App.ViewModels;
using Mnk.App.Views;

namespace Mnk.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private bool closed;

    public MainWindow()
    {
        InitializeComponent();
        DataObject.AddPastingHandler(PointDataGrid, OnPointPasting);
        Rect workArea = SystemParameters.WorkArea;
        if (workArea.Width < MinWidth)
        {
            MinWidth = workArea.Width;
            workspaceView.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        viewModel = new MainViewModel(CommitPointEdit, RequestGeneration, ImportExcelAsync,
            ImportGoogleSheetsAsync, ConfirmReplacement);
        viewModel.PropertyChanged += OnViewModelChanged;
        DataContext = viewModel;
    }

    private void OnExit(object sender, RoutedEventArgs args) => Close();

    protected override void OnClosed(EventArgs args)
    {
        closed = true;
        viewModel.PropertyChanged -= OnViewModelChanged;
        approximationPlot.Release();
        base.OnClosed(args);
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
        UpdateStatus();

    private void OnOpenImportMenu(object sender, RoutedEventArgs args)
    {
        if (sender is Button button && button.ContextMenu is { } menu)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private bool CommitPointEdit() =>
        PointDataGrid.CommitEdit(DataGridEditingUnit.Cell, true)
        && PointDataGrid.CommitEdit(DataGridEditingUnit.Row, true);

    private void OnPointSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (DataContext is MainViewModel model)
        {
            model.SetSelectedRows(PointDataGrid.SelectedItems.OfType<PointRowViewModel>());
        }
    }

    private void OnPointGridKeyDown(object sender, KeyEventArgs args)
    {
        bool editing = Keyboard.FocusedElement is TextBox;
        ModifierKeys modifiers = Keyboard.Modifiers;
        if ((args.Key == Key.V && modifiers == ModifierKeys.Control)
            || (args.Key == Key.Insert && modifiers == ModifierKeys.Shift))
        {
            args.Handled = TryPastePoints(editing);
        }
        else if (!editing && args.Key == Key.Delete && modifiers == ModifierKeys.None
            && viewModel.DeletePointCommand.CanExecute(null))
        {
            viewModel.DeletePointCommand.Execute(null);
            args.Handled = true;
        }
    }

    private void OnPointBeginningEdit(object sender, DataGridBeginningEditEventArgs args)
    {
        if (args.Row.Item is PointRowViewModel { IsFilled: false }
            && viewModel.FilledPointCount >= DataLimits.MaxPointCount)
        {
            args.Cancel = true;
            ShowStatus($"Допустимо не более {DataLimits.MaxPointCount} точек.");
        }
    }

    private void OnPointRowEditEnding(object sender, DataGridRowEditEndingEventArgs args)
    {
        if (args.Row.Item is PointRowViewModel row)
        {
            // Remove cleared rows after the DataGrid completes its edit transaction.
            _ = Dispatcher.InvokeAsync(() => viewModel.DiscardEmptyRow(row), DispatcherPriority.Background);
        }
    }

    private void OnPointPreviewTextInput(object sender, TextCompositionEventArgs args)
    {
        bool isCoordinate = PointDataGrid.CurrentColumn is { IsReadOnly: false };
        if (isCoordinate && !AcceptPointText(Keyboard.FocusedElement as TextBox, args.Text))
        {
            args.Handled = true;
        }
    }

    private void OnPointPasting(object sender, DataObjectPastingEventArgs args)
    {
        if (Keyboard.FocusedElement is TextBox editor
            && (args.DataObject.GetData(DataFormats.UnicodeText) is not string text
                || !AcceptPointText(editor, text)))
        {
            args.CancelCommand();
        }
    }

    private bool AcceptPointText(TextBox? editor, string text)
    {
        string candidate = editor is null ? text : editor.Text
            .Remove(editor.SelectionStart, editor.SelectionLength).Insert(editor.SelectionStart, text);
        if (!NumericInputParser.IsEditableDecimal(candidate))
        {
            ShowStatus("Введите число. Для дробной части используйте точку или запятую.");
            return false;
        }

        UpdateStatus();
        return true;
    }

    private void OnPointGridMouseWheel(object sender, MouseWheelEventArgs args)
    {
        // Find the table's own viewport rather than the surrounding sidebar.
        if (PointDataGrid.Template.FindName("DG_ScrollViewer", PointDataGrid) is not ScrollViewer tableScroll
            || tableScroll.ScrollableHeight == 0)
        {
            return;
        }

        double offset = tableScroll.VerticalOffset - args.Delta / 120.0 * PointDataGrid.RowHeight * 3;
        double target = Math.Clamp(offset, 0, tableScroll.ScrollableHeight);
        if (target != tableScroll.VerticalOffset)
        {
            tableScroll.ScrollToVerticalOffset(target);
        }

        args.Handled = true;
    }

    private void OnPastePoints(object sender, RoutedEventArgs args) => TryPastePoints(editing: false);

    private bool TryPastePoints(bool editing)
    {
        string text;
        try
        {
            if (!Clipboard.ContainsText())
            {
                return false;
            }

            text = Clipboard.GetText();
        }
        catch (ExternalException)
        {
            ShowStatus("Не удалось прочитать буфер обмена. Повторите вставку.");
            return true;
        }

        if (editing && text.TrimEnd('\r', '\n').IndexOfAny(['\t', '\r', '\n']) < 0)
        {
            return false;
        }

        viewModel.AppendClipboardText(text);
        return true;
    }

    private PointGenerationOptions? RequestGeneration()
    {
        var dialog = new GeneratePointsWindow { Owner = this };
        return dialog.ShowDialog() == true ? dialog.Options : null;
    }

    private async Task<ImportResult?> ImportExcelAsync(CancellationToken cancellationToken)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Импорт из Excel",
            Filter = "Excel (*.xlsx)|*.xlsx",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        string path = dialog.FileName;
        ImportResult result = await Task.Run(() => ExcelPointImporter.Import(path), cancellationToken);
        return closed || cancellationToken.IsCancellationRequested ? null : result;
    }

    private Task<ImportResult?> ImportGoogleSheetsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new GoogleSheetsImportWindow(cancellationToken) { Owner = this };
        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (dialog.IsVisible)
                {
                    dialog.Close();
                }
            });
        });
        bool accepted = dialog.ShowDialog() == true && !cancellationToken.IsCancellationRequested;
        return Task.FromResult(accepted ? dialog.Result : null);
    }

    private bool ConfirmReplacement() => !closed && MessageBox.Show(this,
        "Заменить все строки текущей таблицы?", "Замена точек",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void UpdateStatus()
    {
        if (viewModel.InputError is { ErrorMessage: string message } input)
        {
            ShowStatus(FormatLocation(message, input.RowNumber, input.ColumnName));
        }
        else if (viewModel.ImportError is { } import)
        {
            ShowStatus(FormatLocation(import.Message, import.RowNumber, import.ColumnName));
        }
        else if (viewModel.InvalidRows.FirstOrDefault() is { } row)
        {
            ShowStatus(FormatLocation(row.XError ?? row.YError!, row.RowNumber, row.XError is null ? "Y" : "X"));
        }
        else
        {
            ShowStatus(viewModel.PrecisionError
                ?? (viewModel.IsImporting ? "Импорт точек…" : viewModel.IsCalculating ? "Выполняется расчёт…" : null));
        }
    }

    private void ShowStatus(string? text)
    {
        StatusText.Text = text ?? string.Empty;
    }

    internal static string FormatLocation(string message, int? rowNumber, string? column)
    {
        if (rowNumber is not int row)
        {
            return message;
        }

        string location = column is null ? $"Строка {row}" : $"Строка {row}, столбец {column}";
        return $"{location}. {message}";
    }
}
