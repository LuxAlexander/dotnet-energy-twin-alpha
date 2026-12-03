using EnergyTwin.Web.Presentation;

namespace EnergyTwin.Web.Live;

public sealed record PowerGroup(int Expected, int Received, double? Kilowatts);

/// <summary>Berechnete Momentanbilanz der aktiven Feldgeräte, keine Messung am Netzanschluss.</summary>
public sealed record PlantBalance(PowerGroup Generation, PowerGroup Consumption, PowerGroup Battery, double? GridImport)
{
    public int Expected => Generation.Expected + Consumption.Expected + Battery.Expected;
    public int Received => Generation.Received + Consumption.Received + Battery.Received;
    public PowerGroup Chargers { get; init; } = new(0, 0, 0);
    public PowerGroup ColdStores { get; init; } = new(0, 0, 0);

    public static PlantBalance From(IReadOnlyList<(ModuleKind Kind, double? Power)> samples)
    {
        var generation = Group(ModuleKind.Pv);
        var consumption = Group(ModuleKind.Charger, ModuleKind.ColdStore);
        var battery = Group(ModuleKind.Battery);
        // In allen Registern bedeutet positives Vorzeichen Aufnahme, negatives Vorzeichen Abgabe.
        var gridImport = samples.Count == 0 ? null : generation.Kilowatts + consumption.Kilowatts + battery.Kilowatts;
        return new(generation with { Kilowatts = -generation.Kilowatts }, consumption, battery,
            gridImport is { } total && double.IsFinite(total) ? total : null)
        {
            Chargers = Group(ModuleKind.Charger),
            ColdStores = Group(ModuleKind.ColdStore)
        };

        PowerGroup Group(params ModuleKind[] kinds)
        {
            var members = samples.Where(sample => kinds.Contains(sample.Kind)).ToArray();
            var values = members.Select(sample => sample.Power).OfType<double>().Where(double.IsFinite).ToArray();
            var total = values.Sum();
            return new(members.Length, values.Length, members.Length == values.Length && double.IsFinite(total) ? total : null);
        }
    }
}
