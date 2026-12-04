using Tatsu.AI;
using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>A mesa: o jogador embaixo, o parceiro à frente e os rivais aos lados.</summary>
public interface Table : View
{
    [Untracked] Clan Clan { get; set; }
    [Untracked] AiModel? Rival { get; set; }
    [Untracked] Rules Rules { get; set; }
    [Private] float Time { get; set; }
    [Private, Untracked] Match? Match { get; set; }
    [Private, Untracked] CardView[] Cards { get; set; }
    [Private, Untracked] SeatTag[] Tags { get; set; }
    [Private, Untracked] PushButton[] Asks { get; set; }
    [Private, Untracked] ScorePanel[] Scores { get; set; }
    [Private, Untracked] Effects Effects { get; set; }
    [Private, Untracked] ResultBoard Board { get; set; }
    [Private, Untracked] PushButton Again { get; set; }
    [Private, Untracked] PushButton Exit { get; set; }
    [Private, Untracked] PushButton Quit { get; set; }

    void Design()
    {
        Cards = [.. Deck.Create().Select(card => CardView(card))];
        Tags = [.. Enumerable.Range(0, Seats.Count).Select(_ => SeatTag())];
        Asks = [.. Enumerable.Range(0, Seats.Count).Select(_ => PushButton("Pedir carta", w: 120, h: 34, fontSize: 14, primary: true))];
        Scores = [ScorePanel(title: "SUA DUPLA"), ScorePanel(title: "RIVAIS")];
        Effects = Effects();
        Board = ResultBoard();
        Again = PushButton("Jogar de novo", w: 220, primary: true);
        Exit = PushButton("Menu", w: 160);
        Quit = PushButton("Menu", w: 90, h: 34, fontSize: 14, tint: Palette.Muted);

        for (int i = 0; i < Asks.Length; i++)
        {
            var seat = i;
            Asks[i].Clicked = () => Match?.Ask(seat);
        }
        Again.Clicked = Begin;
        Exit.Clicked = Leave;
        Quit.Clicked = Leave;

        Show(() =>
        {
            float w = Window.Width, h = Window.Height, x = w / 2, y = h / 2 + 22;
            Brush.Backdrop(w, h, Time);
            Brush.Ring(x, y, 300, Palette.Line, 0.9f, 0.012f, 0.55f);
            Brush.Ring(x, y, 286, Palette.Line, 0.9f, 0.006f, 0.4f);
            Brush.Eye(x, y, 60, 0x2A3B55, 1, 0.25f);
            if (Match is not { } match)
                return;

            if (match.SwirlPower > 0.01f)
            {
                Brush.Swirl(x - 288, y + 10, 78, Time * 1.4f, 0.32f * match.SwirlPower);
                Brush.Text("em disputa", Brush.Body, 13, 0xFF9D5C, x - 288, y + 102, Align.Center, match.SwirlPower);
            }
            Brush.Text($"Bots: {(Rival ?? AiModel.Random).Label}", Brush.Body, 12, Palette.Muted, w - 24, 82, Align.Right, 0.7f);
            Brush.Text($"Vasa {match.TrickNumber} de {GameState.TrickCount}",
                Brush.Body, 14, Palette.Muted, w - 24, 62, Align.Right);
            Brush.Text(Rules.Play == PlayRule.OwnClanOrAsk ? "A: seu clã ou pedir" : "A: sua mão",
                Brush.Body, 12, Palette.Muted, w - 24, 42, Align.Right, 0.7f);
            Brush.Text(Rules.Lead == LeadRule.Clockwise ? "B: sentido horário" : "B: quem venceu inicia",
                Brush.Body, 12, Palette.Muted, w - 24, 24, Align.Right, 0.7f);
        });
        Show(() =>
        {
            Show(Scores);
            Show(Tags);
            Show(Quit);
        });
        Show(() =>
        {
            if (Match is { } match)
                Show(match.Visible);
        });
        Show(() =>
        {
            // Sempre montados, na mesma ordem: o Pamella identifica filhos pelo tipo e índice,
            // e um novo filho no lugar de outro herdaria seu estado. Place() esconde os inativos.
            Show(Asks);
            Show(Effects);
            Show(Board);
            Show(Again);
            Show(Exit);
        });
    }

    void Unload() => Match?.Cancel();

    void Load()
    {
        Begin();
        Focus(this);
    }

    private void Leave()
    {
        Window.Cursor = Cursor.Arrow;
        App.Pop();
    }

    private void Begin()
    {
        Window.Cursor = Cursor.Arrow;
        Match?.Cancel();
        var random = new Random();
        var state = new GameState(Rules, random, Clan);
        Match = new Match(state, Cards, Rival ?? AiModel.Random, random);
        Effects.Match = Match;
        Board.State = null;
        Place();
        Invalidate();
    }

    void Tick(float dt)
    {
        if (Match is not { } match)
            return;

        match.Update(dt);
        Place();
        Time += dt; // invalida a mesa: fundo animado e lista de cartas
    }

    const float Away = -5000;

    private void Place()
    {
        if (Match is not { } match)
            return;

        float w = Window.Width, h = Window.Height;
        var mine = match.State.ClanOf(Match.Human);
        for (int i = 0; i < 2 && !match.Revealing; i++)
        {
            var clan = i == 0 ? mine : 1 - mine;
            var captured = match.State.Captured(clan);
            var panel = Scores[i];
            panel.LocalX = i == 0 ? 20 : w - ScorePanel.W - 20;
            panel.LocalY = h - ScorePanel.H - 20;
            panel.Clan = clan;
            panel.Simple = match.State.ScoreOf(clan).Simple;
            panel.Cards = captured.Count;
            panel.Gems = captured.Where(c => c.Clan == clan && c.Multiplier > 0).Sum(c => 1 << c.Multiplier - 1);
        }

        (float X, float Y)[] spots = [(w / 2, 186), (94, h / 2 - 160), (w / 2, h - 118), (w - 94, h / 2 - 160)];
        for (int seat = 0; seat < Seats.Count; seat++)
        {
            var tag = Tags[seat];
            tag.LocalX = MathF.Round(spots[seat].X - SeatTag.W / 2);
            tag.LocalY = MathF.Round(spots[seat].Y - SeatTag.H / 2);
            tag.Clan = match.State.ClanOf(seat);
            tag.Name = Match.NameOf(seat);
            tag.Active = match.ActiveSeat == seat;
            Asks[seat].Tint = Palette.Tone(mine);
            Asks[seat].LocalX = !match.CanAsk(seat) ? Away : seat == 2 ? tag.LocalX + SeatTag.W + 14 : MathF.Round(spots[seat].X - 60);
            Asks[seat].LocalY = seat == 2 ? tag.LocalY - 1 : tag.LocalY - 46;
        }

        Quit.LocalX = 20;
        Quit.LocalY = 20;
        Board.Mine = mine;
        if (match.Finished)
            Board.State = match.State;
        Again.LocalX = match.Finished ? w / 2 - 200 : Away;
        Exit.LocalX = match.Finished ? w / 2 + 40 : Away;
        Again.LocalY = Exit.LocalY = MathF.Round(h / 2 - 172);
    }

    void Behaviour()
    {
        OnKeyDown += (key, _) =>
        {
            if (key == Input.Escape)
                Leave();
        };
    }
}
