using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Mnk.App.Models;

namespace Mnk.App.Services.Data;

public sealed class PointCollectionService
{
    private readonly PointRows rows = new();

    public PointCollectionService()
    {
        Rows = new ReadOnlyObservableCollection<PointRow>(rows);
    }

    public ReadOnlyObservableCollection<PointRow> Rows { get; }

    public int FilledRowCount => rows.Count(row => !IsEmpty(row));

    public InputValidationResult AddRow(string? x = null, string? y = null)
    {
        if (rows.Count == DataLimits.MaxPointCount)
        {
            return PointLimitExceeded();
        }

        rows.Add(new PointRow(x, y));
        return InputValidationResult.Success;
    }

    public bool RemoveRow(int index)
    {
        if (index < 0 || index >= rows.Count)
        {
            return false;
        }

        rows.RemoveAt(index);
        return true;
    }

    public bool EditRow(int index, string? x, string? y)
    {
        if (index < 0 || index >= rows.Count)
        {
            return false;
        }

        PointRow row = rows[index];
        row.X = x ?? string.Empty;
        row.Y = y ?? string.Empty;
        return true;
    }

    public void Clear() => rows.Clear();

    public InputValidationResult CreateSnapshot(out IReadOnlyList<DataPoint> points)
    {
        points = Array.Empty<DataPoint>();
        var snapshot = new List<DataPoint>(rows.Count);
        for (int index = 0; index < rows.Count; index++)
        {
            PointRow row = rows[index];
            if (IsEmpty(row))
            {
                continue;
            }

            InputValidationResult result = ValidateRow(row, index + 1, out DataPoint point);
            if (!result.IsValid)
            {
                return result;
            }

            snapshot.Add(point);
        }

        points = snapshot.AsReadOnly();
        return InputValidationResult.Success;
    }

    public InputValidationResult ReplaceAll(IEnumerable<DataPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        var replacement = new List<PointRow>();
        foreach (DataPoint point in points)
        {
            int rowNumber = replacement.Count + 1;
            if (rowNumber > DataLimits.MaxPointCount)
            {
                return PointLimitExceeded(rowNumber);
            }

            if (!double.IsFinite(point.X))
            {
                return InvalidCoordinate(rowNumber, nameof(PointRow.X));
            }

            if (!double.IsFinite(point.Y))
            {
                return InvalidCoordinate(rowNumber, nameof(PointRow.Y));
            }

            replacement.Add(new PointRow(
                point.X.ToString("R", CultureInfo.InvariantCulture),
                point.Y.ToString("R", CultureInfo.InvariantCulture)));
        }

        rows.ApplyBatch(replacement, replace: true);
        return InputValidationResult.Success;
    }

    public InputValidationResult AppendClipboardText(string? text)
    {
        using var reader = new StringReader(text ?? string.Empty);
        var pending = new List<PointRow>();
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            int tab = line.IndexOf('\t');
            if (tab < 0 && string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (tab >= 0 && line.IndexOf('\t', tab + 1) >= 0)
            {
                return InputValidationResult.Failure(
                    "В строке вставки должны быть две координаты, разделённые табуляцией.",
                    lineNumber, nameof(PointRow.Y));
            }

            var row = tab < 0
                ? new PointRow(line)
                : new PointRow(line[..tab], line[(tab + 1)..]);
            if (IsEmpty(row))
            {
                continue;
            }

            InputValidationResult result = ValidateRow(row, lineNumber, out _);
            if (!result.IsValid)
            {
                return result;
            }

            if (rows.Count + pending.Count >= DataLimits.MaxPointCount)
            {
                return PointLimitExceeded(lineNumber);
            }

            pending.Add(row);
        }

        if (pending.Count > 0)
        {
            rows.ApplyBatch(pending, replace: false);
        }

        return InputValidationResult.Success;
    }

    private static bool IsEmpty(PointRow row) =>
        string.IsNullOrWhiteSpace(row.X) && string.IsNullOrWhiteSpace(row.Y);

    private static InputValidationResult ValidateRow(PointRow row, int rowNumber, out DataPoint point)
    {
        point = default;
        if (!NumericInputParser.TryParse(row.X, out double x))
        {
            return InvalidCoordinate(rowNumber, nameof(PointRow.X), row.X);
        }

        if (!NumericInputParser.TryParse(row.Y, out double y))
        {
            return InvalidCoordinate(rowNumber, nameof(PointRow.Y), row.Y);
        }

        point = new DataPoint(x, y);
        return InputValidationResult.Success;
    }

    private static InputValidationResult InvalidCoordinate(int rowNumber, string columnName, string? text) =>
        InputValidationResult.Failure(
            string.IsNullOrWhiteSpace(text) ? "Введите координату." : "Введите конечное число.",
            rowNumber, columnName);

    private static InputValidationResult InvalidCoordinate(int rowNumber, string columnName) =>
        InputValidationResult.Failure("Координата должна быть конечным числом.", rowNumber, columnName);

    private static InputValidationResult PointLimitExceeded(int? rowNumber = null) =>
        InputValidationResult.Failure($"Допустимо не более {DataLimits.MaxPointCount} строк.", rowNumber);

    private sealed class PointRows : ObservableCollection<PointRow>
    {
        public void ApplyBatch(List<PointRow> batch, bool replace)
        {
            CheckReentrancy();
            if (replace)
            {
                Items.Clear();
            }

            foreach (PointRow row in batch)
            {
                Items.Add(row);
            }

            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}

public static class NumericInputParser
{
    private static readonly Regex NumberSyntax = new(
        @"\A[+-]?(?:[0-9]+(?:[.,][0-9]*)?|[.,][0-9]+)(?:[eE][+-]?[0-9]+)?\z",
        RegexOptions.NonBacktracking);

    public static bool TryParse(string? text, out double value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!NumberSyntax.IsMatch(trimmed)
            || !double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double parsed)
            || !double.IsFinite(parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }
}

public static class DataLimits
{
    public const int MaxPointCount = 10_000;
}
