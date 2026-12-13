using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EnergyTwin.Web.History;

internal sealed record HistoryChange(string MasterSession, long RunId, string SimTimeUtc, string EventId,
    string MessageId, long Seq, JsonElement Changes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DeviceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PvSessionId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Location)
{
    public string Kind => "change";
}

internal static class HistoryChanges
{
    public static async IAsyncEnumerable<HistoryChange> ReadAsync(HttpClient http, string queryUrl, string readToken,
        string bucket, string measurement, PvRun run, string from, string to, string sourceTag, string? source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Tabellennamen sind fest. Die übrigen Literale wurden bei der Konfiguration oder am HTTP-Eingang geprüft.
        var sourceFilter = source is null ? "" : $" and r.{sourceTag} == \"{source}\"";
        var flux = FormattableString.Invariant($$"""
            from(bucket: "{{bucket}}")
                |> range(start: time(v: "{{from}}"), stop: time(v: "{{to}}"))
                |> filter(fn: (r) => r._measurement == "{{measurement}}" and r.master_session == "{{run.MasterSession:N}}" and r.run_id == "{{run.RunId}}"{{sourceFilter}})
                |> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")
            """);
        bool pv = sourceTag == "device_id";
        await foreach (var row in PvHistoryReader.QueryAsync(http, queryUrl, readToken, flux, cancellationToken))
        {
            var actualSource = row.GetValueOrDefault(sourceTag);
            var process = row.GetValueOrDefault("pv_session");
            if (actualSource is null || (pv ? !PvHistoryFilter.ValidDevice(actualSource) : !WeatherExportFilter.ValidLocation(actualSource)) ||
                source is not null && actualSource != source || pv && (!Guid.TryParseExact(process, "N", out var id) || id == Guid.Empty) ||
                row.GetValueOrDefault("master_session") != run.MasterSession.ToString("N") ||
                row.GetValueOrDefault("run_id") != run.RunId.ToString(CultureInfo.InvariantCulture) ||
                !WeatherExportFilter.TryUtc(row.GetValueOrDefault("_time") ?? "", out var time) ||
                row.GetValueOrDefault("event_id") is not { Length: 64 } eventId || !eventId.All(char.IsAsciiHexDigit) ||
                row.GetValueOrDefault("message_id") is not { Length: > 0 and <= 200 } messageId ||
                !long.TryParse(row.GetValueOrDefault("seq"), NumberStyles.None, CultureInfo.InvariantCulture, out var seq))
                throw new FormatException("Ungültiger Eintrag im Änderungsstrom.");
            JsonElement changes;
            try
            {
                using var document = JsonDocument.Parse(row.GetValueOrDefault("changes") ?? "");
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new FormatException("Die Ereignisänderungen sind kein JSON-Objekt.");
                changes = document.RootElement.Clone();
            }
            catch (JsonException ex) { throw new FormatException("Ungültiges Änderungs-JSON.", ex); }
            yield return new(run.MasterSession.ToString("N"), run.RunId, time, eventId, messageId, seq, changes,
                pv ? actualSource : null, pv ? process : null, pv ? null : actualSource);
        }
    }
}
