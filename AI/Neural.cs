using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// Uma fronteira de vasa como qualquer jogador a vê: as cartas que ainda não saíram, quantas de cada
/// cor cada jogador tem (os versos são públicos), placar, acumulado, vasa e quem começa. A rede não sabe
/// quem tem cada carta. As cores são trocadas para o time de quem começa ser sempre o dourado, e os
/// jogadores vêm na ordem de jogo a partir de quem começa: o time dele joga em primeiro e terceiro, e o
/// outro decide em último.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct Position(uint Unplayed, uint Counts,
    byte UsPoints, byte UsMultiplier, byte ThemPoints, byte ThemMultiplier,
    byte PotPoints, byte PotUs, byte PotThem, byte Trick)
{
    /// <summary>28 cartas e, por jogador e cor, a quantidade de 0 a 7 em um só bit.</summary>
    public const int Sparse = Deck.Size + 4 * 2 * 8, Dense = 10, Inputs = Sparse + Dense, MaxActive = Deck.Size + 8;

    static uint Swap(uint mask) => (mask & FastState.Gold) << 14 | mask >> 14;

    /// <summary>Monta a posição a partir das mãos por assento (só as cores delas entram) e do capturado.</summary>
    public static Position Of(ReadOnlySpan<uint> hands, int leader, int leaderClan, uint gold, uint red, uint pot, int trick)
    {
        uint unplayed = 0, counts = 0;
        for (int offset = 0; offset < 4; offset++)
        {
            var hand = hands[leader + offset & 3];
            if (leaderClan != 0)
                hand = Swap(hand);
            unplayed |= hand;
            counts |= (uint)(BitOperations.PopCount(hand & FastState.Gold) | BitOperations.PopCount(hand & FastState.Red) << 4) << 8 * offset;
        }
        var (us, them) = leaderClan == 0 ? (gold, red) : (red, gold);
        var swappedPot = leaderClan == 0 ? pot : Swap(pot);
        var swappedUs = leaderClan == 0 ? us : Swap(us);
        var swappedThem = leaderClan == 0 ? them : Swap(them);
        return new(unplayed, counts,
            (byte)FastState.Points(us), (byte)FastState.GoldMultiplier(swappedUs),
            (byte)FastState.Points(them), (byte)FastState.RedMultiplier(swappedThem),
            (byte)FastState.Points(pot), (byte)FastState.GoldMultiplier(swappedPot), (byte)FastState.RedMultiplier(swappedPot),
            (byte)trick);
    }

    public static Position Of(FastState world)
    {
        Span<uint> hands = [world.Hand(0), world.Hand(1), world.Hand(2), world.Hand(3)];
        var leader = world.Actor;
        return Of(hands, leader, world.ClanOf(leader), world.GoldCaptured, world.RedCaptured, world.Pot, world.Trick);
    }

    public static Position Of(GameState game)
    {
        static uint Mask(IEnumerable<GameCard> cards) => cards.Aggregate(0u, (mask, card) => mask | 1u << card.Id);
        Span<uint> hands = [Mask(game.Hand(0)), Mask(game.Hand(1)), Mask(game.Hand(2)), Mask(game.Hand(3))];
        return Of(hands, game.Leader, (int)game.ClanOf(game.Leader), Mask(game.Captured(Clan.Gold)),
            Mask(game.Captured(Clan.Red)), Mask(game.Pot), game.Trick);
    }

    /// <summary>As linhas ativas da primeira camada: cartas não jogadas e as quantidades por cor.</summary>
    public int Active(Span<int> rows)
    {
        var count = 0;
        for (var rest = Unplayed; rest != 0; rest &= rest - 1)
            rows[count++] = BitOperations.TrailingZeroCount(rest);
        for (int index = 0; index < 8; index++)
            rows[count++] = Deck.Size + 8 * index + (int)(Counts >> 4 * index & 15);
        return count;
    }

    public void DenseInto(Span<float> dense)
    {
        dense[0] = UsPoints / 30f;
        dense[1] = UsMultiplier / 6f;
        dense[2] = ThemPoints / 30f;
        dense[3] = ThemMultiplier / 6f;
        dense[4] = PotPoints / 30f;
        dense[5] = PotUs / 6f;
        dense[6] = PotThem / 6f;
        dense[7] = Trick / 7f;
        dense[8] = UsPoints * UsMultiplier / 180f;
        dense[9] = ThemPoints * ThemMultiplier / 180f;
    }
}

