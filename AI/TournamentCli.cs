namespace Tatsu.AI;

/// <summary>Torneio sem janela, em memória: --tournament jogos profundidade mundos [variante 0-4].</summary>
public static class TournamentCli
{
    public static void Run(int games, int depth, int worlds, int variant)
    {
        var store = new ModelStore(null);
        AiModel[] models =
        [
            AiModel.Random,
            .. from kind in new[] { EvaluatorKind.Score, EvaluatorKind.Potential, EvaluatorKind.Strategist }
               from d in new[] { 1, depth }.Distinct()
               select new AiModel(kind, d, worlds)
        ];
        foreach (var model in models)
            store.Add(model);

        var mode = Variant.All[variant];
        var tournament = new Tournament(store, models, mode, games);
        tournament.Completion.Wait();
        Console.WriteLine($"{mode.Label}: {tournament.Finished} partidas {tournament.Error}");
        var ratings = store.RatingsOf(mode.Key);
        foreach (var model in models.OrderByDescending(m => ratings[m.Key].Elo))
        {
            var r = ratings[model.Key];
            var (ms, speed) = tournament.CostOf(model);
            Console.WriteLine($"{model.Label,-38} {r.Elo,6:0} ±{r.Margin,3:0}  {r.Wins}V {r.Draws}E {r.Losses}D  "
                + $"{ms,7:0.00} ms/jogada  {speed / 1e6:0.0} Mnós/s");
        }
    }
}
