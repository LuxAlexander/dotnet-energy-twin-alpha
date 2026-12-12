namespace TelemetryPersistence;

/// <summary>Zuordnung für InfluxDB, unabhängig von Quelle und Transport.</summary>
internal sealed record TelemetryPoint(string Measurement, DateTimeOffset ModelTime,
    IReadOnlyDictionary<string, string> Tags, IReadOnlyDictionary<string, object> Fields);

internal sealed record MappedPoint(TelemetryPoint Point, string Source, long RunId);

internal interface ITelemetryWriter
{
    Task<WriteResult> WriteAsync(TelemetryPoint point, CancellationToken cancellationToken);
}

internal sealed record WriteResult(bool Succeeded, string Reason);

internal interface IMessageMapper
{
    string TopicFilter { get; }
    bool Matches(string topic);
    MappedPoint? Map(string topic, string payload);
    void Written(MappedPoint mapped);
}
