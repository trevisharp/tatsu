using System.Diagnostics;
using System.Numerics;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// A avaliação do Mestre: quantos pontos cada time deve fazer se o jogo continuasse.
/// Pontos e multiplicadores ainda em jogo são divididos pelas vasas restantes, e cada time ganha a sua
/// parte das vasas pela proporção de cartas fortes (força maior que 2). Cada fusão em jogo anula uma vasa.
/// Cartas fortes do rival na minha mão não contam: eu escolho quando entram.
/// </summary>
public static class MasterEvaluation
{
    public static float Evaluate(MasterState state)
    {
        var remaining = GameState.TrickCount - state.Trick;
        if (remaining <= 0)
            return Evaluator.Final(state.Difference);

        var unplayed = state.Unplayed;
        var fusions = BitOperations.PopCount(unplayed & MasterState.Fusions);
        var decided = Math.Max(0, remaining - fusions);
        float perTrick = (state.Avail + state.TablePoints) / (float)remaining;

        // Controlar cartas altas do rival permite fingir que elas não existem.
        var controlled = state.Mine & (state.MyClan == 0 ? FastState.Red : FastState.Gold);
        var gold = BitOperations.PopCount(unplayed & MasterState.Strong & FastState.Gold & ~controlled);
        var red = BitOperations.PopCount(unplayed & MasterState.Strong & FastState.Red & ~controlled);
        var goldWins = decided * (gold + 0.5f) / (gold + red + 1);
        var redWins = decided - goldWins;

        var goldMultipliers = (FastState.GoldMultiplier(unplayed) + state.TableGoldMultiplier) / (float)remaining;
        var redMultipliers = (FastState.RedMultiplier(unplayed) + state.TableRedMultiplier) / (float)remaining;
        var goldScore = (state.Points(0) + perTrick * goldWins) * (state.Multiplier(0) + goldMultipliers * goldWins);
        var redScore = (state.Points(1) + perTrick * redWins) * (state.Multiplier(1) + redMultipliers * redWins);
        var difference = goldScore - redScore;
        return difference / (MathF.Abs(difference) + 60);
    }
}

/// <summary>
/// A ordem em que cada jogador considera as cartas, pela posição na mesa: quem abre é conservador, o
/// terceiro e o último jogam pelo valor da mesa e por quem a está fazendo. A mesma nota serve para
/// todos; a posição muda os pesos.
/// </summary>
public readonly ref struct MasterOrdering
{
    readonly MasterState state;
    readonly int team, position, best, strength, bestTeam, future;
    readonly bool fused;
    readonly float value;

    public MasterOrdering(MasterState state)
    {
        this.state = state;
        team = state.ClanOf(state.Turn);
        position = state.TableCount;
        best = state.Best;
        strength = best < 0 ? -1 : MasterState.Strength(best);
        bestTeam = best < 0 ? -1 : MasterState.ColorOf(best);
        fused = state.Fused;
        value = state.TablePoints + 4 * (state.TableGoldMultiplier + state.TableRedMultiplier);
        // Força futura: cartas fortes do meu time menos as do rival, menos as fusões em jogo.
        var unplayed = state.Unplayed;
        var mine = BitOperations.PopCount(unplayed & MasterState.Strong & (team == 0 ? FastState.Gold : FastState.Red));
        var theirs = BitOperations.PopCount(unplayed & MasterState.Strong & (team == 0 ? FastState.Red : FastState.Gold));
        future = mine - theirs - BitOperations.PopCount(unplayed & MasterState.Fusions);
    }

    public float Score(int card)
    {
        var color = MasterState.ColorOf(card);
        var force = MasterState.Strength(card);
        var points = MasterState.CardPoints(card);
        var multiplier = MasterState.CardMultiplier(card);
        // Numa mesa anulada tudo vai para o acumulado: gasta o mínimo.
        if (fused)
            return -points - 3 * multiplier - (color == team ? 0.5f * force : 0);

        if ((MasterState.Fusions >> card & 1) != 0)
        {
            if (position == 0)
                return future < 0 ? -3 : -9;
            var losing = bestTeam >= 0 && bestTeam != team;
            // Anular só compensa se o futuro promete levar o acumulado.
            if (losing)
                return future >= 0 ? 0.9f * value - 1 : 0.4f * value - 3;
            return -value - 4;
        }

        var beats = force > strength;
        var top = beats ? force : strength;
        var winner = beats ? color : bestTeam;
        float hold = 1;
        if (position < 3)
        {
            // Ameaças: cartas não jogadas do outro time que superam a que faz a mesa.
            var threats = 0;
            var others = state.Unplayed & ~(1u << card) & (winner == 0 ? FastState.Red : FastState.Gold);
            for (var rest = others; rest != 0; rest &= rest - 1)
                if (MasterState.Strength(BitOperations.TrailingZeroCount(rest)) > top)
                    threats++;
            hold = 1 - (3 - position) / 3f * threats / (threats + 1f);
        }
        var ours = winner == team ? hold : 1 - hold;
        var gain = value + points + (color == team ? 4 * multiplier : 0);
        var loss = value + points + (color != team ? 4 * multiplier : 0);
        var score = ours * gain - (1 - ours) * loss;
        // Força do meu clã gasta à toa, sobretudo quando o parceiro já faz a mesa.
        if (color == team && force >= 2)
            score -= 0.4f * force * (beats && bestTeam == team ? 2 : 1);
        // Quem abre a mesa prefere força e pontos baixos.
        if (position == 0)
            score -= 0.5f * force + 0.4f * points;
        return score;
    }
}

