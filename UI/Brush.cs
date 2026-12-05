using Radiance.Fonts;
using Radiance.Shaders;
using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>Cores em 0xRRGGBB, enviadas aos shaders empacotadas em um float.</summary>
public static class Palette
{
    public const int Gold = 0xF2C14E, GoldDark = 0x9A6A14, GoldDeep = 0x4A2F08;
    public const int Red = 0xE5484D, RedDark = 0x8E1B2A, RedDeep = 0x3F0A14;
    public const int Ink = 0x0B1018, Panel = 0x141C2B, PanelTop = 0x1E2A40, Line = 0x33435F;
    public const int Ivory = 0xFFF4DC, Muted = 0x9FB0CC;

    public static int Tone(Clan clan) => clan == Clan.Gold ? Gold : Red;
    public static int Dark(Clan clan) => clan == Clan.Gold ? GoldDark : RedDark;
    public static int Deep(Clan clan) => clan == Clan.Gold ? GoldDeep : RedDeep;
    public static string Name(Clan clan) => clan == Clan.Gold ? "Dourado" : "Vermelho";
}

public sealed record TextOp(string Value, IFont Font, float Size, Vec4 Color, float X, float Y);

public enum Align { Left, Center, Right }

/// <summary>
/// As ferramentas de desenho usadas dentro de Show(() => ...) por todas as views.
/// </summary>
public static class Brush
{
    // Preenchidos pela transformação do shape enquanto o GLSL é gerado, logo antes do shader.
    // Assim posição e tamanho não viajam duas vezes (o limite é de 16 atributos por vértice).
    static vec2 uv = null!, size = null!;

    static Shape<float, float, float, float> Quad => field ??= shape(
        (val left, val bottom, val w, val h) =>
        {
            var p = pos;
            // Sem isto o shader inteiro seria calculado só nos 4 vértices.
            uv = ShaderObject.MergeOrigin(vec(p.x, p.y), ShaderOrigin.FragmentShader);
            size = vec(w, h);
            pos = vec(left + p.x * w, bottom + p.y * h, p.z);
        },
        Rect(1, 1),
        (left, bottom, w, h) => new Area(left, bottom, w, h));

    static vec3 Unpack(val packed) => vec(
        floor(packed / 65536f),
        floor(mod(packed, 65536f) / 256f),
        mod(packed, 256f)) / 255f;

    /// <summary>Distância com sinal até um retângulo arredondado.</summary>
    static val RoundDistance(vec2 p, vec2 half, val radius)
    {
        var q = autoVar(abs(p) - half + vec(radius, radius));
        return length(max(q, 0f)) + min(max(q.x, q.y), 0f) - radius;
    }

    static Shader<Polygon, float, float, float, float, float, float> BoxShader => field ??= shader(
        (val top, val bottom, val border, val alpha, val radius, val lineWidth) =>
        {
            var point = autoVar((uv - (0.5f, 0.5f)) * size);
            // O quad tem 1px de folga para o anti-aliasing.
            var distance = autoVar(RoundDistance(point, size * 0.5f - vec(1f, 1f), radius));
            var body = mix(Unpack(bottom), Unpack(top), smoothstep(0f, 1f, uv.y));
            var inner = smoothstep(-lineWidth - 0.75f, -lineWidth + 0.75f, distance) * step(0.01f, lineWidth);
            var tone = mix(body, Unpack(border), inner);
            color = vec(tone, alpha * (1f - smoothstep(-0.75f, 0.75f, distance)));
            fill();
        });

    static Shader<Polygon, float, float, float, float> GlowShader => field ??= shader(
        (val tint, val alpha, val radius, val soft) =>
        {
            var point = autoVar((uv - (0.5f, 0.5f)) * size);
            var distance = autoVar(RoundDistance(point, size * 0.5f - vec(soft, soft), radius));
            var fade = autoVar(1f - smoothstep(0f, soft, distance));
            color = vec(Unpack(tint), alpha * fade * fade);
            fill();
        });

