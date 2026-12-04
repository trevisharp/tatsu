using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>Placar de um clã: pontos simples, multiplicadores e total.</summary>
public interface ScorePanel : View
{
    public const float W = 250, H = 128;

    Clan Clan { get; set; }
    string Title { get; set; }
    int Simple { get; set; }
    int Cards { get; set; }
    int Gems { get; set; }
    [Private] float Shown { get; set; }
    [Private] float Flash { get; set; }
    [Private, Untracked] int Last { get; set; }

    int Multiplier => (Gems & 1) + (Gems & 2) + (Gems & 4) / 4 * 3;

    void Design() => Show(() =>
    {
        var tone = Palette.Tone(Clan);
        Brush.Glow(0, 0, W, H, tone, 16, 22, 0.12f + 0.7f * Flash);
        Brush.Box(0, 0, W, H, Palette.PanelTop, Palette.Panel, 16, 0.94f, Palette.Dark(Clan), 1.6f);
        Brush.Text(Title ?? "", Brush.Body, 14, tone, 18, H - 27);
        Brush.Text(Cards == 1 ? "1 carta" : $"{Cards} cartas", Brush.Body, 12, Palette.Muted, W - 18, H - 27, Align.Right);

        Brush.Text(MathF.Round(Shown).ToString(), Brush.Title, 46, Palette.Ivory, W - 18, 30, Align.Right);
        Brush.Text("total", Brush.Body, 11, Palette.Muted, W - 18, 13, Align.Right);
        Brush.Text($"{Simple} × {Multiplier}", Brush.Title, 22, Palette.Ivory, 18, 64);

        for (int i = 0; i < 3; i++)
        {
            var on = (Gems >> i & 1) == 1;
            var left = 18 + i * 42;
            if (on)
                Brush.Glow(left, 16, 34, 34, tone, 17, 10, 0.6f);
            Brush.Box(left, 16, 34, 34, on ? tone : Palette.Ink, on ? Palette.Dark(Clan) : Palette.Ink, 17, 1,
                on ? Palette.Ivory : Palette.Line, 1.4f);
            Brush.Text($"×{i + 1}", Brush.Body, 14, on ? Palette.Ivory : Palette.Line, left + 17, 28, Align.Center);
        }
    });

    void Tick(float dt)
    {
        if (Cards != Last)
        {
            Last = Cards;
            Flash = 1;
        }
        Flash = Motion.Approach(Flash, 0, dt, 2.5f);
        Shown = Motion.Approach(Shown, Simple * Multiplier, dt, 5, 0.3f);
    }
}

/// <summary>A etiqueta de um jogador, acesa na sua vez.</summary>
public interface SeatTag : View
{
    public const float W = 150, H = 32;

    Clan Clan { get; set; }
    string Name { get; set; }
    bool Active { get; set; }
    [Private] float Heat { get; set; }
    [Private] float Beat { get; set; }

    void Design() => Show(() =>
    {
        var tone = Palette.Tone(Clan);
        var beat = 0.75f + 0.25f * MathF.Sin(Beat);
        Brush.Glow(0, 0, W, H, tone, H / 2, 20, 0.8f * Heat * beat);
        Brush.Box(0, 0, W, H, Palette.PanelTop, Palette.Panel, H / 2, 0.95f, tone, 1 + Heat);
        Brush.Eye(20, H / 2, 11, tone, 0.4f + 0.6f * Heat);
        Brush.Text(Name ?? "", Brush.Body, 14, Active ? Palette.Ivory : Palette.Muted, W / 2 + 8, 11, Align.Center);
    });

    void Tick(float dt)
    {
        Heat = Motion.Approach(Heat, Active ? 1 : 0, dt, 9);
        if (Heat > 0)
            Beat = (Beat + dt * 5) % MathF.Tau;
    }
}

/// <summary>Ondas, avisos e a frase do turno, sempre acima das cartas.</summary>
public interface Effects : View
{
    [Untracked] Match? Match { get; set; }
    [Private] float Time { get; set; }

    Area Area => default;