/// <summary>Variações do modelo de incerteza, para comparar com o padrão da especificação.</summary>
[Flags]
public enum MasterOptions
{
    None = 0,
    /// <summary>Rival joga a melhor carta pela chance de tê-la, e não sempre a melhor que existe.</summary>
    WeightedRivals = 1,
    /// <summary>Parceiro pode ter qualquer carta, e não só as piores.</summary>
    PartnerAny = 2,
    /// <summary>Parceiro joga a melhor carta pela chance de tê-la (implica PartnerAny).</summary>
    WeightedPartner = 4
}

/// <summary>Os parâmetros do Mestre.</summary>
public readonly record struct MasterSettings(int Depth, int Edge, int Middle, int Endgame, int Threads = 1,
    MasterOptions Options = MasterOptions.None);

/// <summary>
/// Minimax com alpha-beta, Zobrist e tabela de transposição sobre o MasterState. Eu jogo a minha mão;
/// um rival joga a melhor carta entre todas as que pode ter; meu parceiro tem as piores cartas que pode
/// ter, mas joga a melhor delas. A busca vai até o fim de uma vasa dentro da profundidade, e até o fim
/// do jogo quando restam poucas cartas.
/// </summary>
public sealed class MasterSearch(MasterSettings settings, CancellationToken token = default)
{
    const float Limit = 1;
    const int TableDepth = 2, NoMove = 31;
    /// <summary>Do pior ao melhor para quem tem: os uns baratos, o 2, os multiplicadores, até o 6.</summary>
    static readonly int[] worst = [5, 6, 4, 7, 10, 8, 9, 11, 3, 12, 2, 13, 1, 0];
    static long generations;

    readonly List<Worker> workers = [];
    readonly Lock gate = new();
    TranspositionTable table = null!;
    ulong salt;
    (int Move, float Value) best;

    CancellationToken Token => token;
    public bool Pruning { get; init; } = true;
    public bool UseTable { get; init; } = true;
    public long Nodes => workers.Sum(w => w.Nodes);

    /// <summary>Quantas cartas a busca olha a partir deste estado.</summary>
    public int HorizonOf(MasterState state)
    {
        var left = BitOperations.PopCount(state.Unplayed);
        if (left <= settings.Endgame)
            return left;
        // Até o fim de uma vasa: a atual e as seguintes que couberem na profundidade.
        var current = Seats.Count - state.TableCount;
        return current + Math.Max(0, (settings.Depth - current) / Seats.Count) * Seats.Count;
    }

