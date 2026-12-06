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
        CheckMaster();
        CheckNeural();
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

    /// <summary>
    /// A posição da rede é a mesma vinda do motor ou de um mundo, só usa informação pública (trocar cartas
    /// entre mãos com as mesmas cores não muda nada), e a rede salva prevê o mesmo que a original.
    /// </summary>
    static void CheckNeural()
    {
        var network = new Network(16, 8, new Random(3));
        var file = Path.Combine(Path.GetTempPath(), $"tatsu-rede-{Environment.ProcessId}.bin");
        network.Save(file);
        var loaded = Network.Load(file);
        File.Delete(file);
        for (int seed = 0; seed < 60; seed++)
        {
            var random = new Random(seed);
            var game = new GameState(new(PlayRule.OwnHand, LeadRule.Winner), random, (Clan)(seed & 1));
            while (!game.IsOver)
            {
                if (game.Table.Count == 0)
                {
                    var position = Position.Of(game);
                    var world = new FastState();
                    world.Load(game.ViewFor(game.Leader), random);
                    uint[] hands = [.. Enumerable.Range(0, Seats.Count).Select(s => game.Hand(s).Aggregate(0u, (m, c) => m | 1u << c.Id))];
                    world.SetHands(hands);
                    Check(Position.Of(world) == position, "posição do mundo e do motor");
                    // Um mundo sorteado tem as mesmas cores por mão: a posição não pode mudar.
                    var other = new FastState();
                    other.Load(game.ViewFor((game.Leader + 1) % 4), random);
                    Check(Position.Of(other) == position, "posição só com informação pública");
                    Check(MathF.Abs(network.Predict(position) - loaded.Predict(position)) < 1e-6f, "rede salva");
                }
                var moves = game.LegalMoves();
                game.Apply(moves[random.Next(moves.Count)]);
            }
        }
    }

    /// <summary>O estado do Mestre acompanha o motor, a chave incremental confere, e as podas não mudam o valor.</summary>
    static void CheckMaster()
    {
        foreach (var lead in Enum.GetValues<LeadRule>())
            for (int seed = 0; seed < 200; seed++)
            {
                var random = new Random(seed);
                var game = new GameState(new(PlayRule.OwnHand, lead), random, (Clan)(seed & 1));
                var seat = seed % 4;
                MasterState? state = null;
                var snapshots = new Stack<object>();
                while (!game.IsOver)
                {
                    if (game.Actor == seat)
                    {
                        var fresh = new MasterState();
                        fresh.Load(game.ViewFor(seat));
                        state ??= fresh;
                        Check(fresh.Mine == game.LegalMoves().OfType<PlayCard>().Aggregate(0u, (m, p) => m | 1u << p.Card.Id), "mão do Mestre");
                        Check(fresh.ClanOf(seat) == (int)game.ClanOf(seat) && fresh.Trick == game.Trick, "carga do Mestre");
                        if (seed < 12 && game.Trick >= 3)
                            CheckMasterPruning(fresh);
                    }
                    var moves = game.LegalMoves();
                    var move = (PlayCard)moves[random.Next(moves.Count)];
                    if (state is not null)
                    {
                        snapshots.Push(state.Snapshot());
                        state.Apply(move.Card.Id);
                        Check(state.Key == state.Recompute(), "Zobrist incremental");
                        Check(state.CountsMatch(), "cores dos ocultos no Mestre");
                    }
                    game.Apply(move);
                    if (state is not null)
                        Check(state.Trick == game.Trick && state.Turn == game.Turn && state.TableCount == game.Table.Count
                            && state.Points(0) == game.ScoreOf(Clan.Gold).Simple && state.Points(1) == game.ScoreOf(Clan.Red).Simple
                            && state.TablePoints == game.Table.Sum(t => t.Card.Points) + game.Pot.Sum(c => c.Points),
                            "andamento do Mestre");
                }
                if (state is null)
                    continue;
                Check(state.Difference == game.ScoreOf(Clan.Gold).Total - game.ScoreOf(Clan.Red).Total, "placar do Mestre");
                while (snapshots.Count > 0)
                {
                    state.Undo();
                    Check(snapshots.Pop().Equals(state.Snapshot()), "desfazer do Mestre");
                }
            }
    }

    static void CheckMasterPruning(MasterState state)
    {
        foreach (var settings in new MasterSettings[] { new(4, 2, 3, 0), new(8, 2, 2, 8), new(8, 3, 4, 0),
            new(8, 3, 4, 0, Options: MasterOptions.WeightedRivals | MasterOptions.WeightedPartner), new(4, 3, 3, 0, Options: MasterOptions.PartnerAny) })
        {
            var plain = new MasterSearch(settings) { Pruning = false, UseTable = false }.Choose(state);
            var pruned = new MasterSearch(settings) { UseTable = false }.Choose(state);
            var table = new MasterSearch(settings).Choose(state);
            var threads = new MasterSearch(settings with { Threads = 4 }) { UseTable = false }.Choose(state);
            Check(MathF.Abs(plain.Value - table.Value) < 1e-4f, $"tabela do Mestre {settings}: {plain} {table}");
            Check(MathF.Abs(plain.Value - threads.Value) < 1e-4f, $"threads do Mestre {settings}: {plain} {threads}");
            var full = new MasterSearch(settings with { Threads = 4 }).Choose(state);
            Check(MathF.Abs(plain.Value - pruned.Value) < 1e-4f && MathF.Abs(plain.Value - full.Value) < 1e-4f,
                $"podas do Mestre {settings}: {plain} {pruned} {full}");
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
                            state = new() { CountColors = (seed & 4) != 0 };
                            state.Load(game.ViewFor(seat));
                        }
                        if (game.Actor == seat)
                        {
                            var fresh = new BlindState { CountColors = (seed & 4) != 0 };
                            fresh.Load(game.ViewFor(seat));
                            var hand = game.LegalMoves().OfType<PlayCard>().Aggregate(0u, (m, p) => m | 1u << p.Card.Id);
                            Check(fresh.Cards() == hand, "minhas cartas");
                            Check((fresh.Asks() != 0) == game.LegalMoves().Any(m => m is AskPlayer), "meus pedidos");
                            Check(fresh.ActorClan == (int)game.ClanOf(seat), "quem decide sem sorteio");
                            if (seed < 5 && game.Trick >= 2)
                                CheckBlindPruning(fresh);
                            if ((seed is 1 or 5 or 6) && game.Trick >= 2)
                                CheckDeep(fresh);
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
                            Check(state.CountsMatch(), "cores dos ocultos");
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

    /// <summary>O motor iterativo confere com um minimax ingênuo; LMR é aproximado e fica de fora.</summary>
    static void CheckDeep(BlindState state)
    {
        foreach (var options in new[] { BlindOptions.None, BlindOptions.Quiet, BlindOptions.Weighted,
            BlindOptions.Weighted | BlindOptions.Quiet })
            foreach (var (width, depth) in new[] { (0, 3), (2, 6), (3, 5) })
            {
                if (width == 0 && state.Trick < 3)
                    continue;
                var copy = new BlindState();
                copy.CopyFrom(state);
                var naive = Naive(copy, depth, width, options, true, copy.MyClan == 0 ? 1 : -1);
                foreach (var extra in new[] { BlindOptions.None, BlindOptions.Ordering })
                {
                    var (move, value) = new DeepSearch(width, options | extra).Choose(state, depth);
                    if (System.Numerics.BitOperations.PopCount(state.Cards() | state.Asks()) > 1)
                        Check(MathF.Abs(naive - value) < 1e-4f, $"motor {options | extra} {width} {depth}: {value} e {naive}");
                    Check(((state.Cards() | state.Asks()) >> move & 1) != 0, "motor joga ilegal");
                }
            }
    }

    static float Naive(BlindState state, int depth, int width, BlindOptions options, bool root, int sign)
    {
        if (state.IsOver)
            return sign * Evaluator.Final(state.Difference);
        if (!root && depth <= 0 && !state.IsAsking
            && !(options.HasFlag(BlindOptions.Quiet) && state.TableCount > 0))
            return sign * Expectation.Evaluate(state);

        var buffer = new byte[32];
        var count = Candidates.Fill(state, buffer, root ? 0 : depth <= 0 && width == 0 ? 3 : width);
        var mine = state.ActorClan == state.MyClan;
        var results = new List<(float Value, float Chance)>();
        for (int i = 0; i < count; i++)
        {
            var chance = state.ChanceOf(buffer[i]);
            state.Apply(buffer[i]);
            results.Add((Naive(state, buffer[i] < Deck.Size ? depth - 1 : depth, width, options, false, sign), chance));
            state.Undo();
        }
        results = [.. mine ? results.OrderByDescending(r => r.Value) : results.OrderBy(r => r.Value)];
        if (!options.HasFlag(BlindOptions.Weighted) || state.ActorIsMe)
            return results[0].Value;
        float total = 0, left = 1;
        foreach (var (value, chance) in results.SkipLast(1))
        {
            total += left * chance * value;
            left *= 1 - chance;
        }
        return total + left * results[^1].Value;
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