/// <summary>Uma posição e como o jogo terminou para o time de quem começava: 1, 0,5 ou 0.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct Sample(Position Position, float Target);

/// <summary>
/// Rede pequena que prevê se o time de quem começa a vasa vence. A primeira camada é esparsa: só as
/// linhas das cartas não jogadas e das quantidades são somadas, como no NNUE do xadrez.
/// </summary>
public sealed class Network
{
    const int Magic = 0x54415453;
    public readonly int H1, H2;
    public readonly float[] W1, B1, W2, B2, W3;
    public float B3;

    public Network(int h1, int h2, Random? random = null)
    {
        (H1, H2) = (h1, h2);
        W1 = new float[Position.Inputs * h1];
        B1 = new float[h1];
        W2 = new float[h1 * h2];
        B2 = new float[h2];
        W3 = new float[h2];
        if (random is null)
            return;
        // He: a variância compensa as 28 entradas ativas e a ReLU.
        void Fill(float[] weights, int fanIn)
        {
            var scale = MathF.Sqrt(6f / fanIn);
            for (int i = 0; i < weights.Length; i++)
                weights[i] = (random.NextSingle() * 2 - 1) * scale;
        }
        Fill(W1, Position.MaxActive + Position.Dense);
        Fill(W2, h1);
        Fill(W3, h2);
    }

    /// <summary>Probabilidade de o time de quem começa vencer.</summary>
    public float Predict(in Position position)
    {
        Span<float> h1 = stackalloc float[H1];
        Span<float> h2 = stackalloc float[H2];
        return Sigmoid(Forward(position, h1, h1, h2, h2));
    }

    public static float Sigmoid(float x) => 1 / (1 + MathF.Exp(-x));

    /// <summary>Devolve o logit; a1/a2 recebem as somas e h1/h2 as ativações (podem ser os mesmos).</summary>
    public float Forward(in Position position, Span<float> a1, Span<float> h1, Span<float> a2, Span<float> h2)
    {
        Span<int> rows = stackalloc int[Position.MaxActive];
        Span<float> dense = stackalloc float[Position.Dense];
        var count = position.Active(rows);
        position.DenseInto(dense);

        B1.CopyTo(a1);
        var w1 = W1.AsSpan();
        for (int i = 0; i < count; i++)
            Add(a1, w1.Slice(rows[i] * H1, H1));
        for (int d = 0; d < Position.Dense; d++)
            if (dense[d] != 0)
                AddScaled(a1, w1.Slice((Position.Sparse + d) * H1, H1), dense[d]);
        for (int j = 0; j < H1; j++)
            h1[j] = MathF.Max(0, a1[j]);

        B2.CopyTo(a2);
        var w2 = W2.AsSpan();
        for (int j = 0; j < H1; j++)
            if (h1[j] != 0)
                AddScaled(a2, w2.Slice(j * H2, H2), h1[j]);
        var logit = B3;
        for (int k = 0; k < H2; k++)
        {
            h2[k] = MathF.Max(0, a2[k]);
            logit += h2[k] * W3[k];
        }
        return logit;
    }

    static void Add(Span<float> target, ReadOnlySpan<float> source)
    {
        int i = 0, width = Vector<float>.Count;
        for (; i <= target.Length - width; i += width)
            (new Vector<float>(target[i..]) + new Vector<float>(source[i..])).CopyTo(target[i..]);
        for (; i < target.Length; i++)
            target[i] += source[i];
    }

    static void AddScaled(Span<float> target, ReadOnlySpan<float> source, float scale)
    {
        int i = 0, width = Vector<float>.Count;
        for (; i <= target.Length - width; i += width)
            (new Vector<float>(target[i..]) + new Vector<float>(source[i..]) * scale).CopyTo(target[i..]);
        for (; i < target.Length; i++)
            target[i] += source[i] * scale;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write(Magic);
        writer.Write(H1);
        writer.Write(H2);
        foreach (var array in new[] { W1, B1, W2, B2, W3 })
            foreach (var value in array)
                writer.Write(value);
        writer.Write(B3);
    }

