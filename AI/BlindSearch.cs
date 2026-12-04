using System.Diagnostics;
using System.Numerics;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// Minimax com alpha-beta sobre o BlindState: meu time maximiza e o rival minimiza, e um oculto pode
/// jogar qualquer carta não vista. A avaliação é o placar somado à expectativa futura.
/// </summary>
public sealed class BlindSearch(int width, CancellationToken token = default)
{
    const float Limit = 1;
    const int TableDepth = 3;

    static long generations;
    readonly List<Worker> workers = [];
    readonly Lock gate = new();
    TranspositionTable? table;
    ulong salt;
    (int Index, float Value) best;

    public bool Pruning { get; init; } = true;
    /// <summary>Oculto joga a melhor carta que tiver, pela chance de tê-la, em vez de sempre a melhor.</summary>
    public bool Weighted { get; init; }
    public bool UseTable { get; init; } = true;
    public int Threads { get; init; } = 1;
    public long Nodes => workers.Sum(w => w.Nodes);

    /// <summary>A raiz considera todas as jogadas; a largura só vale abaixo dela.</summary>
    public (int Move, float Value) Choose(BlindState state, int depth)
    {
        var moves = new byte[32];
        var count = Candidates.Fill(state, moves, 0);
        if (count == 1)
            return (moves[0], 0);

        salt = (ulong)Interlocked.Increment(ref generations) * 0xD6E8FEB86659FD93;
        table = UseTable && depth > TableDepth ? TranspositionTable.Rent() : null;
        try
        {
            var threads = depth < 10 ? 1 : Math.Min(Threads, count);
            while (workers.Count < Math.Max(1, threads))
                workers.Add(new(this));
            for (int i = 0; i < threads; i++)
                workers[i].Reset(state);

            // A busca rasa ordena a raiz, e a primeira jogada dá a janela das outras.
            var order = new float[count];
            for (int i = 0; i < count; i++)
                order[i] = -workers[0].Run(moves[i], Math.Min(depth, 2), -Limit);
            Array.Sort(order, moves, 0, count);

            best = (-1, float.NegativeInfinity);
            Try(workers[0], moves, 0, depth);
            var next = 0;
            void Drain(int worker)
            {
                for (int i; (i = Interlocked.Increment(ref next)) < count;)
                    Try(workers[worker], moves, i, depth);
            }
            if (threads == 1)
                Drain(0);
            else
            {
                try { Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, Drain); }
                catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
                {
                    throw new OperationCanceledException(token);
                }
            }
            return (moves[best.Index], best.Value);
        }
        finally
        {
            if (table is not null)
                TranspositionTable.Return(table);
        }
    }

    void Try(Worker worker, byte[] moves, int index, int depth)
    {
        float low;
        lock (gate)
            low = Pruning ? MathF.Max(-Limit, best.Value) : -Limit;
        var value = worker.Run(moves[index], depth, low);
        lock (gate)
            if (value > best.Value)
                best = (index, value);
    }

    sealed class Worker(BlindSearch search)
    {
        readonly BlindState state = new();
        readonly int width = search.Width;
        TranspositionTable? table;
        ulong salt;
        int sign;

        public long Nodes { get; private set; }

        public void Reset(BlindState source)
        {
            state.CopyFrom(source);
            (table, salt) = (search.table, search.salt);
            sign = state.MyClan == 0 ? 1 : -1;
        }

        public float Run(int move, int depth, float low)
        {
            state.Apply(move);
            var value = Visit(move < Deck.Size ? depth - 1 : depth, low, Limit);
            state.Undo();
            return value;
        }

        float Visit(int depth, float alpha, float beta)
        {
            if ((++Nodes & 4095) == 0)
                search.Token.ThrowIfCancellationRequested();
            if (state.IsOver)
                return sign * Evaluator.Final(state.Difference);
            if (depth <= 0 && !state.IsAsking)
                return sign * Expectation.Evaluate(state);

            var (low, high) = (alpha, beta);
            ulong key = 0;
            var stored = table is not null && depth >= TableDepth;
            if (stored)
            {
                key = state.Key() ^ salt;
                if (table!.TryGet(key, depth, out var known, out var bound)
                    && (bound == Bound.Exact || bound == Bound.Lower && known >= beta
                        || bound == Bound.Upper && known <= alpha))
                    return known;
            }

            Span<byte> moves = stackalloc byte[32];
            var count = Candidates.Fill(state, moves, width);
            var maximizing = state.ActorClan == state.MyClan;
            var value = maximizing ? float.NegativeInfinity : float.PositiveInfinity;
            if (search.Weighted && !state.ActorIsMe && count > 1)
            {
                Span<float> values = stackalloc float[count];
                Span<float> chances = stackalloc float[count];
                for (int i = 0; i < count; i++)
                {
                    int move = moves[i];
                    chances[i] = state.ChanceOf(move);
                    state.Apply(move);
                    values[i] = Visit(move < Deck.Size ? depth - 1 : depth, -Limit, Limit);
                    state.Undo();
                }
                values.Sort(chances);
                if (maximizing)
                {
                    values.Reverse();
                    chances.Reverse();
                }
                float total = 0, left = 1;
                for (int i = 0; i < count - 1; i++)
                {
                    total += left * chances[i] * values[i];
                    left *= 1 - chances[i];
                }
                total += left * values[count - 1];
                if (stored)
                    table!.Set(key, depth, total, Bound.Exact);
                return total;
            }

            for (int i = 0; i < count; i++)
            {
                var move = moves[i];
                state.Apply(move);
                var child = Visit(move < Deck.Size ? depth - 1 : depth, alpha, beta);
                state.Undo();
                if (maximizing)
                {
                    value = MathF.Max(value, child);
                    alpha = MathF.Max(alpha, value);
                }
                else
                {
                    value = MathF.Min(value, child);
                    beta = MathF.Min(beta, value);
                }
                if (search.Pruning && alpha >= beta)
                    break;
            }

            if (stored)
                table!.Set(key, depth, value, value >= high ? Bound.Lower : value <= low ? Bound.Upper : Bound.Exact);
            return value;
        }
    }

    int Width => width;
    CancellationToken Token => token;
}

