using System.Globalization;
using Devices.Common;
using Devices.Common.Control;
using Devices.Common.Weather;
using WeatherData = SimCore.Contracts.WeatherData;
using EnergySimulator.Data;
using EnergySimulator.Devices;
using EnergySimulator.Output;
using Shared.Weather;

namespace EnergySimulator.Simulation;

/// <summary>
/// Hauptschleife der PV-Anlage: holt die virtuelle Zeit von der Zeitquelle (Master oder lokal), rechnet die fälligen
/// festen Modellschritte, schreibt CSV und Modbus-Register, zeichnet die Anzeige und verarbeitet Tasten –
/// ohne blockierendes Warten. Die Modbus-Register bleiben auch in der Pause und bei verlorenem Master aktuell erreichbar.
/// </summary>
public sealed partial class SimulationEngine
{
    private const int TickMs = 80;
    private static readonly TimeSpan RedirectedInterval = TimeSpan.FromSeconds(5);
    private static readonly int[] RefreshSteps = [100, 200, 400, 800, 1500, 3000];
    private static readonly double[] SpeedKeys = [1, 15, 60, 300, 1800];
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("de-AT");

    /// <summary>Mittlere Dauer bis zum nächsten Wetterwechsel im Auto-Modus (Modellzeit).</summary>
    private static readonly TimeSpan MeanWeatherDuration = TimeSpan.FromMinutes(20);

    private sealed record Note(string Text, DateTime At);

    private readonly SimulationConfig _config;
    private int _refreshMs;
    private readonly PvSystem _pv;
    private readonly PvFaultModel _faults;
    private readonly Random _random;
    private StepScheduler _scheduler;
    private Guid? _modelMasterSession;
    private readonly PvModbus? _modbus;
    private readonly WeatherClient? _weather;
    private string _weatherStatus = "aus (--weather off)";
    private WeatherData? _lastWeather;
    private int _weatherFailures;
    private DateTime _nextWeatherAttempt = DateTime.MinValue;
    private bool _weatherErrorReported;

    private SimulationMode _mode = SimulationMode.Auto;
    private bool _running = true;
    private DateTime _currentDay;
    private DateTime _lastCsvAt;
    private Note _note = new("", DateTime.MinValue);

    public PvSystem Pv => _pv;
    public DeviceTimeSource Time { get; }
    public static Guid PvSessionId { get; } = Guid.NewGuid();

    /// <summary>Virtuelle Zeit des dargestellten Zustands (nach dem letzten Schritt); <c>null</c> bis zur ersten Zeit.</summary>
    public DateTime? SimulationTime { get; private set; }

    public int RunId => _scheduler.RunId;

    /// <summary>
    /// Standalone liefert den lokalen Modus (AUTO/MANUELL), pausiert PAUSE; mit Master gilt nur die Master-Zeit.
    /// </summary>
    public SimulationMode Mode => !Time.IsRunning
        ? SimulationMode.Paused
        : Time.IsStandalone ? _mode : SimulationMode.Auto;

    public SimulationEngine(SimulationConfig config)
    {
        _config = config;
        _refreshMs = config.RefreshMs;
        _random = config.Seed is int seed ? new Random(seed) : new Random();
        _faults = new PvFaultModel(_random);
        _pv = new PvSystem(config.PeakPowerKw, _faults);
        _scheduler = new StepScheduler(config.ModelStep);

        Time = DeviceTimeSource.Create(config.TimeSync, config.DeviceId, "PV");
        Time.Log += (_, message) => SetNotification(message);

        if (!config.Modbus.Disabled)
            _modbus = new PvModbus(_pv, _faults, Time, config.Modbus, config.DeviceId, SetNotification);

        if (config.WeatherUrl is { } url)
        {
            _weather = new WeatherClient(url);
            _weatherStatus = $"warte auf {url} …";
        }
    }

    public string? ModbusStatus => _modbus?.StatusText;

    /// <summary>Zustand der Wetteranbindung für Anzeige und Tests.</summary>
    public string WeatherStatus => _weatherStatus;

