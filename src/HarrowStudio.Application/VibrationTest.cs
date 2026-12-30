namespace HarrowStudio.Application;

/// <summary>
/// Prueba corta de los motores. Se detiene sola con su propio temporizador, sin depender de la interfaz:
/// aunque la ventana se bloquee, el mando no se queda vibrando.
/// </summary>
public sealed class VibrationTest : IDisposable
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(1);

    private readonly IControllerVibration _motors;
    private readonly Timer _timer;
    private readonly Lock _gate = new();
    private bool _running;
    private long _deadline;

    public VibrationTest(IControllerVibration motors)
    {
        _motors = motors;
        _timer = new Timer(_ => OnTimer());
    }

    /// <summary>La prueba ha terminado, por tiempo o porque se detuvo. Puede llegar desde otro hilo.</summary>
    public event EventHandler? Stopped;

    public bool IsRunning { get { lock (_gate) return _running; } }

    /// <summary>Empieza la prueba, o la alarga si ya estaba en marcha. Devuelve <c>false</c> si el mando no la acepta.</summary>
    public bool Start(double left, double right)
    {
        lock (_gate)
        {
            if (_motors.SetMotors(left, right))
            {
                _running = true;
                _deadline = Environment.TickCount64 + (long)Duration.TotalMilliseconds;
                _timer.Change(Duration, Timeout.InfiniteTimeSpan);
                return true;
            }
        }
        Stop();
        return false;
    }

    /// <summary>Cambia la fuerza sin alargar la prueba. Fuera de una prueba no hace nada.</summary>
    public void Adjust(double left, double right)
    {
        lock (_gate)
            if (!_running || _motors.SetMotors(left, right)) return;
        Stop();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _motors.SetMotors(0, 0);
        }
        Stopped?.Invoke(this, EventArgs.Empty);
    }

    private void OnTimer()
    {
        lock (_gate)
        {
            // Un aviso atrasado de la prueba anterior no debe cortar la que acaba de empezar.
            var left = _deadline - Environment.TickCount64;
            if (_running && left > 15) { _timer.Change(left, Timeout.Infinite); return; }
        }
        Stop();
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
    }
}
