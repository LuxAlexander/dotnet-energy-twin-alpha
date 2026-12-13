using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace EnergyTwin.Web.History;

internal static class PvExportEndpoint
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] Newline = "\n"u8.ToArray();

    public static void MapPvExport(this WebApplication app) =>
        app.MapGet("/api/v1/simulations/{simulationId}/pv/export", ExportAsync);

    public static string Url(string simulationId, string deviceId, string? from, string? to)
    {
        var filters = new Dictionary<string, string?> { ["deviceId"] = deviceId, ["from"] = from, ["to"] = to };
        return QueryHelpers.AddQueryString($"/api/v1/simulations/{simulationId}/pv/export", filters);
    }

    private static async Task ExportAsync(string simulationId, HttpContext context, PvHistoryReader reader,
        ILogger<PvHistoryReader> log)
    {
        var query = context.Request.Query;
        if (query.Any(item => item.Key is not ("deviceId" or "from" or "to") || item.Value.Count != 1 ||
                string.IsNullOrEmpty(item.Value[0])) ||
            !PvHistoryFilter.TryCreate(simulationId, query["deviceId"].FirstOrDefault(), query["from"].FirstOrDefault(),
                query["to"].FirstOrDefault(), out var filter) || filter is null)
        {
            await Results.Problem(statusCode: 400, title: "Ungültige PV-Exportfilter",
                detail: "Erwartet: <Master-UUID ohne Bindestriche>:<Lauf>, optional deviceId, from und to in UTC mit Z.")
                .ExecuteAsync(context);
            return;
        }
        if (!reader.IsConfigured)
        {
            await Results.Problem(statusCode: 503, title: "PV-Historie nicht konfiguriert").ExecuteAsync(context);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        try
        {
            await using var rows = reader.ReadAsync(filter, token).GetAsyncEnumerator(token);
            bool hasRow = await rows.MoveNextAsync();
            await using var changes = reader.ReadChangesAsync(filter, token).GetAsyncEnumerator(token);
            bool hasChange = await changes.MoveNextAsync();
            context.Response.ContentType = "application/x-ndjson; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentDisposition = $"attachment; filename=\"pv-{filter.Run.MasterSession:N}-{filter.Run.RunId.ToString(CultureInfo.InvariantCulture)}.ndjson\"";
            while (hasRow)
            {
                await JsonSerializer.SerializeAsync(context.Response.Body, rows.Current, Json, token);
                await context.Response.Body.WriteAsync(Newline, token);
                await context.Response.Body.FlushAsync(token);
                hasRow = await rows.MoveNextAsync();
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
            log.LogWarning("PV-Export abgebrochen: InfluxDB oder Antwortformat nicht verfügbar.");
            if (context.Response.HasStarted)
            {
                context.Abort();
                return;
            }
            context.Response.Clear();
            await Results.Problem(statusCode: ex is OperationCanceledException ? 504 : 502,
                title: "PV-Daten nicht verfügbar").ExecuteAsync(context);
        }
    }
}
