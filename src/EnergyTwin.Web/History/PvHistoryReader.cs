using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using Microsoft.VisualBasic.FileIO;

namespace EnergyTwin.Web.History;

internal sealed record PvHistorySource(PvRun Run, string DeviceId, string LastSampleUtc);

internal sealed record DeviceHistoryPoint(string MasterSession, long RunId, string DeviceId, string? PvSessionId,
    string SimTimeUtc, long Seq, string MessageId, string Quality, string QualityReason,
    IReadOnlyDictionary<string, double?> Values);

internal sealed record PvHistoryPoint(string MasterSession, long RunId, string DeviceId, string PvSessionId,
    string SimTimeUtc, long Seq, string MessageId, string Quality, string QualityReason,
    IReadOnlyDictionary<string, double?> Values)
{
    public double? Value(string key) => Values.GetValueOrDefault(key);
}

internal sealed class PvHistoryReader(HttpClient http, IConfiguration config)
{

    private readonly QuerySettings? _settings = QuerySettings.Load(config);
    public bool IsConfigured => _settings is not null;
    internal bool IsLive => _settings?.Bucket == LiveHistoryConfiguration.Bucket;

    public Task<IReadOnlyList<PvHistorySource>> ListAsync(CancellationToken cancellationToken) =>
        ListAsync(DeviceMeasurement.Pv, cancellationToken);

    public async Task<IReadOnlyList<PvHistorySource>> ListAsync(DeviceMeasurement measurement, CancellationToken cancellationToken)
    {
        var query = Source(measurement, PvHistoryFilter.Earliest, PvHistoryFilter.Latest) + "\n" + """
            |> filter(fn: (r) => r._field == "message_id")
            |> group(columns: ["master_session", "run_id", "device_id"])
            |> sort(columns: ["_time"])
            |> last()
            |> keep(columns: ["_time", "master_session", "run_id", "device_id"])
            """;
        var sources = new List<PvHistorySource>();
        await foreach (var row in QueryAsync(query, cancellationToken))
        {
            var (run, device, time) = ReadIdentity(row);
            sources.Add(new(run, device, time));
        }
        return sources.OrderByDescending(source => source.LastSampleUtc, StringComparer.Ordinal).ToArray();
    }