    public (int Move, float Value) Choose(MasterState state)
    {
        Span<byte> buffer = stackalloc byte[32];
        var count = 0;
        for (var rest = state.Mine; rest != 0; rest &= rest - 1)
            buffer[count++] = (byte)BitOperations.TrailingZeroCount(rest);
        if (count == 1)
            return (buffer[0], 0);

        var ordering = new MasterOrdering(state);
        var scores = new float[count];
        var moves = buffer[..count].ToArray();
        for (int i = 0; i < count; i++)
            scores[i] = -ordering.Score(moves[i]);
        Array.Sort(scores, moves);

        var horizon = HorizonOf(state);
        salt = (ulong)Interlocked.Increment(ref generations) * 0x9E3779B97F4A7C15;
        table = TranspositionTable.Rent();
        try
        {
            var threads = Math.Clamp(settings.Threads, 1, count);
            while (workers.Count < threads)
                workers.Add(new(this));
            for (int i = 0; i < threads; i++)
                workers[i].Reset(state);

            best = (moves[0], float.NegativeInfinity);
            Try(workers[0], moves[0], horizon);
            var next = 0;
            void Drain(int worker)
            {
                for (int i; (i = Interlocked.Increment(ref next)) < count;)
                    Try(workers[worker], moves[i], horizon);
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
            return best;
        }
        finally
        {
            TranspositionTable.Return(table);
        }
    }

    void Try(Worker worker, int move, int horizon)
    {
        float low;
        lock (gate)
            low = Pruning ? MathF.Max(-Limit, best.Value) : -Limit;
        var value = worker.Run(move, horizon, low);
        lock (gate)
            if (value > best.Value)
                best = (move, value);
    }

    /// <summary>As cartas que o jogador da vez considera, já em ordem e limitadas pela largura.</summary>
    public int Candidates(MasterState state, Span<byte> output, int first = NoMove)
    {
        var actor = state.Turn;
        uint cards;
        if (actor == state.Me)
            cards = state.Mine;
        else if (state.ClanOf(actor) != state.MyClan)
            cards = state.Hidden & state.ColorsOf(actor);
        else if ((settings.Options & (MasterOptions.PartnerAny | MasterOptions.WeightedPartner)) != 0)
            cards = state.Hidden & state.ColorsOf(actor);
        else
        {
            // O parceiro tem as piores cartas que pode ter, quantas tiver de cada clã.
            cards = 0;
            var hidden = state.Hidden;
            for (int clan = 0; clan < 2; clan++)
                for (int i = 0, need = state.CountOf(actor, clan); need > 0 && i < worst.Length; i++)
                    if ((hidden >> worst[i] + 14 * clan & 1) != 0)
                    {
                        cards |= 1u << worst[i] + 14 * clan;
                        need--;
                    }
        }

        var position = state.TableCount;
        var width = position is 0 or 3 ? settings.Edge : settings.Middle;
        var ordering = new MasterOrdering(state);
        Span<float> scores = stackalloc float[32];
        var count = 0;
        for (var rest = cards; rest != 0; rest &= rest - 1)
        {
            var card = BitOperations.TrailingZeroCount(rest);
            output[count] = (byte)card;
            scores[count++] = card == first ? float.NegativeInfinity : -ordering.Score(card);
        }
        scores[..count].Sort(output[..count]);
        return Math.Min(count, width);
    }

    MasterSettings settings => settingsValue;
    readonly MasterSettings settingsValue = settings;

    sealed class Worker(MasterSearch search)
    {
        readonly MasterState state = new();
        int sign;

        public long Nodes { get; private set; }

        public void Reset(MasterState source)
        {
            state.CopyFrom(source);
            sign = state.MyClan == 0 ? 1 : -1;
        }

        /// <summary>
        /// Quem decide joga a carta que prefere entre as que tiver: a melhor com a chance de tê-la, senão
        /// a segunda, e assim por diante; o que sobra da chance vai para a última.
        /// </summary>
        float Average(Span<byte> moves, int left, bool maximizing)
        {
            Span<float> values = stackalloc float[moves.Length];
            Span<float> chances = stackalloc float[moves.Length];
            var seat = state.Turn;
            for (int i = 0; i < moves.Length; i++)
            {
                int card = moves[i];
                var clan = MasterState.ColorOf(card);
                chances[i] = Math.Min(1f, state.CountOf(seat, clan)
                    / (float)BitOperations.PopCount(state.Hidden & (clan == 0 ? FastState.Gold : FastState.Red)));
                state.Apply(card);
                values[i] = Visit(left - 1, -Limit, Limit);
                state.Undo();
            }
            values.Sort(chances);
            if (maximizing)
            {
                values.Reverse();
                chances.Reverse();
            }
            float total = 0, rest = 1;
            for (int i = 0; i < moves.Length - 1; i++)
            {
                total += rest * chances[i] * values[i];
                rest *= 1 - chances[i];
            }
            return total + rest * values[^1];
        }

        public float Run(int move, int horizon, float low)
        {
            state.Apply(move);
            var value = Visit(horizon - 1, low, Limit);
            state.Undo();
            return value;
        }

        float Visit(int left, float alpha, float beta)
        {
            if ((++Nodes & 4095) == 0)
                search.Token.ThrowIfCancellationRequested();
            if (state.IsOver)
                return sign * Evaluator.Final(state.Difference);
            if (left <= 0)
                return sign * MasterEvaluation.Evaluate(state);

            var (low, high) = (alpha, beta);
            var stored = search.UseTable && left >= TableDepth;
            ulong key = 0;
            var known = NoMove;
            if (stored)
            {
                key = state.Key ^ search.salt;
                if (search.table.TryGet(key, left, out var found, out var bound, out known)
                    && (bound == Bound.Exact || bound == Bound.Lower && found >= beta
                        || bound == Bound.Upper && found <= alpha))
                    return found;
            }

            Span<byte> moves = stackalloc byte[32];
            var count = search.Candidates(state, moves, known);
            var maximizing = state.ClanOf(state.Turn) == state.MyClan;
            var options = search.settings.Options;
            if (!state.ActorIsMe && count > 1 && (maximizing ? (options & MasterOptions.WeightedPartner) != 0
                : (options & MasterOptions.WeightedRivals) != 0))
            {
                var mean = Average(moves[..count], left, maximizing);
                if (stored)
                    search.table.Set(key, left, mean, Bound.Exact);
                return mean;
            }
            var value = maximizing ? float.NegativeInfinity : float.PositiveInfinity;
            var chosen = NoMove;
            for (int i = 0; i < count; i++)
            {
                state.Apply(moves[i]);
                var child = Visit(left - 1, alpha, beta);
                state.Undo();
                if (maximizing ? child > value : child < value)
                    (value, chosen) = (child, moves[i]);
                if (maximizing)
                    alpha = MathF.Max(alpha, value);
                else beta = MathF.Min(beta, value);
                if (search.Pruning && alpha >= beta)
                    break;
            }

            if (stored)
                search.table.Set(key, left, value,
                    value >= high ? Bound.Lower : value <= low ? Bound.Upper : Bound.Exact, chosen);
            return value;
        }
    }
}

/// <summary>O jogador Mestre. Fora da variante "sua mão" ele joga como o Estrategista.</summary>
public sealed class MasterBot(AiModel model, Random random, CancellationToken token = default, int threads = 1) : IBot, ITimedBot
{
    readonly MasterSearch search = new(new(model.Depth, model.Width, model.Middle, model.Endgame, threads, (MasterOptions)model.Options), token);
    readonly MasterState state = new();
    SearchBot? fallback;

    public long Nodes => search.Nodes + (fallback?.Nodes ?? 0);
    public TimeSpan Elapsed { get; private set; }
    public int Decisions { get; private set; }

    public Move Choose(PlayerView view, IReadOnlyList<Move> moves)
    {
        if (view.Rules.Play != PlayRule.OwnHand)
            return (fallback ??= new(new(EvaluatorKind.Strategist, 4, 8), random, token, threads)).Choose(view, moves);
        if (moves.Count == 1)
            return moves[0];

        var start = Stopwatch.GetTimestamp();
        state.Load(view);
        var (card, _) = search.Choose(state);
        Elapsed += Stopwatch.GetElapsedTime(start);
        Decisions++;
        return moves.First(move => move is PlayCard play && play.Card.Id == card);
    }
}
