using System.Diagnostics;
using System.Globalization;
using System.Text;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// Sensibilidade à sorte: cada distribuição (seed) é jogada com os lados trocados e repetida, mudando só
/// a aleatoriedade dos bots. Separa o quanto o resultado vem das cartas, do modelo e do acaso das jogadas.
/// --luck seeds repetições variante(0 = as 4) [A:B ...], modelos como no --duel.
/// </summary>
public static class LuckStudy
{
    /// <summary>Uma partida: lado 0 tem A com as mãos douradas.</summary>
    public readonly record struct Game(int Seed, int Side, int Rep, int Gold, int Red)
    {
        public int Margin => Gold - Red;
        /// <summary>1 se A venceu, 0,5 empate, 0 derrota.</summary>
        public double AWin => Margin == 0 ? 0.5 : (Margin > 0) == (Side == 0) ? 1 : 0;
        public double GoldWin => Margin == 0 ? 0.5 : Margin > 0 ? 1 : 0;
    }

    static readonly string[] cheap = ["Random:Strategist-1-8", "Strategist-1-8:Strategist-6-8", "Strategist-1-8:Strategist-1-8"];

    public static void Run(int seeds, int reps, int variant, string[] pairs, string folder = "resultados/sorte")
    {
        Directory.CreateDirectory(folder);
        var variants = variant == 0 ? Variant.All.Skip(1) : [Variant.All[variant]];
        foreach (var mode in variants)
            foreach (var pair in pairs.Length == 0 ? cheap : pairs)
            {
                var parts = pair.Split(':');
                var (a, b) = (TournamentCli.Parse(parts[0]), TournamentCli.Parse(parts[1]));
                var start = Stopwatch.GetTimestamp();
                var games = Play(mode.Rules!, a, b, seeds, reps);
                var elapsed = Stopwatch.GetElapsedTime(start);
                var name = $"{mode.Key}_{parts[0]}_vs_{parts[1]}.csv";
                Save(Path.Combine(folder, name), games);
                Console.WriteLine($"\n== {mode.Label} · A = {a.Label} · B = {b.Label} · {games.Length} partidas em {elapsed.TotalSeconds:0} s");
                Report(mode.Rules!, games, reps);
            }
    }

    public static Game[] Play(Rules rules, AiModel a, AiModel b, int seeds, int reps)
    {
        var games = new Game[seeds * 2 * reps];
        Parallel.For(0, games.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, i =>
        {
            var (seed, side, rep) = (i / (2 * reps), i / reps % 2, i % reps);
            var random = new Random(unchecked(seed * 1_000_003 + side * 7_919 + rep * 104_729 + 17));
            var state = new GameState(rules, new Random(seed));
            // Os assentos 0 e 2 são dourados; no lado 1 é B quem joga com eles.
            IBot[] bots = side == 0 ? [a.CreateBot(random), b.CreateBot(random)] : [b.CreateBot(random), a.CreateBot(random)];
            while (!state.IsOver)
                state.Apply(bots[state.Actor % 2].Choose(state.ViewFor(state.Actor), state.LegalMoves()));
            games[i] = new(seed, side, rep, state.ScoreOf(Clan.Gold).Total, state.ScoreOf(Clan.Red).Total);
        });
        return games;
    }

    static void Save(string file, Game[] games)
    {
        var text = new StringBuilder("seed,lado,rep,ouro,vermelho\n");
        foreach (var g in games)
            text.Append(CultureInfo.InvariantCulture, $"{g.Seed},{g.Side},{g.Rep},{g.Gold},{g.Red}\n");
        File.WriteAllText(file, text.ToString());
    }