    /// <returns>Pfad der geschriebenen CSV-Datei.</returns>
    public async Task<string> RunAsync(CancellationToken cancellationToken)
    {
        using var modbus = _modbus;
        using var weather = _weather;
        _modbus?.Start();                                         // Port belegt → IOException, bevor etwas angelegt wird
        await using var csv = await CsvExporter.CreateAsync(_config.DeviceId, _config.OutputDirectory, cancellationToken);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        int? containerControlPort = Environment.GetEnvironmentVariable("ENERGYTWIN_PV_CONTAINER_CONTROL") == "1"
            ? SimulationConfig.ContainerControlPort : null;
        await using var control = await DeviceControl.StartAsync<PvControlState>(
            _config.DeviceId, "PV", DispatchAsync, stop.Token, containerControlPort);
        var syncTask = Time.RunAsync(stop.Token);

        SetNotification(Time.IsStandalone
            ? "Standalone: lokale Uhr, ohne Simulations-Master."
            : $"Verbinde mit Simulations-Master {_config.TimeSync.MasterEndpoint} …");

        bool interactive = !Console.IsOutputRedirected;
        var nextLog = DateTime.MinValue;
        var nextRender = DateTime.MinValue;
        try
        {
            while (_running && !stop.IsCancellationRequested)
            {
                ProcessControlRequests();
                if (!_running) break;
                bool keyPressed = HandleKeys();
                await AdvanceAsync(csv, stop.Token);

                // Modbus läuft auch in der Pause weiter: Befehle umsetzen, Zustand veröffentlichen
                _modbus?.ProcessCommands();
                _modbus?.Publish(SimulationTime, RunId, _modelMasterSession);

                var now = DateTime.UtcNow;
                if (interactive)
                {
                    if (keyPressed || now >= nextRender)
                    {
                        Draw();
                        nextRender = now.AddMilliseconds(_refreshMs);
                    }
                }
                else if (now >= nextLog)
                {
                    await Console.Out.WriteLineAsync(StatusLine());
                    nextLog = now + RedirectedInterval;
                }

                await Task.Delay(TickMs, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Strg+C: geordnet beenden
        }
        finally
        {
            _controlRequests.Writer.TryComplete();
            while (_controlRequests.Reader.TryRead(out var pending))
                pending.Completion.TrySetCanceled();
            await stop.CancelAsync();
            _modbus?.Dispose();
            await syncTask;                                       // meldet sich beim Master ab
            if (SimulationTime is { } last)
                await csv.WriteRowAsync(last, Mode, RunId, _pv, CancellationToken.None);
            await csv.FlushAsync(CancellationToken.None);
        }

        return csv.FilePath;
    }

    /// <summary>Rechnet alle fälligen Schritte bis zur aktuellen virtuellen Zeit.</summary>
    private async Task AdvanceAsync(CsvExporter csv, CancellationToken cancellationToken)
    {
        if (!Time.HasTime)
            return;

        var masterSession = Time.MasterSession;
        var runId = Time.Clock.RunId;
        // Standalone beginnt genau bei --start (die lokale Uhr läuft seit dem Programmstart schon)
        var clockNow = _scheduler.ModelTime is null && Time.IsStandalone ? _config.TimeSync.StandaloneStart : Time.Clock.Now;
        // Die gemeinsame Zeitquelle liefert getrennte Werte. Einen erkennbaren Wechsel in dieser Abfrage nicht verrechnen.
        if (masterSession is null || runId == 0 || clockNow == DateTime.MinValue ||
            runId != Time.Clock.RunId || masterSession != Time.MasterSession)
            return;

        bool newMaster = _modelMasterSession is { } previous && previous != masterSession;
        if (newMaster)
            _scheduler = new StepScheduler(_scheduler.Step, _scheduler.MaxCatchUpSteps);
        _modelMasterSession = masterSession;
        var update = _scheduler.Update(clockNow, runId);

        switch (update.Kind)
        {
            case StepUpdateKind.Started:
            case StepUpdateKind.Restarted:
                _pv.ResetSegmentEnergy();
                if (newMaster || update.Kind == StepUpdateKind.Restarted)
                {
                    SetNotification($"Neustart durch den Master: Lauf {RunId} ab {update.ModelTime.ToString("dd.MM.yyyy HH:mm", Culture)}.");
                    if (update.ModelTime.Date != _currentDay)
                        _pv.ResetDailyEnergy();
                }

                SimulationTime = update.ModelTime;
                _currentDay = update.ModelTime.Date;
                _lastCsvAt = update.ModelTime;
                if (_weather is null)
                {
                    if (_mode == SimulationMode.Auto)
                        UpdateAutoWeather(update.ModelTime, TimeSpan.Zero);
                }
                else
                {
                    await UpdateWeatherAsync(update.ModelTime, cancellationToken);
                }

                _pv.StepContinuous(update.ModelTime, 0.0);        // Anzeigewerte zur Startzeit, ohne Zeitfortschritt
                await csv.WriteRowAsync(update.ModelTime, Mode, RunId, _pv, cancellationToken);
                return;
        }

        if (update.SkippedSteps > 0)
            SetNotification($"WARNUNG: {update.SkippedSteps} Schritte übersprungen (zu viele auf einmal fällig).");

        var step = _config.ModelStep;
        for (int i = 0; i < update.StepCount; i++)
        {
            var stepEnd = update.FirstStepAt + step * (i + 1);
            if (_weather is null)
            {
                if (_mode == SimulationMode.Auto)
                    UpdateAutoWeather(stepEnd, step);
            }
            else
            {
                await UpdateWeatherAsync(stepEnd, cancellationToken);
            }

            _pv.StepContinuous(stepEnd, step.TotalHours);
            SimulationTime = stepEnd;

            if (stepEnd.Date != _currentDay)
            {
                SetNotification($"Neuer Tag · {stepEnd:dd.MM.yyyy} · {_pv.DailyEnergyKwh.ToString("F1", Culture)} kWh Vortag");
                await csv.WriteRowAsync(stepEnd, Mode, RunId, _pv, cancellationToken);
                _pv.ResetDailyEnergy();
                _currentDay = stepEnd.Date;
                _lastCsvAt = stepEnd;
            }
            else if (stepEnd - _lastCsvAt >= TimeSpan.FromMinutes(_config.StepMinutes))
            {
                await csv.WriteRowAsync(stepEnd, Mode, RunId, _pv, cancellationToken);
                _lastCsvAt = stepEnd;
            }
        }

        if (update.StepCount > 0)
            await csv.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// Holt das Wetter je Modellstunde beim Wettersimulator. Fehler werden sichtbar gemeldet
    /// (ab 3 Fehlversuchen in Folge), das letzte gültige Wetter bleibt aktiv, neue Versuche alle 10 s.
    /// </summary>
    private async Task UpdateWeatherAsync(DateTime time, CancellationToken cancellationToken)
    {
        var hour = new DateTime(time.Year, time.Month, time.Day, time.Hour, 0, 0, DateTimeKind.Utc);
        bool needsFetch = _lastWeather is null || _lastWeather.SimTimeUtc != hour || _lastWeather.RunId != RunId;

        if (needsFetch && DateTime.UtcNow >= _nextWeatherAttempt)
        {
            try
            {
                var data = await _weather!.GetAsync(_config.Location, hour, RunId, cancellationToken);
                _lastWeather = data;
                _weatherFailures = 0;
                _weatherErrorReported = false;
                _weatherStatus = FormattableString.Invariant(
                    $"{data.Location}: {German(data.Condition)} · {data.TemperatureC:0.0} °C · {data.WindSpeedMs:0.0} m/s · {data.IrradiationWm2:0} W/m²");
                _pv.ApplyExternalWeather(data);
            }
            catch (WeatherUnavailableException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _weatherFailures++;
                _nextWeatherAttempt = DateTime.UtcNow.AddSeconds(10);
                _weatherStatus = FormattableString.Invariant(
                    $"{ex.Message} – {_weatherFailures}. Fehlversuch, letztes Wetter bleibt");
                if (_weatherFailures >= 3 && !_weatherErrorReported)
                {
                    _weatherErrorReported = true;
                    SetNotification($"WETTER: {ex.Message} – {_config.Location} (Versuche alle 10 s)");
                }
            }
        }

        if (_lastWeather is { } last)
            _pv.ApplyExternalWeather(last);
    }

    private static string German(SimCore.Contracts.WeatherCondition condition) => condition switch
    {
        SimCore.Contracts.WeatherCondition.Sunny => "SONNIG",
        SimCore.Contracts.WeatherCondition.PartlyCloudy => "BEWÖLKT",
        SimCore.Contracts.WeatherCondition.Overcast => "DICHT BEWÖLKT",
        SimCore.Contracts.WeatherCondition.Storm => "GEWITTER",
        SimCore.Contracts.WeatherCondition.Snow => "SCHNEE",
        _ => "NACHT"
    };

    /// <summary>Verarbeitet alle anstehenden Tasten ohne zu warten.</summary>
    /// <returns><c>true</c>, wenn eine Taste gedrückt wurde (Anzeige sofort neu zeichnen).</returns>
    private bool HandleKeys()
    {
        bool any = false;
        while (AsyncConsole.TryReadKey() is { } key)
        {
            any = true;
            HandleKey(key.Key);
        }
        return any;
    }

    private void HandleKey(ConsoleKey key)
    {
        bool localOnly = key == ConsoleKey.P || key == ConsoleKey.M
            || key is >= ConsoleKey.D0 and <= ConsoleKey.D9
            || key is >= ConsoleKey.NumPad0 and <= ConsoleKey.NumPad9;
        if (localOnly && !Time.IsStandalone)
            return;

        switch (key)
        {
            case ConsoleKey.P: SetNotification(Time.TogglePause()); break;
            case ConsoleKey.M: ToggleMode(); break;
            case ConsoleKey.Q: _running = false; SetNotification("Beendet"); break;
            case ConsoleKey.F: ToggleFault(); break;
            case ConsoleKey.T: ToggleOverheat(); break;
            case ConsoleKey.G: ToggleGrid(); break;
            case ConsoleKey.C: CleanModules(); break;
            case ConsoleKey.R: CycleRefresh(); break;

            case ConsoleKey.D0 or ConsoleKey.NumPad0: SetWeather(WeatherCondition.Night); break;
            case ConsoleKey.D1 or ConsoleKey.NumPad1: SetWeather(WeatherCondition.Sunny); break;
            case ConsoleKey.D2 or ConsoleKey.NumPad2: SetWeather(WeatherCondition.PartlyCloudy); break;
            case ConsoleKey.D3 or ConsoleKey.NumPad3: SetWeather(WeatherCondition.Overcast); break;
            case ConsoleKey.D4 or ConsoleKey.NumPad4: SetWeather(WeatherCondition.Storm); break;

            case >= ConsoleKey.D5 and <= ConsoleKey.D9:
                SetNotification(Time.SetSpeed(SpeedKeys[key - ConsoleKey.D5]));
                break;
            case >= ConsoleKey.NumPad5 and <= ConsoleKey.NumPad9:
                SetNotification(Time.SetSpeed(SpeedKeys[key - ConsoleKey.NumPad5]));
                break;
        }
    }

    private void CycleRefresh()
    {
        int index = Array.IndexOf(RefreshSteps, _refreshMs);
        if (index < 0)
            index = 2;

        SetRefresh(RefreshSteps[(index + 1) % RefreshSteps.Length]);
    }

    private void ToggleFault()
    {
        _faults.ToggleInverterFault();
        SetNotification(_faults.InverterFault ? "Störung → Inverterfehler ausgelöst" : "Störung → Inverterfehler zurückgesetzt");
    }

    private void ToggleOverheat()
    {
        _faults.ToggleForceOverheat();
        SetNotification(_faults.OverheatForced ? "Störung → Überhitzung erzwungen" : "Störung → Überhitzung aus");
    }

    private void ToggleGrid()
    {
        _faults.ToggleGridDisturbance();
        SetNotification(_faults.GridDisturbanceForced ? "Störung → Netzspannungsstörung aktiv" : "Störung → Netzspannung normal");
    }

    private void CleanModules()
    {
        _faults.CleanModules();
        SetNotification("Wartung → Module gereinigt, Verschmutzung zurückgesetzt");
    }

    /// <summary>
    /// Auto-Wetter: nachts Nacht, tagsüber zufällige Wechsel mit mittlerer Dauer <see cref="MeanWeatherDuration"/> (Modellzeit),
    /// unabhängig von Tempo und Schrittweite. Mit <c>--seed</c> wiederholbar.
    /// </summary>
    private void UpdateAutoWeather(DateTime time, TimeSpan step)
    {
        Season season = SeasonInfo.FromMonth(time.Month);
        double hour = time.Hour + time.Minute / 60.0 + time.Second / 3600.0;

        if (!IrradiationCalculator.IsDaylight(hour, season))
        {
            if (!_pv.IsNight)
                _pv.SetWeather(WeatherCondition.Night);
            return;
        }

        if (_pv.IsNight)
            _pv.SetWeather(RandomWeather(season));

        double changeProbability = 1.0 - Math.Exp(-step / MeanWeatherDuration);
        if (_random.NextDouble() < changeProbability)
        {
            var next = RandomWeather(season);
            _pv.SetWeather(next);
            if (next == WeatherCondition.Snow)
                SetNotification("Wetter → Schneefall");
        }
    }

    private WeatherCondition RandomWeather(Season season)
    {
        if (_random.NextDouble() < season.SnowProbability())
            return WeatherCondition.Snow;

        WeatherCondition[] options = [WeatherCondition.Sunny, WeatherCondition.PartlyCloudy, WeatherCondition.Overcast, WeatherCondition.Storm];
        return options[_random.Next(options.Length)];
    }

    private void Draw()
    {
        var note = _note;
        string notification = (DateTime.Now - note.At).TotalSeconds > 4 ? "" : note.Text;
        var time = SimulationTime;

        ConsoleDisplay.Render(
            time,
            SeasonInfo.FromMonth((time ?? _config.TimeSync.StandaloneStart).Month),
            Mode,
            _pv,
            _config.PeakPowerKw,
            Time.HasTime ? Time.Clock.Speed : 0,
            notification,
            time?.TimeOfDay.TotalHours / 24.0 ?? 0.0,
            Time.StatusText,
            _modbus?.StatusText,
            _weatherStatus,
            Time.IsStandalone);
    }

    /// <summary>Kurzfassung für umgeleitete Ausgabe (Protokoll statt Bildschirm).</summary>
    private string StatusLine()
    {
        string time = SimulationTime?.ToString("yyyy-MM-dd HH:mm", Culture) ?? "--";
        return FormattableString.Invariant($"{time}  Lauf {RunId}  {_pv.PowerKw:F2} kW  {_pv.TotalEnergyKwh:F2} kWh  {_pv.Weather.ToGerman()}  | {Time.StatusText}  | Modbus {_modbus?.StatusText ?? "aus"}  | Wetter {_weatherStatus}  | {_note.Text}");
    }

    private void ToggleMode()
    {
        SetMode(_mode == SimulationMode.Auto ? SimulationMode.Manual : SimulationMode.Auto);
    }

    private void SetMode(SimulationMode mode)
    {
        _mode = mode;
        SetNotification($"Modus → {(_mode == SimulationMode.Auto ? "AUTO" : "MANUELL")}");
    }

    private void SetWeather(WeatherCondition weather)
    {
        if (_weather is not null)
        {
            SetNotification("Wetter kommt vom Wettersimulator (lokales Wetter: --weather off).");
            return;
        }

        _pv.SetWeather(weather);
        SetNotification($"Wetter → {weather.ToGerman()}");
    }

    private void SetNotification(string message) => _note = new Note(message, DateTime.Now);
}
