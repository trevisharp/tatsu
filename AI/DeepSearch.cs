using System.Diagnostics;
using System.Numerics;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>As técnicas da busca sem sorteio, ligadas uma a uma para comparar.</summary>
[Flags]
public enum BlindOptions
{
    None = 0,
    /// <summary>Oculto joga a melhor carta que tiver, pela chance de tê-la, em vez de sempre a melhor.</summary>
    Weighted = 1,
    /// <summary>Só avalia com a vasa encerrada.</summary>
    Quiet = 2,
    /// <summary>Conta as cores de cada oculto, que não joga mais do que tem.</summary>
    Counts = 4,
    /// <summary>Melhor jogada da tabela, killers, history e janela nula (PVS).</summary>
    Ordering = 8,
    /// <summary>Jogadas tardias são buscadas mais rasas e refeitas se surpreenderem (LMR).</summary>
    Reduce = 16
}

/// <summary>Busca com aprofundamento iterativo, por tempo ou profundidade, no estilo dos motores de xadrez.</summary>
public sealed class DeepSearch(int width, BlindOptions options, CancellationToken token = default)
{
    const float Limit = 1;
    const int TableDepth = 2, QuietWidth = 3, None = 31;

    static long generations;
    readonly bool weighted = options.HasFlag(BlindOptions.Weighted), quiet = options.HasFlag(BlindOptions.Quiet),
        ordering = options.HasFlag(BlindOptions.Ordering), reduce = options.HasFlag(BlindOptions.Reduce);
    readonly BlindState state = new();
    readonly int[] killers = new int[2 * 64];
    readonly int[] history = new int[2 * 32];
    TranspositionTable table = null!;
    ulong salt;
    long deadline;
    bool stopped;
    int sign;

    public long Nodes { get; private set; }
    /// <summary>A última profundidade concluída.</summary>
    public int Reached { get; private set; }

    /// <summary>Aprofunda até maxDepth cartas ou até o tempo; 0 ms não limita o tempo.</summary>
    public (int Move, float Value) Choose(BlindState source, int maxDepth, double millis = 0)
    {
        state.CopyFrom(source);
        sign = state.MyClan == 0 ? 1 : -1;
        var moves = new byte[32];
        var count = Candidates.Fill(state, moves, 0);
        Reached = 0;
        if (count == 1)
            return (moves[0], 0);

        deadline = millis > 0 ? Stopwatch.GetTimestamp() + (long)(millis * Stopwatch.Frequency / 1000) : long.MaxValue;
        stopped = false;
        salt = (ulong)Interlocked.Increment(ref generations) * 0xA0761D6478BD642F;
        Array.Fill(killers, None);
        Array.Clear(history);
        table = TranspositionTable.Rent();
        try
        {
            var total = BitOperations.PopCount(state.Mine | state.Pool);
            (int Index, float Value) best = (0, 0);
            for (int depth = 1; depth <= Math.Min(maxDepth, total); depth++)
            {
                (int Index, float Value) current = (-1, -Limit - 1);
                for (int i = 0; i < count; i++)
                {
                    var value = Child(moves[i], depth, 1, MathF.Max(-Limit, current.Value), Limit);
                    if (stopped)
                        break;
                    if (value > current.Value)
                        current = (i, value);
                }
                // Uma iteração incompleta vale se a melhor anterior, que vem primeiro, já foi refeita.
                if (current.Index >= 0)
                {
                    best = (0, current.Value);
                    var move = moves[current.Index];
                    Array.Copy(moves, 0, moves, 1, current.Index);
                    moves[0] = move;
                }
                if (stopped)
                    break;
                Reached = depth;
            }
            return (moves[0], best.Value);
        }
        finally
        {
            // Uma exceção de cancelamento deixa jogadas aplicadas, mas o CopyFrom seguinte recomeça.
            TranspositionTable.Return(table);
        }
    }

    float Child(int move, int depth, int ply, float alpha, float beta)
    {
        state.Apply(move);
        var value = Visit(move < Deck.Size ? depth - 1 : depth, ply, alpha, beta);
        state.Undo();
        return value;
    }

