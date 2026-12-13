using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using Microsoft.VisualBasic.FileIO;

namespace EnergyTwin.Web.History;

internal sealed class WeatherHistoryReader(HttpClient http, IConfiguration config)
{
    private static readonly string[] Columns = ["_time", "location", "model_hour_utc", "message_id", "seq",
        "temperature_c", "irradiation_w_m2", "mode", "condition"];
    private static readonly string ColumnList = string.Join(", ", Columns.Select(column => $"\"{column}\""));
    private readonly QuerySettings? _settings = QuerySettings.Load(config);
    public bool IsConfigured => _settings is not null;

    public IAsyncEnumerable<HistoryChange> ReadChangesAsync(WeatherExportFilter filter, CancellationToken cancellationToken)
    {
        var settings = _settings ?? throw new InvalidOperationException("Wetterexport nicht konfiguriert.");
        return HistoryChanges.ReadAsync(http, settings.QueryUrl, settings.Token, settings.Bucket, "weather_changes",
            new(filter.MasterSession, filter.RunId), filter.From, filter.To, "location", filter.Location, cancellationToken);
    }

    public IAsyncEnumerable<WeatherExportPoint> ReadAsync(WeatherExportFilter filter, CancellationToken cancellationToken) =>
        ReadAsync(filter, null, cancellationToken);