    public static Network Load(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(file));
        if (reader.ReadInt32() != Magic)
            throw new InvalidDataException($"Rede inválida: {file}");
        var network = new Network(reader.ReadInt32(), reader.ReadInt32());
        foreach (var array in new[] { network.W1, network.B1, network.W2, network.B2, network.W3 })
            for (int i = 0; i < array.Length; i++)
                array[i] = reader.ReadSingle();
        network.B3 = reader.ReadSingle();
        return network;
    }

    static readonly ConcurrentDictionary<string, Network> cache = [];

    /// <summary>Uma rede pelo nome, na pasta Redes ao lado do programa ou da pasta atual.</summary>
    public static Network Named(string name) => cache.GetOrAdd(name, _ =>
    {
        foreach (var folder in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var file = Path.Combine(folder, "Redes", name + ".bin");
            if (File.Exists(file))
                return Load(file);
        }
        throw new FileNotFoundException($"Rede não encontrada: {name}");
    });

    public static string FileOf(string name) => Path.Combine("Redes", name + ".bin");
}

/// <summary>Treino com Adam e entropia cruzada, com o lote dividido entre threads.</summary>
public static class Trainer
{
    sealed class Gradients(Network shape)
    {
        public readonly float[] W1 = new float[shape.W1.Length], B1 = new float[shape.B1.Length],
            W2 = new float[shape.W2.Length], B2 = new float[shape.B2.Length], W3 = new float[shape.W3.Length];
        public float B3;
        public double Loss;

        float[][]? arrays;
        public float[][] Arrays => arrays ??= [W1, B1, W2, B2, W3];

        public void Clear()
        {
            foreach (var array in Arrays)
                Array.Clear(array);
            (B3, Loss) = (0, 0);
        }
    }