    // Escamas de dragão (seigaiha).
    static Shader<Polygon, float, float, float, float> ScaleShader => field ??= shader(
        (val tint, val alpha, val radius, val cell) =>
        {
            var local = autoVar(uv * size);
            var edge = autoVar(RoundDistance(local - size * 0.5f, size * 0.5f - vec(1f, 1f), radius));

            var row = autoVar(floor(local.y / (cell * 0.5f)));
            val best = 0f;
            for (int k = 0; k < 2; k++)
            {
                var line = row - k;
                var shift = mod(line, 2f) * cell * 0.5f;
                var dx = fract((local.x + shift) / cell) * cell - cell * 0.5f;
                var dy = local.y - line * cell * 0.5f;
                var ring = autoVar(length(vec(dx, dy)) / (cell * 0.5f));
                var wave = smoothstep(0.35f, 0.9f, abs(fract(ring * 3f) * 2f - 1f));
                best = autoVar(select(ring < 1f, wave * (0.35f + 0.65f * ring), best));
            }
            color = vec(Unpack(tint), alpha * best * (1f - smoothstep(-0.75f, 0.75f, edge)));
            fill();
        });

    // Turbilhão dourado e vermelho das fusões.
    static Shader<Polygon, float, float> SwirlShader => field ??= shader(
        (val alpha, val time) =>
        {
            var p = autoVar((uv - (0.5f, 0.5f)) * 2f);
            var r = autoVar(length(p));
            var a = autoVar(time + r * 2.2f);
            var rx = autoVar(p.x * cos(a) - p.y * sin(a));
            var ry = autoVar(p.x * sin(a) + p.y * cos(a));
            var half = smoothstep(-0.06f, 0.06f, rx - 0.5f * sin(ry * 3.1f));
            var tone = mix(vec(0.95f, 0.76f, 0.31f), vec(0.9f, 0.2f, 0.24f), half);
            var light = 0.75f + 0.5f * exp(r * -4f);
            color = vec(tone * light, alpha * (1f - smoothstep(0.94f, 1f, r)));
            fill();
        });

    // Olho de dragão, o emblema do verso e do menu.
    static Shader<Polygon, float, float, float> EyeShader => field ??= shader(
        (val tint, val alpha, val open) =>
        {
            var p = autoVar((uv - (0.5f, 0.5f)) * 2f);
            var lid = autoVar(open * (1f - p.x * p.x) * 0.62f);
            var white = 1f - smoothstep(-0.03f, 0.03f, abs(p.y) - lid);
            var r = autoVar(length(p));
            var iris = 1f - smoothstep(0.5f, 0.54f, r);
            var slit = 1f - smoothstep(-0.02f, 0.03f, abs(p.x) - 0.13f * (1f - p.y * p.y * 3.2f));
            var burn = 0.55f + 0.75f * smoothstep(0.1f, 0.5f, r);
            var tone = mix(vec(0.05f, 0.03f, 0.04f), Unpack(tint) * burn, iris);
            var final = mix(tone, vec(0.02f, 0.01f, 0.02f), slit * iris);
            color = vec(final, alpha * white);
            fill();
        });

    static Shader<Polygon, float, float, float, float> RingShader => field ??= shader(
        (val tint, val alpha, val radius, val thickness) =>
        {
            var p = autoVar((uv - (0.5f, 0.5f)) * 2f);
            var distance = abs(length(p) - radius);
            color = vec(Unpack(tint), alpha * (1f - smoothstep(0f, thickness, distance)));
            fill();
        });

