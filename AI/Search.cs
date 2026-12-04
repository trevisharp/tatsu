using System.Numerics;

namespace Tatsu.AI;

/// <summary>
/// Expectiminimax: a raiz maximiza a média sobre mundos sorteados (nó de chance) e cada mundo é
/// resolvido por minimax com alpha-beta. A profundidade conta cartas jogadas; pedidos não gastam.
/// </summary>
public sealed class Search(Evaluator evaluator, CancellationToken token = default)
{
    const float Limit = 1;

    readonly List<Worker> workers = [];
    static long generations;
    TranspositionTable? table;
    ulong salt;

    /// <summary>Desligar só serve para conferir que a poda não muda o resultado.</summary>
    public bool Pruning { get; init; } = true;

    /// <summary>
    /// Nulo decide pelo que o --bench mostrou: pedidos geram transposições que pagam a tabela em buscas
    /// fundas; em "sua mão" elas são raras e consultar custa mais do que poupa.
    /// </summary>
    public bool? UseTable { get; init; }

    /// <summary>A menor profundidade restante que consulta a tabela.</summary>
    public int TableDepth { get; init; } = 2;
    public int Threads { get; init; } = 1;
    public long Nodes => workers.Sum(w => w.Nodes);
    public long Hits => workers.Sum(w => w.Hits);

    /// <summary>A melhor jogada e seu valor médio para o clã de quem decide.</summary>
    public (int Move, float Value) Choose(FastState[] worlds, int depth)
    {
        var rest = worlds[0].Moves();
        var moves = new int[BitOperations.PopCount(rest)];
        for (int i = 0; i < moves.Length; i++, rest &= rest - 1)
            moves[i] = BitOperations.TrailingZeroCount(rest);
        if (moves.Length == 1)
            return (moves[0], 0);

        // Cada decisão usa um sal único na chave: a tabela não precisa ser limpa nem é de um só modelo.
        salt = (ulong)Interlocked.Increment(ref generations) * 0xD6E8FEB86659FD93;
        table = UseTable ?? (worlds[0].OwnClanOnly && depth >= 9) ? TranspositionTable.Rent() : null;
        try { return Solve(worlds, moves, depth); }
        finally
        {
            if (table is not null)
                TranspositionTable.Return(table);
        }
    }

