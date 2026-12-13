using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TelemetryPersistence;

/// <summary>Vergleicht beobachtete fachliche Stände, ohne Messpunkte bei gleicher Modellzeit zu überschreiben.</summary>
internal sealed class ChangeTracker(string? directory = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<(string Measurement, string Source), (string Key, Snapshot Snapshot)> _latest = new();

    public MappedPoint? Map(TelemetryPoint point, string source, long runId)
    {
        var key = Key(point, source);
        var stream = (point.Measurement, source);
        var current = SnapshotOf(point);
        var previous = _latest.TryGetValue(stream, out var cached) && cached.Key == key ? cached.Snapshot : null;
        if (previous is null && directory is not null && File.Exists(PathFor(key)))
        {
            try
            {
                previous = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(PathFor(key)), Json)
                    ?? throw new InvalidDataException("Ungültiger Ereignis-Checkpoint.");
            }
            catch (JsonException ex) { throw new InvalidDataException("Ungültiger Ereignis-Checkpoint.", ex); }
            _latest[stream] = (key, previous);
        }
        if (previous is null)
            return new(point, source, runId);
        if (current.Time < previous.Time || previous.Seen.Contains(current.MessageId, StringComparer.Ordinal))
            return null;

        var changes = new Dictionary<string, Change>(StringComparer.Ordinal);
        foreach (var (field, value) in current.Values)
            if (previous.Values.TryGetValue(field, out var old) && !JsonElement.DeepEquals(old, value))
                changes.Add(field, new(old, value));

        if (current.Time > previous.Time)
            return point.Measurement == "weather" && previous.Hour == current.Hour && changes.Count == 0
                ? null : new(point, source, runId);
        var seen = previous.Seen.Append(current.MessageId).ToArray();
        if (changes.Count == 0)
            return new(point, source, runId, Seen: seen, CheckpointOnly: true);

        var tags = new Dictionary<string, string>(point.Tags, StringComparer.Ordinal)
        {
            ["event_id"] = Hash(key + ":" + current.MessageId)
        };
        var fields = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["message_id"] = current.MessageId,
            ["seq"] = point.Fields["seq"],
            ["changes"] = JsonSerializer.Serialize(changes, Json)
        };
        return new(new(point.Measurement + "_changes", point.ModelTime, tags, fields), source, runId,
            point, seen);
    }

    public async Task SaveAsync(MappedPoint mapped, CancellationToken cancellationToken)
    {
        if (directory is null || !Tracks(mapped))
            return;
        var point = mapped.Observed ?? mapped.Point;
        Directory.CreateDirectory(directory);
        var path = PathFor(Key(point, mapped.Source));
        var pending = path + ".tmp";
        await File.WriteAllTextAsync(pending, JsonSerializer.Serialize(SnapshotOf(point, mapped.Seen), Json), cancellationToken);
        File.Move(pending, path, overwrite: true);
    }

    public void Written(MappedPoint mapped)
    {
        var point = mapped.Observed ?? mapped.Point;
        _latest[(point.Measurement, mapped.Source)] = (Key(point, mapped.Source), SnapshotOf(point, mapped.Seen));
    }

    private static bool Tracks(MappedPoint mapped) => (mapped.Observed ?? mapped.Point).Measurement is "pv" or "weather";
    private string PathFor(string key) => Path.Combine(directory!, key + ".json");
    private static string Key(TelemetryPoint point, string source) => Hash(string.Join(':', point.Measurement, source,
        point.Tags["master_session"], point.Tags["run_id"], point.Tags.GetValueOrDefault("pv_session")));
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static Snapshot SnapshotOf(TelemetryPoint point, string[]? seen = null)
    {
        var id = (string)point.Fields["message_id"];
        return new(point.ModelTime, id, point.Fields.GetValueOrDefault("model_hour_utc") as string,
            point.Fields.Where(field => field.Key is not ("message_id" or "seq" or "quality" or "quality_reason" or "model_hour_utc"))
                .ToDictionary(field => field.Key, field => JsonSerializer.SerializeToElement(field.Value), StringComparer.Ordinal),
            seen ?? [id]);
    }

    private sealed record Snapshot(DateTimeOffset Time, string MessageId, string? Hour,
        Dictionary<string, JsonElement> Values, string[] Seen);
    private sealed record Change(JsonElement OldValue, JsonElement NewValue);
}