    static void Report(Rules rules, Game[] games, int reps)
    {
        var seeds = games.GroupBy(g => g.Seed).Select(s => s.ToArray()).ToArray();
        var pA = games.Average(g => g.AWin);
        var gold = games.Average(g => g.GoldWin);
        Console.WriteLine($"A vence {pA:P1} · ouro vence {gold:P1} · margem média de A {games.Average(g => g.Side == 0 ? g.Margin : -g.Margin):+0.0;-0.0} pontos");

        // Por seed: se as cartas não importassem, ouro venceria perto de 50% em todas; muita seed perto de
        // 0% ou 100% é sorte. A vitória de A por seed mostra se a força se mantém em todas as distribuições.
        Console.WriteLine("Por seed, em faixas de 10%:      0-10 ...                     ... 90-100");
        Console.WriteLine("  P(ouro vence) " + Histogram(seeds.Select(s => s.Average(g => g.GoldWin))));
        Console.WriteLine("  P(A vence)    " + Histogram(seeds.Select(s => s.Average(g => g.AWin))));

        // Decididas: o mesmo lado vence 90% ou mais com as duas atribuições.
        int byColor = 0, byModel = 0;
        var extremes = new List<(int Seed, double Gold)>();
        foreach (var s in seeds)
        {
            var g0 = s.Where(g => g.Side == 0).Average(g => g.GoldWin);
            var g1 = s.Where(g => g.Side == 1).Average(g => g.GoldWin);
            if (g0 >= 0.9 && g1 >= 0.9 || g0 <= 0.1 && g1 <= 0.1)
            {
                byColor++;
                extremes.Add((s[0].Seed, (g0 + g1) / 2));
            }
            var a0 = s.Where(g => g.Side == 0).Average(g => g.AWin);
            var a1 = s.Where(g => g.Side == 1).Average(g => g.AWin);
            if (a0 >= 0.9 && a1 >= 0.9 || a0 <= 0.1 && a1 <= 0.1)
                byModel++;
        }
        Console.WriteLine($"Seeds decididas pela cor {100.0 * byColor / seeds.Length:0.0}% · pelo modelo {100.0 * byModel / seeds.Length:0.0}% (≥ 90% nos dois lados)");

        // Margem dourada = cartas da seed + força (sinal pelo lado) + interação + acaso das jogadas.
        var skill = games.Average(g => g.Side == 0 ? g.Margin : -g.Margin);
        var bias = games.Average(g => (double)g.Margin);
        var noise = seeds.SelectMany(s => s.GroupBy(g => g.Side)).Average(c => Variance(c.Select(g => (double)g.Margin)));
        var dealMeans = seeds.Select(s => s.Average(g => (double)g.Margin)).ToArray();
        var cellSkill = seeds.Select(s => (s.Where(g => g.Side == 0).Average(g => (double)g.Margin)
            - s.Where(g => g.Side == 1).Average(g => (double)g.Margin)) / 2).ToArray();
        var deal = Math.Max(0, Variance(dealMeans) - noise / (2 * reps));
        var interaction = Math.Max(0, Variance(cellSkill) - noise / (2 * reps));
        var total = deal + skill * skill + interaction + noise;
        Console.WriteLine($"Variância da margem: cartas {deal / total:P0} · modelo {skill * skill / total:P0} · "
            + $"interação {interaction / total:P0} · acaso das jogadas {noise / total:P0}");
        Console.WriteLine($"Em pontos: as cartas valem ±{Math.Sqrt(deal):0.0}, o modelo {skill:+0.0;-0.0}, o acaso ±{Math.Sqrt(noise):0.0} (viés do ouro {bias:+0.0;-0.0})");

        foreach (var (seed, share) in extremes.OrderBy(e => Math.Abs(e.Gold - 0.5)).TakeLast(2))
            Console.WriteLine($"  seed {seed}: ouro vence {share:P0} · {Hands(rules, seed)}");
    }

    /// <summary>As mãos de uma seed: assentos 0 e 2 dourados, 1 e 3 vermelhos.</summary>
    public static string Hands(Rules rules, int seed)
    {
        var state = new GameState(rules, new Random(seed));
        static string Name(GameCard c) => (c.Clan == Clan.Gold ? "o" : "v")
            + (c.IsFusion ? "F" : c.Multiplier > 0 ? $"×{c.Multiplier}" : c.Strength == 1 ? $"1({c.Points})" : $"{c.Strength}");
        return $"começa {state.Leader} | " + string.Join(" | ", Enumerable.Range(0, Seats.Count)
            .Select(s => $"{s}: " + string.Join(" ", state.Hand(s).OrderBy(c => c.Id).Select(Name))));
    }

    static string Histogram(IEnumerable<double> shares)
    {
        var bins = new int[10];
        var count = 0;
        foreach (var p in shares)
        {
            bins[Math.Min(9, (int)(p * 10))]++;
            count++;
        }
        return string.Join(" ", bins.Select(b => $"{100.0 * b / count,4:0}%"));
    }

    static double Variance(IEnumerable<double> values)
    {
        var list = values as IList<double> ?? [.. values];
        if (list.Count < 2)
            return 0;
        var mean = list.Average();
        return list.Sum(v => (v - mean) * (v - mean)) / (list.Count - 1);
    }

    static double Sd(IEnumerable<double> values) => Math.Sqrt(Variance(values));
}
