using System.Numerics;

namespace HarrowStudio.Rendering;

public enum ControllerViewPreset { Front, Top, Back }

/// <summary>
/// Estado animado del mando: giro, recorrido de los botones y resaltados. No depende de la interfaz ni de la
/// tarjeta gráfica, así que se puede probar por separado.
/// </summary>
public sealed class ControllerScene
{
    internal const float CameraDistance = 13;
    private static readonly Rgb SelectedColor = new(231, 60, 78);
    private static readonly Rgb PressedColor = new(60, 214, 116);
    private static readonly Rgb HoverColor = new(112, 120, 136);

    private readonly ControllerModel _model;
    private readonly Dictionary<string, Vector3> _highlights = [];
    private readonly Dictionary<string, Spring> _travel = [];
    private readonly Spring _yaw = new(0, 90, 17), _pitch = new(9, 90, 17), _zoom = new(1, 110, 20);
    private readonly Spring _leftX = new(0, 900, 55), _leftY = new(0, 900, 55), _rightX = new(0, 900, 55), _rightY = new(0, 900, 55);
    private HashSet<string> _pressed = [];
    private float _power = 1, _led = 1;
    private float _clear;
    private readonly Motor _leftMotor = new(3.5, 5, .034f), _rightMotor = new(6, 9, .015f);

    private ControllerScene(ControllerModel model)
    {
        _model = model;
        foreach (var control in model.Parts.Select(p => p.Control).OfType<string>().Distinct())
        {
            _highlights[control] = Vector3.Zero;
            _travel[control] = new Spring(0, 1400, 62);
        }
    }

    /// <summary>Genera el mando. Tarda cerca de un segundo: conviene llamarlo fuera del hilo de la interfaz.</summary>
    public static ControllerScene Create() => new(SharedModel.Value);

    /// <summary>La geometría no cambia nunca: todas las vistas usan la misma.</summary>
    private static readonly Lazy<ControllerModel> SharedModel = new(ControllerModel.Create);

    internal ControllerModel Model => _model;
    public string? Selected { get; set; }
    public string? Hovered { get; set; }

    /// <summary>Si el mando está encendido: ilumina el logotipo y los cuatro indicadores.</summary>
    public bool Powered { get; set; } = true;

    /// <summary>Estado del botón LED: línea central, aro del stick y A, B, X, Y.</summary>
    public bool LedOn { get; set; } = true;

    /// <summary>Muestra las empuñaduras translúcidas, con los motores dentro.</summary>
    public bool Translucent { get; set; }

    /// <summary>
    /// Simula la vibración, de 0 a 1 por motor. Es solo visual: no toca el giro, el zoom ni dónde se pulsa cada botón.
    /// </summary>
    public void SetVibration(double left, double right) => (_leftMotor.Target, _rightMotor.Target) = (Math.Clamp(left, 0, 1), Math.Clamp(right, 0, 1));

    internal float Clearness => _clear;
    internal Vector3 ShakeLeft => Vector3.TransformNormal(_leftMotor.Offset, Pose);
    internal Vector3 ShakeRight => Vector3.TransformNormal(_rightMotor.Offset, Pose);

    /// <summary>Para saber a qué lado del mando queda un punto ya girado.</summary>
    internal Vector4 SideAxis
    {
        get
        {
            var axis = new Vector3(Pose.M11, Pose.M12, Pose.M13);
            return new Vector4(axis, -Vector3.Dot(axis, Pose.Translation));
        }
    }

    /// <summary>Con <c>false</c> todo cambia al instante, para quien ha desactivado las animaciones de Windows.</summary>
    public bool Animated { get; set; } = true;

    public float Width { get; private set; } = 1;
    public float Height { get; private set; } = 1;
    public float PixelsPerUnit { get; private set; } = 100;
    internal Matrix4x4 Pose { get; private set; } = Matrix4x4.Identity;

