using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>
/// Uma carta. Flip vai de 0 (verso) a 1 (frente) e W define a escala.
/// </summary>
public interface CardView : View
{
    public const float Big = 96, Small = 50, Ratio = 1.44f;

    [Required] GameCard Card { get; set; }
    [Default(50f)] float W { get; set; }
    float Flip { get; set; }
    float Dim { get; set; }
    float Glow { get; set; }
    [Private, Untracked] bool Hover { get; set; }
    [Private, Untracked] Action? Clicked { get; set; }

    float H => W * Ratio;

    // A folga embaixo evita que a carta erguida perca o mouse.
    Area Area => new(0, -18, W, H + 18);

    void Design() => Show(() =>
    {
        var main = Palette.Tone(Card.Clan);
        var (w, h) = (W, H);
        var squeeze = MathF.Max(0.04f, MathF.Abs(MathF.Cos(MathF.PI * Flip)));
        var cw = w * squeeze;
        var left = (w - cw) / 2;
        var radius = MathF.Min(w * 0.11f, cw / 2);

        Brush.Glow(left + 2, -3, cw - 4, h - 4, 0, radius, 10, 0.5f);
        if (Glow > 0.01f)
            Brush.Glow(left, 0, cw, h, main, radius, 22, 0.85f * Glow);

        if (Flip < 0.5f)
            Back(left, cw, w, h, radius);
        else Face(left, cw, w, h, radius, squeeze);

        if (Dim > 0.01f)
            Brush.Box(left, 0, cw, h, Palette.Ink, Palette.Ink, radius, 0.62f * Dim);
    });

    private void Back(float left, float cw, float w, float h, float radius)
    {
        var clan = Card.Clan;
        Brush.Box(left, 0, cw, h, Palette.Dark(clan), Palette.Deep(clan), radius, 1, Palette.Tone(clan), w * 0.03f);
        if (cw < w * 0.35f)
            return;
        var pad = w * 0.08f;
        Brush.Scales(left + pad, pad, cw - 2 * pad, h - 2 * pad, Palette.Tone(clan), radius * 0.5f, w * 0.24f, 0.6f);
        Brush.Glow(w / 2 - w * 0.2f, h / 2 - w * 0.14f, w * 0.4f, w * 0.28f, Palette.Deep(clan), w * 0.14f, w * 0.14f, 1f);
        Brush.Eye(w / 2, h / 2, w * 0.3f, Palette.Tone(clan));
    }

    private void Face(float left, float cw, float w, float h, float radius, float squeeze)
    {
        var clan = Card.Clan;
        var gold = clan == Clan.Gold;
        var ink = gold ? Palette.GoldDeep : Palette.Ivory;
        Brush.Box(left, 0, cw, h, gold ? 0xFFE7A6 : 0xD93A45, gold ? 0xDFA233 : 0x7E1424, radius, 1,
            gold ? 0xFFF6D8 : 0xFF9A8F, w * 0.025f);
        Brush.Scales(left + 4, 4, MathF.Max(1, cw - 8), h - 8, gold ? 0xFFFFFF : 0xFF8A80, radius * 0.6f, w * 0.3f, 0.22f);
        if (squeeze < 0.95f)
            return;

        var big = w > 75;
        void Number(string value, float size, float y, float alpha = 1)
            => Brush.Text(value, Brush.Title, big ? size : MathF.Round(size * Small / Big), ink, w / 2, y, Align.Center, alpha);

        if (Card.IsFusion)
        {
            Brush.Swirl(w / 2, h * 0.56f, w * 0.34f, 0.6f);
            Number("FUSÃO", 17, h * 0.11f);
        }
        else if (Card.Multiplier > 0)
        {
            Brush.Glow(w / 2 - 4, h * 0.56f - 4, 8, 8, 0xFFFFFF, 4, w * 0.45f, 0.55f);
            Number($"×{Card.Multiplier}", 50, h * 0.48f);
            Brush.Text("força 0", Brush.Body, big ? 14 : 7, ink, w / 2, h * 0.11f, Align.Center);
        }
        else
        {
            Number(Card.Strength.ToString(), 64, h * 0.42f);
            var pill = w * 0.78f;
            Brush.Box((w - pill) / 2, h * 0.07f, pill, h * 0.18f, Palette.Deep(clan), Palette.Deep(clan), h * 0.09f,
                Card.Points > 1 ? 0.95f : 0.45f);
            Brush.Text(Card.Points == 1 ? "1 ponto" : $"{Card.Points} pontos", Brush.Body, big ? 14 : 7,
                Card.Points > 1 ? Palette.Gold : Palette.Ivory, w / 2, h * 0.125f, Align.Center);
        }
    }

    void Behaviour()
    {
        OnMouseEnter += () => Hover = true;
        OnMouseLeave += () => Hover = false;
        OnMouseDown += button =>
        {
            if (button == MouseButton.Left)
                Clicked?.Invoke();
        };
    }
}