    public static Network Train(Sample[] samples, int h1, int h2, int epochs, float rate, int seed, Action<string> log)
    {
        var random = new Random(seed);
        random.Shuffle(samples);
        var holdout = samples.Length / 20;
        var test = samples[..holdout];
        var train = samples[holdout..];
        var network = new Network(h1, h2, random);
        float[][] parameters = [network.W1, network.B1, network.W2, network.B2, network.W3];
        var first = parameters.Select(p => new float[p.Length]).ToArray();
        var second = parameters.Select(p => new float[p.Length]).ToArray();
        float firstB3 = 0, secondB3 = 0;
        var threads = Math.Max(1, Environment.ProcessorCount - 1);
        var gradients = Enumerable.Range(0, threads).Select(_ => new Gradients(network)).ToArray();
        const int batch = 512;
        const float beta1 = 0.9f, beta2 = 0.999f, decay = 1e-5f;
        var step = 0;
        log($"treino {train.Length} · teste {test.Length} · antes {Evaluate(network, test)}");
        for (int epoch = 0; epoch < epochs; epoch++)
        {
            random.Shuffle(train);
            var epochRate = rate * (epoch < epochs * 2 / 3 ? 1 : 0.3f);
            double loss = 0;
            for (int start = 0; start + batch <= train.Length; start += batch)
            {
                Parallel.For(0, threads, t =>
                {
                    var g = gradients[t];
                    g.Clear();
                    Span<float> a1 = stackalloc float[h1], o1 = stackalloc float[h1], d1 = stackalloc float[h1];
                    Span<float> a2 = stackalloc float[h2], o2 = stackalloc float[h2], d2 = stackalloc float[h2];
                    Span<int> rows = stackalloc int[Position.MaxActive];
                    Span<float> dense = stackalloc float[Position.Dense];
                    for (int i = start + t; i < start + batch; i += threads)
                    {
                        ref readonly var sample = ref train[i];
                        var logit = network.Forward(sample.Position, a1, o1, a2, o2);
                        var p = Network.Sigmoid(logit);
                        var y = sample.Target;
                        g.Loss -= y * Math.Log(p + 1e-7) + (1 - y) * Math.Log(1 - p + 1e-7);
                        var delta = p - y;
                        g.B3 += delta;
                        for (int k = 0; k < h2; k++)
                        {
                            g.W3[k] += delta * o2[k];
                            d2[k] = a2[k] > 0 ? delta * network.W3[k] : 0;
                            g.B2[k] += d2[k];
                        }
                        for (int j = 0; j < h1; j++)
                        {
                            d1[j] = 0;
                            if (a1[j] <= 0)
                                continue;
                            var row = j * h2;
                            float sum = 0;
                            for (int k = 0; k < h2; k++)
                            {
                                g.W2[row + k] += o1[j] * d2[k];
                                sum += network.W2[row + k] * d2[k];
                            }
                            d1[j] = sum;
                            g.B1[j] += sum;
                        }
                        var count = sample.Position.Active(rows);
                        sample.Position.DenseInto(dense);
                        for (int r = 0; r < count; r++)
                        {
                            var offset = rows[r] * h1;
                            for (int j = 0; j < h1; j++)
                                g.W1[offset + j] += d1[j];
                        }
                        for (int d = 0; d < Position.Dense; d++)
                        {
                            if (dense[d] == 0)
                                continue;
                            var offset = (Position.Sparse + d) * h1;
                            for (int j = 0; j < h1; j++)
                                g.W1[offset + j] += dense[d] * d1[j];
                        }
                    }
                });

                step++;
                var correction1 = 1 - MathF.Pow(beta1, step);
                var correction2 = 1 - MathF.Pow(beta2, step);
                for (int p = 0; p < parameters.Length; p++)
                {
                    var values = parameters[p];
                    var m = first[p];
                    var v = second[p];
                    Parallel.For(0, threads, t =>
                    {
                        var chunk = (values.Length + threads - 1) / threads;
                        for (int i = t * chunk; i < Math.Min(values.Length, (t + 1) * chunk); i++)
                        {
                            float grad = 0;
                            foreach (var g in gradients)
                                grad += g.Arrays[p][i];
                            grad = grad / batch + decay * values[i];
                            m[i] = beta1 * m[i] + (1 - beta1) * grad;
                            v[i] = beta2 * v[i] + (1 - beta2) * grad * grad;
                            values[i] -= epochRate * (m[i] / correction1) / (MathF.Sqrt(v[i] / correction2) + 1e-8f);
                        }
                    });
                }
                var gradB3 = gradients.Sum(g => g.B3) / batch;
                firstB3 = beta1 * firstB3 + (1 - beta1) * gradB3;
                secondB3 = beta2 * secondB3 + (1 - beta2) * gradB3 * gradB3;
                network.B3 -= epochRate * (firstB3 / correction1) / (MathF.Sqrt(secondB3 / correction2) + 1e-8f);
                loss += gradients.Sum(g => g.Loss);
            }
            log($"época {epoch + 1}: treino {loss / train.Length:0.0000} · teste {Evaluate(network, test)}");
        }
        return network;
    }

    /// <summary>Entropia cruzada e acerto do vencedor nas posições decididas.</summary>
    public static string Evaluate(Network network, Sample[] samples)
    {
        double loss = 0;
        int right = 0, decided = 0;
        foreach (var sample in samples)
        {
            var p = network.Predict(sample.Position);
            loss -= sample.Target * Math.Log(p + 1e-7) + (1 - sample.Target) * Math.Log(1 - p + 1e-7);
            if (sample.Target != 0.5f)
            {
                decided++;
                if (p > 0.5f == sample.Target > 0.5f)
                    right++;
            }
        }
        return $"perda {loss / samples.Length:0.0000} · acerto {100.0 * right / Math.Max(1, decided):0.0}%";
    }
}

/// <summary>Gera, grava e lê datasets: partidas entre modelos, uma amostra por fronteira de vasa.</summary>
public static class Dataset
{
    /// <summary>--dataset jogos arquivo [--acaso 0.03] modelos...: cada dupla recebe um modelo sorteado.</summary>
    public static void Run(string[] args)
    {
        var games = int.Parse(args[0]);
        var file = args[1];
        var chance = 0.03;
        List<AiModel> models = [];
        for (int i = 2; i < args.Length; i++)
            if (args[i] == "--acaso")
                chance = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            else models.Add(TournamentCli.Parse(args[i]));
        var start = Stopwatch.GetTimestamp();
        var samples = Generate(games, [.. models], chance, Environment.TickCount);
        Save(file, samples);
        Console.WriteLine($"{samples.Length} amostras de {games} partidas em {Stopwatch.GetElapsedTime(start).TotalSeconds:0} s → {file}");
    }

