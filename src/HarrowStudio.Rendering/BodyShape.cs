namespace HarrowStudio.Rendering;

/// <summary>
/// Carcasa del mando. Parte de la silueta frontal, la «infla» resolviendo una ecuación de Poisson
/// (lo ancho queda grueso y lo estrecho, redondo) y extrae la superficie resultante.
/// </summary>
internal sealed class BodyShape
{
    public const double Left = -2.4, Right = 2.4, Bottom = -1.75, Top = 1.65;
    private const double Cell = .016;
    private const double FrontHeight = .40, BackHeight = .50;

    // Mitad de la silueta: distancia al eje y altura, en centésimas de unidad.
    private static readonly (double X, double Y)[] HalfOutline =
    [
        (0, 142), (30, 142), (58, 142), (74, 146), (90, 149), (113, 144), (141, 135), (163, 123), (176, 106),
        (184, 88), (193, 66), (201, 45), (208, 22), (214, 2), (219, -18), (223, -40), (226, -64), (227, -86),
        (225, -110), (219, -131), (207, -147), (189, -157), (169, -160), (153, -153), (142, -141), (133, -125),
        (125, -108), (117, -90), (108, -75), (96, -66), (78, -62), (50, -62), (25, -63), (0, -63)
    ];

    private readonly int _columns = (int)Math.Round((Right - Left) / Cell) + 1;
    private readonly int _rows = (int)Math.Round((Top - Bottom) / Cell) + 1;
    private readonly double[] _inflation;
    private readonly (double X, double Y, double Radius, double Depth)[] _wells;

    public BodyShape((double X, double Y, double Radius, double Depth)[] wells)
    {
        _wells = wells;
        _inflation = Inflate(Distances());
    }

    public double FrontZ(double x, double y) => CenterZ(x, y) + Math.Sqrt(Math.Max(0, Squared(x, y, FrontHeight)));

    public Vec3 FrontNormal(double x, double y)
    {
        const double e = .12;
        var normal = new Vec3(FrontZ(x - e, y) - FrontZ(x + e, y), FrontZ(x, y - e) - FrontZ(x, y + e), 2 * e);
        normal = normal.Normalized();
        return normal;
    }

    public double BackZ(double x, double y) => CenterZ(x, y) - Math.Sqrt(Math.Max(0, Squared(x, y, BackHeight)));

    public Vec3 BackNormal(double x, double y)
    {
        const double e = .12;
        return new Vec3(BackZ(x + e, y) - BackZ(x - e, y), BackZ(x, y + e) - BackZ(x, y - e), -2 * e).Normalized();
    }

    /// <summary>Malla delantera (con textura) y trasera.</summary>
    public (Mesh Front, Mesh Back) Build()
    {
        const double step = .030, near = -1.45, far = .62;
        int nx = (int)((Right - Left) / step), ny = (int)((Top - Bottom) / step), nz = (int)((far - near) / step);
        var field = new float[(nx + 1) * (ny + 1) * (nz + 1)];
        Parallel.For(0, ny + 1, j =>
        {
            for (var i = 0; i <= nx; i++)
                for (var k = 0; k <= nz; k++)
                    field[Index(i, j, k)] = (float)Field(Left + i * step, Bottom + j * step, near + k * step);
        });

        // Surface nets: un vértice por celda atravesada por la superficie.
        var vertices = new Dictionary<int, Vec3>();
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
                for (var k = 0; k < nz; k++)
                {
                    var inside = 0;
                    for (var c = 0; c < 8; c++) if (field[Index(i + (c & 1), j + (c >> 1 & 1), k + (c >> 2))] < 0) inside++;
                    if (inside is 0 or 8) continue;
                    vertices[Index(i, j, k)] = Project(new Vec3(Left + (i + .5) * step, Bottom + (j + .5) * step, near + (k + .5) * step), step);
                }

        var front = new MeshBuilder();
        var back = new MeshBuilder();
        var frontMap = new Dictionary<(int, int), int>();
        var backMap = new Dictionary<(int, int), int>();
        var normals = vertices.ToDictionary(v => v.Key, v => Gradient(v.Value).Normalized());
        for (var j = 1; j < ny; j++)
            for (var i = 1; i < nx; i++)
                for (var k = 1; k < nz; k++)
                {
                    var here = field[Index(i, j, k)] < 0;
                    if (here != field[Index(i + 1, j, k)] < 0) Face(Index(i, j, k), Index(i, j - 1, k), Index(i, j - 1, k - 1), Index(i, j, k - 1));
                    if (here != field[Index(i, j + 1, k)] < 0) Face(Index(i, j, k), Index(i - 1, j, k), Index(i - 1, j, k - 1), Index(i, j, k - 1));
                    if (here != field[Index(i, j, k + 1)] < 0) Face(Index(i, j, k), Index(i - 1, j, k), Index(i - 1, j - 1, k), Index(i, j - 1, k));
                }
        return (front.Build(), back.Build());

        int Index(int i, int j, int k) => (j * (nx + 1) + i) * (nz + 1) + k;

        void Face(int a, int b, int c, int d)
        {
            Split(a, b, c);
            Split(a, c, d);
        }

        // El triángulo que cruza la unión se corta justo por ella: si no, el borde entre los dos dibujos sale dentado.
        void Split(int a, int b, int c)
        {
            ReadOnlySpan<int> corners = [a, b, c];
            foreach (var isFront in (ReadOnlySpan<bool>)[true, false])
            {
                var (builder, map) = isFront ? (front, frontMap) : (back, backMap);
                var polygon = new List<int>(4);
                for (var n = 0; n < 3; n++)
                {
                    int from = corners[n], to = corners[(n + 1) % 3];
                    double start = Side(from), end = Side(to);
                    if (start >= 0 == isFront) polygon.Add(Vertex((from, from), 0));
                    if (start >= 0 == end >= 0) continue;
                    // El corte se calcula siempre en el mismo sentido para que ambas mitades casen exactamente.
                    polygon.Add(from < to ? Vertex((from, to), start / (start - end)) : Vertex((to, from), end / (end - start)));
                }
                for (var n = 2; n < polygon.Count; n++) builder.Triangle(polygon[0], polygon[n - 1], polygon[n]);

                int Vertex((int From, int To) edge, double t)
                {
                    if (map.TryGetValue(edge, out var index)) return index;
                    var p = vertices[edge.From] * (1 - t) + vertices[edge.To] * t;
                    var normal = normals[edge.From] * (1 - t) + normals[edge.To] * t;
                    return map[edge] = builder.Add(p, normal, isFront ? Unfold(p, normal) : TextureAt(p.X, p.Y));
                }
            }
        }

        // En los hombros las dos carcasas se unen en una línea vertical, como se ve de lado en el mando.
        double Side(int key)
        {
            var p = vertices[key];
            var shoulder = Step(.70, 1.0, Math.Abs(p.X)) * Step(.55, .95, p.Y);
            return (normals[key].Z + .12) * (1 - shoulder) + (p.Z - .02) * 3 * shoulder;
        }
    }

