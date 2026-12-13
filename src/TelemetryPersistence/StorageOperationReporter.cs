using Microsoft.Extensions.Logging;
using Shared.Config;

namespace TelemetryPersistence;

/// <summary>Protokolliert nur Änderungen des Schreibzustands und fasst gleiche Fehler zusammen.</summary>
internal sealed class StorageOperationReporter(StorageOperations operations, ILogger<StorageOperationReporter> log)
{
    private StorageOperation[]? _entries;
    private bool _logUnavailable;

    public async Task ObserveAsync(WriteResult result, CancellationToken cancellationToken)
    {
        try
        {
            _entries ??= await operations.ReadAsync(cancellationToken);
            var previous = _entries.LastOrDefault();
            if (result.Succeeded && previous?.Failure is null)
                return;

            var now = DateTimeOffset.UtcNow;
            if (previous is not null && previous.LastUtc > now)
                now = previous.LastUtc;
            StorageOperation[] updated;
            if (!result.Succeeded && previous is { Failure: { } failure } &&
                failure == result.Failure && previous.HttpStatus == result.HttpStatus)
            {
                updated = [.. _entries.Take(_entries.Length - 1), previous with
                {
                    LastUtc = now,
                    Attempts = previous.Attempts == int.MaxValue ? int.MaxValue : previous.Attempts + 1
                }];
            }
            else
            {
                updated = [.. _entries.TakeLast(99), new(now, now, result.Failure, result.HttpStatus, 1)];
            }
            await operations.SaveAsync(updated, cancellationToken);
            _entries = updated;
            _logUnavailable = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!_logUnavailable)
                log.LogWarning("Lokales Betriebslog für die Datenspeicherung nicht verfügbar.");
            _logUnavailable = true;
        }
    }
}