/// <summary>
/// Quantos pontos cada time deve fazer se o jogo continuasse: capturado, mais a vasa na mesa, mais o peso
/// das cartas por jogar. Os pesos vêm prontos do BlindState; aqui só há contas.
/// </summary>
public static class Expectation
{
    public static float Evaluate(BlindState state)
    {
        var future = state.Future;
        var goldPower = (future & 0xFFFF) / 64f;
        var redPower = (future >> 16 & 0xFFFF) / 64f;
        var handPoints = (float)(future >> 32 & 0xFF);
        var goldHome = (future >> 40 & 0xFF) / 16f;
        var redHome = (future >> 48 & 0xFF) / 16f;
        var goldAway = (future >> 56 & 7) - goldHome;
        var redAway = (future >> 59 & 7) - redHome;
        var control = 0.5f + 0.45f * (goldPower - redPower) / (goldPower + redPower + 6);

        uint disputed = state.Pot;
        var fused = false;
        int best = -1, strength = -1;
        for (int i = 0; i < state.TableCount; i++)
        {
            var card = state.TableCard(i);
            disputed |= 1u << card;
            fused |= (FastState.Fusions >> card & 1) != 0;
            if (FastState.Strength(card) > strength)
                (best, strength) = (card, FastState.Strength(card));
        }

        var disputedGold = control;
        if (best >= 0 && !fused)
        {
            var above = strength == 0 ? 0x3FFu : (1u << 6 - strength) - 1;
            var threats = BitOperations.PopCount((state.Mine | state.Pool) & above << (best < 14 ? 14 : 0));
            var hold = 1 - (4 - state.TableCount) / 4f * threats / (threats + 1.2f);
            disputedGold = best < 14 ? hold : 1 - hold;
        }
        // Vasa final anulada: o que está em disputa se perde.
        var alive = fused && state.Trick == GameState.TrickCount - 1 ? 0f : 1f;
        var points = FastState.Points(disputed) * alive;
        var tilt = state.OwnClanOnly ? 0f : 0.15f;

        var gold = (FastState.Points(state.GoldCaptured) + points * disputedGold + handPoints * control)
            * (FastState.GoldMultiplier(state.GoldCaptured)
                + FastState.GoldMultiplier(disputed) * disputedGold * alive
                + goldHome * Share(control + tilt) + goldAway * Share(control - tilt));
        var red = (FastState.Points(state.RedCaptured) + points * (1 - disputedGold) + handPoints * (1 - control))
            * (FastState.RedMultiplier(state.RedCaptured)
                + FastState.RedMultiplier(disputed) * (1 - disputedGold) * alive
                + redHome * Share(1 - control + tilt) + redAway * Share(1 - control - tilt));
        return (gold - red) / (MathF.Abs(gold - red) + 60);
    }

    static float Share(float value) => Math.Clamp(value, 0.05f, 0.95f);
}

/// <summary>O jogador que usa a busca sem sorteio.</summary>
public sealed class BlindBot(AiModel model, CancellationToken token = default, int threads = 1) : IBot, ITimedBot
{
    readonly BlindSearch search = new(model.Width, token) { Threads = threads, Weighted = model.Worlds == 1 };
    readonly BlindState state = new();

    public long Nodes => search.Nodes;
    public TimeSpan Elapsed { get; private set; }
    public int Decisions { get; private set; }

    public Move Choose(PlayerView view, IReadOnlyList<Move> moves)
    {
        if (moves.Count == 1)
            return moves[0];

        var start = Stopwatch.GetTimestamp();
        state.Load(view);
        var (code, _) = search.Choose(state, model.Depth);
        Elapsed += Stopwatch.GetElapsedTime(start);
        Decisions++;
        var partner = Seats.Partner(view.Seat);
        return moves.First(move => code switch
        {
            BlindState.AskFriend => move is AskPlayer ask && ask.Seat == partner,
            BlindState.AskRival => move is AskPlayer ask && ask.Seat != partner,
            _ => move is PlayCard play && play.Card.Id == code
        });
    }
}
