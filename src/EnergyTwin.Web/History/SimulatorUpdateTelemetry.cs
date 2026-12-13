using EnergyTwin.Web.Live;
using EnergyTwin.Web.Management;
using EnergyTwin.Web.Presentation;

namespace EnergyTwin.Web.History;

internal static class SimulatorUpdateTelemetry
{
    public static async Task<string> CheckAsync(SimulatorUpdateResult result, PvHistoryReader history, LiveStore live)
    {
        if (!history.IsLive) return "Live-Bucket nicht als Leseziel eingerichtet.";
        var name = result.DeviceKind switch
        {
            ModuleKind.Pv => "pv",
            ModuleKind.Charger => "charger",
            ModuleKind.ColdStore => "cold_room",
            _ => throw new InvalidOperationException("Unbekannter Container-Typ.")
        };
        var measurement = DeviceMeasurement.All.Single(device => device.Name == name);
        var topic = LiveStore.DeviceMeasurementsTopic(result.Result.Id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                var message = live.Snapshot().Messages.FirstOrDefault(entry => entry.Topic == topic && entry.ReceivedAt >= result.StartedAt);
                if (message is null || !message.Data.TryGetProperty("simTimeEpoch", out var time) ||
                    time.ValueKind != System.Text.Json.JsonValueKind.Number || !time.TryGetUInt32(out var epoch) || epoch == 0 ||
                    LiveStore.Text(message.Data, "messageId") is not { Length: > 0 and <= 200 } id || id == "—") continue;
                var start = DateTimeOffset.FromUnixTimeSeconds(epoch);
                var run = $"{LiveStore.Text(message.Data, "masterSession")}:{LiveStore.Text(message.Data, "runId")}";
                if (!PvHistoryFilter.TryCreate(run, result.Result.Id, start.UtcDateTime.ToString("O"),
                        start.AddSeconds(1).UtcDateTime.ToString("O"), out var filter) || filter is null) continue;
                await foreach (var point in history.ReadAsync(measurement, filter, null, timeout.Token))
                    if (point.MessageId == id) return "Neuer Messpunkt in Live-Sim-Data bestätigt.";
            } while (await timer.WaitForNextTickAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or FormatException or IOException)
        {
            return "Live-Bucket konnte nicht geprüft werden.";
        }
        return "Noch kein neuer Messpunkt bestätigt. Modellzeit und Fehlerdiagnose prüfen.";
    }
}
