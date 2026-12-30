using System.Numerics;

namespace HarrowStudio.Rendering;

internal enum Motion { None, Press, Stick, Trigger, Pad, Motor }

/// <summary>Qué enciende una pieza: el botón LED o el propio mando.</summary>
internal enum Lamp { Led, Power }

/// <summary>Interior de un botón transparente, en coordenadas de la pieza: el grabado está en <paramref name="Bottom"/>.</summary>
internal sealed record Glass(double Radius, double Bottom, double Top);

/// <summary>
/// Una pieza del mando. <paramref name="Control"/> es el nombre del botón asignable, si lo es.
/// <paramref name="Pick"/> es el control que se elige al pulsar una pieza fija, como el aro de un stick.
/// <paramref name="Side"/> dice a qué motor pertenece un peso giratorio: -1 el izquierdo y 1 el derecho.
/// </summary>
internal sealed record Part(
    Mesh Mesh, Matrix4x4 Placement, Rgb Color, double Gloss = .25, string? Control = null, Motion Motion = Motion.None,
    Drawing? Surface = null, Drawing? Glow = null, Rgb? Emissive = null, string? Pick = null,
    Glass? Glass = null, Lamp Lamp = Lamp.Led,
    bool Shell = false, int Side = 0, bool Metal = false);

/// <summary>Geometría completa del mando, generada por código y congelada para poder crearla en otro hilo.</summary>
internal sealed class ControllerModel
{
    private static readonly Rgb Dark = new Rgb(20, 21, 24);
    private static readonly Rgb Rubber = new Rgb(30, 31, 34);
    private static readonly Rgb Plastic = new Rgb(46, 48, 53);
    private static readonly Rgb Gloss = new Rgb(17, 18, 20);
    private const string RightBack = "MR", LeftBack = "ML";

    /// <summary>Centro de los botones traseros: distancia al eje y altura.</summary>
    public static readonly Vec2 BackButton = new(.57, -.16);

    private readonly List<Part> _parts = [];
    private readonly Dictionary<string, (Vector3 Point, Vector3 Normal)> _anchors = [];
    private readonly Dictionary<string, (Vector3 Point, Vector3 Axis)> _hinges = [];
    private readonly BodyShape _body;

    private ControllerModel()
    {
        var leftStick = ControllerTextures.ToWorld(337, 323);
        var rightStick = ControllerTextures.ToWorld(936, 540);
        _body = new BodyShape([(leftStick.X, leftStick.Y, .30, .13), (rightStick.X, rightStick.Y, .30, .13)]);

        var (front, back) = _body.Build();
        _parts.Add(new Part(front, Matrix4x4.Identity, new Rgb(255, 255, 255), .30, Surface: ControllerTextures.Front, Glow: ControllerTextures.FrontGlow, Shell: true));
        _parts.Add(new Part(back, Matrix4x4.Identity, new Rgb(255, 255, 255), .42, Surface: ControllerTextures.Back, Shell: true));

        AddStick("L3", leftStick, lit: true);
        AddStick("R3", rightStick, lit: false);
        AddPad();
        AddFace("A", 1125, 414, "M 27,72 L 50,28 L 73,72 M 36,72 L 50,46", new Rgb(38, 232, 84));
        AddFace("B", 1216, 321, "M 36,74 L 36,27 L 58,27 C 72,27 72,49 58,49 L 48,49 M 58,49 C 76,49 76,74 58,74 L 36,74", new Rgb(255, 44, 52));
        AddFace("X", 1032, 321, "M 29,28 L 71,73 M 71,28 L 29,73", new Rgb(44, 112, 255));
        AddFace("Y", 1124, 228, "M 29,27 L 50,51 L 71,27 M 50,51 L 50,75", new Rgb(255, 158, 28));
        AddPill("Back", 616, 310);
        AddPill("Start", 850, 309);
        AddFixedButtons();
        foreach (var side in new[] { 1, -1 })
        {
            AddShoulder(side);
            AddBackButton(side);
        }
        AddPorts();
        AddMotor(-1, .262, -.20);
        AddMotor(1, .185, -.30);
    }

    public IReadOnlyList<Part> Parts => _parts;

    /// <summary>Punto y dirección hacia fuera de cada control, para etiquetas y cámara.</summary>
    public IReadOnlyDictionary<string, (Vector3 Point, Vector3 Normal)> Anchors => _anchors;

    public IReadOnlyDictionary<string, (Vector3 Point, Vector3 Axis)> TriggerHinges => _hinges;

