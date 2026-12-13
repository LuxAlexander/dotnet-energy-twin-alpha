using Shared.Config;

namespace TelemetryPersistence;

/// <summary>Zuordnung für InfluxDB, unabhängig von Quelle und Transport.</summary>
internal sealed record TelemetryPoint(string Measurement, DateTimeOffset ModelTime,
    IReadOnlyDictionary<string, string> Tags, IReadOnlyDictionary<string, object> Fields);

internal sealed record MappedPoint(TelemetryPoint Point, string Source, long RunId,
    TelemetryPoint? Observed = null, string[]? Seen = null, bool CheckpointOnly = false);

internal interface ITelemetryWriter
{
    Task<WriteResult> WriteAsync(TelemetryPoint point, CancellationToken cancellationToken);
}

internal sealed record WriteResult(StorageFailure? Failure = null, int? HttpStatus = null)
{
    public bool Succeeded => Failure is null;
    public string Reason => Succeeded ? "" : StorageOperation.Describe(Failure, HttpStatus);
}

internal interface IMessageMapper
{
    string TopicFilter { get; }
    bool Matches(string topic);
    MappedPoint? Map(string topic, string payload);
    void Written(MappedPoint mapped);
}