    public void Resize(double width, double height) => (Width, Height) = ((float)Math.Max(1, width), (float)Math.Max(1, height));

    /// <summary>Refleja el mando físico. Devuelve si hay algo nuevo que dibujar.</summary>
    public bool UpdateState(IReadOnlyCollection<string> pressed, double leftX, double leftY, double rightX, double rightY, double leftTrigger, double rightTrigger)
    {
        var changed = !_pressed.SetEquals(pressed);
        if (changed) _pressed = new HashSet<string>(pressed, StringComparer.OrdinalIgnoreCase);

        changed |= Aim(_leftX, DeadZone(leftX)) | Aim(_leftY, DeadZone(leftY)) | Aim(_rightX, DeadZone(rightX)) | Aim(_rightY, DeadZone(rightY));
        foreach (var (control, spring) in _travel)
        {
            // Los mandos DInput solo dicen si el gatillo está pulsado, no cuánto.
            var analog = control switch { "LT" => leftTrigger, "RT" => rightTrigger, _ => 0 };
            changed |= Aim(spring, analog > 0 ? analog : _pressed.Contains(control) ? 1 : 0);
        }
        return changed;

        static bool Aim(Spring spring, double target)
        {
            if (Math.Abs(spring.Target - target) < .004) return false;
            spring.Target = target;
            return true;
        }

        static double DeadZone(double value) => Math.Abs(value) < .08 ? 0 : value;
    }

    public void ShowView(ControllerViewPreset preset)
    {
        var (yaw, pitch) = preset switch
        {
            ControllerViewPreset.Top => (0d, 66d),
            ControllerViewPreset.Back => (180d, 8d),
            _ => (0d, 9d)
        };
        // Por el camino más corto, aunque se hayan dado varias vueltas.
        _yaw.Target = yaw + 360 * Math.Round((_yaw.Target - yaw) / 360);
        _pitch.Target = pitch;
        _zoom.Target = 1;
    }

    /// <summary>Coloca el mando girado para que entre en escena con un pequeño movimiento.</summary>
    public void BeginEntrance() => (_yaw.Value, _zoom.Value) = (-38, .86);

    public void Turn(double yaw, double pitch)
    {
        _yaw.Target += yaw;
        _pitch.Target = Math.Clamp(_pitch.Target + pitch, -75, 85);
    }

    public void Zoom(double steps) => _zoom.Target = Math.Clamp(_zoom.Target * Math.Pow(1.12, steps), .7, 2.2);

    /// <summary>Vista desde la que se ve un control, o <c>null</c> si ya está a la vista.</summary>
    public ControllerViewPreset? ViewFor(string control)
    {
        if (!_model.Anchors.TryGetValue(control, out var anchor)) return null;
        if (Vector3.TransformNormal(anchor.Normal, Rotation(_yaw.Target, _pitch.Target)).Z >= .45f) return null;
        return control switch
        {
            "LT" or "RT" or "LB" or "RB" => ControllerViewPreset.Top,
            "ML" or "MR" => ControllerViewPreset.Back,
            _ => ControllerViewPreset.Front
        };
    }

    /// <summary>Avanza la animación y devuelve si todavía queda movimiento.</summary>
    public bool Advance(double elapsed)
    {
        var moving = false;
        foreach (var spring in (Spring[])[_yaw, _pitch, _zoom, _leftX, _leftY, _rightX, _rightY, .. _travel.Values]) moving |= spring.Advance(elapsed, Animated);

        var amount = Animated ? 1 - MathF.Exp((float)-elapsed * 22) : 1;
        foreach (var control in _highlights.Keys)
        {
            var target = ColorFor(control)?.Linear() ?? Vector3.Zero;
            var next = Vector3.Lerp(_highlights[control], target, amount);
            var done = Vector3.Distance(next, target) < .004f;
            _highlights[control] = done ? target : next;
            moving |= !done;
        }

        moving |= Fade(ref _power, Powered) | Fade(ref _led, Powered && LedOn) | Fade(ref _clear, Translucent);
        moving |= _leftMotor.Advance(elapsed) | _rightMotor.Advance(elapsed);

        PixelsPerUnit = Math.Max(1, Math.Min(Width / 5.15f, Height / 4.1f) * (float)_zoom.Value);
        Pose = Matrix4x4.CreateTranslation(0, .02f, .25f) * Rotation(_yaw.Value, _pitch.Value);
        return moving;

        bool Fade(ref float value, bool on)
        {
            var target = on ? 1f : 0f;
            if (value == target) return false;
            value = float.Lerp(value, target, Animated ? 1 - MathF.Exp((float)-elapsed * 9) : 1);
            if (Math.Abs(value - target) < .004f) value = target;
            return true;
        }
    }

