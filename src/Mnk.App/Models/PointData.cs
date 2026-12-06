using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Mnk.App.Models;

public readonly record struct DataPoint(double X, double Y);

public sealed class PointRow : INotifyPropertyChanged
{
    private string x;
    private string y;

    public PointRow(string? x = null, string? y = null)
    {
        this.x = x ?? string.Empty;
        this.y = y ?? string.Empty;
    }

    public string X
    {
        get => x;
        set => SetText(ref x, value);
    }

    public string Y
    {
        get => y;
        set => SetText(ref y, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetText(ref string field, string? value, [CallerMemberName] string? propertyName = null)
    {
        string text = value ?? string.Empty;
        if (field == text)
        {
            return;
        }

        field = text;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed record PointGenerationOptions(
    int Count = 10,
    double MinX = -10,
    double MaxX = 10,
    double MinY = -10,
    double MaxY = 10);

public sealed class InputValidationResult
{
    private InputValidationResult(string? errorMessage, int? rowNumber = null, string? columnName = null)
    {
        ErrorMessage = errorMessage;
        RowNumber = rowNumber;
        ColumnName = columnName;
    }

    public static InputValidationResult Success { get; } = new(null);

    public bool IsValid => ErrorMessage is null;
    public string? ErrorMessage { get; }
    public int? RowNumber { get; }
    public string? ColumnName { get; }

    internal static InputValidationResult Failure(
        string errorMessage, int? rowNumber = null, string? columnName = null) =>
        new(errorMessage, rowNumber, columnName);
}
