using Mnk.App.Models;
using Mnk.App.Services.Data;

namespace Mnk.App.Services.Import;

public static class TabularPointReader
{
    public static ImportResult Read(IEnumerable<IReadOnlyList<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return ReadNumberedRows(rows.Select((row, index) => (index + 1, row)));
    }

    internal static ImportResult ReadNumberedRows(IEnumerable<(int RowNumber, IReadOnlyList<string?> Cells)> rows)
    {
        var points = new List<DataPoint>();
        bool isFirstNonEmptyRow = true;

        foreach (var (rowNumber, row) in rows)
        {
            string? xText = row.Count > 0 ? row[0] : null;
            string? yText = row.Count > 1 ? row[1] : null;
            if (string.IsNullOrWhiteSpace(xText) && string.IsNullOrWhiteSpace(yText))
            {
                continue;
            }

            bool isHeader = isFirstNonEmptyRow
                && string.Equals(xText?.Trim(), nameof(DataPoint.X), StringComparison.OrdinalIgnoreCase)
                && string.Equals(yText?.Trim(), nameof(DataPoint.Y), StringComparison.OrdinalIgnoreCase);
            isFirstNonEmptyRow = false;
            if (isHeader)
            {
                continue;
            }

            if (!NumericInputParser.TryParse(xText, out double x))
            {
                return InvalidCoordinate(xText, rowNumber, nameof(DataPoint.X));
            }

            if (!NumericInputParser.TryParse(yText, out double y))
            {
                return InvalidCoordinate(yText, rowNumber, nameof(DataPoint.Y));
            }

            if (points.Count == DataLimits.MaxPointCount)
            {
                return ImportResult.Failure(new ImportError(
                    $"Допустимо не более {DataLimits.MaxPointCount} точек.", rowNumber));
            }

            points.Add(new DataPoint(x, y));
        }

        return points.Count == 0
            ? ImportResult.Failure(new ImportError("В таблице нет точек для импорта."))
            : ImportResult.Success(points);
    }

    private static ImportResult InvalidCoordinate(string? text, int rowNumber, string columnName) =>
        ImportResult.Failure(new ImportError(
            string.IsNullOrWhiteSpace(text) ? "Координата отсутствует." : "Координата должна быть конечным числом.",
            rowNumber, columnName));
}