    /// <summary>Cuánta luz da una pieza ahora, de 0 a 1.</summary>
    internal float LightOf(Part part) => part.Lamp == Lamp.Power ? _power : _led;

    internal Vector3 HighlightOf(Part part) => part.Control is { } control ? _highlights[control]
        : part.Motion == Motion.Motor && part.Side != 0 ? SelectedColor.Linear() * MotorOf(part).Level * .12f
        : Vector3.Zero;

    private Motor MotorOf(Part part) => part.Side < 0 ? _leftMotor : _rightMotor;

    internal Matrix4x4 WorldOf(Part part) => MotionOf(part) * part.Placement * Pose;

    internal Matrix4x4 ViewProjection
    {
        get
        {
            const float near = 8, far = 19;
            var view = Matrix4x4.CreateLookAt(new Vector3(0, 0, CameraDistance), Vector3.Zero, Vector3.UnitY);
            var scale = near / CameraDistance / PixelsPerUnit;
            return view * Matrix4x4.CreatePerspective(Width * scale, Height * scale, near, far);
        }
    }

    /// <summary>Dónde se ve un control y hasta qué punto mira hacia la cámara (0 oculto, 1 de frente).</summary>
    public (Vector2 Position, double Visibility)? Locate(string control)
    {
        if (!_model.Anchors.TryGetValue(control, out var anchor)) return null;
        var point = Vector3.Transform(anchor.Point, Pose);
        var facing = Vector3.TransformNormal(anchor.Normal, Pose).Z;
        var scale = PixelsPerUnit * CameraDistance / (CameraDistance - point.Z);
        return (new Vector2(Width / 2 + point.X * scale, Height / 2 - point.Y * scale), Math.Clamp((facing + .25) * 4, 0, 1));
    }

    /// <summary>Control que hay bajo un punto de la vista, si hay alguno.</summary>
    public string? ControlAt(double x, double y)
    {
        var eye = new Vector3(0, 0, CameraDistance);
        var ray = new Vector3(((float)x - Width / 2) / PixelsPerUnit, (Height / 2 - (float)y) / PixelsPerUnit, 0) - eye;
        var nearest = float.PositiveInfinity;
        string? found = null;
        foreach (var part in _model.Parts)
        {
            if (part.Motion == Motion.Motor) continue;
            if (!Matrix4x4.Invert(WorldOf(part), out var inverse)) continue;
            var distance = part.Mesh.Hit(Vector3.Transform(eye, inverse), Vector3.TransformNormal(ray, inverse));
            if (distance >= nearest) continue;
            nearest = distance;
            found = part.Control ?? part.Pick;
        }
        return found;
    }

    private Rgb? ColorFor(string control) =>
        _pressed.Contains(control) ? PressedColor
        : control == Selected ? SelectedColor
        : control == Hovered ? HoverColor
        : null;

    private static Matrix4x4 Rotation(double yaw, double pitch) =>
        Matrix4x4.CreateRotationY(Radians(yaw)) * Matrix4x4.CreateRotationX(Radians(pitch));

