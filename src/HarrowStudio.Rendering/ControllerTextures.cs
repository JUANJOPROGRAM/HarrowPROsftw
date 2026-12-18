using System.Numerics;
using Vortice.Mathematics;

namespace HarrowStudio.Rendering;

/// <summary>
/// Dibujos de la carcasa. El lienzo mide 1440 x 1020 y equivale a la vista frontal;
/// <see cref="ToWorld"/> lo convierte a coordenadas del modelo.
/// </summary>
internal static class ControllerTextures
{
    public const double AxisX = 732.5;
    private const float Scale = 2;
    public static readonly Rgb Led = new(48, 178, 255);
    private static readonly Rgb LedCore = new(150, 226, 255);
    private const string Strip = "M 366,548 L 424,446 C 452,398 486,382 540,382 L 925,382 C 979,382 1013,398 1041,446 L 1099,548";

    public static Vec2 ToWorld(double x, double y) => new((x - AxisX) / 300, (510 - y) / 300);

    public static Drawing Front { get; } = Canvas(p =>
    {
        Base(p);
        // Zona central inferior, más oscura.
        p.Fill(Strip + " L 1260,1060 L 205,1060 Z", Solid(0x1F2023));
        Both(p, () =>
        {
            Grip(p, "M -200,20 L 366,548 C 330,700 270,850 215,1060 L -200,1060 Z");
            p.Fill("M 430,-60 L 408,92 L 130,318 L -200,20 L -200,-60 Z", Solid(0x1E1F22));
            Seam(p, "M -200,20 L 366,548 C 330,700 270,850 215,1060");
            Seam(p, "M 440,-20 L 408,92 L 130,318");
            // Marco de la placa central.
            Seam(p, "M 408,92 L 540,226 C 560,246 580,252 610,252 L 733,252");
        });

        (double X, double Y, double Radius)[] shaded =
        [
            (337, 323, 165), (936, 540, 165), (548, 546, 190), (1124, 228, 78), (1216, 321, 78),
            (1032, 321, 78), (1125, 414, 78), (733, 179, 84), (735, 451, 52)
        ];
        foreach (var (x, y, radius) in shaded) p.Shade(x, y + radius * .04, radius, Solid(0x050607, .9));
        p.Stroke("M 596,310 L 636,310", Solid(0x0B0C0E), 64, round: true);
        p.Stroke("M 830,309 L 870,309", Solid(0x0B0C0E), 64, round: true);

        p.Label("SELECT", 616, 354, 0, 15, Solid(0x8E929B));
        p.Label("START", 850, 354, 0, 15, Solid(0x8E929B));
        p.Label("LED", 735, 511, 0, 17, Solid(0x8E929B));
        p.Label("TURBO", 478, 200, 45, 17, Solid(0x8E929B));
        p.Label("CLEAR", 987, 200, -45, 17, Solid(0x8E929B));
        // Pestaña donde se unen las dos carcasas.
        Seam(p, "M 690,712 L 697,672 L 768,672 L 775,712");
        p.Stroke(Strip, Solid(0x000000), 29);
        // Difusor gris que se ve con la luz apagada.
        p.Stroke(Strip, Solid(0x6C7077), 20);
    });

    /// <summary>Luz de la línea LED, con su halo sobre el plástico.</summary>
    public static Drawing FrontGlow { get; } = Canvas(p =>
    {
        for (var width = 78; width > 22; width -= 5) p.Stroke(Strip, Led.With(.016), width);
        p.Stroke(Strip, Led.With(), 21);
        p.Stroke(Strip, LedCore.With(), 15);
    });

    /// <summary>Espalda lisa: placa de la etiqueta, tornillos y el hueco de los botones MR y ML.</summary>
    public static Drawing Back { get; } = Canvas(p =>
    {
        p.Gradient(-200, -60, 1700, 1160, Solid(0x27282B), Solid(0x1D1E21));
        const string plate = "M 549,189 L 916,189 C 926,189 932,195 932,205 L 932,413 C 932,423 926,429 916,429 L 549,429 C 539,429 533,423 533,413 L 533,205 C 533,195 539,189 549,189 Z";
        p.Fill(plate, Solid(0x18191B));
        Seam(p, plate);
        Both(p, () =>
        {
            Screw(p, 468, 207, 15);
            Screw(p, 665, 663, 14);
            Screw(p, 198, 399, 14);
            Screw(p, 112, 905, 14);
            p.Shade(AxisX - ControllerModel.BackButton.X * 300, 510 - ControllerModel.BackButton.Y * 300, 66, Solid(0x050607, .8));
        });
    });

    /// <summary>Letras grabadas de un botón trasero, apenas visibles como en el mando real.</summary>
    public static Drawing BackLabel(string text) => new(256, 256, p =>
    {
        p.Gradient(0, 0, 256, 256, Solid(0x27282B), Solid(0x1D1E21));
        p.Label(text, 128, 130, 0, 50, Solid(0x0D0E10));
        p.Label(text, 128, 128, 0, 50, Solid(0x4B4E55));
    });

    /// <summary>Símbolo luminoso centrado en un lienzo de 100 x 100.</summary>
    public static Drawing Glyph(string path, Rgb color, double thickness = 7, bool ring = false, bool filled = false) => new(512, 512, p =>
        p.With(Matrix3x2.CreateScale(5.12f), () =>
        {
            for (var i = 3; i > 0; i--) p.Stroke(path, color.With(.07), thickness + i * 4, round: true);
            p.Stroke(path, color.With(), thickness, round: true);
            if (filled) p.Fill(path, color.With());
            if (ring) p.Circle(50, 50, 45, color.With(), 4);
        }));

    private static void Base(Painter p) => p.Gradient(-200, -60, 1700, 1160, Solid(0x35373C), Solid(0x27292D));

    private static void Grip(Painter p, string path)
    {
        p.Fill(path, Solid(0x3A3C42));
        p.Hatch(path, Solid(0x000000, .34), 10, 2.4);
    }

    private static void Seam(Painter p, string path)
    {
        p.With(Matrix3x2.CreateTranslation(1.5f, 3), () => p.Stroke(path, Solid(0x4A4D54), 3));
        p.Stroke(path, Solid(0x08090A), 4.5);
    }

    private static void Screw(Painter p, double x, double y, double radius)
    {
        p.Shade(x, y, radius * 1.5, Solid(0x050607, .8));
        p.Circle(x, y, radius, Solid(0x08090B));
        p.Circle(x, y, radius * .58, Solid(0x565A62));
        p.Stroke(FormattableString.Invariant($"M {x - radius * .34:0.##},{y:0.##} L {x + radius * .34:0.##},{y:0.##} M {x:0.##},{y - radius * .34:0.##} L {x:0.##},{y + radius * .34:0.##}"),
            Solid(0x0C0D0F), radius * .18);
    }

    private static Matrix3x2 Mirror => new(-1, 0, 0, 1, (float)(2 * AxisX), 0);

    private static void Both(Painter p, Action draw)
    {
        draw();
        p.With(Mirror, draw);
    }

    private static Drawing Canvas(Action<Painter> paint) => new((int)(2 * BodyShape.TextureHalfWidth * 300 * Scale), (int)(1020 * Scale), p => p.With(
        new Matrix3x2(Scale, 0, 0, Scale, (float)(BodyShape.TextureHalfWidth * 300 - AxisX) * Scale, (float)(1.65 * 300 - 510) * Scale), () => paint(p)));

    private static Color4 Solid(int value, double alpha = 1) => Rgb.Hex(value).With(alpha);
}
