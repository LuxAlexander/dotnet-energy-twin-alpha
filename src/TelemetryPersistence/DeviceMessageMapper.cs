using System.Globalization;
using System.Text.Json;

namespace TelemetryPersistence;

/// <summary>Ein Messwert der Gateway-Nachricht; <c>Value</c> ist <c>null</c>, wenn das Register keine endliche Zahl enthielt.</summary>
internal sealed record DeviceValue(double? Value, string Unit);

/// <summary>Geprüfte Gerätelesung mit eindeutiger Laufkennung, wie sie eine Feldzuordnung erhält.</summary>
internal sealed record DeviceReading(string DeviceId, string DeviceType, Guid MasterSession, long RunId, long SimTimeEpoch,
    long Seq, string MessageId, string Quality, string QualityReason, IReadOnlyDictionary<string, DeviceValue> Values);

/// <summary>
/// Fachliche Feldzuordnung eines Gerätetyps (Feldliste im Zeitreihenvertrag LB05). Je Gerätetyp eine Klasse,
/// verantwortet von der für das Gerät zuständigen Person; registriert über DI.
/// </summary>
internal interface IDeviceFieldMap
{
    /// <summary>Wert von <c>deviceType</c> in der Gateway-Nachricht, z. B. <c>Charger</c>.</summary>
    string DeviceType { get; }

    /// <summary>InfluxDB-Measurement des Gerätetyps.</summary>
    string Measurement { get; }

    /// <summary>Messpunkte dieser Quelle zusätzlich nach PV-Prozessabschnitt trennen.</summary>
    bool UsesPvSession => false;

    /// <summary>
    /// Ausgewählte Felder. Ein fehlender Wert (<c>null</c>) wird ausgelassen, nie als 0 geschrieben.
    /// </summary>
    /// <exception cref="FormatException">Die Nachricht passt nicht zum Registerplan des Geräts (Schlüssel oder Einheit).</exception>
    IReadOnlyDictionary<string, object> Fields(DeviceReading reading);
}

/// <summary>
/// Gemeinsamer Empfang der Gerätenachrichten des Gateways (Nachrichtenvertrag LB03 §3 mit den optionalen LB05-Feldern).
/// Prüft den Umschlag, wendet die Qualitätsregeln des Zeitreihenvertrags an und übergibt an die Feldzuordnung des
/// Gerätetyps. Geräte ohne registrierte Zuordnung werden quittiert, aber nicht gespeichert.
/// </summary>
/// <remarks>
/// Ein Messpunkt entsteht nur mit Master-Sitzung, Lauf und Modellzeit und nur für eine neue Modellzeit innerhalb des
/// Laufs. Wiederholungen desselben Stands (Pause, Wiederzustellung) und Änderungen bei gleicher Modellzeit erzeugen
/// keinen Punkt; Letztere sind Ereignisse und gehören in den Ereignisstrom. <c>stale</c>, <c>masterLost</c>,
/// <c>noTime</c> und <c>standalone</c> erzeugen keinen Punkt.
/// </remarks>
internal sealed class DeviceMessageMapper : IMessageMapper
{
    private const string Prefix = "energytwin/devices/";
    private const string Suffix = "/measurements";
    private const string PvSessionTag = "pv_session";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> Qualities = ["good", "uncertain", "bad"];
    private static readonly HashSet<string> Reasons =
        ["running", "paused", "standalone", "stale", "invalidValue", "masterLost", "noTime"];
    private static readonly HashSet<string> NotHistorized = ["stale", "masterLost", "noTime", "standalone"];

    private readonly Dictionary<string, IDeviceFieldMap> _maps;
    private readonly Dictionary<string, Sample> _last = new(StringComparer.Ordinal);
    private readonly ChangeTracker _changes;

    public DeviceMessageMapper(IEnumerable<IDeviceFieldMap> maps, ChangeTracker? changes = null)
    {
        _maps = maps.ToDictionary(map => map.DeviceType, StringComparer.Ordinal);
        _changes = changes ?? new();
    }

    public string TopicFilter => "energytwin/devices/+/measurements";

    public bool Matches(string topic) => topic.StartsWith(Prefix, StringComparison.Ordinal) &&
        topic.EndsWith(Suffix, StringComparison.Ordinal);

