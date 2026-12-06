using System.Diagnostics;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.AI;

/// <summary>
/// A configuração de um bot. Duas iguais são o mesmo modelo. Expectation usa a busca sem sorteio, com
/// largura e sem mundos; Master usa profundidade, larguras (pontas e meio) e o início do fim de jogo;
/// as outras avaliações usam mundos sorteados e não têm largura.
/// </summary>
public sealed record AiModel(EvaluatorKind Evaluator, int Depth, int Worlds, int Width = 0,
    BlindOptions Options = BlindOptions.None, int Millis = 0, int Middle = 0, int Endgame = 0, string? Net = null)
{
    public const int MaxDepth = 12, MaxWorlds = 64;

    public static readonly AiModel Random = new(EvaluatorKind.Random, 0, 0);

    public bool IsBlind => Evaluator == EvaluatorKind.Expectation;
    public bool IsMaster => Evaluator == EvaluatorKind.Master;
    public bool IsNeural => Evaluator == EvaluatorKind.Neural;
    public string Key => Evaluator == EvaluatorKind.Random ? "Random"
        : IsNeural ? $"{Evaluator}-{Net}-{Worlds}-{Depth}"
        : IsMaster ? $"{Evaluator}-{Depth}-{Width}-{Middle}-{Endgame}" + (Options == 0 ? "" : $"-{(int)Options}")
        : IsBlind ? $"{Evaluator}-{Depth}-w{Width}-{(int)Options}-{Millis}ms" : $"{Evaluator}-{Depth}-{Worlds}";
    public bool IsValid => Evaluator == EvaluatorKind.Random ? this == Random
        : IsNeural ? !string.IsNullOrWhiteSpace(Net) && !Net.Contains('-') && Worlds is >= 1 and <= 512 && Depth is >= 1 and <= 3
            && Width == 0 && Options == 0 && Millis == 0 && Middle == 0 && Endgame == 0
        : Net is not null ? false
        : IsMaster ? Depth is >= 1 and <= Deck.Size && Worlds == 0 && Width is >= 1 and <= 14 && Middle is >= 1 and <= 14
            && Endgame is >= 0 and <= Deck.Size && (int)Options is >= 0 and < 8 && Millis == 0
        : IsBlind ? Depth is >= 1 and <= Deck.Size && Worlds == 0 && Millis >= 0 && Width is >= 0 and <= 8
        : Width == 0 && Middle == 0 && Endgame == 0 && Enum.IsDefined(Evaluator) && Depth is >= 1 and <= MaxDepth && Worlds is >= 1 and <= MaxWorlds;

    public string Label => Evaluator == EvaluatorKind.Random ? "Aleatório"
        : IsNeural ? $"Rede {Net} · {Worlds} mundos · {Depth} {(Depth == 1 ? "vasa" : "vasas")}"
        : IsMaster ? $"{NameOf(Evaluator)} · prof. {Depth} · larg. {Width}/{Middle} · final {Endgame}"
            + (Options == 0 ? "" : $" · {(MasterOptions)Options}")
        : IsBlind ? $"{NameOf(Evaluator)} · prof. {Depth} · {(Width == 0 ? "sem limite" : $"larg. {Width}")}"
            + (Options == 0 ? "" : $" · {Options}") + (Millis == 0 ? "" : $" · {Millis} ms")
        : $"{NameOf(Evaluator)} · prof. {Depth} · {Worlds} {(Worlds == 1 ? "mundo" : "mundos")}";

    public static string NameOf(EvaluatorKind kind) => kind switch
    {
        EvaluatorKind.Random => "Aleatório",
        EvaluatorKind.Score => "Placar",
        EvaluatorKind.Potential => "Potencial",
        EvaluatorKind.Strategist => "Estrategista",
        EvaluatorKind.Master => "Mestre",
        EvaluatorKind.Neural => "Rede",
        _ => "Expectativa"
    };

    public IBot CreateBot(System.Random random, CancellationToken token = default, int threads = 1)
        => Evaluator == EvaluatorKind.Random ? new RandomBot(random)
        : IsNeural ? new NeuralBot(this, random, token, threads)
        : IsMaster ? new MasterBot(this, random, token, threads)
        : IsBlind ? new BlindBot(this, token) : new SearchBot(this, random, token, threads);
}

/// <summary>Um bot que mede o próprio custo.</summary>
public interface ITimedBot
{
    long Nodes { get; }
    TimeSpan Elapsed { get; }
    int Decisions { get; }
}

public sealed class SearchBot(AiModel model, Random random, CancellationToken token = default, int threads = 1) : IBot, ITimedBot
{
    readonly Search search = new(Evaluator.Create(model.Evaluator), token) { Threads = threads };
    readonly FastState[] worlds = [.. Enumerable.Range(0, model.Worlds).Select(_ => new FastState())];

    public long Nodes => search.Nodes;
    public TimeSpan Elapsed { get; private set; }
    public int Decisions { get; private set; }

    public Move Choose(PlayerView view, IReadOnlyList<Move> moves)
    {
        if (moves.Count == 1)
            return moves[0];

        var start = Stopwatch.GetTimestamp();
        foreach (var world in worlds)
            world.Load(view, random);
        var (code, _) = search.Choose(worlds, model.Depth);
        Elapsed += Stopwatch.GetElapsedTime(start);
        Decisions++;
        return moves.First(move => Encode(move) == code);
    }

    public static int Encode(Move move) => move switch
    {
        PlayCard play => play.Card.Id,
        AskPlayer ask => FastState.AskBase + ask.Seat,
        _ => throw new ArgumentException("Jogada desconhecida.", nameof(move))
    };
}