    /// <summary>Genera la geometría. Tarda cerca de un segundo: conviene llamarlo fuera del hilo de la interfaz.</summary>
    public static ControllerModel Create() => new();

    private Matrix4x4 Place(double x, double y, double lift = 0) => Place(ControllerTextures.ToWorld(x, y), lift);

    /// <summary>Apoya una pieza en la carcasa siguiendo su inclinación.</summary>
    private Matrix4x4 Place(Vec2 at, double lift = 0) =>
        Frame(new Vec3(at.X, at.Y, _body.FrontZ(at.X, at.Y)), (_body.FrontNormal(at.X, at.Y) + new Vec3(0, 0, .6)).Normalized(), new Vec3(0, 1, 0), lift);

    private static Matrix4x4 Frame(Vec3 origin, Vec3 normal, Vec3 vertical, double lift = 0)
    {
        var right = Vec3.Cross(vertical, normal).Normalized();
        var up = Vec3.Cross(normal, right);
        Vector3 x = right, y = up, z = normal, o = origin + normal * lift;
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1);
    }

    private void Anchor(string control, Matrix4x4 placement, Vec3 local) =>
        _anchors[control] = (Vector3.Transform(local, placement), Vector3.TransformNormal(Vector3.UnitZ, placement));

    /// <summary>Botón de plástico transparente, alto y abombado, con la letra grabada en el fondo.</summary>
    private void AddFace(string control, double x, double y, string glyph, Rgb color)
    {
        var place = Place(x, y);
        _parts.Add(new Part(MeshTools.Lathe([new(.182, -.06), new(.182, .012), new(.174, .02), new(.163, .012), new(.163, -.06)], 48), place, Dark, .5));
        _parts.Add(new Part(Dome(.157, .098, .034), place, color, 1, control, Motion.Press,
            Glow: ControllerTextures.Glyph(glyph, color, 7, ring: true), Glass: new Glass(.157, -.035, .128)));
        Anchor(control, place, new Vec3(0, 0, .13));
    }

    /// <summary>Cilindro con el canto redondeado y la cara superior abombada.</summary>
    private static Mesh Dome(double radius, double height, double rise)
    {
        List<Vec2> profile = [new(radius, -.10), new(radius, height - .022)];
        for (var i = 1; i <= 4; i++)
        {
            var angle = Math.PI / 2 * i / 5;
            profile.Add(new Vec2(radius - .022 * (1 - Math.Cos(angle)), height - .022 + .022 * Math.Sin(angle)));
        }
        var edge = radius - .022;
        for (var i = 0; i <= 10; i++)
        {
            var r = edge * (1 - i / 10d);
            profile.Add(new Vec2(r, height + rise * (1 - r * r / (edge * edge))));
        }
        return MeshTools.Lathe(profile, 72, radius);
    }

    private void AddPill(string control, double x, double y)
    {
        var place = Place(x, y);
        var outline = MeshTools.Round([new(-.135, -.073), new(.135, -.073), new(.135, .073), new(-.135, .073)], .13, 10);
        _parts.Add(new Part(MeshTools.Extrude(outline, -.08, .06, .03, .006), place, Plastic, .4, control, Motion.Press));
        Anchor(control, place, new Vec3(0, 0, .06));
    }

    /// <summary>Logotipo y botones que gestiona el propio mando (LED, TURBO y CLEAR): se eligen para ver su guía.</summary>
    private void AddFixedButtons()
    {
        var home = Place(733, 179);
        _parts.Add(new Part(MeshTools.Lathe([new(.196, -.05), new(.196, .018), new(.190, .028), new(.178, .028), new(.172, .018), new(.172, -.05)], 64), home, Dark, .8));
        _parts.Add(new Part(Dome(.170, .030, .024), home, ControllerTextures.Led, 1, Lamp: Lamp.Power, Glass: new Glass(.170, -.030, .052),
            Glow: ControllerTextures.Glyph("M 24,44 L 46,34 L 76,30 L 58,44 L 70,46 L 54,55 L 60,62 L 44,62 L 34,74 L 36,58 L 24,58 Z", ControllerTextures.Led, 2, ring: true, filled: true)));
        for (var i = 0; i < 4; i++)
            _parts.Add(new Part(MeshTools.Lathe([new(.0175, -.02), new(.0175, .002), new(0, .004)], 20), Place(696.5 + i * 24.5, 310), new Rgb(70, 73, 79), .4,
                Emissive: ControllerTextures.Led, Lamp: Lamp.Power));
        var led = Place(735, 451);
        _parts.Add(new Part(MeshTools.Lathe([new(.085, -.05), new(.085, .035), new(.07, .05), new(0, .055)], 40), led, Plastic, Control: "LED", Motion: Motion.Press));
        Anchor("LED", led, new Vec3(0, 0, .055));

        var corners = new[] { (470d, 124d), (512, 124), (563, 166), (563, 222) }.Select(p => ControllerTextures.ToWorld(p.Item1, p.Item2)).ToList();
        var center = new Vec2(corners.Average(p => p.X), corners.Average(p => p.Y));
        foreach (var mirror in new[] { 1, -1 })
        {
            var outline = corners.Select(p => new Vec2((p.X - center.X) * mirror, p.Y - center.Y)).ToList();
            var (name, place) = (mirror > 0 ? "TURBO" : "CLEAR", Place(new Vec2(center.X * mirror, center.Y)));
            _parts.Add(new Part(MeshTools.Extrude(MeshTools.Round(outline, .025), -.08, .05, .02), place, Plastic, .4, name, Motion.Press));
            Anchor(name, place, new Vec3(0, 0, .05));
        }
    }

    private void AddStick(string control, Vec2 at, bool lit)
    {
        var place = Place(at, .13);
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.43, -.10), new(.42, .0), new(.40, .035), new(.37, .05), new(.335, .045), new(.31, .01), new(.29, -.14), new(0, -.14)], 72), place, Dark, .6, Pick: control));
        if (lit)
            _parts.Add(new Part(MeshTools.Lathe([new(.365, .045), new(.360, .062), new(.335, .060), new(.318, .035)], 72), place, new Rgb(74, 77, 83), .3, Emissive: ControllerTextures.Led, Pick: control));

        // Cúpula con vástago, borde moleteado y superficie cóncava.
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.27, -.12), new(.24, -.03), new(.17, .04), new(.125, .07), new(.115, .20), new(.16, .25)], 48), place, Dark, .35, control, Motion.Stick));
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.12, .21), new(.25, .235), new(.272, .255), new(.272, .315), new(.258, .338)], 288, 1,
            (angle, ring) => ring is 2 or 3 ? 1 + .022 * Math.Sign(Math.Sin(angle * 48)) : 1), place, Rubber, .3, control, Motion.Stick));
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.262, .330), new(.250, .345), new(.232, .350), new(.212, .343), new(.19, .325), new(.12, .312), new(0, .308)], 72), place, Plastic, .2, control, Motion.Stick));
        Anchor(control, place, new Vec3(0, 0, .33));
    }

    private void AddPad()
    {
        var place = Place(548, 546, .02);
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.475, -.16), new(.475, .015), new(.462, .030), new(.445, .030), new(.432, .015), new(.40, -.005), new(0, -.02)], 96), place, new Rgb(34, 36, 40), .45));

        const double inner = .133, outer = .395;
        var arm = MeshTools.Round([new(-.128, inner - .02), new(.128, inner - .02), new(.128, outer), new(-.128, outer)], .035);
        var plate = MeshTools.Round([new(-.15, inner - .05), new(.15, inner - .05), new(.15, outer + .022), new(-.15, outer + .022)], .045);
        foreach (var (control, degrees, x, y) in new[] { ("D-pad ↑", 0d, 0, 1), ("D-pad ←", 90, -1, 0), ("D-pad ↓", 180, 0, -1), ("D-pad →", 270, 1, 0) })
        {
            _parts.Add(new Part(MeshTools.Extrude(Turn(plate, degrees), -.05, .004, .002), place, new Rgb(8, 9, 10), .1));
            _parts.Add(new Part(MeshTools.Extrude(Turn(arm, degrees), -.05, .085, .022), place, Plastic, .35, control, Motion.Pad));
            Anchor(control, place, new Vec3(x * .28, y * .28, .085));
        }
        var hub = MeshTools.Round([new(-.135, -.135), new(.135, -.135), new(.135, .135), new(-.135, .135)], .02);
        _parts.Add(new Part(MeshTools.Extrude(hub, -.05, .078, .012, -.018), place, Plastic, .35, null, Motion.Pad));
    }

    /// <summary>Bumper y gatillo. Medidas tomadas de fotos del mando real: de lado, por detrás y desde arriba.</summary>
    private void AddShoulder(int side)
    {
        List<Vec2> Path(params (double X, double Y)[] points) =>
            MeshTools.Smooth(points.Select(p => new Vec2(p.X / 100 * side, p.Y / 100)).ToList(), 10, closed: false);
        static List<Vec2> Section(double radius, params (double N, double Z)[] points) =>
            MeshTools.Round(points.Select(p => new Vec2(p.N, p.Z)).ToList(), radius, 5);

        // Hueco oscuro que se ve entre el bumper, el gatillo y la carcasa.
        _parts.Add(new Part(MeshTools.Sweep(
            Path((92, 138), (112, 137), (138, 129), (158, 116), (168, 103)),
            Section(.03, (.02, .10), (-.03, -.34), (-.30, -.34), (-.30, .10)), .05, .9), Matrix4x4.Identity, new Rgb(7, 8, 9), .5));

        // Placa plana, más ancha hacia el centro del mando.
        var bumper = side > 0 ? "RB" : "LB";
        _parts.Add(new Part(MeshTools.Sweep(
            Path((86, 142), (100, 143), (120, 139), (142, 130), (160, 117), (172, 101)),
            Section(.035, (.02, .20), (.085, .12), (.085, -.17), (-.20, -.19), (-.20, .20)), .035, .5,
            p => p with { Z = p.Z * (1 - .30 * BodyShape.Step(1.0, 1.7, Math.Abs(p.X))) }),
            Matrix4x4.Identity, Gloss, .88, bumper, Motion.Press));
        _anchors[bumper] = (new Vec3(1.30 * side, 1.44, .02), Normalized(.35 * side, 1, .25));

        // Cara superior cóncava que termina en un labio levantado; se estrecha hacia atrás por el lado interior.
        const double outer = 1.72, start = -.24, length = .54;
        var trigger = side > 0 ? "RT" : "LT";
        _parts.Add(new Part(MeshTools.Sweep(
            Path((96, 134), (112, 136), (130, 134), (146, 128), (160, 118), (170, 105)),
            Section(.035, (-.32, -.24), (-.01, -.24), (-.035, -.34), (-.02, -.46), (.03, -.58), (.115, -.70), (.125, -.755), (.02, -.79), (-.25, -.75)), .045, .9,
            p =>
            {
                var depth = Math.Clamp((start - p.Z) / length, 0, 1);
                var x = outer - (outer - Math.Abs(p.X)) * (1 - .24 * depth);
                // Faceta interior inclinada, con la arista que se ve desde arriba.
                var facet = Math.Clamp((1.38 - x) / .25, 0, 1) * .13 * depth;
                return new Vec3(x * side, p.Y - facet, p.Z * (1 - .13 * BodyShape.Step(1.45, 1.72, x)));
            }),
            Matrix4x4.Identity, Gloss, .9, trigger, Motion.Trigger));
        _anchors[trigger] = (new Vec3(1.46 * side, 1.38, -.60), Normalized(.3 * side, 1, -.45));
        _hinges[trigger] = (new Vec3(1.40 * side, 1.30, -.22), Normalized(-1, .25 * side, 0));
    }

    /// <summary>Los dos botones redondos de la espalda, casi al ras: MR a la derecha del mando y ML a la izquierda.</summary>
    private void AddBackButton(int side)
    {
        var name = side > 0 ? RightBack : LeftBack;
        var (x, y) = (BackButton.X * side, BackButton.Y);
        var place = Frame(new Vec3(x, y, _body.BackZ(x, y)), _body.BackNormal(x, y), new Vec3(0, 1, 0));
        _parts.Add(new Part(MeshTools.Lathe([new(.186, -.08), new(.186, .004), new(.178, .006), new(.174, -.02), new(.174, -.08)], 96), place, new Rgb(8, 9, 10), .4, Pick: name));
        _parts.Add(new Part(MeshTools.Lathe(
            [new(.170, -.08), new(.170, .018), new(.164, .030), new(.152, .034), new(.11, .028), new(.05, .024), new(0, .023)], 96, .170),
            place, new Rgb(255, 255, 255), .5, name, Surface: ControllerTextures.BackLabel(side > 0 ? "MR" : "ML")));
        Anchor(name, place, new Vec3(0, 0, .03));
    }

    /// <summary>
    /// Motor de vibración a lo largo de la empuñadura, como en los mandos abiertos: el eje mira hacia la punta y lleva
    /// un único peso de medio disco; los cables salen por arriba. El izquierdo es el grande.
    /// La posición es ilustrativa: no está medida en el mando real.
    /// </summary>
    private void AddMotor(int side, double radius, double top)
    {
        double half = radius * .98, weight = radius * .62;
        Vec3 Inside(double x, double y) => new(x * side, y, (_body.FrontZ(x, y) + _body.BackZ(x, y)) / 2);
        var start = Inside(1.75, top);
        var down = (Inside(1.83, top - 1) - start).Normalized();
        // Z local va del motor a la punta de la empuñadura; el peso gira en el plano XY.
        var place = Frame(start + down * half, down, new Vec3(0, 0, 1));
        void Add(Mesh mesh, Rgb color, double gloss, bool metal = true, int spin = 0) =>
            _parts.Add(new Part(mesh, place, color, gloss, Motion: Motion.Motor, Side: spin, Metal: metal));

        var steel = new Rgb(186, 190, 197);
        Add(MeshTools.Lathe(
            [new(radius, -half), new(radius, half - .035), new(radius - .012, half - .012), new(radius - .035, half), new(radius * .42, half), new(radius * .40, half + .022), new(.045, half + .022), new(.045, half + .015), new(0, half + .015)], 64), steel, .72);
        Add(MeshTools.Lathe([new(0, -half - .03), new(radius - .03, -half - .03), new(radius - .012, -half - .018), new(radius - .012, -half + .01), new(0, -half + .01)], 64), new Rgb(17, 18, 20), .5, metal: false);

        var gap = radius * .52;
        Add(MeshTools.Lathe([new(.030, half), new(.030, half + gap + weight + .035), new(.022, half + gap + weight + .045), new(0, half + gap + weight + .045)], 20), steel, .85);

        // Medio disco grueso, formado por láminas apiladas y con un cubo alrededor del eje.
        var outline = new List<Vec2>();
        for (var i = 0; i <= 28; i++)
        {
            var (sin, cos) = Math.SinCos(Math.PI * (i / 28d - .5));
            outline.Add(new Vec2(cos * radius * .98 - .045, sin * radius * .98));
        }
        const int plates = 3;
        for (var i = 0; i < plates; i++)
            Add(MeshTools.Slab(outline, half + gap + weight * (i + .5) / plates, weight / plates - .008, .008), new Rgb(200, 158, 84), .62, spin: side);
        Add(MeshTools.Lathe([new(0, half + gap - .012), new(.068, half + gap - .012), new(.068, half + gap + weight + .012), new(0, half + gap + weight + .012)], 24), new Rgb(200, 158, 84), .62, spin: side);

        // Cables hacia el centro del mando, por debajo de la carcasa opaca.
        foreach (var (offset, color) in new[] { (-.035, new Rgb(186, 26, 28)), (.035, new Rgb(14, 14, 16)) })
        {
            var origin = start - down * .02 + new Vec3(offset, 0, 0);
            _parts.Add(new Part(MeshTools.Tube(
                [origin, origin + new Vec3(-.01 * side, .10, .02), origin + new Vec3(-.12 * side, .20, .05), Inside(1.42, top + .17) + new Vec3(0, offset, .06), Inside(1.10, top + .02) + new Vec3(0, offset, .06)], .021),
                Matrix4x4.Identity, color, .55, Motion: Motion.Motor));
        }
    }

    /// <summary>Puerto USB-C y botón pequeño del canto superior.</summary>
    private void AddPorts()
    {
        Matrix4x4 Edge(double x) => Frame(new Vec3(x, 1.40, -.16), new Vec3(0, 1, 0), new Vec3(0, 0, -1));
        static List<Vec2> Slot(double width, double height) => MeshTools.Round([new(-width, -height), new(width, -height), new(width, height), new(-width, height)], height, 8);
        _parts.Add(new Part(MeshTools.Extrude(Slot(.215, .098), -.1, .030, .012), Edge(0), Dark, .55));
        _parts.Add(new Part(MeshTools.Extrude(Slot(.150, .050), -.1, .0315, .001), Edge(0), new Rgb(3, 3, 4), .1));
        _parts.Add(new Part(MeshTools.Extrude(Slot(.088, .062), -.1, .030, .010), Edge(-.42), Dark, .55));
        _parts.Add(new Part(MeshTools.Extrude(Slot(.058, .034), -.1, .042, .012), Edge(-.42), Plastic, .5));
    }

    private static List<Vec2> Turn(IEnumerable<Vec2> points, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return points.Select(p => new Vec2(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos)).ToList();
    }

    private static Vec3 Normalized(double x, double y, double z) => new Vec3(x, y, z).Normalized();
}
