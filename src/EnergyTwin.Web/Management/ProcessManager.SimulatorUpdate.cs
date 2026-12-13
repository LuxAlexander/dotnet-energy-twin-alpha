using EnergyTwin.Web.Presentation;

namespace EnergyTwin.Web.Management;

internal sealed record SimulatorUpdateTarget(string Id, ModuleKind Kind, string ContainerId, Guid Session);
internal sealed record SimulatorUpdateResult(StartStepResult Result, ModuleKind? DeviceKind = null, DateTimeOffset? StartedAt = null);

public sealed partial class ProcessManager
{
    internal SimulatorUpdateTarget[] SimulatorUpdateTargets(IReadOnlyList<InstanceConfig> configs) => configs
        .Where(config => config.Kind is ModuleKind.Pv or ModuleKind.Charger or ModuleKind.ColdStore)
        .Select(config => sessions.For(config.Id) is [var session] && session.Startup.Kind == config.Kind &&
            session.ContainerId is { } id ? new SimulatorUpdateTarget(config.Id, config.Kind, id, session.Registration.Session) : null)
        .OfType<SimulatorUpdateTarget>().ToArray();

    internal async Task<SimulatorUpdateResult[]> UpdateSimulatorImagesAsync(IReadOnlyList<SimulatorUpdateTarget> targets,
        Action<string> progress)
    {
        if (!await _actions.WaitAsync(0))
            return [new(new("Update", false, "Es läuft bereits eine andere Start-, Stopp- oder Update-Aktion."))];
        try
        {
            var results = new List<SimulatorUpdateResult>();
            (string Name, Func<CancellationToken, Task<string?>> Build)[] images =
            [ ("PV", pvContainers.RebuildImageAsync), ("Ladesäule", chargerContainers.RebuildImageAsync),
                ("Kühlhaus", coldStoreContainers.RebuildImageAsync) ];
            foreach (var (name, build) in images)
            {
                progress($"{name}-Image wird gebaut …");
                var failure = await build(CancellationToken.None);
                results.Add(new(new($"Image {name}", failure is null, failure ?? "Neu gebaut.")));
                if (failure is not null)
                {
                    results.Add(new(new("Update", false, "Kein Container wurde gestoppt oder ersetzt.")));
                    return results.ToArray();
                }
            }

            foreach (var target in targets)
            {
                progress($"{target.Id} wird ersetzt …");
                var active = sessions.For(target.Id);
                var containers = target.Kind == ModuleKind.Pv ? pvContainers.For(target.Id) : Equipment(target.Kind)?.For(target.Id) ?? [];
                if (active is not [var session] || session.ContainerId != target.ContainerId ||
                    session.Registration.Session != target.Session || session.Startup.Kind != target.Kind ||
                    containers is not [var container] || container.ContainerId != target.ContainerId)
                {
                    results.Add(new(new(target.Id, false, "Übersprungen: Der bestätigte Container ist nicht mehr eindeutig erreichbar.")));
                    continue;
                }
                var stopped = await StopDeviceAsync(target.Id, target.Kind, active);
                if (!stopped.Started)
                {
                    results.Add(new(stopped));
                    continue;
                }
                // Die laufenden Startwerte erhalten; gespeicherte Änderungen nicht nebenbei anwenden.
                var startedAt = DateTimeOffset.UtcNow;
                var started = TrackStart(await StartCoreAsync(session.Startup, [], target.Session));
                var detail = started.Started ? "Container ersetzt; Steuerzugang bestätigt."
                    : $"Alter Container entfernt, Ersatz nicht bestätigt: {started.Detail}";
                results.Add(new(started with { Detail = detail }, target.Kind, started.Started ? startedAt : null));
            }
            return results.ToArray();
        }
        finally { _actions.Release(); }
    }
}
