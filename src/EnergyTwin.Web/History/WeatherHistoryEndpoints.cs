using System.Globalization;

namespace EnergyTwin.Web.History;

internal sealed record WeatherHistorySource(string SimulationId, string Location, string LastSampleUtc);

internal static class WeatherHistoryEndpoints
{
    public static void MapWeatherHistory(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/simulations").WithTags("Wetterhistorie LB05");
        group.MapGet("/weather", ListAsync).WithSummary("Gespeicherte Wetterläufe und Standorte finden")
            .Produces<WeatherHistorySource[]>().ProducesProblem(502).ProducesProblem(503);
        group.MapGet("/{simulationId}/weather", ReadAsync).WithSummary("Wetter-Messpunkte lesen")
            .WithDescription("Laufkennung und Standort liefert GET /api/v1/simulations/weather. Standort ist Pflicht. " +
                "Modellzeit in UTC: fromUtc inklusiv, toUtc exklusiv (ISO 8601 mit Z). " +
                "Aufsteigend nach Modellzeit; limit: 1–1000 (Standard 200). Änderungsereignisse stehen im NDJSON-Export.")
            .Produces<WeatherExportPoint[]>().ProducesProblem(400).ProducesProblem(502).ProducesProblem(503);
    }

    private static Task<IResult> ListAsync(WeatherHistoryReader reader, CancellationToken cancellationToken) =>
        QueryAsync(reader, async token =>
        {
            var sources = new List<WeatherHistorySource>();
            await foreach (var source in reader.ListAsync(token))
                sources.Add(source);
            return Results.Ok(sources.OrderByDescending(source => source.LastSampleUtc, StringComparer.Ordinal)
                .ThenBy(source => source.Location, StringComparer.Ordinal).ToArray());
        }, cancellationToken);

    private static Task<IResult> ReadAsync(string simulationId, string? location, string? fromUtc, string? toUtc,
        string? limit, WeatherHistoryReader reader, CancellationToken cancellationToken)
    {
        var from = WeatherExportFilter.Earliest;
        var to = WeatherExportFilter.Latest;
        int count = 200;
        if (!PvRun.TryParse(simulationId, out var run) || location is null || !WeatherExportFilter.ValidLocation(location) ||
            fromUtc is not null && !WeatherExportFilter.TryUtc(fromUtc, out from) ||
            toUtc is not null && !WeatherExportFilter.TryUtc(toUtc, out to) || string.CompareOrdinal(from, to) >= 0 ||
            limit is not null && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 1 or > 1000))
            return Task.FromResult(Results.Problem(statusCode: 400, title: "Ungültiger Wetterfilter",
                detail: "Laufkennung und Standort sind Pflicht. Zeitgrenzen müssen UTC sein; limit muss zwischen 1 und 1000 liegen."));

        var filter = new WeatherExportFilter(run.MasterSession, run.RunId, location, from, to);
        return QueryAsync(reader, async token =>
        {
            var result = new List<WeatherExportPoint>();
            await foreach (var point in reader.ReadAsync(filter, count, token))
            {
                result.Add(point);
                if (result.Count == count)
                    break;
            }
            return Results.Ok(result.ToArray());
        }, cancellationToken);
    }

    private static async Task<IResult> QueryAsync(WeatherHistoryReader reader, Func<CancellationToken, Task<IResult>> query,
        CancellationToken cancellationToken)
    {
        if (!reader.IsConfigured)
            return Results.Problem(statusCode: 503, title: "Wetterhistorie ist nicht konfiguriert.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await query(timeout.Token); }
        catch (Exception ex) when (ex is HttpRequestException or FormatException or IOException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 502, title: "Wetterhistorie konnte nicht gelesen werden.");
        }
    }
}
