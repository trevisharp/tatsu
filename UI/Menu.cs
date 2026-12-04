using Tatsu.AI;
using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>Tela inicial: escolha do clã e das variantes.</summary>
public interface Menu : View
{
    [Private] float Time { get; set; }
    [Private, Untracked] Clan Clan { get; set; }
    [Private, Untracked] PlayRule Play { get; set; }
    [Private, Untracked] LeadRule Lead { get; set; }
    [Private, Untracked] OptionCard[] Options { get; set; }
    [Private, Untracked] PushButton Start { get; set; }
    [Private, Untracked] PushButton Ai { get; set; }
    [Private, Untracked] PushButton Rivals { get; set; }
    [Private, Untracked] AiModel? Rival { get; set; }

    void Design()
    {
        Options =
        [
            OptionCard("Clã Dourado", "Vence as vasas com cartas douradas", tint: Palette.Gold),
            OptionCard("Clã Vermelho", "Vence as vasas com cartas vermelhas", tint: Palette.Red),
            OptionCard("Seu clã ou pedir", "Joga o seu clã ou pede a outro jogador"),
            OptionCard("Sua mão", "Qualquer carta da mão, até a do clã rival"),
            OptionCard("Sentido horário", "Cada vasa é iniciada pelo próximo jogador"),
            OptionCard("Quem venceu", "Inicia quem venceu a vasa ou jogou a fusão"),
        ];
        Start = PushButton("Jogar", w: 240, h: 58, fontSize: 22, primary: true);

        Ai = PushButton("Modo IA", w: 150, h: 44, fontSize: 16);
        Rivals = PushButton("", w: 290, h: 44, fontSize: 13, tint: Palette.Muted);
        Ai.Clicked = () => App.Push<Lab>();
        // Passa pelos modelos salvos no Modo IA.
        Rivals.Clicked = () =>
        {
            AiModel[] models = [.. ModelStore.Shared.Models];
            Rival = models[(Array.IndexOf(models, Rival ?? AiModel.Random) + 1) % models.Length];
        };

        Options[0].Clicked = () => Clan = Clan.Gold;
        Options[1].Clicked = () => Clan = Clan.Red;
        Options[2].Clicked = () => Play = PlayRule.OwnClanOrAsk;
        Options[3].Clicked = () => Play = PlayRule.OwnHand;
        Options[4].Clicked = () => Lead = LeadRule.Clockwise;
        Options[5].Clicked = () => Lead = LeadRule.Winner;
        Start.Clicked = () => App.Push<Table>(table =>
        {
            table.Clan = Clan;
            table.Rules = new(Play, Lead);
            table.Rival = Rival;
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
            Brush.Text("duplas · vasas · fusões", Brush.Body, 17, Palette.Muted, middle, h - 302, Align.Center);

            string[] labels = ["SEU CLÃ", "A · O QUE SE JOGA", "B · QUEM INICIA A VASA"];
            for (int row = 0; row < 3; row++)
                Brush.Text(labels[row], Brush.Body, 13, Palette.Gold, middle - 345, Top(h) - row * 118 + 94);
        });
        Show(() => { Show(Options); Show(Start); Show(Ai); Show(Rivals); });
    }

    private static float Top(float h) => h - 450;

    void Load() => Arrange();

    void Tick(float dt)
    {
        Time += dt;
        Arrange();
    }

    private void Arrange()
    {
        float w = Window.Width, h = Window.Height;
        for (int i = 0; i < Options.Length; i++)
        {
            Options[i].LocalX = MathF.Round(w / 2) - 345 + i % 2 * 360;
            Options[i].LocalY = Top(h) - i / 2 * 118;
        }
        // Um modelo escolhido pode ter sido apagado no Modo IA.
        if (Rival is { } rival && !ModelStore.Shared.Models.Contains(rival))
            Rival = null;
        Rivals.Label = $"Bots: {(Rival ?? AiModel.Random).Label}";
        Ai.LocalX = MathF.Round(w / 2) - 365;
        Start.LocalX = MathF.Round(w / 2) - 195;
        Rivals.LocalX = MathF.Round(w / 2) + 65;
        Start.LocalY = MathF.Max(18, Top(h) - 2 * 118 - 88);
        Ai.LocalY = Rivals.LocalY = Start.LocalY + 7;

        Options[0].Selected = Clan == Clan.Gold;
        Options[1].Selected = Clan == Clan.Red;
        Options[2].Selected = Play == PlayRule.OwnClanOrAsk;
        Options[3].Selected = Play == PlayRule.OwnHand;
        Options[4].Selected = Lead == LeadRule.Clockwise;
        Options[5].Selected = Lead == LeadRule.Winner;
    }
}
