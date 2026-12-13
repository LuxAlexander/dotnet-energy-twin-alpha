using System.Text.Json;

namespace Shared.Config;

public enum StorageFailure { Http, Timeout, Unreachable, InvalidPoint }

public sealed record StorageOperation(DateTimeOffset FirstUtc, DateTimeOffset LastUtc,
    StorageFailure? Failure, int? HttpStatus, int Attempts)
{
    public string Title => Failure is null ? "Schreiben wieder möglich" : "Schreibfehler";
    public string Detail => Describe(Failure, HttpStatus);

    public static string Describe(StorageFailure? failure, int? httpStatus) => failure switch
    {
        StorageFailure.Http => $"InfluxDB antwortet mit HTTP {httpStatus}.",
        StorageFailure.Timeout => "Zeitlimit beim InfluxDB-Schreibzugriff.",
        StorageFailure.Unreachable => "InfluxDB ist für den Schreibzugriff nicht erreichbar.",
        StorageFailure.InvalidPoint => "Telemetrie kann nicht als InfluxDB-Zeile geschrieben werden.",
        null => "InfluxDB hat einen Schreibzugriff bestätigt.",
        _ => "Unbekannter Schreibfehler."
    };
}

/// <summary>Begrenztes Dateiprotokoll für einen Worker und beliebig viele lesende Leitstände.</summary>
public sealed class StorageOperations(string path)
{
    private const int MaxEntries = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { IgnoreReadOnlyProperties = true };

    public static string PathFor(string? configuredPath) => Path.GetFullPath(configuredPath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnergyTwin", "telemetry-operations.json"));

    public async Task<StorageOperation[]> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 4096, useAsync: true);
            if (input.Length > 64 * 1024)
                throw new InvalidDataException("Betriebslog überschreitet die Größenbegrenzung.");
            var entries = await JsonSerializer.DeserializeAsync<StorageOperation[]>(input, Json, cancellationToken);
            if (entries is null || entries.Length > MaxEntries || entries.Any(entry => entry is null || entry.Attempts < 1 ||
                    entry.FirstUtc == default || entry.FirstUtc > entry.LastUtc ||
                    (entry.Failure == StorageFailure.Http ? entry.HttpStatus is not (>= 100 and <= 599) : entry.HttpStatus is not null) ||
                    entry.Failure is { } failure && !Enum.IsDefined(failure)))
                throw new InvalidDataException("Betriebslog enthält ungültige Einträge.");
            return entries;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException ex) { throw new InvalidDataException("Betriebslog ist nicht lesbar.", ex); }
    }

    public async Task SaveAsync(StorageOperation[] entries, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = path + ".tmp";
        await using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None,
                         bufferSize: 4096, useAsync: true))
            await JsonSerializer.SerializeAsync(output, entries.TakeLast(MaxEntries).ToArray(), Json, cancellationToken);
        File.Move(pending, path, overwrite: true);
    }
}