    public MappedPoint? Map(string topic, string payload)
    {
        var message = JsonSerializer.Deserialize<GatewayMessage>(payload, Json);
        if (message is null || message.SchemaVersion != 1 ||
            message.DeviceId is not { } deviceId || !IsDeviceId(deviceId) ||
            topic != $"{Prefix}{deviceId}{Suffix}" ||
            message.DeviceType is not { Length: > 0 and <= 40 } deviceType ||
            message.SimTimeEpoch is not { } epoch || message.RunId is not { } runId || message.Seq is not { } seq ||
            message.Quality is not { } quality || !Qualities.Contains(quality) ||
            message.QualityReason is not { } reason || !Reasons.Contains(reason) ||
            message.Measurements is not { } measurements)
        {
            throw new FormatException("Gerätenachricht erfüllt den Nachrichtenvertrag nicht.");
        }

        var values = new Dictionary<string, DeviceValue>(StringComparer.Ordinal);
        foreach (var measurement in measurements)
        {
            if (measurement is not { Key: { } key, Unit: { } unit } || !IsKey(key) ||
                measurement.Value is { } v && !double.IsFinite(v) || !values.TryAdd(key, new(measurement.Value, unit)))
                throw new FormatException("Messwert ohne gültigen Schlüssel, mit ungültiger Zahl oder doppelt.");
        }

        // Ohne Feldzuordnung (noch nicht angebundenes Gerät) oder ohne eindeutige Laufkennung (Altgerät, Lücke): nur live
        if (!_maps.TryGetValue(deviceType, out var map) ||
            message.MasterSession is not { } session || session == Guid.Empty || message.MessageId is not { } messageId ||
            runId <= 0 || epoch <= 0 || quality == "bad" || NotHistorized.Contains(reason))
            return null;

        Guid? process = map.UsesPvSession ? message.PvSessionId : null;
        if (map.UsesPvSession && (process is null || process == Guid.Empty))
            return null;

        if (messageId.Length > 200 || !messageId.StartsWith(
                FormattableString.Invariant($"{deviceId}:{session:N}:{runId}:{epoch}:"), StringComparison.Ordinal) ||
            process is { } pv && !messageId.EndsWith($":{pv:N}", StringComparison.Ordinal))
            throw new FormatException("messageId passt nicht zu Gerät, Lauf, Modellzeit oder Prozessabschnitt.");

        if (!map.UsesPvSession && _last.TryGetValue(deviceId, out var last) && last.Session == session && last.RunId == runId &&
            epoch <= last.Epoch)
            return null;

        var reading = new DeviceReading(deviceId, deviceType, session, runId, epoch, seq, messageId, quality, reason, values);
        var fields = new Dictionary<string, object>(map.Fields(reading), StringComparer.Ordinal);
        if (fields.Count == 0)
            return null;

        fields["seq"] = seq;
        fields["message_id"] = messageId;
        fields["quality"] = quality;
        fields["quality_reason"] = reason;

        var tags = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["device_id"] = deviceId,
            ["master_session"] = session.ToString("N"),
            ["run_id"] = runId.ToString(CultureInfo.InvariantCulture)
        };
        if (process is { } processSession)
            tags[PvSessionTag] = processSession.ToString("N");

        var point = new TelemetryPoint(map.Measurement, DateTimeOffset.FromUnixTimeSeconds(epoch), tags, fields);
        return map.UsesPvSession ? _changes.Map(point, deviceId, runId) : new(point, deviceId, runId);
    }

    public void Written(MappedPoint mapped)
    {
        if (mapped.Point.Tags.ContainsKey(PvSessionTag))
        {
            _changes.Written(mapped);
            return;
        }
        _last[mapped.Source] = new(Guid.ParseExact(mapped.Point.Tags["master_session"], "N"), mapped.RunId,
            mapped.Point.ModelTime.ToUnixTimeSeconds());
    }

    private static bool IsDeviceId(string value) => value.Length is > 0 and <= 40 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static bool IsKey(string value) => value.Length is > 0 and <= 80 &&
        value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    private sealed record GatewayMessage(int SchemaVersion, string? DeviceId, string? DeviceType, long? SimTimeEpoch,
        long? RunId, long? Seq, string? Quality, string? QualityReason, Guid? MasterSession, string? MessageId,
        GatewayMeasurement?[]? Measurements, Guid? PvSessionId);

    private sealed record GatewayMeasurement(string? Key, double? Value, string? Unit);

    private sealed record Sample(Guid Session, long RunId, long Epoch);
}

/// <summary>Lesehilfen für Feldzuordnungen: Schlüssel und Einheit prüfen, fehlende Werte auslassen.</summary>
internal static class DeviceFields
{
    /// <summary>Gleitkommawert; fehlt der Wert (<c>null</c>), bleibt das Feld weg.</summary>
    public static void AddFloat(Dictionary<string, object> fields, DeviceReading reading, string key, string unit)
    {
        if (Read(reading, key, unit) is { } value)
            fields[key] = value;
    }

    /// <summary>Ganzzahl (Zustände, Codes, Zähler aus UInt16-Registern); fehlt der Wert, bleibt das Feld weg.</summary>
    public static void AddInteger(Dictionary<string, object> fields, DeviceReading reading, string key, string unit = "")
    {
        if (Integer(reading, key, unit) is { } value)
            fields[key] = value;
    }

    /// <exception cref="FormatException">Schlüssel fehlt, Einheit falsch oder keine Ganzzahl.</exception>
    public static long? Integer(DeviceReading reading, string key, string unit = "")
    {
        if (Read(reading, key, unit) is not { } value)
            return null;
        if (value != Math.Floor(value) || value is < 0 or > uint.MaxValue)
            throw new FormatException($"{key} ist keine gültige Ganzzahl.");
        return (long)value;
    }

    /// <exception cref="FormatException">Schlüssel fehlt oder Einheit passt nicht zur Feldliste.</exception>
    public static double? Read(DeviceReading reading, string key, string unit)
    {
        if (!reading.Values.TryGetValue(key, out var value) || value.Unit != unit)
            throw new FormatException($"{reading.DeviceType}: Messwert {key} fehlt oder hat nicht die Einheit '{unit}'.");
        return value.Value;
    }
}
