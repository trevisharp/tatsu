namespace Tatsu.AI;

/// <summary>Torneio sem janela, em memória: --tournament jogos profundidade mundos [variante 0-4].
/// Com teto de tempo: --duel segundos variante modelos..., cada um Avaliação-profundidade-mundos,
/// ou Expectation-profundidade-largura-opções-ms, ou Master-profundidade-pontas-meio-final.</summary>
public static class TournamentCli
{
    public static void Duel(int seconds, int variant, string[] specs)
        => Play(1_000_000, variant, [.. specs.Select(Parse)], seconds);

    public static AiModel Parse(string spec)
    {
        var p = spec.Split('-');
        int At(int i) => p.Length > i ? int.Parse(p[i]) : 0;
        var kind = Enum.Parse<EvaluatorKind>(p[0]);
        var model = kind switch
        {
            EvaluatorKind.Expectation => new AiModel(kind, At(1), 0, At(2), (BlindOptions)At(3), At(4)),
            EvaluatorKind.Master => new AiModel(kind, At(1), 0, At(2), (BlindOptions)At(5), Middle: At(3), Endgame: At(4)),
            EvaluatorKind.Random => AiModel.Random,
            EvaluatorKind.Neural => new AiModel(kind, At(3), At(2), Net: p[1]),
            _ => new AiModel(kind, At(1), At(2))
        };
        return model.IsValid ? model : throw new ArgumentException($"Modelo inválido: {spec}");
    }

    /// <summary>
    /// --rate [--jogos N] [--segundos S] [--variante 1-4] [--arquivo caminho] modelos...: torneio sem janela na variante em
    /// foco (sua mão, quem venceu), somado ao arquivo de modelos que o jogo lê. Sem --arquivo, o do usuário.
    /// </summary>
    public static void Rate(string[] args)
    {
        int games = 2000, seconds = int.MaxValue / 1000, variant = Variant.All.ToList().FindIndex(v => v.Rules == UI.Features.Focus);
        string? file = null;
        List<AiModel> models = [];
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--jogos": games = int.Parse(args[++i]); break;
                case "--variante": variant = int.Parse(args[++i]); break;
                case "--arquivo": file = args[++i]; break;
                case "--segundos": seconds = int.Parse(args[++i]); break;
                default: models.Add(Parse(args[i])); break;
            }
        var store = file is null ? ModelStore.Shared : new ModelStore(file);
        Play(games, variant, [.. models.Distinct()], seconds, store);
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

    static void Play(int games, int variant, AiModel[] models, int seconds, ModelStore? store = null)
    {
        store ??= new ModelStore(null);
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
