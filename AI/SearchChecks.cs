using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>Confere o estado rápido contra o motor, e as podas contra a busca completa.</summary>
public static class SearchChecks
{
    public static void Run()
    {
        foreach (var play in Enum.GetValues<PlayRule>())
            foreach (var lead in Enum.GetValues<LeadRule>())
                foreach (var clan in Enum.GetValues<Clan>())
                    for (int seed = 0; seed < 150; seed++)
                        Compare(new(play, lead), clan, seed);
        CheckParallel();
        CheckBlind();
        Console.WriteLine("Estado rápido e podas conferem com o motor.");
    }

    static void Compare(Rules rules, Clan clan, int seed)
    {
        var random = new Random(seed);
        var game = new GameState(rules, random, clan);
        var fast = new FastState();
        var fresh = new FastState();
        // Com o estado real, e não um sorteio, as duas implementações devem andar juntas.
        LoadExact(fast, game);
        int applied = 0;
        var snapshots = new Stack<object>();
        var pruneAt = seed < 6 ? 8 + seed * 2 : -1;
        while (!game.IsOver)
        {
            LoadExact(fresh, game);
            Check(fresh.Snapshot().Equals(fast.Snapshot()), "estado");
            var moves = game.LegalMoves();
            Check(moves.Aggregate(0u, (mask, m) => mask | 1u << SearchBot.Encode(m)) == fast.Moves(), "jogadas");
            Check(fast.ActorClan == (int)game.ClanOf(game.Actor), "quem decide");
            CheckSample(game, random);
            if (applied == pruneAt)
                CheckPruning(game, seed);

            var move = moves[random.Next(moves.Count)];
            snapshots.Push(fast.Snapshot());
            game.Apply(move);
            fast.Apply(SearchBot.Encode(move));
            applied++;
        }
        Check(fast.IsOver && fast.Difference == game.ScoreOf(Clan.Gold).Total - game.ScoreOf(Clan.Red).Total, "placar");
        while (applied-- > 0)
        {
            fast.Undo();
            Check(snapshots.Pop().Equals(fast.Snapshot()), "desfazer");
        }
    }

    static void LoadExact(FastState fast, GameState game)
    {
        var view = game.ViewFor(game.Actor);
        fast.Load(view, new Random(0));
        fast.SetHands([.. Enumerable.Range(0, 4).Select(s => game.Hand(s).Aggregate(0u, (m, c) => m | 1u << c.Id))]);
    }

    /// <summary>O sorteio mantém minha mão e as contagens de cada cor.</summary>
    static void CheckSample(GameState game, Random random)
    {
        var view = game.ViewFor(game.Actor);
        var world = new FastState();
        world.Load(view, random);
        uint all = 0;
        for (int seat = 0; seat < 4; seat++)
        {
            var hand = world.Hand(seat);
            Check((all & hand) == 0, "carta repetida");
            all |= hand;
            Check(uint.PopCount(hand & FastState.Gold) == view.Backs[seat].Gold
                && uint.PopCount(hand & FastState.Red) == view.Backs[seat].Red, "cores dos versos");
        }
        Check(view.Hand.All(c => (world.Hand(view.Seat) >> c.Id & 1) == 1), "minha mão");
    }

    static void CheckPruning(GameState game, int seed)
    {
        foreach (var kind in new[] { EvaluatorKind.Score, EvaluatorKind.Potential, EvaluatorKind.Strategist })
            foreach (var depth in new[] { 1, 2, 4 })
            {
                FastState[] Worlds()
                {
                    var random = new Random(seed);
                    return [.. Enumerable.Range(0, 3).Select(_ =>
                    {
                        var world = new FastState();
                        world.Load(game.ViewFor(game.Actor), random);
                        return world;
                    })];
                }
                var pruned = new Search(Evaluator.Create(kind)) { UseTable = false };
                var full = new Search(Evaluator.Create(kind)) { Pruning = false, UseTable = false };
                var (a, b) = (pruned.Choose(Worlds(), depth), full.Choose(Worlds(), depth));
                Check(MathF.Abs(a.Value - b.Value) < 1e-3f, $"poda {kind} {depth}: {a} e {b}");
                foreach (var from in new[] { 1, 3 })
                {
                    var tabled = new Search(Evaluator.Create(kind)) { UseTable = true, TableDepth = from };
                    var c = tabled.Choose(Worlds(), depth);
                    Check(MathF.Abs(c.Value - b.Value) < 1e-3f, $"tabela {kind} {depth}: {c} e {b}");
                }
                // O empate pode escolher outra jogada; o valor não pode mudar.
                Check(pruned.Nodes <= full.Nodes, "a poda visitou mais nós");
            }
    }

