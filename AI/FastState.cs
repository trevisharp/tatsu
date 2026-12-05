using System.Numerics;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>
/// Estado em bits, sem alocações: cartas são bits 0 a 27 (14 por clã) e jogadas são inteiros
/// (0 a 27 joga a carta, 28 a 31 pede ao assento). Apply e Undo fazem e desfazem no lugar.
/// </summary>
public sealed class FastState
{
    public const int AskBase = Deck.Size;
    public const uint Gold = (1u << 14) - 1, Red = Gold << 14;
    public const uint Fusions = 1u << 13 | 1u << 27;

    static readonly int[] points = new int[1 << 14], multipliers = new int[1 << 14];
    static readonly int[] strengths = new int[Deck.Size];

    // Zobrist: um número por carta em cada mão (0 a 3) e em cada posição da mesa (4 a 7).
    static readonly ulong[] zobrist = new ulong[8 * 32];
    ulong hash;

    struct Saved
    {
        public ulong Hash;
        public uint Gold, Red, Pot, Table;
        public int TableCount, Leader, Turn, Asked, Trick, Actor, Move;
    }

    readonly uint[] hands = new uint[Seats.Count];
    readonly Saved[] stack = new Saved[2 * Deck.Size + 4];
    int top;
    bool ownClan, winnerLeads;
    int firstClan;
    uint goldCaptured, redCaptured, pot, table;
    int tableCount, leader, turn, asked, trick;

    static FastState()
    {
        var random = new Random(20260101);
        for (int i = 0; i < zobrist.Length; i++)
            zobrist[i] = (ulong)random.NextInt64() << 1 ^ (ulong)random.NextInt64();
        var deck = Deck.Create();
        foreach (var card in deck)
            strengths[card.Id] = card.Strength;
        for (int mask = 1; mask < 1 << 14; mask++)
        {
            var rest = mask & mask - 1;
            var card = deck[BitOperations.TrailingZeroCount(mask)];
            points[mask] = points[rest] + card.Points;
            multipliers[mask] = multipliers[rest] + card.Multiplier;
        }
    }

    public bool IsOver => trick == GameState.TrickCount;
    public bool OwnClanOnly => ownClan;
    public bool IsAsking => asked >= 0;
    public int Trick => trick;
    public int Actor => asked >= 0 ? asked : turn;
    public int ActorClan => ClanOf(Actor);
    public uint Hand(int seat) => hands[seat];
    public uint GoldCaptured => goldCaptured;
    public uint RedCaptured => redCaptured;
    public uint Pot => pot;
    public int TableCount => tableCount;

    public int ClanOf(int seat) => seat & 1 ^ firstClan;
    public int TableCard(int index) => (int)(table >> 5 * index & 31);
    public static int Strength(int card) => strengths[card];
    public static int Points(uint mask) => points[mask & Gold] + points[mask >> 14];
    public static int GoldMultiplier(uint mask) => multipliers[mask & Gold];
    public static int RedMultiplier(uint mask) => multipliers[mask >> 14];

    /// <summary>A diferença de pontos a favor do dourado.</summary>
    public int Difference => Points(goldCaptured) * GoldMultiplier(goldCaptured)
        - Points(redCaptured) * RedMultiplier(redCaptured);

    /// <summary>As jogadas legais como bits, na mesma codificação das jogadas.</summary>
    public uint Moves()
    {
        if (!ownClan)
            return hands[turn];

        var mine = ClanOf(turn) == 0 ? Gold : Red;
        if (asked >= 0)
            return hands[asked] & mine;

        var moves = hands[turn] & mine;
        for (int seat = 0; seat < Seats.Count; seat++)
            if (seat != turn && (hands[seat] & mine) != 0)
                moves |= 1u << AskBase + seat;
        return moves;
    }

    /// <summary>
    /// A chave do estado: Zobrist das mãos e da mesa, mais o que o passado deixou. Das cartas capturadas
    /// só entram os totais, pois duas capturas com os mesmos totais têm o mesmo futuro.
    /// </summary>
    public ulong Key()
    {
        var past = (ulong)(uint)Points(goldCaptured) | (ulong)(uint)Points(redCaptured) << 6
            | (ulong)(uint)Points(pot) << 12
            | (ulong)(uint)GoldMultiplier(goldCaptured) << 18 | (ulong)(uint)RedMultiplier(redCaptured) << 21
            | (ulong)(uint)GoldMultiplier(pot) << 24 | (ulong)(uint)RedMultiplier(pot) << 27
            | (ulong)(uint)leader << 30 | (ulong)(uint)turn << 32 | (ulong)(uint)(asked + 1) << 34
            | (ulong)(uint)trick << 37 | (ulong)(uint)tableCount << 40;
        past = (past ^ past >> 31) * 0x9E3779B97F4A7C15;
        past = (past ^ past >> 29) * 0xBF58476D1CE4E5B9;
        return hash ^ past ^ past >> 32;
    }

    void Rehash()
    {
        hash = 0;
        for (int seat = 0; seat < Seats.Count; seat++)
            for (var rest = hands[seat]; rest != 0; rest &= rest - 1)
                hash ^= zobrist[seat * 32 + BitOperations.TrailingZeroCount(rest)];
        for (int i = 0; i < tableCount; i++)
            hash ^= zobrist[(4 + i) * 32 + TableCard(i)];
    }