    (int Move, float Value) Solve(FastState[] worlds, int[] moves, int depth)
    {
        // Buscas rasas duram menos que acordar as threads.
        var threads = depth < 6 ? 1 : Math.Min(Threads, moves.Length * worlds.Length);
        while (workers.Count < threads)
            workers.Add(new(this));
        for (int i = 0; i < threads; i++)
            workers[i].Reset(worlds);

        // Uma busca rasa ordena a raiz: com um bom primeiro valor, Star1 descarta o resto cedo.
        var order = new float[moves.Length];
        for (int i = 0; i < moves.Length; i++)
            for (int world = 0; world < worlds.Length; world++)
                order[i] -= workers[0].Run(world, moves[i], 1, -Limit);
        Array.Sort(order, moves);

        var root = new Root(moves, worlds.Length, depth, Pruning);
        if (threads == 1)
            workers[0].Drain(root);
        else
        {
            // Falha em uma thread encerra as outras: sem trabalho novo, todas saem.
            try
            {
                Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads },
                    i => workers[i].Drain(root));
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
            {
                throw new OperationCanceledException(token);
            }
        }
        return root.Best();
    }

    /// <summary>
    /// A raiz dividida em trabalhos (jogada, mundo). Star1: cada mundo só precisa ser exato dentro da
    /// faixa em que a média ainda pode superar a melhor jogada, supondo o máximo nos mundos que faltam.
    /// </summary>
    sealed class Root(int[] moves, int worlds, int depth, bool pruning)
    {
        readonly Lock gate = new();
        readonly float[] sums = new float[moves.Length];
        readonly int[] done = new int[moves.Length];
        readonly bool[] pruned = new bool[moves.Length];
        int next;
        (int Index, float Value) best = (-1, float.NegativeInfinity);

        public int Depth => depth;

        public bool Take(out int index, out int world, out int move, out float low)
        {
            lock (gate)
            {
                while (next < moves.Length * worlds && pruned[next / worlds])
                    next++;
                (index, world, move, low) = (next / worlds, next % worlds, 0, -Limit);
                if (next >= moves.Length * worlds)
                    return false;

                next++;
                move = moves[index];
                if (pruning && best.Index >= 0)
                {
                    var needed = worlds * best.Value - sums[index] - Limit * (worlds - done[index] - 1);
                    // Folga contra arredondamento: a poda nunca descarta um valor realmente melhor.
                    low = MathF.Max(-Limit, needed - 1e-4f);
                }
                return true;
            }
        }

        public void Finish(int index, float value, float low)
        {
            lock (gate)
            {
                sums[index] += value;
                done[index]++;
                if (pruning && low > -Limit && value <= low)
                    pruned[index] = true;
                if (pruned[index] || done[index] < worlds)
                    return;

                var average = sums[index] / worlds;
                if (average > best.Value || average == best.Value && index < best.Index)
                    best = (index, average);
            }
        }

        public (int Move, float Value) Best() => (moves[best.Index], best.Value);
    }

    /// <summary>O estado de uma thread: cópias dos mundos, history e contadores.</summary>
    sealed class Worker(Search search)
    {
        readonly Evaluator evaluator = search.Evaluator;
        readonly int[] history = new int[64];
        FastState[] worlds = [];
        FastState state = null!;
        TranspositionTable? table;
        ulong salt;
        int sign;

        public long Nodes { get; private set; }
        public long Hits { get; private set; }

        public void Reset(FastState[] source)
        {
            if (worlds.Length != source.Length)
                worlds = [.. source.Select(_ => new FastState())];
            for (int i = 0; i < worlds.Length; i++)
                worlds[i].CopyFrom(source[i]);
            Array.Clear(history);
            table = search.table;
            salt = search.salt;
            sign = worlds[0].ActorClan == 0 ? 1 : -1;
        }

        public void Drain(Root root)
        {
            while (root.Take(out var index, out var world, out var move, out var low))
                root.Finish(index, Run(world, move, root.Depth, low), low);
        }

        public float Run(int world, int move, int depth, float low)
        {
            state = worlds[world];
            state.Apply(move);
            var value = Visit(move < FastState.AskBase ? depth - 1 : depth, low, Limit);
            state.Undo();
            return value;
        }

        float Visit(int depth, float alpha, float beta)
        {
            if ((++Nodes & 4095) == 0)
                search.Token.ThrowIfCancellationRequested();
            if (state.IsOver)
                return sign * Evaluator.Final(state.Difference);
            // Nunca avalia no meio de um pedido.
            if (depth <= 0 && !state.IsAsking)
                return sign * evaluator.Evaluate(state);

            var (low, high) = (alpha, beta);
            ulong key = 0;
            var stored = table is not null && depth >= search.TableDepth;
            if (stored)
            {
                key = state.Key() ^ salt;
                if (table!.TryGet(key, depth, out var known, out var bound)
                    && (bound == Bound.Exact || bound == Bound.Lower && known >= beta
                        || bound == Bound.Upper && known <= alpha))
                {
                    Hits++;
                    return known;
                }
            }

            var maximizing = (state.ActorClan == 0) == (sign > 0);
            var side = maximizing ? 0 : 32;
            var best = maximizing ? float.NegativeInfinity : float.PositiveInfinity;
            for (var rest = state.Moves(); rest != 0;)
            {
                var move = Next(rest, side);
                rest &= ~(1u << move);

                state.Apply(move);
                var value = Visit(move < FastState.AskBase ? depth - 1 : depth, alpha, beta);
                state.Undo();

                if (maximizing)
                {
                    best = MathF.Max(best, value);
                    alpha = MathF.Max(alpha, best);
                }
                else
                {
                    best = MathF.Min(best, value);
                    beta = MathF.Min(beta, best);
                }
                if (search.Pruning && alpha >= beta)
                {
                    history[side + move] += depth * depth + 1;
                    break;
                }
            }

            if (stored)
                table!.Set(key, depth, best, best >= high ? Bound.Lower : best <= low ? Bound.Upper : Bound.Exact);
            return best;
        }

        /// <summary>A jogada que mais causou cortes até agora (history heuristic).</summary>
        int Next(uint moves, int side)
        {
            var best = BitOperations.TrailingZeroCount(moves);
            for (var rest = moves & moves - 1; rest != 0; rest &= rest - 1)
            {
                var move = BitOperations.TrailingZeroCount(rest);
                if (history[side + move] > history[side + best])
                    best = move;
            }
            return best;
        }
    }

    Evaluator Evaluator => evaluator;
    CancellationToken Token => token;
}
