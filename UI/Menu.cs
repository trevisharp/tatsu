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
        Start = PushButton("Jogar", w: 260, h: 58, fontSize: 22, primary: true);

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
        Show(() => { Show(Options); Show(Start); });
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
        Start.LocalX = MathF.Round(w / 2) - 130;
        Start.LocalY = MathF.Max(18, Top(h) - 2 * 118 - 88);

        Options[0].Selected = Clan == Clan.Gold;
        Options[1].Selected = Clan == Clan.Red;
        Options[2].Selected = Play == PlayRule.OwnClanOrAsk;
        Options[3].Selected = Play == PlayRule.OwnHand;
        Options[4].Selected = Lead == LeadRule.Clockwise;
        Options[5].Selected = Lead == LeadRule.Winner;
    }
}