    /// <summary>Copia outro estado, como raiz (sem o que desfazer).</summary>
    public void CopyFrom(FastState other)
    {
        other.hands.CopyTo(hands, 0);
        (hash, top, ownClan, winnerLeads, firstClan) = (other.hash, 0, other.ownClan, other.winnerLeads, other.firstClan);
        (goldCaptured, redCaptured, pot, table) = (other.goldCaptured, other.redCaptured, other.pot, other.table);
        (tableCount, leader, turn, asked, trick) = (other.tableCount, other.leader, other.turn, other.asked, other.trick);
    }

    public void Apply(int move)
    {
        ref var saved = ref stack[top++];
        saved.Hash = hash;
        saved.Gold = goldCaptured;
        saved.Red = redCaptured;
        saved.Pot = pot;
        saved.Table = table;
        saved.TableCount = tableCount;
        saved.Leader = leader;
        saved.Turn = turn;
        saved.Asked = asked;
        saved.Trick = trick;
        saved.Move = move;
        if (move >= AskBase)
        {
            asked = move - AskBase;
            return;
        }

        saved.Actor = Actor;
        hands[saved.Actor] ^= 1u << move;
        hash ^= zobrist[saved.Actor * 32 + move] ^ zobrist[(4 + tableCount) * 32 + move];
        table |= (uint)move << 5 * tableCount;
        tableCount++;
        asked = -1;
        turn = turn + 1 & 3;
        if (tableCount == Seats.Count)
            FinishTrick();
    }

    public void Undo()
    {
        ref var saved = ref stack[--top];
        hash = saved.Hash;
        goldCaptured = saved.Gold;
        redCaptured = saved.Red;
        pot = saved.Pot;
        table = saved.Table;
        tableCount = saved.TableCount;
        leader = saved.Leader;
        turn = saved.Turn;
        asked = saved.Asked;
        trick = saved.Trick;
        if (saved.Move < AskBase)
            hands[saved.Actor] ^= 1u << saved.Move;
    }

    void FinishTrick()
    {
        uint cards = pot;
        int best = -1, bestStrength = -1, fusion = -1;
        for (int i = 0; i < Seats.Count; i++)
        {
            var card = TableCard(i);
            cards |= 1u << card;
            hash ^= zobrist[(4 + i) * 32 + card];
            if (fusion < 0 && (Fusions >> card & 1) != 0)
                fusion = i;
            if (strengths[card] > bestStrength)
                (best, bestStrength) = (i, strengths[card]);
        }

        trick++;
        pot = 0;
        if (fusion >= 0)
        {
            best = fusion;
            if (!IsOver)
                pot = cards;
        }
        else if (TableCard(best) < 14)
            goldCaptured |= cards;
        else redCaptured |= cards;

        leader = winnerLeads ? leader + best & 3 : leader + 1 & 3;
        turn = leader;
        table = 0;
        tableCount = 0;
    }

    /// <summary>
    /// Carrega o que um assento vê e sorteia as mãos ocultas respeitando as cores dos versos.
    /// O sorteio é uniforme entre as distribuições possíveis.
    /// </summary>
    public void Load(PlayerView view, Random random)
    {
        top = 0;
        ownClan = view.Rules.Play == PlayRule.OwnClanOrAsk;
        winnerLeads = view.Rules.Lead == LeadRule.Winner;
        firstClan = (int)view.Clan ^ view.Seat & 1;
        (leader, turn, asked, trick) = (view.Leader, view.Turn, view.Asked ?? -1, view.Trick);
        goldCaptured = Mask(view.GoldCaptured);
        redCaptured = Mask(view.RedCaptured);
        pot = Mask(view.Pot);
        table = 0;
        tableCount = view.Table.Count;
        uint seen = goldCaptured | redCaptured | pot;
        for (int i = 0; i < tableCount; i++)
        {
            table |= (uint)view.Table[i].Card.Id << 5 * i;
            seen |= 1u << view.Table[i].Card.Id;
        }

        Array.Clear(hands);
        hands[view.Seat] = Mask(view.Hand);
        var unknown = ~(seen | hands[view.Seat]) & (Gold | Red);
        Span<int> cards = stackalloc int[14];
        for (int clan = 0; clan < 2; clan++)
        {
            int count = 0;
            for (var rest = unknown & (clan == 0 ? Gold : Red); rest != 0; rest &= rest - 1)
                cards[count++] = BitOperations.TrailingZeroCount(rest);
            random.Shuffle(cards[..count]);

            int next = 0;
            for (int seat = 0; seat < Seats.Count; seat++)
            {
                if (seat == view.Seat)
                    continue;
                var size = clan == 0 ? view.Backs[seat].Gold : view.Backs[seat].Red;
                for (int i = 0; i < size; i++)
                    hands[seat] |= 1u << cards[next++];
            }
        }
        Rehash();
    }

    /// <summary>Troca as mãos sorteadas por mãos conhecidas.</summary>
    public void SetHands(uint[] known)
    {
        known.CopyTo(hands, 0);
        Rehash();
    }

    static uint Mask(IReadOnlyList<GameCard> cards)
    {
        uint mask = 0;
        foreach (var card in cards)
            mask |= 1u << card.Id;
        return mask;
    }

    /// <summary>Todo o estado, para conferir que Undo restaura tudo.</summary>
    public (ulong, uint, uint, uint, uint, uint, uint, uint, uint, int, int, int, int, int) Snapshot()
        => (hash, hands[0], hands[1], hands[2], hands[3], goldCaptured, redCaptured, pot, table,
            tableCount, leader, turn, asked, trick);
}