    /// <summary>El dibujo sobresale de la silueta para poder cubrir también los costados.</summary>
    public const double TextureHalfWidth = 2.9;

    public static Vec2 TextureAt(double x, double y) => new((x + TextureHalfWidth) / (2 * TextureHalfWidth), (Top - y) / (Top - Bottom));

    /// <summary>En el costado de las empuñaduras el dibujo sigue la curva; proyectado de frente saldría estirado.</summary>
    private static Vec2 Unfold(Vec3 p, Vec3 normal)
    {
        var side = Math.Sign(p.X);
        var outward = Math.Clamp(normal.Normalized().X * side * 4, 0, 1) * Step(1.25, 1.7, Math.Abs(p.X)) * Step(.85, .45, p.Y);
        var depth = Math.Max(0, CenterZ(p.X, p.Y) + .26 - p.Z);
        return TextureAt(p.X + side * outward * Math.Min(depth, .55), p.Y);
    }

    private static double CenterZ(double x, double y)
    {
        var grip = Step(.9, -1.3, y) * Step(.5, 1.4, Math.Abs(x));
        var shoulder = Step(.7, 1.5, y);
        return -.68 * grip - .12 * shoulder;
    }

    private static double Shoulder(double x, double y) => Step(.75, 1.15, Math.Abs(x)) * Step(.45, 1.05, y);

    /// <summary>Altura de la repisa inclinada sobre la que se apoyan el bumper y el gatillo.</summary>
    public static double Ledge(double x, double z)
    {
        x = Math.Abs(x);
        return 1.38 - .62 * Math.Pow(Math.Max(0, x - 1.12), 1.7) + .25 * (z - .25) + .48 * (1 - Step(.72, 1.02, x));
    }

    private double Field(double x, double y, double z)
    {
        var dz = z - CenterZ(x, y);
        var shell = dz * dz - Squared(x, y, dz >= 0 ? FrontHeight : BackHeight, dz >= 0);
        if (y < .6) return shell;
        shell /= 1 + 5 * Shoulder(x, y); // Pendiente parecida a la del corte: así se funden sin rizos.
        // Intersección suavizada: la carcasa termina en la repisa con un canto redondeado.
        var cut = (y - Ledge(x, z)) * .8;
        const double soft = .07;
        var blend = Math.Max(soft - Math.Abs(shell - cut), 0) / soft;
        return Math.Max(shell, cut) + blend * blend * soft / 4;
    }

    private double Squared(double x, double y, double limit, bool carve = false)
    {
        var g = Sample(x, y);
        if (g <= 0) return g;
        // Los hombros son casi una caja: sobre ellos se apoyan el bumper y el gatillo.
        var shoulder = Shoulder(x, y);
        g *= 1 + 8 * shoulder;
        if (limit == BackHeight) limit += .25 * shoulder;
        var ratio = g / (limit * limit);
        var height = Math.Sqrt(g / Math.Sqrt(1 + ratio * ratio));
        if (carve)
            foreach (var well in _wells)
            {
                var distance = Math.Sqrt((x - well.X) * (x - well.X) + (y - well.Y) * (y - well.Y));
                height -= well.Depth * Step(well.Radius + .04, well.Radius - .04, distance);
            }
        return height * height;
    }