    float Visit(int depth, int ply, float alpha, float beta)
    {
        if ((++Nodes & 255) == 0)
        {
            token.ThrowIfCancellationRequested();
            if (deadline != long.MaxValue && Stopwatch.GetTimestamp() > deadline)
                stopped = true;
        }
        if (stopped)
            return 0;
        if (state.IsOver)
            return sign * Evaluator.Final(state.Difference);
        if (depth <= 0 && !state.IsAsking && !(quiet && state.TableCount > 0))
            return sign * Expectation.Evaluate(state);

        var (low, high) = (alpha, beta);
        ulong key = 0;
        var stored = depth >= TableDepth;
        var known = None;
        if (stored)
        {
            key = state.Key() ^ salt;
            if (table.TryGet(key, depth, out var found, out var bound, out known)
                && (bound == Bound.Exact || bound == Bound.Lower && found >= beta
                    || bound == Bound.Upper && found <= alpha))
                return found;
        }

        Span<byte> moves = stackalloc byte[32];
        var count = Candidates.Fill(state, moves, depth <= 0 && width == 0 ? QuietWidth : width);
        var maximizing = state.ActorClan == state.MyClan;
        if (weighted && !state.ActorIsMe && count > 1)
        {
            var mean = Average(moves[..count], depth, ply, maximizing);
            if (stored && !stopped)
                table.Set(key, depth, mean, Bound.Exact);
            return mean;
        }

        var side = maximizing ? 0 : 1;
        if (ordering)
            Sort(moves[..count], known, ply, side);
        var value = maximizing ? float.NegativeInfinity : float.PositiveInfinity;
        var best = None;
        for (int i = 0; i < count; i++)
        {
            int move = moves[i];
            float child;
            if (i == 0 || !ordering)
                child = Child(move, depth, ply + 1, alpha, beta);
            else
            {
                // Janela nula: só pergunta se a jogada supera a melhor; refaz se superar.
                var (a, b) = maximizing ? (alpha, MathF.BitIncrement(alpha)) : (MathF.BitDecrement(beta), beta);
                // Jogadas tardias perdem profundidade, e em múltiplos de um para não pular a vasa.
                var less = reduce && depth >= 3 && i >= 3 && move < Deck.Size ? i >= 8 ? 2 : 1 : 0;
                child = Child(move, depth - less, ply + 1, a, b);
                var surprise = maximizing ? child > alpha : child < beta;
                if (surprise && less > 0)
                {
                    child = Child(move, depth, ply + 1, a, b);
                    surprise = maximizing ? child > alpha : child < beta;
                }
                if (surprise && child > low && child < high)
                    child = Child(move, depth, ply + 1, alpha, beta);
            }
            if (stopped)
                return 0;
            if (maximizing ? child > value : child < value)
                (value, best) = (child, move);
            if (maximizing)
                alpha = MathF.Max(alpha, value);
            else beta = MathF.Min(beta, value);
            if (alpha >= beta)
            {
                if (ordering && move < Deck.Size)
                {
                    if (killers[2 * ply] != move)
                        (killers[2 * ply], killers[2 * ply + 1]) = (move, killers[2 * ply]);
                    history[32 * side + move] += Math.Max(1, depth) * Math.Max(1, depth);
                }
                break;
            }
        }

        if (stored)
            table.Set(key, depth, value, value >= high ? Bound.Lower : value <= low ? Bound.Upper : Bound.Exact, best);
        return value;
    }

    /// <summary>A jogada da tabela, as 3 melhores candidatas, killers e o resto por history.</summary>
    void Sort(Span<byte> moves, int known, int ply, int side)
    {
        Span<int> scores = stackalloc int[moves.Length];
        for (int i = 0; i < moves.Length; i++)
        {
            int move = moves[i];
            scores[i] = move == known ? int.MinValue
                : i < 3 ? -2_000_000_000 + i
                : move == killers[2 * ply] || move == killers[2 * ply + 1] ? -1_900_000_000 + i
                : -Math.Min(history[32 * side + move], 10_000_000) * 32 + i;
        }
        scores.Sort(moves);
    }

    float Average(Span<byte> moves, int depth, int ply, bool maximizing)
    {
        Span<float> values = stackalloc float[moves.Length];
        Span<float> chances = stackalloc float[moves.Length];
        for (int i = 0; i < moves.Length; i++)
        {
            chances[i] = state.ChanceOf(moves[i]);
            values[i] = Child(moves[i], depth, ply + 1, -Limit, Limit);
            if (stopped)
                return 0;
        }
        values.Sort(chances);
        if (maximizing)
        {
            values.Reverse();
            chances.Reverse();
        }
        float total = 0, left = 1;
        for (int i = 0; i < moves.Length - 1; i++)
        {
            total += left * chances[i] * values[i];
            left *= 1 - chances[i];
        }
        return total + left * values[^1];
    }
}