    public async IAsyncEnumerable<WeatherHistorySource> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = _settings ?? throw new InvalidOperationException("Wetterhistorie nicht konfiguriert.");
        var flux = $$"""
            from(bucket: "{{settings.Bucket}}")
                |> range(start: time(v: "{{WeatherExportFilter.Earliest}}"), stop: time(v: "{{WeatherExportFilter.Latest}}"))
                |> filter(fn: (r) => r._measurement == "weather" and r._field == "message_id")
                |> last()
                |> keep(columns: ["_time", "master_session", "run_id", "location"])
            """;
        await foreach (var row in PvHistoryReader.QueryAsync(http, settings.QueryUrl, settings.Token, flux, cancellationToken))
        {
            if (!PvRun.TryParse($"{row.GetValueOrDefault("master_session")}:{row.GetValueOrDefault("run_id")}", out var run) ||
                row.GetValueOrDefault("location") is not { } location || !WeatherExportFilter.ValidLocation(location) ||
                !WeatherExportFilter.TryUtc(row.GetValueOrDefault("_time") ?? "", out var time))
                throw new FormatException("Ungültiger Wetterstandort oder Simulationslauf.");
            yield return new(run.Id, location, time);
        }
    }

    public async IAsyncEnumerable<WeatherExportPoint> ReadAsync(WeatherExportFilter filter, int? limit,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = _settings ?? throw new InvalidOperationException("Wetterexport nicht konfiguriert.");
        // Bucket, Laufkennung, Zeitgrenzen und Standort sind bereits auf eindeutige Literale beschränkt.
        var location = filter.Location is null ? "" : $" and r.location == \"{filter.Location}\"";
        var flux = FormattableString.Invariant($$"""
            from(bucket: "{{settings.Bucket}}")
                |> range(start: time(v: "{{filter.From}}"), stop: time(v: "{{filter.To}}"))
                |> filter(fn: (r) => r._measurement == "weather" and r.master_session == "{{filter.MasterSession:N}}" and r.run_id == "{{filter.RunId}}"{{location}})
                |> pivot(rowKey: ["_time"], columnKey: ["_field"], valueColumn: "_value")
                |> keep(columns: [{{ColumnList}}])
            """);
        if (limit is { } count)
            flux += FormattableString.Invariant($"\n|> sort(columns: [\"_time\"]) |> limit(n: {count})");
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.QueryUrl)
        {
            Content = JsonContent.Create(new { query = flux, dialect = new { annotations = Array.Empty<string>(), header = true } })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", settings.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/csv"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is not ("text/csv" or "application/csv"))
            throw new FormatException("InfluxDB hat keine CSV-Antwort geliefert.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var csv = new StreamReader(stream);
        int[]? indexes = null;
        while (await csv.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            // Das Wetter-Schema enthält keine Zeilenumbrüche in Textfeldern. Quoting und Kommas unterstützt der CSV-Parser.
            using var parser = new TextFieldParser(new StringReader(line)) { TrimWhiteSpace = false };
            parser.SetDelimiters(",");
            string[]? fields;
            try { fields = parser.ReadFields(); }
            catch (MalformedLineException) { throw new FormatException("Ungültige Wetter-CSV-Zeile."); }
            if (fields is null)
                continue;
            if (fields.Contains("error", StringComparer.Ordinal) && fields.Contains("reference", StringComparer.Ordinal))
                throw new FormatException("InfluxDB hat einen Abfragefehler gemeldet.");
            if (fields.Contains("_time", StringComparer.Ordinal))
            {
                indexes = Columns.Select(column => Array.IndexOf(fields, column)).ToArray();
                if (indexes.Any(index => index < 0))
                    throw new FormatException("Wetter-Abfragespalten fehlen.");
                continue;
            }
            if (indexes is null || fields.Length <= indexes.Max())
                throw new FormatException("Unvollständige Wetter-CSV-Zeile.");
            yield return ReadPoint(fields, indexes, filter);
        }
    }

    private static WeatherExportPoint ReadPoint(string[] fields, int[] indexes, WeatherExportFilter filter)
    {
        string Value(int position) => fields[indexes[position]];
        if (!WeatherExportFilter.TryUtc(Value(0), out var time) || !WeatherExportFilter.ValidLocation(Value(1)) ||
            filter.Location is not null && Value(1) != filter.Location ||
            !WeatherExportFilter.TryUtc(Value(2).Replace("+00:00", "Z", StringComparison.Ordinal), out var modelHour) ||
            Value(3).Length is 0 or > 100 || !long.TryParse(Value(4), NumberStyles.None, CultureInfo.InvariantCulture, out var seq) ||
            seq <= 0 || !TryNumber(Value(5), out var temperature) || !TryNumber(Value(6), out var irradiation) ||
            Value(7) is not ("automatic" or "manual") ||
            Value(8) is not ("Sunny" or "PartlyCloudy" or "Overcast" or "Storm" or "Snow" or "Night"))
            throw new FormatException("Wetterpunkt entspricht nicht dem Pilot-Schema.");
        return new(filter.MasterSession.ToString("N"), filter.RunId, Value(1), time, modelHour, Value(3), seq,
            temperature, irradiation, Value(7), Value(8));
    }

    private static bool TryNumber(string input, out double value) =>
        double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private sealed class QuerySettings(string bucket, string queryUrl, string token)
    {
        public string Bucket { get; } = bucket;
        public string QueryUrl { get; } = queryUrl;
        public string Token { get; } = token;

        public static QuerySettings? Load(IConfiguration config)
        {
            var bucket = config["WeatherExport:Bucket"] ?? LiveHistoryConfiguration.Bucket;
            var live = bucket.Equals(LiveHistoryConfiguration.Bucket, StringComparison.Ordinal);
            var org = config["WeatherExport:Organization"] ?? (live ? LiveHistoryConfiguration.Organization() : null);
            var token = Environment.GetEnvironmentVariable("ENERGYTWIN_WEATHER_EXPORT_TOKEN") ??
                (live ? LiveHistoryConfiguration.ReadToken() : null);
            if (string.IsNullOrWhiteSpace(org) || string.IsNullOrWhiteSpace(bucket) || bucket.Length > 100 ||
                !bucket.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ' ') ||
                string.IsNullOrWhiteSpace(token) || token.Any(c => c is < '!' or > '~') ||
                !Uri.TryCreate(config["WeatherExport:Url"] ?? "http://127.0.0.1:8086", UriKind.Absolute, out var uri) ||
                !uri.IsLoopback || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return null;
            return new(bucket, $"{uri.AbsoluteUri.TrimEnd('/')}/api/v2/query?org={Uri.EscapeDataString(org)}", token);
        }
    }
}

internal sealed record WeatherExportPoint(string MasterSession, long RunId, string Location, string SimTimeUtc,
    string ModelTimeUtc, string MessageId, long Seq, double TemperatureC, double IrradiationWm2, string Mode, string Condition);