    public static Sample[] Generate(int games, AiModel[] models, double chance, int seed)
    {
        var all = new ConcurrentBag<Sample[]>();
        var rules = UI.Features.Focus;
        Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, game =>
        {
            var random = new Random(unchecked(seed * 7919 + game));
            var state = new GameState(rules, new Random(random.Next()));
            var teams = new[] { models[random.Next(models.Length)], models[random.Next(models.Length)] };
            var bots = Enumerable.Range(0, Seats.Count).Select(seat => teams[seat % 2].CreateBot(new Random(random.Next()))).ToArray();
            List<(Position Position, Clan Leader)> positions = [];
            while (!state.IsOver)
            {
                if (state.Table.Count == 0)
                    positions.Add((Position.Of(state), state.ClanOf(state.Leader)));
                var moves = state.LegalMoves();
                var move = random.NextDouble() < chance ? moves[random.Next(moves.Count)]
                    : bots[state.Actor].Choose(state.ViewFor(state.Actor), moves);
                state.Apply(move);
            }
            var winner = state.Winner;
            all.Add([.. positions.Select(p => new Sample(p.Position, winner is null ? 0.5f : winner == p.Leader ? 1 : 0))]);
        });
        return [.. all.SelectMany(s => s)];
    }

    public static void Save(string file, Sample[] samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllBytes(file, MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
    }

    public static Sample[] Load(params string[] files)
        => [.. files.SelectMany(file => MemoryMarshal.Cast<byte, Sample>(File.ReadAllBytes(file)).ToArray())];

    /// <summary>--train nome h1 h2 épocas datasets...: grava a rede em Redes/nome.bin.</summary>
    public static void Train(string[] args)
    {
        var samples = Load(args[4..]);
        var network = Trainer.Train(samples, int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), 1e-3f, 7, Console.WriteLine);
        network.Save(Network.FileOf(args[0]));
        Console.WriteLine($"→ {Network.FileOf(args[0])}");
    }
}

/// <summary>
/// O jogador com rede: sorteia mundos coerentes com as cores visíveis e, em cada um, faz minimax até o
/// fim da vasa atual (ou de mais vasas); a rede avalia cada fronteira de vasa. A jogada vale a média
/// sobre os mundos.
/// </summary>
public sealed class NeuralBot(AiModel model, Random random, CancellationToken token = default, int threads = 1) : IBot, ITimedBot
{
    readonly Network network = Network.Named(model.Net!);
    readonly FastState[] worlds = [.. Enumerable.Range(0, model.Worlds).Select(_ => new FastState())];
    SearchBot? fallback;
    long nodes;

    public long Nodes => nodes + (fallback?.Nodes ?? 0);
    public TimeSpan Elapsed { get; private set; }
    public int Decisions { get; private set; }

