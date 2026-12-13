namespace TelemetryPersistence;

/// <summary>
/// Feldzuordnung des Batteriespeichers nach der Feldliste im Zeitreihenvertrag LB05 (Verantwortlich: Dominik Zach).
/// Schlüssel und Einheiten stammen aus dem Registerplan (<c>Modbus.Contracts.BatteryRegisters</c>) über das Gateway.
/// </summary>
internal sealed class BatteryFieldMap : IDeviceFieldMap
{
    public string DeviceType => "Battery";

    public string Measurement => "battery";

    public IReadOnlyDictionary<string, object> Fields(DeviceReading reading)
    {
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        DeviceFields.AddFloat(fields, reading, "wirkleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "kumulierte_energie", "kWh");
        DeviceFields.AddFloat(fields, reading, "entladene_energie", "kWh");
        DeviceFields.AddFloat(fields, reading, "ladezustand_soc", "%");
        DeviceFields.AddFloat(fields, reading, "temperatur", "°C");
        DeviceFields.AddFloat(fields, reading, "vollzyklen", "");
        DeviceFields.AddFloat(fields, reading, "kapazitaet", "kWh");
        DeviceFields.AddFloat(fields, reading, "max_ladeleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "max_entladeleistung", "kW");
        DeviceFields.AddFloat(fields, reading, "soc_minimum", "%");
        DeviceFields.AddFloat(fields, reading, "soc_maximum", "%");
        DeviceFields.AddFloat(fields, reading, "leistungssollwert", "kW");
        DeviceFields.AddInteger(fields, reading, "betriebsmodus");
        DeviceFields.AddInteger(fields, reading, "geraetezustand");
        DeviceFields.AddInteger(fields, reading, "betriebszustand");
        DeviceFields.AddInteger(fields, reading, "fehlercode");
        return fields;
    }
}