    private Matrix4x4 MotionOf(Part part)
    {
        var travel = part.Control is null ? 0 : (float)_travel[part.Control].Value;
        switch (part.Motion)
        {
            case Motion.Press when part.Control is "LB" or "RB":
                return Matrix4x4.CreateTranslation(new Vector3(0, -.045f, -.03f) * travel);
            case Motion.Press:
                return Matrix4x4.CreateTranslation(0, 0, -.05f * travel);
            case Motion.Trigger:
                var (point, axis) = _model.TriggerHinges[part.Control!];
                return Around(axis, 14 * travel, point);
            case Motion.Stick:
                var (x, y) = part.Control == "L3" ? (_leftX.Value, _leftY.Value) : (_rightX.Value, _rightY.Value);
                return Lean(-y, x, 21, -.12f) * Matrix4x4.CreateTranslation(0, 0, -.045f * travel);
            case Motion.Pad:
                return Lean(Travel("D-pad ↓") - Travel("D-pad ↑"), Travel("D-pad →") - Travel("D-pad ←"), 6.5f, -.05f);
            case Motion.Motor when part.Side != 0:
                return Matrix4x4.CreateRotationZ(MotorOf(part).Angle);
            default:
                return Matrix4x4.Identity;
        }

        double Travel(string control) => _travel.TryGetValue(control, out var spring) ? spring.Value : 0;

        static Matrix4x4 Lean(double x, double y, float degrees, float pivot)
        {
            var axis = new Vector3((float)x, (float)y, 0);
            return axis.Length() < .001f
                ? Matrix4x4.Identity
                : Around(Vector3.Normalize(axis), degrees * Math.Min(1, axis.Length()), new Vector3(0, 0, pivot));
        }

        static Matrix4x4 Around(Vector3 axis, float degrees, Vector3 point) =>
            Matrix4x4.CreateTranslation(-point) * Matrix4x4.CreateFromAxisAngle(axis, Radians(degrees)) * Matrix4x4.CreateTranslation(point);
    }

    private static float Radians(double degrees) => (float)(degrees * Math.PI / 180);

    /// <summary>
    /// Motor con peso excéntrico: el lado del mando se desplaza hacia donde apunta el peso. Gira mucho más despacio que
    /// uno real, que a la vista sería un borrón.
    /// </summary>
    private sealed class Motor(double slow, double extra, float reach)
    {
        private double _turns;
        public double Target { get; set; }
        public float Level { get; private set; }
        public float Angle => (float)(_turns * Math.Tau);
        public Vector3 Offset => new Vector3(MathF.Cos(Angle), .4f * MathF.Sin(Angle), MathF.Sin(Angle)) * reach * Level;

        public bool Advance(double elapsed)
        {
            if (Level == 0 && Target == 0) return false;
            Level = float.Lerp(Level, (float)Target, 1 - MathF.Exp((float)-elapsed * 22));
            if (Target == 0 && Level < .01f) Level = 0;
            _turns = (_turns + (slow + extra * Level) * Math.Min(1, Level * 8) * elapsed) % 1;
            return true;
        }
    }

    /// <summary>Muelle amortiguado: da inercia al giro y recorrido a los botones.</summary>
    private sealed class Spring(double value, double stiffness, double damping)
    {
        private double _velocity;
        public double Value { get; set; } = value;
        public double Target { get; set; } = value;

        public bool Advance(double elapsed, bool animated)
        {
            if (!animated) { Value = Target; _velocity = 0; return false; }
            const double step = 1 / 240d;
            for (var left = elapsed; left > 0; left -= step)
            {
                var dt = Math.Min(step, left);
                _velocity += ((Target - Value) * stiffness - _velocity * damping) * dt;
                Value += _velocity * dt;
            }
            if (Math.Abs(Target - Value) > .0015 || Math.Abs(_velocity) > .01) return true;
            Value = Target;
            _velocity = 0;
            return false;
        }
    }
}
