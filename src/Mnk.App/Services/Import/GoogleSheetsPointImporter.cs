using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Net;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using Mnk.App.Models;

namespace Mnk.App.Services.Import;

public static class GoogleSheetsPointImporter
{
    private const int MaxResponseBytes = 5 * 1024 * 1024;
    private const int MaxRedirects = 3;
    private const string AccessError = "Нет доступа к таблице. Откройте доступ по ссылке";
    private const string NetworkError = "Не удалось загрузить таблицу. Проверьте подключение к интернету";
    private const string SizeError = "Размер ответа Google Таблиц превышает 5 МиБ.";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        MaxResponseDrainSize = 0
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static Task<ImportResult> ImportAsync(string? link, CancellationToken cancellationToken = default) =>
        ImportAsync(link, Client, cancellationToken);

    internal static async Task<ImportResult> ImportAsync(
        string? link, HttpClient client, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GoogleSheetsUrlParser.TryCreateExportUrl(link, out Uri? exportUrl))
        {
            return Failure("Укажите HTTPS-ссылку на Google Таблицу.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));

        try
        {
            ImportResult result = await DownloadAsync(client, exportUrl, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return Failure("Google Таблицы не ответили за 15 секунд.");
        }
        catch (HttpRequestException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Failure(NetworkError);
        }
        catch (IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Failure(NetworkError);
        }
        catch (DecoderFallbackException)
        {
            return Failure("Ответ Google Таблиц содержит некорректный текст UTF-8.");
        }
    }

    private static async Task<ImportResult> DownloadAsync(HttpClient client, Uri exportUrl, CancellationToken cancellationToken)
    {
        Uri requestUrl = exportUrl;
        for (int redirects = 0; ; redirects++)
        {
            using HttpResponseMessage response = await client.GetAsync(
                requestUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                return await ReadResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }

            if (response.Headers.Location is not Uri location || !Uri.TryCreate(requestUrl, location, out Uri? target))
            {
                return Failure("Google Таблицы вернули некорректное перенаправление.");
            }

            if (GoogleSheetsUrlParser.IsSignInRedirect(target))
            {
                return Failure(AccessError);
            }

            if (redirects == MaxRedirects || !GoogleSheetsUrlParser.IsExportRedirect(target, exportUrl))
            {
                return Failure("Не удалось перейти к CSV-экспорту Google Таблиц.");
            }

            requestUrl = target;
        }
    }

    private static async Task<ImportResult> ReadResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return Failure(AccessError);
        }

        if (response.StatusCode != HttpStatusCode.OK)
        {
            return Failure($"Не удалось загрузить таблицу. Google Таблицы вернули HTTP {(int)response.StatusCode}.");
        }

        string? mediaType = response.Content.Headers.ContentType?.MediaType;
        if (string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase))
        {
            return Failure(AccessError);
        }

        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            return Failure(SizeError);
        }

        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            int remaining = MaxResponseBytes - (int)data.Length;
            int readSize = Math.Min(buffer.Length, remaining + 1);
            int read = await stream.ReadAsync(buffer.AsMemory(0, readSize), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (read > remaining)
            {
                return Failure(SizeError);
            }

            data.Write(buffer, 0, read);
        }

        string csv = Utf8.GetString(data.GetBuffer(), 0, (int)data.Length);
        if (csv.TrimStart('\uFEFF').AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            return Failure(AccessError);
        }

        return CsvPointReader.Read(csv, cancellationToken);
    }

    private static ImportResult Failure(string message) => ImportResult.Failure(new ImportError(message));
}

public static class GoogleSheetsUrlParser
{
    private const string SheetsHost = "docs.google.com";

    public static bool TryCreateExportUrl(string? link, [NotNullWhen(true)] out Uri? exportUrl)
    {
        exportUrl = null;
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out Uri? source)
            || !IsStandardHttps(source) || !HasHost(source, SheetsHost))
        {
            return false;
        }

        string[] path = source.AbsolutePath.Split('/');
        if (path.Length != 5 || path[1] != "spreadsheets" || path[2] != "d"
            || path[3].Length == 0 || !path[3].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            || path[4] is not ("edit" or "export"))
        {
            return false;
        }

        string[] query = source.Query.TrimStart('?').Split('&');
        string[] fragment = source.Fragment.TrimStart('#').Split('&');
        if ((path[4] == "export" && !query.Contains("format=csv"))
            || !TryReadGid(query, out string? queryGid)
            || !TryReadGid(fragment, out string? fragmentGid))
        {
            return false;
        }

        string? gid = queryGid ?? fragmentGid;
        string gidParameter = gid is null ? string.Empty : $"&gid={gid}";
        exportUrl = new Uri($"https://{SheetsHost}/spreadsheets/d/{path[3]}/export?format=csv{gidParameter}");
        return true;
    }

    internal static bool IsSignInRedirect(Uri target) =>
        HasHost(target, "accounts.google.com")
        || (HasHost(target, SheetsHost) && target.AbsolutePath.StartsWith("/ServiceLogin", StringComparison.OrdinalIgnoreCase));

    internal static bool IsExportRedirect(Uri target, Uri exportUrl)
    {
        if (!IsStandardHttps(target))
        {
            return false;
        }

        if (HasHost(target, SheetsHost))
        {
            return target.AbsolutePath == exportUrl.AbsolutePath;
        }

        const string prefix = "doc-";
        const string suffix = "-sheets.googleusercontent.com";
        string host = target.IdnHost;
        return HasHost(target, "sheets.googleusercontent.com")
            || (host.Length > prefix.Length + suffix.Length
                && host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                && host[prefix.Length..^suffix.Length].All(character => char.IsAsciiLetterOrDigit(character) || character == '-'));
    }

    private static bool IsStandardHttps(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0;

    private static bool HasHost(Uri uri, string host) => uri.IdnHost.Equals(host, StringComparison.OrdinalIgnoreCase);

    private static bool TryReadGid(string[] parameters, out string? gid)
    {
        gid = null;
        foreach (string parameter in parameters)
        {
            int separator = parameter.IndexOf('=');
            string name = separator < 0 ? parameter : parameter[..separator];
            if (name != "gid")
            {
                continue;
            }

            string value = separator < 0 ? string.Empty : parameter[(separator + 1)..];
            if (gid is not null || value.Length == 0 || !value.All(char.IsAsciiDigit))
            {
                return false;
            }

            gid = value;
        }

        return true;
    }
}

public static class CsvPointReader
{
    public static ImportResult Read(string csv, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csv);
        cancellationToken.ThrowIfCancellationRequested();
        using var parser = new TextFieldParser(new StringReader(csv.TrimStart('\uFEFF')))
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        try
        {
            return TabularPointReader.Read(ReadRecords(parser, cancellationToken));
        }
        catch (MalformedLineException exception)
        {
            int? lineNumber = exception.LineNumber is > 0 and <= int.MaxValue
                ? (int)exception.LineNumber
                : null;
            return ImportResult.Failure(new ImportError("Некорректный формат записи CSV.", lineNumber));
        }
    }

    private static IEnumerable<IReadOnlyList<string?>> ReadRecords(
        TextFieldParser parser, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[]? fields = parser.ReadFields();
            if (fields is null)
            {
                yield break;
            }

            yield return fields;
        }
    }
}