    public Move Choose(PlayerView view, IReadOnlyList<Move> moves)
    {
        if (view.Rules.Play != PlayRule.OwnHand)
            return (fallback ??= new(new(EvaluatorKind.Strategist, 4, 8), random, token, threads)).Choose(view, moves);
        if (moves.Count == 1)
            return moves[0];

        var start = Stopwatch.GetTimestamp();
        int[] cards = [.. moves.Select(move => ((PlayCard)move).Card.Id)];
        foreach (var world in worlds)
            world.Load(view, random);
        var myClan = (int)view.Clan;
        var horizon = Seats.Count - view.Table.Count + Seats.Count * (model.Depth - 1);
        var totals = new double[cards.Length];
        var gate = new Lock();
        long counted = 0;
        if (threads <= 1)
        {
            for (int w = 0; w < worlds.Length; w++)
            {
                var search = new WorldSearch(network, worlds[w], myClan, token);
                for (int i = 0; i < cards.Length; i++)
                {
                    worlds[w].Apply(cards[i]);
                    totals[i] += search.Visit(horizon - 1, -2, 2);
                    worlds[w].Undo();
                }
                counted += search.Nodes;
            }
        }
        else try
        {
            Parallel.For(0, worlds.Length, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = token },
                () => (Sums: new double[cards.Length], Nodes: 0L),
                (w, _, local) =>
                {
                    var search = new WorldSearch(network, worlds[w], myClan, token);
                    for (int i = 0; i < cards.Length; i++)
                    {
                        worlds[w].Apply(cards[i]);
                        local.Sums[i] += search.Visit(horizon - 1, -2, 2);
                        worlds[w].Undo();
                    }
                    local.Nodes += search.Nodes;
                    return local;
                },
                local =>
                {
                    lock (gate)
                    {
                        for (int i = 0; i < cards.Length; i++)
                            totals[i] += local.Sums[i];
                        counted += local.Nodes;
                    }
                });
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
        {
            throw new OperationCanceledException(token);
        }
        nodes += counted;
        var best = 0;
        for (int i = 1; i < cards.Length; i++)
            if (totals[i] > totals[best])
                best = i;
        Elapsed += Stopwatch.GetElapsedTime(start);
        Decisions++;
        return moves[best];
    }

    /// <summary>Minimax com alpha-beta num mundo de informação completa; folhas nas fronteiras de vasa.</summary>
    sealed class WorldSearch(Network network, FastState world, int myClan, CancellationToken token)
    {
        public long Nodes;

        /// <summary>
        /// Ordem para o alpha-beta cortar cedo, sem mudar o valor: primeiro o que leva a vasa para o time de
        /// quem joga, com a carta mais barata que basta; depois os descartes mais baratos.
        /// </summary>
        int Order(uint legal, Span<byte> moves)
        {
            Span<int> scores = stackalloc int[16];
            int best = -1, strength = -1;
            uint table = world.Pot;
            var fused = false;
            for (int i = 0; i < world.TableCount; i++)
            {
                var card = world.TableCard(i);
                table |= 1u << card;
                fused |= (FastState.Fusions >> card & 1) != 0;
                if (FastState.Strength(card) > strength)
                    (best, strength) = (card, FastState.Strength(card));
            }
            var team = world.ActorClan;
            var value = FastState.Points(table);
            var count = 0;
            for (var rest = legal; rest != 0; rest &= rest - 1)
            {
                var card = BitOperations.TrailingZeroCount(rest);
                var force = FastState.Strength(card);
                var color = card < 14 ? 0 : 1;
                var winner = force > strength ? color : best < 0 ? color : best < 14 ? 0 : 1;
                var points = FastState.Points(1u << card);
                int score;
                if (fused)
                    score = -points - force;
                else if ((FastState.Fusions >> card & 1) != 0)
                    score = winner != team && value >= 6 ? 50 + value : -20;
                else if (winner == team)
                    score = 100 + value + points - (color == team && force > strength ? force : 0);
                else score = -points - (color == team ? force : 0);
                moves[count] = (byte)card;
                scores[count++] = -score;
            }
            scores[..count].Sort(moves[..count]);
            return count;
        }

        public float Visit(int left, float alpha, float beta)
        {
            if ((++Nodes & 4095) == 0)
                token.ThrowIfCancellationRequested();
            if (world.IsOver)
            {
                var d = world.Difference;
                // Vencer é o que conta; a margem só desempata.
                var gold = MathF.Sign(d) + 1e-3f * d / (MathF.Abs(d) + 60);
                return myClan == 0 ? gold : -gold;
            }
            if (left <= 0 && world.TableCount == 0)
            {
                var p = network.Predict(Position.Of(world));
                return world.ClanOf(world.Actor) == myClan ? 2 * p - 1 : 1 - 2 * p;
            }

            var maximizing = world.ActorClan == myClan;
            var value = maximizing ? float.NegativeInfinity : float.PositiveInfinity;
            Span<byte> moves = stackalloc byte[16];
            var count = Order(world.Moves(), moves);
            for (int i = 0; i < count; i++)
            {
                world.Apply(moves[i]);
                var child = Visit(left - 1, alpha, beta);
                world.Undo();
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
                if (alpha >= beta)
                    break;
            }
            return value;
        }
    }
}