    public async IAsyncEnumerable<PvHistoryPoint> ReadAsync(PvHistoryFilter filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var point in ReadAsync(DeviceMeasurement.Pv, filter, null, cancellationToken))
            yield return new(point.MasterSession, point.RunId, point.DeviceId, point.PvSessionId!, point.SimTimeUtc,
                point.Seq, point.MessageId, point.Quality, point.QualityReason, point.Values);
    }

    public async IAsyncEnumerable<DeviceHistoryPoint> ReadAsync(DeviceMeasurement measurement, PvHistoryFilter filter,
        int? limit, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Filterliterale stammen ausschließlich aus der validierten Laufkennung, der Geräte-ID und UTC-Zeitgrenzen.
        var device = filter.DeviceId is null ? "" : $" and r.device_id == \"{filter.DeviceId}\"";
        var query = Source(measurement, filter.From, filter.To) + "\n" + FormattableString.Invariant($$"""
            |> filter(fn: (r) => r.master_session == "{{filter.Run.MasterSession:N}}" and r.run_id == "{{filter.Run.RunId}}"{{device}})
            |> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")
            |> sort(columns: ["_time"])
            """);
        if (limit is { } count)
            query += FormattableString.Invariant($"\n|> limit(n: {count})");
        await foreach (var row in QueryAsync(query, cancellationToken))
        {
            var (run, deviceId, time) = ReadIdentity(row);
            string? processId = null;
            if (measurement == DeviceMeasurement.Pv)
            {
                if (!Guid.TryParseExact(row.GetValueOrDefault("pv_session"), "N", out var process) || process == Guid.Empty)
                    throw new FormatException("Ungültige PV-Prozesskennung.");
                processId = process.ToString("N");
            }
            if (run != filter.Run || filter.DeviceId is not null && filter.DeviceId != deviceId ||
                !long.TryParse(row.GetValueOrDefault("seq"), NumberStyles.None, CultureInfo.InvariantCulture, out var seq) ||
                row.GetValueOrDefault("message_id") is not { Length: > 0 and <= 200 } messageId ||
                row.GetValueOrDefault("quality") is not ("good" or "uncertain") ||
                row.GetValueOrDefault("quality_reason") is not { Length: > 0 } reason)
                throw new FormatException("Gerätepunkt entspricht nicht dem Historienvertrag.");

            var values = new Dictionary<string, double?>(StringComparer.Ordinal);
            foreach (var key in measurement.Fields)
            {
                var raw = row.GetValueOrDefault(key);
                if (string.IsNullOrEmpty(raw))
                    values[key] = null;
                else if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
                    values[key] = value;
                else
                    throw new FormatException("Ungültiger Zahlenwert in der Gerätehistorie.");
            }
            yield return new(run.MasterSession.ToString("N"), run.RunId, deviceId, processId, time,
                seq, messageId, row["quality"], reason, values);
        }
    }

    private string Source(DeviceMeasurement measurement, string from, string to)
    {
        var settings = _settings ?? throw new InvalidOperationException("PV-Historie nicht konfiguriert.");
        return $$"""
            from(bucket: "{{settings.Bucket}}")
            |> range(start: time(v: "{{from}}"), stop: time(v: "{{to}}"))
            |> filter(fn: (r) => r._measurement == "{{measurement.Name}}")
            """;
    }

    private static (PvRun Run, string DeviceId, string Time) ReadIdentity(Dictionary<string, string> row)
    {
        if (!PvRun.TryParse($"{row.GetValueOrDefault("master_session")}:{row.GetValueOrDefault("run_id")}", out var run) ||
            row.GetValueOrDefault("device_id") is not { } device || !PvHistoryFilter.ValidDevice(device) ||
            row.GetValueOrDefault("_time") is not { } rawTime || !WeatherExportFilter.TryUtc(rawTime, out var time))
            throw new FormatException("Ungültige PV-Laufkennung oder Modellzeit.");
        return (run, device, time);
    }

    private async IAsyncEnumerable<Dictionary<string, string>> QueryAsync(string flux,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = _settings ?? throw new InvalidOperationException("PV-Historie nicht konfiguriert.");
        await foreach (var row in QueryAsync(http, settings.QueryUrl, settings.Token, flux, cancellationToken))
            yield return row;
    }

    public IAsyncEnumerable<HistoryChange> ReadChangesAsync(PvHistoryFilter filter, CancellationToken cancellationToken)
    {
        var settings = _settings ?? throw new InvalidOperationException("PV-Historie nicht konfiguriert.");
        return HistoryChanges.ReadAsync(http, settings.QueryUrl, settings.Token, settings.Bucket, "pv_changes",
            filter.Run, filter.From, filter.To, "device_id", filter.DeviceId, cancellationToken);
    }

    internal static async IAsyncEnumerable<Dictionary<string, string>> QueryAsync(HttpClient http,
        string queryUrl, string readToken, string flux, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, queryUrl)
        {
            Content = JsonContent.Create(new { query = flux, dialect = new { annotations = Array.Empty<string>(), header = true } })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", readToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/csv"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is not ("text/csv" or "application/csv"))
            throw new FormatException("InfluxDB hat keine CSV-Antwort geliefert.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var csv = new StreamReader(stream);
        string[]? header = null;
        while (await csv.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            // Historienfelder sind numerisch oder einzeilig, auch das JSON der Änderungsfelder.
            using var parser = new TextFieldParser(new StringReader(line)) { TrimWhiteSpace = false };
            parser.SetDelimiters(",");
            string[]? fields;
            try { fields = parser.ReadFields(); }
            catch (MalformedLineException ex) { throw new FormatException("Ungültige Historien-CSV-Zeile.", ex); }
            if (fields is null)
                continue;
            if (fields.Contains("error", StringComparer.Ordinal) && fields.Contains("reference", StringComparer.Ordinal))
                throw new FormatException("InfluxDB hat einen Historien-Abfragefehler gemeldet.");
            if (fields.Contains("_time", StringComparer.Ordinal) && fields.Contains("table", StringComparer.Ordinal))
            {
                header = fields;
                continue;
            }
            if (header is null || header.Length != fields.Length)
                throw new FormatException("Unvollständige Historien-CSV-Zeile.");
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < fields.Length; i++)
                row[header[i]] = fields[i];
            yield return row;
        }
    }

    private sealed record QuerySettings(string Bucket, string QueryUrl, string Token)
    {
        public static QuerySettings? Load(IConfiguration config)
        {
            var bucket = config["PvHistory:Bucket"] ?? LiveHistoryConfiguration.Bucket;
            var live = bucket.Equals(LiveHistoryConfiguration.Bucket, StringComparison.Ordinal);
            var org = config["PvHistory:Organization"] ?? (live ? LiveHistoryConfiguration.Organization() : null);
            var token = Environment.GetEnvironmentVariable("ENERGYTWIN_PV_HISTORY_TOKEN") ??
                (live ? LiveHistoryConfiguration.ReadToken() : null);
            if (string.IsNullOrWhiteSpace(org) || string.IsNullOrWhiteSpace(bucket) || bucket.Length > 100 ||
                !bucket.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ' ') ||
                string.IsNullOrWhiteSpace(token) || token.Any(c => c is < '!' or > '~') ||
                !Uri.TryCreate(config["PvHistory:Url"] ?? "http://127.0.0.1:8086", UriKind.Absolute, out var uri) ||
                !uri.IsLoopback || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return null;
            return new(bucket, $"{uri.AbsoluteUri.TrimEnd('/')}/api/v2/query?org={Uri.EscapeDataString(org)}", token);
        }
    }
}
