using System.Diagnostics;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>Compara configurações da busca nas mesmas posições: --bench [profundidades...].</summary>
public static class Benchmark
{
    public static void Run(int[] depths)
    {
        Console.WriteLine($"{Environment.ProcessorCount} processadores lógicos");
        foreach (var play in Enum.GetValues<PlayRule>())
            foreach (var depth in depths)
            {
                Console.WriteLine($"{play}, profundidade {depth}, 8 mundos");
                Measure(new(Evaluator.Create(EvaluatorKind.Strategist)) { UseTable = true }, play, 6, 10);
                double baseline = 0;
                foreach (var (name, use, from, threads) in new[]
                {
                    ("sem tabela", (bool?)false, 2, 1), ("com tabela", true, 2, 1),
                    ("paralelo sem tabela", false, 2, Environment.ProcessorCount - 1),
                    ("paralelo com tabela", true, 2, Environment.ProcessorCount - 1),
                    ("como no jogo", null, 2, Environment.ProcessorCount - 1)
                })
                {
                    var search = new Search(Evaluator.Create(EvaluatorKind.Strategist))
                    { UseTable = use, TableDepth = from, Threads = threads };
                    Measure(search, play, Math.Min(depth, 6), 2);
                    var (nodes, hits) = (search.Nodes, search.Hits);
                    var ms = Measure(search, play, depth, 10);
                    nodes = search.Nodes - nodes;
                    hits = search.Hits - hits;
                    if (baseline == 0)
                        baseline = ms;
                    Console.WriteLine($"  {name,-20} {ms,9:0.0} ms  {baseline / ms,6:0.00}x  {nodes / 1e6,8:0.00} Mnós  {hits / 1e6,7:0.00} M acertos");
                }
            }
    }

    static double Measure(Search search, PlayRule play, int depth, int positions)
    {
        var total = TimeSpan.Zero;
        for (int seed = 0; seed < positions; seed++)
        {
            var random = new Random(seed);
            var game = new GameState(new(play, LeadRule.Winner), random);
            for (int i = 0; i < seed; i++) // aberturas e meios de jogo
            {
                var moves = game.LegalMoves();
                game.Apply(moves[random.Next(moves.Count)]);
            }
            FastState[] worlds = [.. Enumerable.Range(0, 8).Select(_ => new FastState())];
            foreach (var world in worlds)
                world.Load(game.ViewFor(game.Actor), random);
            var start = Stopwatch.GetTimestamp();
            search.Choose(worlds, depth);
            total += Stopwatch.GetElapsedTime(start);
        }
        return total.TotalMilliseconds / positions;
    }
}
