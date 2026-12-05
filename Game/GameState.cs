namespace Tatsu.Game;

/// <summary>
/// O motor do jogo: estado completo, jogadas legais e transições.
/// </summary>
public sealed class GameState
{
    public const int TrickCount = 7;

    readonly List<GameCard>[] hands;
    readonly List<GameCard>[] captured = [[], []];
    readonly List<GameCard> lost = [];
    readonly List<GameCard> pot = [];
    readonly List<TablePlay> table = [];
    readonly Clan firstClan;

    public GameState(Rules rules, Random random, Clan firstSeatClan = Clan.Gold)
    {
        Rules = rules;
        firstClan = firstSeatClan;
        var deck = Deck.Create().ToArray();
        random.Shuffle(deck);
        hands = [.. deck.Chunk(TrickCount).Select(chunk => chunk.ToList())];
        Leader = Turn = random.Next(Seats.Count);
    }

    GameState(GameState other)
    {
        Rules = other.Rules;
        firstClan = other.firstClan;
        hands = [.. other.hands.Select(hand => hand.ToList())];
        captured = [.. other.captured.Select(cards => cards.ToList())];
        lost = [.. other.lost];
        pot = [.. other.pot];
        table = [.. other.table];
        Leader = other.Leader;
        Turn = other.Turn;
        Asked = other.Asked;
        Trick = other.Trick;
    }

    public Rules Rules { get; }

    /// <summary>Quem iniciou a vasa atual.</summary>
    public int Leader { get; private set; }

    /// <summary>De quem é a vez.</summary>
    public int Turn { get; private set; }

    /// <summary>Quem foi solicitado a jogar por Turn, se houver pedido.</summary>
    public int? Asked { get; private set; }

    /// <summary>Quem precisa decidir agora.</summary>
    public int Actor => Asked ?? Turn;

    /// <summary>Quantas vasas já terminaram.</summary>
    public int Trick { get; private set; }

    public bool IsOver => Trick == TrickCount;
    public IReadOnlyList<TablePlay> Table => table;

    /// <summary>Cartas de vasas anuladas, disputadas na vasa atual.</summary>
    public IReadOnlyList<GameCard> Pot => pot;
    public IReadOnlyList<GameCard> Lost => lost;

    public IReadOnlyList<GameCard> Hand(int seat) => hands[seat];
    public IReadOnlyList<GameCard> Captured(Clan clan) => captured[(int)clan];
    public Score ScoreOf(Clan clan) => Score.Of(clan, captured[(int)clan]);
    public Clan ClanOf(int seat) => seat % 2 == 0 ? firstClan : 1 - firstClan;

    /// <summary>A dupla com mais pontos, ou nulo no empate.</summary>
    public Clan? Winner => (ScoreOf(Clan.Gold).Total - ScoreOf(Clan.Red).Total) switch
    {
        > 0 => Clan.Gold,
        < 0 => Clan.Red,
        _ => null
    };

    public GameState Clone() => new(this);

    public List<Move> LegalMoves()
    {
        if (IsOver)
            return [];

        if (Rules.Play == PlayRule.OwnHand)
            return [.. hands[Turn].Select(card => new PlayCard(card))];

        var clan = ClanOf(Turn);
        List<Move> moves = [.. hands[Actor].Where(c => c.Clan == clan).Select(c => new PlayCard(c))];
        if (Asked is null)
            for (int seat = 0; seat < Seats.Count; seat++)
                if (seat != Turn && hands[seat].Any(c => c.Clan == clan))
                    moves.Add(new AskPlayer(seat));
        return moves;
    }

    /// <summary>
    /// Executa a jogada do Actor. Devolve o resultado da vasa quando ela termina.
    /// </summary>
    public TrickResult? Apply(Move move)
    {
        if (!LegalMoves().Contains(move))
            throw new InvalidOperationException($"Jogada ilegal do assento {Actor}: {move}.");

        if (move is AskPlayer ask)
        {
            Asked = ask.Seat;
            return null;
        }

        var card = ((PlayCard)move).Card;
        hands[Actor].Remove(card);
        table.Add(new TablePlay(card, Turn, Actor));
        Asked = null;
        Turn = Seats.Next(Turn);
        return table.Count == Seats.Count ? FinishTrick() : null;
    }

    TrickResult FinishTrick()
    {
        TablePlay[] plays = [.. table];
        table.Clear();
        Trick++;

        var fusion = plays.FirstOrDefault(p => p.Card.IsFusion);
        // MaxBy devolve o primeiro em caso de empate: vence quem jogou antes.
        var decisive = fusion ?? plays.MaxBy(p => p.Card.Strength)!;
        GameCard[] cards = [.. pot, .. plays.Select(p => p.Card)];
        pot.Clear();

        var isLost = fusion is not null && IsOver;
        if (fusion is null)
            captured[(int)decisive.Card.Clan].AddRange(cards);
        else (isLost ? lost : pot).AddRange(cards);

        Leader = Turn = Rules.Lead == LeadRule.Winner ? decisive.Owner : Seats.Next(Leader);
        return new(plays, cards, fusion is null ? decisive.Card.Clan : null, decisive, isLost);
    }

    /// <summary>O que um assento pode saber.</summary>
    public PlayerView ViewFor(int seat) => new(
        seat, ClanOf(seat), Rules, Leader, Turn, Asked, Trick,
        [.. hands[seat]],
        [.. hands.Select(h => new HandBacks(h.Count(c => c.Clan == Clan.Gold), h.Count(c => c.Clan == Clan.Red)))],
        [.. table], [.. pot], [.. captured[0]], [.. captured[1]]);
}

/// <summary>Quantos versos de cada cor são visíveis em uma mão.</summary>
public sealed record HandBacks(int Gold, int Red);

/// <summary>
/// A informação disponível a um jogador, sem as cartas ocultas dos demais.
/// </summary>
public sealed record PlayerView(
    int Seat, Clan Clan, Rules Rules, int Leader, int Turn, int? Asked, int Trick,
    IReadOnlyList<GameCard> Hand,
    IReadOnlyList<HandBacks> Backs,
    IReadOnlyList<TablePlay> Table,
    IReadOnlyList<GameCard> Pot,
    IReadOnlyList<GameCard> GoldCaptured,
    IReadOnlyList<GameCard> RedCaptured);