    void Design() => Show(() =>
    {
        _ = Time;
        if (Match is not { } match)
            return;

        float w = Window.Width, h = Window.Height;
        foreach (var pulse in match.Pulses)
        {
            var p = pulse.Age / 1.2f;
            Brush.Ring(pulse.X, pulse.Y, pulse.Size, pulse.Tint, 0.15f + 0.75f * MathF.Sqrt(p), 0.1f, 1 - p);
        }

        if (match.ToastTime > 0)
        {
            var alpha = MathF.Min(1, match.ToastTime * 4);
            var width = Brush.Title.MeasureWidth(match.Toast, 23) + 70;
            var y = MathF.Min(h / 2 + 186, h - 196); // entre as cartas jogadas e o parceiro
            Brush.Glow(w / 2 - width / 2, y, width, 46, match.ToastTint, 23, 26, 0.45f * alpha);
            Brush.Box(w / 2 - width / 2, y, width, 46, Palette.PanelTop, Palette.Ink, 23, 0.93f * alpha, match.ToastTint, 1.5f);
            Brush.Text(match.Toast, Brush.Title, 23, match.ToastTint, w / 2, y + 15, Align.Center, alpha);
        }

        var prompt = match.Prompt;
        if (prompt.Length > 0)
        {
            var mine = match.Choosing;
            Brush.Text(prompt, Brush.Body, 16, mine ? Palette.Gold : Palette.Muted, w / 2, 214, Align.Center);
        }
    });

    void Tick(float dt) => Time += dt;
}

/// <summary>Resultado final, sobre a mesa escurecida.</summary>
public interface ResultBoard : View
{
    [Untracked] GameState? State { get; set; }
    [Untracked] Clan Mine { get; set; }
    [Private] float Heat { get; set; }
    [Private] float Time { get; set; }

    // Cobre a mesa para bloquear os cliques nas cartas.
    Area Area => State is null ? default : new(0, 0, Window.Width, Window.Height);

    void Design() => Show(() =>
    {
        if (State is not { } state)
            return;

        float w = Window.Width, h = Window.Height, x = w / 2, y = h / 2 + (1 - Heat) * 40;
        var winner = state.Winner;
        var tone = winner is Clan clan ? Palette.Tone(clan) : Palette.Ivory;
        Brush.Box(-2, -2, w + 4, h + 4, Palette.Ink, Palette.Ink, 0, 0.8f * Heat);
        Brush.Glow(x - 310, y - 190, 620, 400, tone, 26, 60, 0.4f * Heat);
        Brush.Box(x - 310, y - 190, 620, 400, Palette.PanelTop, Palette.Panel, 26, Heat, tone, 2);
        Brush.Eye(x, y + 150, 62, tone, Heat * (0.9f + 0.1f * MathF.Sin(Time * 2)), Heat);

        var title = winner is null ? "Empate" : winner == Mine ? "Vitória!" : "Derrota";
        Brush.Text(title, Brush.Title, 52, tone, x, y + 58, Align.Center, Heat);
        Brush.Text(winner is Clan w2 ? $"Clã {Palette.Name(w2)} venceu" : "Nenhum clã prevaleceu",
            Brush.Body, 16, Palette.Muted, x, y + 28, Align.Center, Heat);

        for (int i = 0; i < 2; i++)
        {
            var side = i == 0 ? Mine : 1 - Mine;
            var score = state.ScoreOf(side);
            var left = x - 280 + i * 290;
            Brush.Box(left, y - 88, 270, 96, Palette.Ink, Palette.Ink, 14, 0.7f * Heat, Palette.Dark(side), 1.5f);
            Brush.Text(i == 0 ? "Sua dupla" : "Rivais", Brush.Body, 13, Palette.Tone(side), left + 18, y - 18, Align.Left, Heat);
            Brush.Text($"{score.Simple} × {score.Multiplier}", Brush.Title, 24, Palette.Ivory, left + 18, y - 66, Align.Left, Heat);
            Brush.Text(score.Total.ToString(), Brush.Title, 46, Palette.Tone(side), left + 252, y - 66, Align.Right, Heat);
        }
        if (state.Lost.Count > 0)
            Brush.Text($"{state.Lost.Count} cartas perdidas em fusões", Brush.Body, 12, Palette.Muted, x, y - 110, Align.Center, Heat);
    });

    void Tick(float dt)
    {
        if (State is null)
        {
            Heat = 0;
            return;
        }
        Heat = Motion.Approach(Heat, 1, dt, 5);
        Time += dt;
    }
}
