using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Config;
using TelemetryPersistence;

var builder = Host.CreateApplicationBuilder(args);
var readyFile = builder.Configuration["Telemetry:ReadyFile"];
if (readyFile is not null) File.Delete(readyFile);
var settings = WorkerSettings.Load(builder.Configuration);
if (settings is null)
{
    Console.Error.WriteLine("Konfiguration fehlt oder ist ungültig. MQTT, Influx:Url, Influx:Organization, Influx:Bucket und das Schreibtoken prüfen. Live-Sim-Data erfordert Influx:Live=true.");
    return 2;
}

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(new StorageOperations(StorageOperations.PathFor(builder.Configuration["Telemetry:OperationsLog"])));
builder.Services.AddSingleton<StorageOperationReporter>();
var checkpointRoot = builder.Configuration["Influx:CheckpointDirectory"] ?? Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnergyTwin", "telemetry-checkpoints");
builder.Services.AddSingleton(new ChangeTracker(Path.Combine(checkpointRoot,
    ChangeTracker.Hash(settings.WriteUrl + "|" + settings.ClientId))));
builder.Services.AddSingleton<IMessageMapper, WeatherMapper>();
// Gerätenachrichten des Gateways; je Gerätetyp eine Feldzuordnung (Feldlisten im Zeitreihenvertrag LB05)
builder.Services.AddSingleton<IDeviceFieldMap, ChargerFieldMap>();
builder.Services.AddSingleton<IDeviceFieldMap, PvFieldMap>();
builder.Services.AddSingleton<IDeviceFieldMap, BatteryFieldMap>();
builder.Services.AddSingleton<IDeviceFieldMap, KuehlhausFieldMap>();
builder.Services.AddSingleton<IMessageMapper, DeviceMessageMapper>();
builder.Services.AddHttpClient<ITelemetryWriter, InfluxHttpWriter>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Services.AddHostedService<TelemetryWorker>();
using var host = builder.Build();
try { await host.RunAsync(); }
finally { if (readyFile is not null) File.Delete(readyFile); }
return Environment.ExitCode;
