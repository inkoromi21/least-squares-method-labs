using System.ComponentModel;
using Mnk.App.Models;
using Mnk.App.Services.Data;

namespace Mnk.App.ViewModels;

public sealed class PointRowViewModel : INotifyPropertyChanged
{
    private readonly PointRow row;

    internal PointRowViewModel(PointRow row, int rowNumber)
    {
        this.row = row;
        RowNumber = rowNumber;
        Validate();
        row.PropertyChanged += OnRowChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int RowNumber { get; private set; }
    public string? XError { get; private set; }
    public string? YError { get; private set; }
    public bool HasXError => XError is not null;
    public bool HasYError => YError is not null;
    internal bool IsFilled { get; private set; }
    internal DataPoint? ValidPoint { get; private set; }

    public string X
    {
        get => row.X;
        set => row.X = value;
    }

    public string Y
    {
        get => row.Y;
        set => row.Y = value;
    }

    internal void Detach() => row.PropertyChanged -= OnRowChanged;

    internal void Renumber(int rowNumber)
    {
        RowNumber = rowNumber;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowNumber)));
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        Validate();
        PropertyChanged?.Invoke(this, args);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(XError)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(YError)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasXError)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasYError)));
    }

    private void Validate()
    {
        IsFilled = !string.IsNullOrWhiteSpace(X) || !string.IsNullOrWhiteSpace(Y);
        ValidPoint = null;
        XError = YError = null;
        if (!IsFilled)
        {
            return;
        }

        XError = ReadCoordinate(X, out double x);
        YError = ReadCoordinate(Y, out double y);
        if (XError is null && YError is null)
        {
            ValidPoint = new DataPoint(x, y);
        }
    }

    private static string? ReadCoordinate(string text, out double value) =>
        NumericInputParser.TryParse(text, out value)
            ? null
            : string.IsNullOrWhiteSpace(text) ? "Введите координату." : "Введите конечное число.";
}