    private Vec3 Project(Vec3 p, double limit)
    {
        var start = p;
        for (var i = 0; i < 6; i++)
        {
            var gradient = Gradient(p);
            var move = gradient * (-Field(p.X, p.Y, p.Z) / Math.Max(1e-4, gradient.LengthSquared));
            if (move.Length > limit * .5) move *= limit * .5 / move.Length;
            p += move;
            if ((p - start).Length > limit * 1.2) break;
        }
        return p;
    }

    private Vec3 Gradient(Vec3 p)
    {
        const double e = .02;
        return new Vec3(
            Field(p.X + e, p.Y, p.Z) - Field(p.X - e, p.Y, p.Z),
            Field(p.X, p.Y + e, p.Z) - Field(p.X, p.Y - e, p.Z),
            Field(p.X, p.Y, p.Z + e) - Field(p.X, p.Y, p.Z - e)) * (1 / (2 * e));
    }

    private double Sample(double x, double y)
    {
        var u = Math.Clamp((x - Left) / Cell, 0, _columns - 1.001);
        var v = Math.Clamp((y - Bottom) / Cell, 0, _rows - 1.001);
        int i = (int)u, j = (int)v;
        double a = u - i, b = v - j;
        var at = j * _columns + i;
        return (_inflation[at] * (1 - a) + _inflation[at + 1] * a) * (1 - b)
            + (_inflation[at + _columns] * (1 - a) + _inflation[at + _columns + 1] * a) * b;
    }

    private double[] Distances()
    {
        var half = HalfOutline.Select(p => new Vec2(p.X / 100, p.Y / 100)).ToList();
        var loop = half.Concat(half.Skip(1).SkipLast(1).Reverse().Select(p => new Vec2(-p.X, p.Y))).ToList();
        var outline = MeshTools.Smooth(loop, 6, closed: true);
        var distances = new double[_columns * _rows];
        Parallel.For(0, _rows, j =>
        {
            for (var i = 0; i < _columns; i++)
            {
                double x = Left + i * Cell, y = Bottom + j * Cell, best = double.MaxValue;
                var inside = false;
                for (var s = 0; s < outline.Count; s++)
                {
                    var a = outline[s];
                    var b = outline[(s + 1) % outline.Count];
                    double ex = b.X - a.X, ey = b.Y - a.Y, px = x - a.X, py = y - a.Y;
                    var t = Math.Clamp((px * ex + py * ey) / (ex * ex + ey * ey), 0, 1);
                    double qx = px - ex * t, qy = py - ey * t;
                    best = Math.Min(best, qx * qx + qy * qy);
                    if (a.Y > y != b.Y > y && x < ex * (y - a.Y) / ey + a.X) inside = !inside;
                }
                distances[j * _columns + i] = Math.Sqrt(best) * (inside ? 1 : -1);
            }
        });
        return distances;
    }

    private double[] Inflate(double[] distance)
    {
        var u = new double[distance.Length];
        for (var pass = 0; pass < 420; pass++)
            for (var j = 1; j < _rows - 1; j++)
                for (var i = 1; i < _columns - 1; i++)
                {
                    var at = j * _columns + i;
                    if (distance[at] <= 0) continue;
                    var target = (u[at - 1] + u[at + 1] + u[at - _columns] + u[at + _columns] + Cell * Cell) / 4;
                    u[at] += 1.94 * (target - u[at]);
                }

        // Cerca del borde se usa la distancia exacta a la silueta para que el canto salga limpio.
        var slope = new double[distance.Length];
        for (var at = 0; at < slope.Length; at++) slope[at] = distance[at] > .05 ? 2 * u[at] / distance[at] : double.NaN;
        for (var pass = 0; pass < 60; pass++)
        {
            var next = (double[])slope.Clone();
            for (var j = 1; j < _rows - 1; j++)
                for (var i = 1; i < _columns - 1; i++)
                {
                    var at = j * _columns + i;
                    double sum = 0, count = 0;
                    foreach (var other in (ReadOnlySpan<int>)[at, at - 1, at + 1, at - _columns, at + _columns])
                        if (!double.IsNaN(slope[other])) { sum += slope[other]; count++; }
                    if (count > 0) next[at] = sum / count;
                }
            slope = next;
        }

        var result = new double[distance.Length];
        for (var at = 0; at < result.Length; at++)
        {
            var edge = distance[at] * (double.IsNaN(slope[at]) ? 1 : slope[at]);
            var blend = Step(.10, .30, distance[at]);
            result[at] = edge * (1 - blend) + 2 * u[at] * blend;
        }
        return result;
    }

    internal static double Step(double from, double to, double value)
    {
        var t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
