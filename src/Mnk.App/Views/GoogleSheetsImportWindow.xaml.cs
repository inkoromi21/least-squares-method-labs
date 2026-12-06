using System.Diagnostics;
using System.Windows;
using Mnk.App.Models;
using Mnk.App.Services.Import;

namespace Mnk.App.Views;

public partial class GoogleSheetsImportWindow : Window
{
    private readonly CancellationToken operationToken;
    private CancellationTokenSource? activeRequest;
    private bool closed;

    public GoogleSheetsImportWindow(CancellationToken operationToken)
    {
        this.operationToken = operationToken;
        InitializeComponent();
        DialogPlacement.KeepOnOwnerMonitor(this);
    }

    public ImportResult? Result { get; private set; }

    private async void OnImport(object sender, RoutedEventArgs args)
    {
        if (activeRequest is not null || operationToken.IsCancellationRequested)
        {
            return;
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(operationToken);
        activeRequest = request;
        ErrorText.Visibility = Visibility.Collapsed;
        SetLoading(true);
        try
        {
            ImportResult result = await GoogleSheetsPointImporter.ImportAsync(LinkText.Text, request.Token);
            if (closed || request.IsCancellationRequested)
            {
                return;
            }

            if (result.Error is { } error)
            {
                ShowError(MainWindow.FormatLocation(error.Message, error.RowNumber, error.ColumnName));
                return;
            }

            Result = result;
            DialogResult = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Trace.TraceError("Ошибка импорта Google Таблиц: {0}", exception);
            if (!closed && !request.IsCancellationRequested)
            {
                ShowError("Не удалось импортировать таблицу.");
            }
        }
        finally
        {
            activeRequest = null;
            if (!closed)
            {
                SetLoading(false);
            }
        }
    }

    protected override void OnClosed(EventArgs args)
    {
        closed = true;
        activeRequest?.Cancel();
        base.OnClosed(args);
    }

    private void SetLoading(bool loading)
    {
        ImportButton.IsEnabled = LinkText.IsEnabled = !loading;
        LoadingText.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
