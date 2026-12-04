using System.Collections.Concurrent;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// Torneio Monte Carlo em segundo plano: sorteia confrontos e distribuições. Cada distribuição é jogada
/// duas vezes com os lados trocados, para a sorte das cartas não favorecer ninguém.
/// </summary>
public sealed class Tournament
{
    readonly ModelStore store;
    readonly IReadOnlyList<AiModel> models;
    readonly Variant variant;
    readonly CancellationTokenSource source = new();
    readonly ConcurrentDictionary<string, (double Ms, long Decisions, long Nodes)> costs = [];
    readonly int[] scheduled;
    readonly Lock gate = new();
    int reserved, finished;

    public Tournament(ModelStore store, IReadOnlyList<AiModel> models, Variant variant, int games)
    {
        if (models.Count < 2)
            throw new ArgumentException("Um torneio precisa de 2 modelos.", nameof(models));

        this.store = store;
        this.models = models;
        this.variant = variant;
        Total = games + games % 2;
        scheduled = new int[models.Count];
        var workers = Math.Max(1, Environment.ProcessorCount - 2);
        Completion = Task.WhenAll(Enumerable.Range(0, workers)
            .Select(_ => Task.Factory.StartNew(Work, TaskCreationOptions.LongRunning)))
            .ContinueWith(task =>
            {
                store.Save();
                Error = task.Exception?.GetBaseException().Message;
            });
    }

    public int Total { get; }
    public int Finished => Volatile.Read(ref finished);
    public Task Completion { get; }
    public string? Error { get; private set; }

    public void Stop() => source.Cancel();

    /// <summary>Milissegundos por decisão e nós por segundo de um modelo neste torneio.</summary>
    public (double Ms, double NodesPerSecond) CostOf(AiModel model)
        => costs.TryGetValue(model.Key, out var c) && c.Decisions > 0
            ? (c.Ms / c.Decisions, c.Nodes / Math.Max(0.001, c.Ms / 1000)) : default;

    void Work()
    {
        var random = new Random();
        try
        {
            while (!source.IsCancellationRequested && Reserve(random) is var (a, b))
            {
                var rules = (variant.Rules is null
                    ? Variant.All[random.Next(1, Variant.All.Count)] : variant).Rules!;
                var seed = random.Next();
                var results = (Play(a, b, rules, seed, random), -Play(b, a, rules, seed, random));
                // O par entra junto: uma parada no meio não deixa lados desiguais.
                store.Record(variant.Key, a, b, results.Item1);
                store.Record(variant.Key, a, b, results.Item2);
                Interlocked.Add(ref finished, 2);
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            source.Cancel();
            throw;
        }
    }

    /// <summary>O modelo menos escalado contra um rival sorteado.</summary>
    (AiModel, AiModel)? Reserve(Random random)
    {
        lock (gate)
        {
            if (reserved >= Total)
                return null;
            reserved += 2;
            var fewest = scheduled.Min();
            int[] candidates = [.. Enumerable.Range(0, models.Count).Where(i => scheduled[i] == fewest)];
            var first = candidates[random.Next(candidates.Length)];
            var second = (first + random.Next(1, models.Count)) % models.Count;
            scheduled[first]++;
            scheduled[second]++;
            return (models[first], models[second]);
        }
    }

    /// <summary>Joga com a primeira dupla nos assentos 0 e 2. Devolve 1, 0 ou -1 para ela.</summary>
    int Play(AiModel first, AiModel second, Rules rules, int seed, Random random)
    {
        var state = new GameState(rules, new Random(seed));
        // Um bot por dupla basta: ele não guarda estado entre jogadas.
        IBot[] bots = [first.CreateBot(random, source.Token), second.CreateBot(random, source.Token)];
        while (!state.IsOver)
        {
            source.Token.ThrowIfCancellationRequested();
            state.Apply(bots[state.Actor % 2].Choose(state.ViewFor(state.Actor), state.LegalMoves()));
        }

        for (int i = 0; i < 2; i++)
            if (bots[i] is ITimedBot bot)
                costs.AddOrUpdate((i == 0 ? first : second).Key,
                    (bot.Elapsed.TotalMilliseconds, bot.Decisions, bot.Nodes),
                    (_, c) => (c.Ms + bot.Elapsed.TotalMilliseconds, c.Decisions + bot.Decisions, c.Nodes + bot.Nodes));
        return state.Winner is not Clan winner ? 0 : winner == state.ClanOf(0) ? 1 : -1;
    }
}
