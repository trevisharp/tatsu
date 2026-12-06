using Tatsu.AI;
using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>Recursos escondidos atrás de flags da linha de comando.</summary>
public static class Features
{
    /// <summary>--variantes: as 4 variantes, a escolha do clã e o Modo IA na tela.</summary>
    public static bool AllVariants { get; set; }

    /// <summary>A variante em foco: "sua mão", e inicia quem venceu a vasa ou jogou a fusão.</summary>
    public static readonly Rules Focus = new(PlayRule.OwnHand, LeadRule.Winner);
}

/// <summary>
/// Tela inicial: escolha dos bots de cada assento e "Iniciar partida". Os bots são os modelos salvos,
/// ordenados pelo ELO na variante. Com --variantes, também a variante, o clã e o Modo IA.
/// </summary>
public interface Menu : View
{
    const float RowWidth = 560, RowHeight = 46, RowGap = 56;
    static readonly string[] seats = ["", "Ryu · rival", "Mizu · parceiro", "Kaen · rival"];

    [Private] float Time { get; set; }
    [Private, Untracked] Clan Clan { get; set; }
    [Private, Untracked] int VariantIndex { get; set; }
    [Private, Untracked] PushButton VariantButton { get; set; }
    [Private, Untracked] PushButton ClanButton { get; set; }
    [Private, Untracked] PushButton[] BotButtons { get; set; }
    [Private, Untracked] AiModel?[] Bots { get; set; }
    [Private, Untracked] PushButton Start { get; set; }
    [Private, Untracked] PushButton Ai { get; set; }

    Rules Rules => Features.AllVariants ? Variant.All[VariantIndex + 1].Rules! : Features.Focus;

    void Design()
    {
        VariantIndex = Variant.All.Skip(1).ToList().FindIndex(v => v.Rules == Features.Focus);
        Bots = new AiModel?[Seats.Count];
        VariantButton = PushButton("", w: RowWidth, h: RowHeight, fontSize: 15, tint: Palette.Muted);
        ClanButton = PushButton("", w: RowWidth, h: RowHeight, fontSize: 15, tint: Palette.Muted);
        BotButtons = [.. Enumerable.Range(0, Seats.Count - 1).Select(_ => PushButton("", w: RowWidth, h: RowHeight, fontSize: 14))];
        Start = PushButton("Iniciar partida", w: 300, h: 58, fontSize: 21, primary: true);
        Ai = PushButton("Modo IA", w: 150, h: 46, fontSize: 16);

        VariantButton.Clicked = () => VariantIndex = (VariantIndex + 1) % (Variant.All.Count - 1);
        ClanButton.Clicked = () => Clan = 1 - Clan;
        for (int i = 0; i < BotButtons.Length; i++)
        {
            var seat = i + 1;
            // Passa pelos modelos salvos, do maior ELO ao menor.
            BotButtons[i].Clicked = () =>
            {
                var models = Ranked();
                Bots[seat] = models[(Array.IndexOf(models, Bots[seat] ?? models[0]) + 1) % models.Length];
            };
        }
        Ai.Clicked = () => App.Push<Lab>();
        Start.Clicked = () => App.Push<Table>(table =>
        {
            var models = Ranked();
            table.Clan = Clan;
            table.Rules = Rules;
            table.Bots = [.. Bots.Select(bot => bot ?? models[0])];
        });

        Show(() =>
        {
            float w = Window.Width, h = Window.Height;
            var middle = w / 2;
            Brush.Backdrop(w, h, Time);
            Brush.Glow(middle - 20, h - 135, 40, 30, Palette.RedDark, 15, 220, 0.7f);
            // O olho pisca de vez em quando.
            var blink = Time % 5f;
            var open = blink < 0.3f ? MathF.Abs(blink - 0.15f) / 0.15f : 1;
            Brush.Eye(middle, h - 120, 95, Palette.Gold, MathF.Max(0.02f, open));
            Brush.Text("TATSU", Brush.Title, 76, Palette.Ivory, middle, h - 270, Align.Center);
            var rules = Rules;
            var subtitle = (rules.Play == PlayRule.OwnHand ? "sua mão" : "seu clã ou pedir")
                + (rules.Lead == LeadRule.Winner ? " · inicia quem venceu ou jogou a fusão" : " · sentido horário");
            Brush.Text(subtitle, Brush.Body, 17, Palette.Muted, middle, h - 302, Align.Center);
            Brush.Text("BOTS", Brush.Body, 13, Palette.Gold, middle - RowWidth / 2, BotButtons[0].LocalY + RowHeight + 10);
        });
        Show(() => { Show(VariantButton); Show(ClanButton); Show(BotButtons); Show(Start); Show(Ai); });
    }

    /// <summary>Os modelos salvos, do maior ELO ao menor na variante escolhida.</summary>
    private AiModel[] Ranked()
    {
        var store = ModelStore.Shared;
        var ratings = store.RatingsOf(Variant.All[VariantIndex + 1].Key);
        AiModel[] models = [.. store.Models.OrderByDescending(m => ratings.TryGetValue(m.Key, out var r) && r.Games > 0 ? r.Elo : double.MinValue)];
        return models.Length > 0 ? models : [AiModel.Random];
    }

    void Load() => Arrange();

    void Tick(float dt)
    {
        Time += dt;
        Arrange();
    }

    private void Arrange()
    {
        float w = Window.Width, h = Window.Height;
        var left = MathF.Round((w - RowWidth) / 2);
        var y = h - 360 - RowHeight;
        // Todos os filhos ficam montados; o que não aparece sai da tela.
        foreach (var extra in new[] { VariantButton, ClanButton })
        {
            extra.LocalX = Features.AllVariants ? left : -5000;
            extra.LocalY = y;
            if (Features.AllVariants)
                y -= RowGap;
        }
        if (Features.AllVariants)
            y -= 18;

        var models = Ranked();
        var ratings = ModelStore.Shared.RatingsOf(Variant.All[VariantIndex + 1].Key);
        for (int i = 0; i < BotButtons.Length; i++)
        {
            var seat = i + 1;
            // Um modelo escolhido pode ter sido apagado no Modo IA.
            if (Bots[seat] is { } chosen && !models.Contains(chosen))
                Bots[seat] = null;
            var model = Bots[seat] ?? models[0];
            var elo = ratings.TryGetValue(model.Key, out var r) && r.Games > 0 ? $" · ELO {r.Elo:0}" : "";
            BotButtons[i].Label = $"{seats[seat]}:  {ModelStore.Shared.Display(model)}{elo}";
            BotButtons[i].LocalX = left;
            BotButtons[i].LocalY = y;
            y -= RowGap;
        }

        var variant = Variant.All[VariantIndex + 1];
        VariantButton.Label = $"Variante: {variant.Label}";
        ClanButton.Label = $"Seu clã: {(Clan == Clan.Gold ? "Dourado" : "Vermelho")}";
        Start.LocalY = Ai.LocalY = MathF.Max(14, y - 20);
        Start.LocalX = Features.AllVariants ? left + RowWidth - 300 : MathF.Round((w - 300) / 2);
        Ai.LocalX = Features.AllVariants ? left : -5000;
        Ai.LocalY += 6;
    }
}