    /// <summary>A busca sem sorteio: regras, desfazer, expectativa incremental, candidatas e podas.</summary>
    static void CheckBlind()
    {
        foreach (var play in Enum.GetValues<PlayRule>())
            foreach (var lead in Enum.GetValues<LeadRule>())
                for (int seed = 0; seed < 120; seed++)
                {
                    var random = new Random(seed);
                    var game = new GameState(new(play, lead), random, (Clan)(seed & 1));
                    var seat = seed % 4;
                    BlindState? state = null;
                    var snapshots = new Stack<object>();
                    while (!game.IsOver)
                    {
                        if (state is null && game.Actor == seat && game.Asked is null)
                        {
                            state = new();
                            state.Load(game.ViewFor(seat));
                        }
                        if (game.Actor == seat)
                        {
                            var fresh = new BlindState();
                            fresh.Load(game.ViewFor(seat));
                            var hand = game.LegalMoves().OfType<PlayCard>().Aggregate(0u, (m, p) => m | 1u << p.Card.Id);
                            Check(fresh.Cards() == hand, "minhas cartas");
                            Check((fresh.Asks() != 0) == game.LegalMoves().Any(m => m is AskPlayer), "meus pedidos");
                            Check(fresh.ActorClan == (int)game.ClanOf(seat), "quem decide sem sorteio");
                            if (seed < 5 && game.Trick >= 2)
                                CheckBlindPruning(fresh);
                        }
                        if (state is not null && game.Asked is null)
                            CheckCandidates(state);

                        var moves = game.LegalMoves();
                        var move = moves[random.Next(moves.Count)];
                        if (move is PlayCard played && state is not null)
                        {
                            snapshots.Push(state.Snapshot());
                            state.Apply(played.Card.Id);
                            Check(state.Future == state.RecomputeFuture(), "expectativa incremental");
                        }
                        game.Apply(move);
                        if (state is not null && game.Asked is null)
                            Check(state.Trick == game.Trick && state.TurnClan == (int)game.ClanOf(game.Turn)
                                && state.TableCount == game.Table.Count, "andamento sem sorteio");
                    }
                    if (state is null)
                        continue;
                    Check(state.Difference == game.ScoreOf(Clan.Gold).Total - game.ScoreOf(Clan.Red).Total, "placar sem sorteio");
                    Check(state.Future == 0, "expectativa zera no fim");
                    while (snapshots.Count > 0)
                    {
                        state.Undo();
                        Check(snapshots.Pop().Equals(state.Snapshot()), "desfazer sem sorteio");
                    }
                }
    }

    static void CheckCandidates(BlindState state)
    {
        var legal = state.Cards() | state.Asks();
        Span<byte> moves = stackalloc byte[32];
        foreach (var width in new[] { 0, 1, 2, 3, 5 })
        {
            var count = Candidates.Fill(state, moves, width);
            uint found = 0;
            foreach (var move in moves[..count])
                found |= 1u << move;
            var size = (int)uint.PopCount(legal);
            Check(size > 0, "beco sem saída");
            Check((found & ~legal) == 0 && uint.PopCount(found) == count, "candidatas repetidas ou ilegais");
            Check(count == (width == 0 ? size : Math.Min(width, size)), "quantidade de candidatas");
        }
    }

    static void CheckBlindPruning(BlindState state)
    {
        foreach (var width in new[] { 2, 3, 0 })
        {
            if (width > 0)
            {
                var full = new BlindSearch(width) { Pruning = false, UseTable = false }.Choose(state, 6);
                var pruned = new BlindSearch(width) { UseTable = false }.Choose(state, 6);
                Check(MathF.Abs(full.Value - pruned.Value) < 1e-4f, $"poda sem sorteio {width}: {pruned} e {full}");
            }
            foreach (var depth in width == 0 ? new[] { 4 } : [4, 6, 10])
            {
                var plain = new BlindSearch(width) { UseTable = false }.Choose(state, depth);
                var quick = new BlindSearch(width) { Threads = 8 }.Choose(state, depth);
                Check(MathF.Abs(plain.Value - quick.Value) < 1e-4f, $"tabela sem sorteio {width} {depth}: {quick} e {plain}");
            }
        }
    }

    /// <summary>Fundo demais para a busca completa: paralelo e tabela contra alpha-beta puro.</summary>
    static void CheckParallel()
    {
        foreach (var play in Enum.GetValues<PlayRule>())
            foreach (var kind in new[] { EvaluatorKind.Score, EvaluatorKind.Potential, EvaluatorKind.Strategist })
                for (int seed = 0; seed < 12; seed++)
                {
                    var random = new Random(seed);
                    var game = new GameState(new(play, (LeadRule)(seed % 2)), random);
                    for (int i = 0; i < seed; i++)
                    {
                        var moves = game.LegalMoves();
                        game.Apply(moves[random.Next(moves.Count)]);
                    }
                    FastState[] worlds = [.. Enumerable.Range(0, 5).Select(_ => new FastState())];
                    foreach (var world in worlds)
                        world.Load(game.ViewFor(game.Actor), random);
                    var plain = new Search(Evaluator.Create(kind)) { UseTable = false }.Choose(worlds, 6);
                    var quick = new Search(Evaluator.Create(kind)) { UseTable = true, Threads = 8 }.Choose(worlds, 6);
                    Check(MathF.Abs(plain.Value - quick.Value) < 1e-3f, $"paralelo {kind}: {quick} e {plain}");
                }
    }

    static void Check(bool condition, string rule)
    {
        if (!condition)
            throw new InvalidOperationException($"IA divergente: {rule}.");
    }
}
