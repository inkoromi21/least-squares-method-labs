using System.Globalization;
using System.IO;
using System.IO.Compression;
using ClosedXML.Excel;
using Mnk.App.Models;

namespace Mnk.App.Services.Import;

public static class ExcelPointImporter
{
    private const int MaxFileSize = 32 * 1024 * 1024;
    private const int MaxExpandedSize = 128 * 1024 * 1024;
    private const string UnreadableWorkbook = "Не удалось прочитать книгу Excel. Файл повреждён или защищён паролем.";
    private const string InvalidCellText = "Недопустимое значение ячейки";

    public static ImportResult Import(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Failure("Укажите путь к файлу Excel.");
        }

        if (!string.Equals(Path.GetExtension(filePath), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Failure("Поддерживаются только файлы .xlsx.");
        }

        try
        {
            using var stream = File.OpenRead(filePath);
            if (stream.Length > MaxFileSize || ExceedsExpandedSizeLimit(stream))
            {
                return Failure("Размер книги превышает предел импорта (32 МиБ для файла, 128 МиБ после распаковки).");
            }

            stream.Position = 0;
            return ImportWorkbook(stream);
        }
        catch (FileNotFoundException)
        {
            return Failure("Файл Excel не найден.");
        }
        catch (DirectoryNotFoundException)
        {
            return Failure("Папка с файлом Excel не найдена.");
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("Нет доступа к файлу Excel.");
        }
        catch (InvalidDataException)
        {
            return Failure(UnreadableWorkbook);
        }
        catch (IOException)
        {
            return Failure("Не удалось прочитать файл Excel. Проверьте, доступен ли файл и не занят ли он другой программой.");
        }
        catch (ArgumentException)
        {
            return Failure("Некорректный путь к файлу Excel.");
        }
        catch (NotSupportedException)
        {
            return Failure("Некорректный путь к файлу Excel.");
        }
    }

    private static bool ExceedsExpandedSizeLimit(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        long remaining = MaxExpandedSize;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            remaining -= entry.Length;
            if (remaining < 0)
            {
                return true;
            }
        }

        return false;
    }

    private static ImportResult ImportWorkbook(Stream stream)
    {
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(stream);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or OperationCanceledException))
        {
            // Повреждённые или зашифрованные пакеты могут быть отклонены на разных уровнях загрузки.
            return Failure(UnreadableWorkbook);
        }

        using (workbook)
        {
            IXLWorksheet? sheet = workbook.Worksheets.MinBy(worksheet => worksheet.Position);
            if (sheet is null)
            {
                return Failure("В книге Excel нет рабочих листов.");
            }

            ImportResult result = TabularPointReader.ReadNumberedRows(ReadRows(sheet));
            if (result.Error is not { RowNumber: int rowNumber, ColumnName: string coordinate } error)
            {
                return result;
            }

            int column = coordinate == nameof(DataPoint.X) ? 1 : 2;
            string message = sheet.Cell(rowNumber, column).HasFormula
                ? "У формулы нет сохранённого конечного числового значения."
                : error.Message;
            return ImportResult.Failure(new ImportError(message, rowNumber, column == 1 ? "A" : "B"));
        }
    }

    private static IEnumerable<(int RowNumber, IReadOnlyList<string?> Cells)> ReadRows(IXLWorksheet sheet)
    {
        IEnumerable<int> rowNumbers = sheet.Range("A:B").CellsUsed(XLCellsUsedOptions.Contents)
            .Select(cell => cell.Address.RowNumber)
            .Distinct()
            .Order();

        foreach (int rowNumber in rowNumbers)
        {
            yield return (rowNumber, new[]
            {
                ReadCell(sheet.Cell(rowNumber, 1)),
                ReadCell(sheet.Cell(rowNumber, 2))
            });
        }
    }

    private static string? ReadCell(IXLCell cell)
    {
        XLCellValue value = cell.CachedValue;
        if (value.IsNumber)
        {
            return value.GetNumber().ToString("R", CultureInfo.InvariantCulture);
        }

        if (cell.HasFormula)
        {
            return InvalidCellText;
        }

        return value.Type switch
        {
            XLDataType.Blank => null,
            XLDataType.Text => value.GetText(),
            _ => InvalidCellText
        };
    }

    private static ImportResult Failure(string message) => ImportResult.Failure(new ImportError(message));
}
