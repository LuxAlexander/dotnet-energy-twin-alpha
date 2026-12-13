namespace EnergyTwin.Web.History;

internal sealed record DeviceHistorySource(string SimulationId, string DeviceId, string Measurement, string LastSampleUtc);

internal static class DeviceHistoryEndpoints
{
    private const int DefaultLimit = 200;
    private const int MaxLimit = 1000;

    public static void MapDeviceHistory(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/simulations").WithTags("Gerätehistorie LB05");
        group.MapGet("", ListAsync).WithSummary("Gespeicherte Simulationsläufe und Geräte finden")
            .Produces<DeviceHistorySource[]>().ProducesProblem(502).ProducesProblem(503);
        foreach (var measurement in DeviceMeasurement.All)
        {
            group.MapGet($"/{{simulationId}}/{measurement.Name}",
                    (string simulationId, string? deviceId, string? fromUtc, string? toUtc, string? limit,
                        PvHistoryReader reader, CancellationToken cancellationToken) =>
                        ReadAsync(measurement, simulationId, deviceId, fromUtc, toUtc, limit, reader, cancellationToken))
                .WithSummary($"Messpunkte lesen: {measurement.Label}")
                .WithDescription("Laufkennung und Geräte-ID liefert GET /api/v1/simulations. " +
                    "Modellzeit in UTC: fromUtc inklusiv, toUtc exklusiv (ISO 8601 mit Z). " +
                    "Aufsteigend nach Modellzeit; limit: 1–1000 (Standard 200). Fehlende Messwerte sind null.")
                .Produces<DeviceHistoryPoint[]>().ProducesProblem(400).ProducesProblem(502).ProducesProblem(503);
        }
    }

    private static Task<IResult> ListAsync(PvHistoryReader reader, CancellationToken cancellationToken) =>
        QueryAsync(reader, async token =>
        {
            var sources = new List<DeviceHistorySource>();
            foreach (var measurement in DeviceMeasurement.All)
                foreach (var source in await reader.ListAsync(measurement, token))
                    sources.Add(new(source.Run.Id, source.DeviceId, measurement.Name, source.LastSampleUtc));
            return Results.Ok(sources.OrderByDescending(source => source.LastSampleUtc, StringComparer.Ordinal)
                .ThenBy(source => source.DeviceId, StringComparer.Ordinal).ToArray());
        }, cancellationToken);

    private static Task<IResult> ReadAsync(DeviceMeasurement measurement, string simulationId, string? deviceId,
        string? fromUtc, string? toUtc, string? limit, PvHistoryReader reader, CancellationToken cancellationToken)
    {
        var count = DefaultLimit;
        if (deviceId is null || !PvHistoryFilter.TryCreate(simulationId, deviceId, fromUtc, toUtc, out var filter) ||
            (limit is not null && (!int.TryParse(limit, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out count) || count is < 1 or > MaxLimit)))
            return Task.FromResult(Results.Problem(statusCode: 400,
                title: "Ungültiger Historienfilter",
                detail: "Laufkennung und Geräte-ID sind Pflicht. Zeitgrenzen müssen UTC sein; limit muss zwischen 1 und 1000 liegen."));

        return QueryAsync(reader, async token =>
        {
            var points = new List<DeviceHistoryPoint>();
            await foreach (var point in reader.ReadAsync(measurement, filter!, count, token))
            {
                points.Add(point);
                if (points.Count == count)
                    break;
            }
            return Results.Ok(points.ToArray());
        }, cancellationToken);
    }

    private static async Task<IResult> QueryAsync(PvHistoryReader reader, Func<CancellationToken, Task<IResult>> query,
        CancellationToken cancellationToken)
    {
        if (!reader.IsConfigured)
            return Results.Problem(statusCode: 503, title: "Gerätehistorie ist nicht konfiguriert.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await query(timeout.Token); }
        catch (Exception ex) when (ex is HttpRequestException or FormatException or IOException ||
            ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 502, title: "Gerätehistorie konnte nicht gelesen werden.");
        }
    }
}
