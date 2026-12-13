using System.Globalization;
using System.Text.Json;

namespace EnergyTwin.Web.History;

internal static class WeatherExportEndpoint
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] Newline = "\n"u8.ToArray();

    public static void MapWeatherExport(this WebApplication app) =>
        app.MapGet("/api/v1/simulations/{simulationId}/weather/export", ExportAsync);

    private static async Task ExportAsync(string simulationId, HttpContext context, WeatherHistoryReader reader,
        ILogger<WeatherHistoryReader> log)
    {
        if (!WeatherExportFilter.TryParse(simulationId, context.Request.Query, out var filter))
        {
            await Results.Problem(statusCode: 400, title: "Ungültige Wetterexport-Filter",
                detail: "Erwartet: Master-UUID ohne Bindestriche und positive Laufnummer (<UUID>:<Lauf>), optional location, from und to in UTC mit Z.")
                .ExecuteAsync(context);
            return;
        }
        if (!reader.IsConfigured)
        {
            await Results.Problem(statusCode: 503, title: "Wetterexport nicht konfiguriert").ExecuteAsync(context);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        try
        {
            await using var cursor = reader.ReadAsync(filter!, token).GetAsyncEnumerator(token);
            bool hasRow = await cursor.MoveNextAsync();
            await using var changes = reader.ReadChangesAsync(filter!, token).GetAsyncEnumerator(token);
            bool hasChange = await changes.MoveNextAsync();
            context.Response.ContentType = "application/x-ndjson; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentDisposition = $"attachment; filename=\"wetter-{filter!.MasterSession:N}-{filter.RunId.ToString(CultureInfo.InvariantCulture)}.ndjson\"";
            while (hasRow)
            {
                await JsonSerializer.SerializeAsync(context.Response.Body, cursor.Current, Json, token);
                await context.Response.Body.WriteAsync(Newline, token);
                await context.Response.Body.FlushAsync(token);
                hasRow = await cursor.MoveNextAsync();
            }
            while (hasChange)
            {
                await JsonSerializer.SerializeAsync(context.Response.Body, changes.Current, Json, token);
                await context.Response.Body.WriteAsync(Newline, token);
                await context.Response.Body.FlushAsync(token);
                hasChange = await changes.MoveNextAsync();
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (IOException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or OperationCanceledException)
        {
            log.LogWarning("Wetterexport abgebrochen: InfluxDB oder Antwortformat nicht verfügbar.");
            if (context.Response.HasStarted)
            {
                context.Abort(); // Ein unterbrochener Export darf nicht als vollständiger Download erscheinen.
                return;
            }
            context.Response.Clear();
            await Results.Problem(statusCode: ex is OperationCanceledException ? 504 : 502,
                title: "Wetterdaten nicht verfügbar").ExecuteAsync(context);
        }
    }
}

internal sealed record WeatherExportFilter(Guid MasterSession, long RunId, string? Location, string From, string To)
{
    public const string Earliest = "1677-09-21T00:12:43.145224194Z";
    public const string Latest = "2262-04-11T23:47:16.854775807Z";

    public static bool TryParse(string simulationId, IQueryCollection query, out WeatherExportFilter? filter)
    {
        filter = null;
        if (simulationId.Length < 34 || simulationId[32] != ':' ||
            !Guid.TryParseExact(simulationId.AsSpan(0, 32), "N", out var master) || master == Guid.Empty ||
            !long.TryParse(simulationId.AsSpan(33), NumberStyles.None, CultureInfo.InvariantCulture, out var run) || run <= 0)
            return false;

        string? location = null;
        string from = Earliest;
        string to = Latest;
        foreach (var (key, values) in query)
        {
            if (values.Count != 1 || string.IsNullOrEmpty(values[0]))
                return false;
            switch (key)
            {
                case "location" when ValidLocation(values[0]!): location = values[0]; break;
                case "from" when TryUtc(values[0]!, out var start): from = start; break;
                case "to" when TryUtc(values[0]!, out var stop): to = stop; break;
                default: return false;
            }
        }
        if (string.CompareOrdinal(from, to) >= 0)
            return false;
        filter = new(master, run, location, from, to);
        return true;
    }

    public static bool ValidLocation(string value) => value.Length is > 0 and <= 40 &&
        value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    public static bool TryUtc(string value, out string utc)
    {
        utc = "";
        if (value.Length is < 20 or > 30 || value[10] != 'T' || value[^1] != 'Z' ||
            !DateTime.TryParseExact(value.AsSpan(0, 19), "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            return false;
        string fraction = "";
        if (value.Length != 20)
        {
            if (value.Length == 21 || value[19] != '.')
                return false;
            fraction = value[20..^1];
            if (!fraction.All(char.IsAsciiDigit))
                return false;
        }
        utc = $"{value[..19]}.{fraction.PadRight(9, '0')}Z";
        return string.CompareOrdinal(utc, Earliest) >= 0 && string.CompareOrdinal(utc, Latest) <= 0;
    }
}
