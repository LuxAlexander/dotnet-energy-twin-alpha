using System.Globalization;

namespace EnergyTwin.Web.History;

internal readonly record struct PvRun(Guid MasterSession, long RunId)
{
    public string Id => FormattableString.Invariant($"{MasterSession:N}:{RunId}");

    public static bool TryParse(string value, out PvRun run)
    {
        run = default;
        if (value.Length < 34 || value[32] != ':' ||
            !Guid.TryParseExact(value.AsSpan(0, 32), "N", out var session) || session == Guid.Empty ||
            !long.TryParse(value.AsSpan(33), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
            return false;
        run = new(session, number);
        return true;
    }
}

internal sealed record PvHistoryFilter(PvRun Run, string? DeviceId, string From, string To)
{
    // Modbus liefert die Modellzeit als vorzeichenlose Unix-Sekunden. Die Obergrenze ist exklusiv.
    public const string Earliest = "1970-01-01T00:00:00.000000000Z";
    public const string Latest = "2106-02-07T06:28:16.000000000Z";

    public static bool TryCreate(string simulationId, string? deviceId, string? from, string? to,
        out PvHistoryFilter? filter)
    {
        filter = null;
        var start = Earliest;
        var stop = Latest;
        if (!PvRun.TryParse(simulationId, out var run) || deviceId is not null && !ValidDevice(deviceId) ||
            (from is not null && !WeatherExportFilter.TryUtc(from, out start)) ||
            (to is not null && !WeatherExportFilter.TryUtc(to, out stop)) ||
            string.CompareOrdinal(start, stop) >= 0)
            return false;
        filter = new(run, deviceId, start, stop);
        return true;
    }

    public static bool ValidDevice(string value) => value.Length is > 0 and <= 40 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
