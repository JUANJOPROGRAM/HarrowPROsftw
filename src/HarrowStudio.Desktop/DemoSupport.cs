using HarrowStudio.Application;
using HarrowStudio.Domain;

namespace HarrowStudio.Desktop;

/// <summary>Modo de prueba (HARROW_DEMO=1): mando simulado y perfil en memoria, sin tocar el perfil real.</summary>
public static class Demo
{
    public static bool IsEnabled { get; } =
        Environment.GetEnvironmentVariable("HARROW_DEMO") == "1";
}

/// <summary>Mando simulado: botones y sticks que varían con el tiempo.</summary>
public sealed class DemoControllerInput : IControllerInput, IControllerVibration
{
    private static readonly string[] Cycle =
        ["A", "B", "X", "Y", "LB", "RB", "L3", "R3", "Back", "Start", "D-pad ↑", "D-pad →", "D-pad ↓", "D-pad ←"];

    private readonly long _start = Environment.TickCount64;

    public bool SetMotors(double left, double right) => true;

    public ControllerState Read()
    {
        var seconds = (Environment.TickCount64 - _start) / 1000.0;
        var step = (int)(seconds / 0.7);
        var pressed = new HashSet<string> { Cycle[step % Cycle.Length] };
        if (step % 3 == 0) pressed.Add(Cycle[(step + 4) % Cycle.Length]);

        return new ControllerState
        {
            IsConnected = Environment.GetEnvironmentVariable("HARROW_DEMO_CONTROLLER") != "off",
            InputMode = "XInput",
            PressedButtons = pressed,
            LeftX = Math.Cos(seconds * 1.3) * 0.8,
            LeftY = Math.Sin(seconds * 1.3) * 0.8,
            RightX = Math.Sin(seconds * 0.9) * 0.6,
            RightY = Math.Cos(seconds * 1.7) * 0.6,
            LeftTrigger = 0.5 + 0.5 * Math.Sin(seconds * 1.1),
            RightTrigger = 0.5 + 0.5 * Math.Sin(seconds * 0.7 + 1)
        };
    }
}

/// <summary>Repositorio en memoria con algunas asignaciones cambiadas.</summary>
public sealed class InMemoryProfileRepository : IProfileRepository
{
    private ControllerProfile _profile = Build();

    public Task<ControllerProfile> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_profile);

    public Task SaveAsync(ControllerProfile profile, CancellationToken cancellationToken = default)
    {
        _profile = profile;
        return Task.CompletedTask;
    }

    private static ControllerProfile Build()
    {
        var profile = ControllerProfile.CreateDefault();
        void Set(string source, string action, string target)
        {
            var binding = profile.Bindings.First(item => item.SourceButton == source);
            binding.Action = action;
            binding.TargetButton = target;
        }

        Set("B", Assignment.Macro, "Esquiva");
        Set("X", Assignment.Turbo, "B");
        Set("Y", Assignment.Button, "A");
        Set("RB", Assignment.Macro, "Recarga rápida");
        Set("Start", Assignment.Disabled, "Start");
        Set("D-pad ↑", Assignment.Button, "LB");
        return profile;
    }
}

/// <summary>Servicio de actualización falso (HARROW_DEMO_UPDATE = none | available | error | badhash). No usa red.</summary>
public sealed class DemoUpdateService(string mode) : IUpdateService
{
    private readonly bool _offersUpdate = mode is "available" or "badhash";

    public async Task<UpdateCheckResult> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        await Task.Delay(700, cancellationToken);
        if (mode == "error") return UpdateCheckResult.Failed("Sin conexión (simulado).");
        if (!_offersUpdate) return UpdateCheckResult.UpToDate;
        return UpdateCheckResult.Found(new AppRelease(
            new Version(9, 9, 9), "v9.9.9", new Uri("https://github.com/JUANJOPROGRAM/HarrowPROsftw/releases"),
            new Uri("https://github.com/JUANJOPROGRAM/HarrowPROsftw/releases/download/v9.9.9/HarrowStudioSetup.exe"),
            "- Nuevo diseño del mando en 3D.\n- Los gatillos y los sticks se parecen más al mando real.\n- Actualizaciones desde la propia app.\n- Correcciones menores.",
            DateTimeOffset.Now.AddDays(-1), 48_300_000));
    }

    public async Task DownloadInstallerAsync(AppRelease release, string destinationPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        for (var step = 0; step <= 30; step++)
        {
            progress?.Report(step / 30.0);
            await Task.Delay(100, cancellationToken);
        }
        if (mode == "badhash")
            throw new InvalidDataException("El instalador descargado no coincide con el publicado (huella SHA-256 distinta). Se descartó por seguridad.");
    }
}
