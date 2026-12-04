using Tatsu.Game;

namespace Tatsu.Players;

/// <summary>
/// Joga partidas só com bots nas 4 variantes, conferindo as invariantes do motor.
/// </summary>
public static class Simulation
{
    public static void Run(int games)
    {
        CheckTricks();
        AI.SearchChecks.Run();
        foreach (var play in Enum.GetValues<PlayRule>())
            foreach (var lead in Enum.GetValues<LeadRule>())
            {
                int gold = 0, red = 0, draws = 0, lost = 0;
                long points = 0;
                for (int seed = 0; seed < games; seed++)
                {
                    var state = Play(new Rules(play, lead), seed);
                    points += state.ScoreOf(Clan.Gold).Total + state.ScoreOf(Clan.Red).Total;
                    lost += state.Lost.Count;
                    _ = state.Winner switch { Clan.Gold => gold++, Clan.Red => red++, _ => draws++ };
                }
                Console.WriteLine($"{play,-13}{lead,-10} ouro {gold,6}  vermelho {red,6}  empates {draws,5}  "
                    + $"pontos/dupla {points / (2.0 * games),6:0.0}  perdidas/jogo {(double)lost / games:0.00}");
            }
    }

    static GameState Play(Rules rules, int seed)
    {
        var random = new Random(seed);
        var state = new GameState(rules, random);
        IBot bot = new RandomBot(random);
        while (!state.IsOver)
        {
            var (trick, leader) = (state.Trick, state.Leader);
            var view = state.ViewFor(state.Actor);
            var move = bot.Choose(view, state.LegalMoves());
            if (rules.Play == PlayRule.OwnClanOrAsk && move is PlayCard played)
                Check(played.Card.Clan == state.ClanOf(state.Turn), "carta de outro clã");
            var result = state.Apply(move);
            Check((result is not null) == (state.Trick > trick), "vasa sem resultado");
            if (result is not null && rules.Lead == LeadRule.Clockwise)
                Check(state.Leader == Seats.Next(leader), "rotação do início");
            if (result is not null && rules.Lead == LeadRule.Winner)
                Check(state.Leader == result.Decisive.Owner, "início de quem venceu");

            var total = Enumerable.Range(0, 4).Sum(s => state.Hand(s).Count) + state.Table.Count
                + state.Pot.Count + state.Lost.Count
                + state.Captured(Clan.Gold).Count + state.Captured(Clan.Red).Count;
            Check(total == Deck.Size, "cartas sumiram");
        }
        Check(state.Pot.Count == 0 && Enumerable.Range(0, 4).All(s => state.Hand(s).Count == 0), "sobras no fim");
        return state;
    }

    /// <summary>Reconfere cada vasa de várias partidas com uma leitura independente das regras.</summary>
    static void CheckTricks()
    {
        var all = Deck.Create();
        Check(all.Count == Deck.Size && all.Sum(c => c.Points) == 60, "baralho");
        Check(Score.Of(Clan.Gold, all) == new Score(60, 6), "multiplicador só da própria cor");
        Check(Score.Of(Clan.Gold, [.. all.Where(c => c.Clan == Clan.Red)]).Total == 0, "sem multiplicador, sem pontos");

        for (int seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            var state = new GameState(new(PlayRule.OwnHand, LeadRule.Winner), random);
            var pot = 0;
            while (!state.IsOver)
            {
                var moves = state.LegalMoves();
                if (state.Apply(moves[random.Next(moves.Count)]) is not { } result)
                    continue;

                Check(result.Cards.Count == pot + 4, "acúmulo");
                var fusion = result.Plays.Any(p => p.Card.IsFusion);
                Check(fusion == result.Winner is null, "fusão anula");
                Check(result.Lost == (fusion && state.IsOver), "perda na última");
                pot = fusion ? pot + 4 : 0;
                if (fusion)
                    continue;

                var best = result.Plays[0];
                foreach (var play in result.Plays)
                    if (play.Card.Strength > best.Card.Strength)
                        best = play;
                Check(result.Decisive == best && result.Winner == best.Card.Clan, "vencedor da vasa");
            }
        }
    }

    static void Check(bool condition, string rule)
    {
        if (!condition)
            throw new InvalidOperationException($"Invariante violada: {rule}.");
    }
}
