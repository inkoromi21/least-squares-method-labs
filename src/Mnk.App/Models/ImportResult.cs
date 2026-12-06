namespace Mnk.App.Models;

public sealed class ImportResult
{
    private ImportResult(IReadOnlyList<DataPoint> points, ImportError? error)
    {
        Points = points;
        Error = error;
    }

    public bool IsSuccess => Error is null;
    public IReadOnlyList<DataPoint> Points { get; }
    public int PointCount => Points.Count;
    public ImportError? Error { get; }

    internal static ImportResult Success(List<DataPoint> points) => new(points.AsReadOnly(), null);

    internal static ImportResult Failure(ImportError error) => new(Array.Empty<DataPoint>(), error);
}

public sealed record ImportError(string Message, int? RowNumber = null, string? ColumnName = null);
