using System.Numerics;

namespace Tatsu.AI;

/// <summary>
/// Expectiminimax: a raiz maximiza a média sobre mundos sorteados (nó de chance) e cada mundo é
/// resolvido por minimax com alpha-beta. A profundidade conta cartas jogadas; pedidos não gastam.
/// </summary>
public sealed class Search(Evaluator evaluator, CancellationToken token = default)
{
    const float Limit = 1;
    readonly int[] history = new int[64];
    FastState state = null!;
    int sign;

    /// <summary>Desligar só serve para conferir que a poda não muda o resultado.</summary>
    public bool Pruning { get; init; } = true;
    public long Nodes { get; private set; }

    /// <summary>A melhor jogada e seu valor médio para o clã de quem decide.</summary>
    public (int Move, float Value) Choose(FastState[] worlds, int depth)
    {
        Array.Clear(history);
        Span<int> moves = stackalloc int[32];
        var count = 0;
        for (var rest = worlds[0].Moves(); rest != 0; rest &= rest - 1)
            moves[count++] = BitOperations.TrailingZeroCount(rest);
        if (count == 1)
            return (moves[0], 0);

        // Uma busca rasa ordena a raiz: com um bom primeiro valor, Star1 descarta o resto cedo.
        Span<float> order = stackalloc float[count];
        for (int i = 0; i < count; i++)
            order[i] = -Expect(worlds, moves[i], 1, float.NegativeInfinity);
        order.Sort(moves[..count]);

        var best = (Move: moves[0], Value: float.NegativeInfinity);
        for (int i = 0; i < count; i++)
        {
            var value = Expect(worlds, moves[i], depth, best.Value);
            if (value > best.Value)
                best = (moves[i], value);
        }
        return best;
    }

    /// <summary>
    /// A média de uma jogada nos mundos. Star1: cada mundo só precisa ser exato dentro da faixa em que
    /// a média ainda pode superar alpha, supondo o máximo nos mundos que faltam.
    /// </summary>
    float Expect(FastState[] worlds, int move, int depth, float alpha)
    {
        var sum = 0f;
        var count = worlds.Length;
        for (int i = 0; i < count; i++)
        {
            state = worlds[i];
            sign = state.ActorClan == 0 ? 1 : -1;
            var needed = Pruning && alpha >= -Limit ? count * alpha - sum - Limit * (count - i - 1) : -Limit;
            // Folga contra arredondamento: a poda nunca descarta um valor realmente melhor.
            var low = MathF.Max(-Limit, needed - 1e-4f);

            state.Apply(move);
            var value = Visit(move < FastState.AskBase ? depth - 1 : depth, low, Limit);
            state.Undo();

            sum += value;
            if (Pruning && value <= low && low > -Limit)
                return float.NegativeInfinity;
        }
        return sum / count;
    }

    float Visit(int depth, float alpha, float beta)
    {
        if ((++Nodes & 4095) == 0)
            token.ThrowIfCancellationRequested();
        if (state.IsOver)
            return sign * Evaluator.Final(state.Difference);
        // Nunca avalia no meio de um pedido.
        if (depth <= 0 && !state.IsAsking)
            return sign * evaluator.Evaluate(state);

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
            if (Pruning && alpha >= beta)
            {
                history[side + move] += depth * depth + 1;
                break;
            }
        }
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
