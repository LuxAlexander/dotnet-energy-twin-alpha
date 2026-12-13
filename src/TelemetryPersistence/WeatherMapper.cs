using System.Globalization;
using System.Text.Json;

namespace TelemetryPersistence;

internal sealed class WeatherMapper(ChangeTracker? changes = null) : IMessageMapper
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ChangeTracker _changes = changes ?? new();
    public string TopicFilter => "energytwin/weather/+/measurements";
    public bool Matches(string topic) => topic.StartsWith("energytwin/weather/", StringComparison.Ordinal) &&
        topic.EndsWith("/measurements", StringComparison.Ordinal);

    public MappedPoint? Map(string topic, string payload)
    {
        var message = JsonSerializer.Deserialize<WeatherMessage>(payload, Json);
        if (message is null || message.SchemaVersion != 1 ||
            message.Location is not { Length: > 0 and <= 40 } location ||
            !location.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-') ||
            topic != $"energytwin/weather/{location}/measurements" ||
            message.MasterSession is not { } session || session == Guid.Empty ||
            message.RunId is not > 0 || message.Seq is not > 0 ||
            message.MessageId is not { Length: > 0 and <= 100 } id || id.Contains('\r') || id.Contains('\n') ||
            message.SimTimeUtc is not { } simTime || simTime.Offset != TimeSpan.Zero || simTime == default ||
            message.ModelTimeUtc is not { } modelTime || modelTime.Offset != TimeSpan.Zero || modelTime == default ||
            message.Mode is not ("automatic" or "manual") ||
            message.Condition is not ("Sunny" or "PartlyCloudy" or "Overcast" or "Storm" or "Snow" or "Night") ||
            message.Measurements is not { } values)
        {
            throw new FormatException("Wetter-Nachricht erfüllt den Vertrag nicht.");
        }

        var temperature = Read(values, "temperature_c", "°C");
        var irradiation = Read(values, "irradiation_w_m2", "W/m²");
        var hour = modelTime.ToString("O", CultureInfo.InvariantCulture);

        var runId = message.RunId.Value;
        var point = new TelemetryPoint("weather", simTime,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["location"] = location,
                ["master_session"] = session.ToString("N"),
                ["run_id"] = runId.ToString(CultureInfo.InvariantCulture)
            },
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["temperature_c"] = temperature,
                ["irradiation_w_m2"] = irradiation,
                ["condition"] = message.Condition,
                ["mode"] = message.Mode,
                ["model_hour_utc"] = hour,
                ["seq"] = message.Seq.Value,
                ["message_id"] = id
            });
        return _changes.Map(point, location, runId);
    }

    public void Written(MappedPoint mapped) => _changes.Written(mapped);

    private static double Read(WeatherValue?[] values, string key, string unit)
    {
        var matches = values.Where(value => value?.Key == key).Take(2).ToArray();
        if (matches is [{ Value: { } number, Unit: { } actualUnit }] && double.IsFinite(number) && actualUnit == unit)
            return number;
        throw new FormatException("Wetter-Messwert fehlt, ist doppelt oder hat eine ungültige Einheit.");
    }

    private sealed record WeatherMessage(int SchemaVersion, string? Location, Guid? MasterSession, long? RunId,
        long? Seq, string? MessageId, DateTimeOffset? SimTimeUtc, DateTimeOffset? ModelTimeUtc,
        string? Mode, string? Condition, WeatherValue?[]? Measurements);
    private sealed record WeatherValue(string? Key, double? Value, string? Unit);
}
