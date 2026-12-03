namespace EnergyTwin.Web.Live;

public sealed record GridClock(Guid Session, string Run, DateTime Time);
public sealed record GridPoint(DateTime Time, double? Kilowatts);

/// <summary>Begrenzter Verlauf der berechneten Anlagenbilanz für den aktuellen Simulationslauf.</summary>
public sealed class GridHistory(PlantStatus plant) : BackgroundService
{
    private const int Capacity = 360;
    private readonly object _gate = new();
    private readonly List<GridPoint> _points = [];
    private GridClock? _clock;
    private bool _missingClock;

    public GridPoint[] Read()
    {
        lock (_gate) return _points.ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            Record(plant.Read());
    }

    private void Record(PlantSnapshot snapshot)
    {
        lock (_gate)
        {
            if (snapshot.Clock is not { } clock)
            {
                _missingClock = true;
                return;
            }

            var point = new GridPoint(clock.Time, snapshot.Balance.GridImport);
            if (_clock is null || _clock.Session != clock.Session || _clock.Run != clock.Run || clock.Time < _clock.Time)
            {
                _points.Clear();
            }
            else if (_points.Count > 0 && clock.Time == _clock.Time)
            {
                _points[^1] = point;
                _missingClock = false;
                return;
            }
            else if (_missingClock && _points.Count > 0 && _points[^1].Kilowatts is not null)
            {
                // Beim Wiederverbinden keine Linie über die nicht beobachtete Zeit ziehen.
                _points.Add(new(clock.Time, null));
            }

            _missingClock = false;
            _clock = clock;
            _points.Add(point);
            if (_points.Count > Capacity) _points.RemoveRange(0, _points.Count - Capacity);
        }
    }
}