    // Mesa laqueada com brasas lentas subindo.
    static Shader<Polygon, float> BackdropShader => field ??= shader((val time) =>
    {
        var p = autoVar(uv * size);
        var c = autoVar(uv - (0.5f, 0.5f));
        var vignette = autoVar(1f - smoothstep(0.1f, 0.95f, length(c) * 1.25f));
        var smoke = autoVar(brownian(vec(uv.x * 4f + time * 0.03f, uv.y * 4f - time * 0.05f)));
        var deep = vec(0.018f, 0.026f, 0.045f);
        var table = vec(0.055f, 0.105f, 0.15f);
        var tone = mix(deep, table, vignette * (0.65f + 0.5f * smoke));
        var warm = smoothstep(0.35f, 0f, length(vec(uv.x + 0.02f, uv.y - 0.5f))) * 0.35f;
        var hot = smoothstep(0.35f, 0f, length(vec(uv.x - 1.02f, uv.y - 0.5f))) * 0.35f;

        val ember = 0f;
        for (int k = 0; k < 3; k++)
        {
            var scale = 110f + 60f * k;
            var gx = p.x / scale + 0.15f * sin(time * 0.5f + k * 2f);
            var gy = p.y / scale - time * (0.16f + 0.05f * k);
            var cell = autoVar(floor(vec(gx, gy)));
            var seed = autoVar(rand(cell + (3.1f * k, 7.7f)));
            var spot = fract(vec(gx, gy)) - vec(0.2f + 0.6f * seed, 0.5f);
            ember = autoVar(ember + step(0.72f, seed) * exp(length(spot) * -38f)
                * (0.5f + 0.5f * sin(time * 2f + seed * 40f)));
        }
        vec3 goldLight = (0.30f, 0.20f, 0.05f);
        vec3 redLight = (0.30f, 0.05f, 0.07f);
        vec3 emberLight = (0.8f, 0.48f, 0.2f);
        var final = tone + goldLight * warm + redLight * hot + emberLight * ember;
        color = vec(final, 1f);
        fill();
    });

    static Canvas<TextOp> TextCanvas => field ??= canvas((Graphics g, TextOp op)
        => g.DrawString(op.Value, op.Font, op.Size, op.Color, op.X, op.Y));

    public static IFont Title => field ??= Load("palab.ttf", "georgiab.ttf");
    public static IFont Body => field ??= Load("seguisb.ttf", "segoeui.ttf");

    static IFont Load(params string[] names)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var file in names.Select(name => Path.Combine(folder, name)).Where(File.Exists))
        {
            try { return Font.Open(file); }
            catch (Exception) { /* fonte não suportada: usa a embutida */ }
        }
        return Font.Default;
    }

    public static Vec4 Color(int hex, float alpha = 1) => new(
        (hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, alpha);

    public static void Box(float left, float bottom, float w, float h, int top, int low, float radius,
        float alpha = 1, int border = 0, float line = 0)
        => BoxShader(Quad(left - 1, bottom - 1, w + 2, h + 2), top, low, border, alpha, radius, line);

    public static void Glow(float left, float bottom, float w, float h, int tint, float radius, float soft, float alpha)
        => GlowShader(Quad(left - soft, bottom - soft, w + 2 * soft, h + 2 * soft), tint, alpha, radius, soft);

    public static void Scales(float left, float bottom, float w, float h, int tint, float radius, float cell, float alpha)
        => ScaleShader(Quad(left, bottom, w, h), tint, alpha, radius, cell);

    public static void Swirl(float centerX, float centerY, float radius, float time, float alpha = 1)
        => SwirlShader(Quad(centerX - radius, centerY - radius, 2 * radius, 2 * radius), alpha, time);

    public static void Eye(float centerX, float centerY, float radius, int tint, float open = 1, float alpha = 1)
        => EyeShader(Quad(centerX - radius, centerY - radius, 2 * radius, 2 * radius), tint, alpha, open);

    public static void Ring(float centerX, float centerY, float radius, int tint, float at, float thickness, float alpha)
        => RingShader(Quad(centerX - radius, centerY - radius, 2 * radius, 2 * radius), tint, alpha, at, thickness);

    public static void Backdrop(float w, float h, float time)
        => BackdropShader(Quad(0, 0, w, h), time);

    /// <summary>Escreve com a linha de base em y.</summary>
    public static void Text(string value, IFont font, float size, int tint, float left, float baseline,
        Align align = Align.Left, float alpha = 1)
    {
        if (value.Length == 0)
            return;

        if (align != Align.Left)
        {
            var width = font.MeasureWidth(value, size);
            left -= align == Align.Center ? width / 2 : width;
        }
        TextCanvas(new(value, font, size, Color(tint, alpha), left, baseline));
    }
}
