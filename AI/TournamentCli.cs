namespace Tatsu.AI;

/// <summary>Torneio sem janela, em memória: --tournament jogos profundidade mundos [variante 0-4].
/// Com teto de tempo: --duel segundos variante modelos..., cada um Avaliação-profundidade-mundos,
/// ou Expectation-profundidade-largura-opções-ms.</summary>
public static class TournamentCli
{
    public static void Duel(int seconds, int variant, string[] specs)
        => Play(1_000_000, variant, [.. specs.Select(Parse)], seconds);

    public static AiModel Parse(string spec)
    {
        var p = spec.Split('-');
        int At(int i) => p.Length > i ? int.Parse(p[i]) : 0;
        var model = Enum.Parse<EvaluatorKind>(p[0]) is var kind && kind == EvaluatorKind.Expectation
            ? new AiModel(kind, At(1), 0, At(2), (BlindOptions)At(3), At(4)) : new AiModel(kind, At(1), At(2));
        return model.IsValid ? model : throw new ArgumentException($"Modelo inválido: {spec}");
    }

    public static void Run(int games, int depth, int worlds, int variant)
    {
        AiModel[] models =
        [
            AiModel.Random,
            .. from kind in new[] { EvaluatorKind.Score, EvaluatorKind.Potential, EvaluatorKind.Strategist }
               from d in new[] { 1, depth }.Distinct()
               select new AiModel(kind, d, worlds)
        ];
        Play(games, variant, models, 3600);
    }

    static void Play(int games, int variant, AiModel[] models, int seconds)
    {
        var store = new ModelStore(null);
        foreach (var model in models)
            store.Add(model);

        var mode = Variant.All[variant];
        var tournament = new Tournament(store, models, mode, games);
        if (!tournament.Completion.Wait(TimeSpan.FromSeconds(seconds)))
            tournament.Stop();
        tournament.Completion.Wait();
        Console.WriteLine($"{mode.Label}: {tournament.Finished} partidas {tournament.Error}");
        var ratings = store.RatingsOf(mode.Key);
        foreach (var model in models.OrderByDescending(m => ratings[m.Key].Elo))
        {
            var r = ratings[model.Key];
            var (ms, speed) = tournament.CostOf(model);
            Console.WriteLine($"{model.Label,-62} {r.Elo,6:0} ±{r.Margin,3:0}  {r.Wins}V {r.Draws}E {r.Losses}D  "
                + $"{ms,7:0.00} ms/jogada  {speed / 1e6:0.0} Mnós/s"
                + (BlindBot.Depths.TryGetValue(model.Key, out var d) ? $"  prof. média {(double)d.Sum / d.Count:0.0}" : ""));
        }
    }
}
