using HarrowStudio.Application;
using Microsoft.UI.Dispatching;

namespace HarrowStudio.Desktop;

/// <summary>Prueba de vibración: fuerza de cada motor, prueba de un segundo y vista translúcida. Se usa desde el hilo de interfaz.</summary>
public sealed class VibrationModel : Observable
{
    private readonly MainViewModel _main;
    private readonly VibrationTest _test;
    private double _left = 70, _right = 70;
    private bool _isRunning, _rejected;
    private bool _isTranslucent = Preferences.Read("translucent", false);

    public VibrationModel(MainViewModel main, IControllerVibration motors)
    {
        _main = main;
        _test = new VibrationTest(motors);
        var queue = DispatcherQueue.GetForCurrentThread();
        // Un aviso atrasado no debe dar por terminada una prueba que ya ha vuelto a empezar.
        _test.Stopped += (_, _) => queue.TryEnqueue(() => { if (!_test.IsRunning) SetRunning(false); });
        _main.PropertyChanged += (_, e) =>
        {
            // Al elegir otro control se detienen los motores.
            if (e.PropertyName is nameof(MainViewModel.SelectedControl) && !_main.IsVibration) Stop();
            if (e.PropertyName is not nameof(MainViewModel.IsConnected)) return;
            // Desconectado o en otro modo: se para aquí, sin esperar al segundo.
            if (Blocked is not null) Stop();
            if (!_main.IsConnected) _rejected = false;
            RaiseState();
        };
    }

    /// <summary>Fuerza del motor izquierdo, de 0 a 100.</summary>
    public double Left { get => _left; set => SetLevel(ref _left, value, nameof(Left), nameof(LeftText)); }

    /// <summary>Fuerza del motor derecho, de 0 a 100.</summary>
    public double Right { get => _right; set => SetLevel(ref _right, value, nameof(Right), nameof(RightText)); }

    public string LeftText => $"{_left:0} %";
    public string RightText => $"{_right:0} %";

    public bool IsRunning => _isRunning;
    public bool CanTest => Blocked is null && (_left > 0 || _right > 0);

    /// <summary>Por qué no se puede probar, o qué está pasando.</summary>
    public string Status => Blocked
        ?? (_left <= 0 && _right <= 0 ? "Sube al menos un motor para poder probar."
            : _rejected ? "El mando no aceptó la vibración. Comprueba que sigue encendido e inténtalo otra vez."
            : _isRunning ? "Vibrando…"
            : Demo.IsEnabled ? "Demostración: solo vibra el modelo, no el mando."
            : "Vibra durante 1 segundo y se detiene sola.");

    private string? Blocked =>
        Demo.IsEnabled ? null
        : !_main.IsConnected ? "No hay ningún mando conectado. Enciéndelo y conéctalo por cable o con el receptor para probar sus motores."
        : _main.Controller.InputMode != "XInput" ? "El mando está en modo DInput y así Windows no permite activar sus motores. Para probarlos, conéctalo en modo XInput."
        : null;

    /// <summary>Empuñaduras translúcidas, con los motores a la vista.</summary>
    public bool IsTranslucent
    {
        get => _isTranslucent;
        set
        {
            if (_isTranslucent == value) return;
            _isTranslucent = value;
            Raise();
            Preferences.Write("translucent", value);
        }
    }

    public void Start()
    {
        if (!CanTest) return;
        _rejected = !_test.Start(_left / 100, _right / 100);
        SetRunning(!_rejected);
    }

    /// <summary>Solo los motores, sin tocar la interfaz: sirve desde cualquier hilo.</summary>
    public void StopMotors() => _test.Stop();

    public void Stop()
    {
        _test.Stop();
        SetRunning(false);
    }

    private void SetLevel(ref double field, double value, string name, string text)
    {
        value = Math.Round(Math.Clamp(value, 0, 100));
        if (field == value) return;
        field = value;
        if (_isRunning) _test.Adjust(_left / 100, _right / 100);
        Raise(name);
        Raise(text);
        RaiseState();
    }

    private void SetRunning(bool running)
    {
        _isRunning = running;
        RaiseState();
    }

    private void RaiseState()
    {
        Raise(nameof(IsRunning));
        Raise(nameof(CanTest));
        Raise(nameof(Status));
    }
}
