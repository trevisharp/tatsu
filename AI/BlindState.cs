using System.Numerics;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>
/// O jogo visto de um assento: minha mão é exata e qualquer oculto pode jogar qualquer carta não vista
/// das cores que ele tem. Não há sorteio: uma única busca minimax cobre todas as distribuições.
/// </summary>
public sealed class BlindState
{
    /// <summary>Pedido a um oculto do meu time, do time rival, ou a mim.</summary>
    public const int AskFriend = 28, AskRival = 29, AskMe = 30;

    const uint Gold = FastState.Gold, Red = FastState.Red, All = Gold | Red;

    struct Saved
    {
        public ulong Future;
        public uint Mine, Pool, Gold, Red, Pot, Table;
        public uint Counts;
        public int TableCount, Leader, Turn, Asked, Trick;
    }

    readonly Saved[] stack = new Saved[2 * Deck.Size + 4];
    readonly ulong[] weights = new ulong[Deck.Size];
    readonly uint[] colors = new uint[Seats.Count];
    // Chance de cada assento ter uma carta não vista, por cor: [assento, cor].
    readonly float[] chance = new float[2 * Seats.Count];
    int top, me, firstClan;
    bool ownClan, winnerLeads;
    // Cores que cada oculto ainda tem: 4 bits por assento e cor, só na variante "sua mão".
    uint counts;
    uint mine, pool, goldCaptured, redCaptured, pot, table;
    // Expectativa futura em um ulong: a soma dos pesos das cartas ainda não jogadas (ver SetWeights).
    ulong future;
    int tableCount, leader, turn, asked, trick;

    /// <summary>Desconta as cores jogadas pelos ocultos. Vale antes de Load.</summary>
    public bool CountColors { get; set; }

    public bool IsOver => trick == GameState.TrickCount;
    public bool IsAsking => asked >= 0;
    public bool OwnClanOnly => ownClan;
    public int Trick => trick;
    public int TableCount => tableCount;
    public int MyClan => ClanOf(me);
    public uint Mine => mine;
    public uint Pool => pool;
    public uint GoldCaptured => goldCaptured;
    public uint RedCaptured => redCaptured;
    public uint Pot => pot;
    public ulong Future => future;
    public int Difference => FastState.Points(goldCaptured) * FastState.GoldMultiplier(goldCaptured)
        - FastState.Points(redCaptured) * FastState.RedMultiplier(redCaptured);

    public int ClanOf(int seat) => seat & 1 ^ firstClan;
    public int TableCard(int index) => (int)(table >> 5 * index & 31);

    /// <summary>Quem decide: a vez, ou quem foi pedido. O assento do rival pedido é indiferente.</summary>
    int Actor => asked switch
    {
        AskFriend => Seats.Partner(me),
        AskRival => Seats.Next(me),
        AskMe => me,
        _ => turn
    };

    public int ActorClan => ClanOf(Actor);
    public bool ActorIsMe => Actor == me;
    public int TurnClan => ClanOf(turn);

    static uint MaskOf(int clan) => clan == 0 ? Gold : Red;

    /// <summary>As cartas que quem decide pode jogar, sem pedidos.</summary>
    public uint Cards()
    {
        if (ownClan)
            return (ActorIsMe ? mine : pool) & MaskOf(TurnClan);
        if (ActorIsMe)
            return mine;

        if (CountColors)
            return pool & ((CountOf(turn, 0) > 0 ? Gold : 0) | (CountOf(turn, 1) > 0 ? Red : 0));

        var cards = pool & colors[turn];
        // As cores não são recontadas: se a busca as esgotou, vale qualquer não vista.
        return cards != 0 ? cards : pool;
    }

    /// <summary>
    /// Os pedidos possíveis, como bits. Pedidos entre ocultos somem: na vez de um deles a carta pode
    /// vir de qualquer um.
    /// </summary>
    public uint Asks()
    {
        if (!ownClan || asked >= 0)
            return 0;

        var clan = MaskOf(TurnClan);
        if (turn != me)
            return (mine & clan) != 0 ? 1u << AskMe : 0;

        uint asks = 0;
        if ((pool & clan & colors[Seats.Partner(me)]) != 0)
            asks |= 1u << AskFriend;
        if ((pool & clan & (colors[Seats.Next(me)] | colors[Seats.Next(Seats.Partner(me))])) != 0)
            asks |= 1u << AskRival;
        return asks;
    }

    uint CountOf(int seat, int color) => counts >> 4 * (2 * seat + color) & 15;

    public void Apply(int move)
    {
        ref var saved = ref stack[top++];
        saved.Future = future;
        saved.Counts = counts;
        saved.Mine = mine;
        saved.Pool = pool;
        saved.Gold = goldCaptured;
        saved.Red = redCaptured;
        saved.Pot = pot;
        saved.Table = table;
        saved.TableCount = tableCount;
        saved.Leader = leader;
        saved.Turn = turn;
        saved.Asked = asked;
        saved.Trick = trick;
        if (move >= Deck.Size)
        {
            asked = move;
            return;
        }

        if (CountColors && !ownClan && turn != me)
            counts -= 1u << 4 * (2 * turn + (move < 14 ? 0 : 1));
        var bit = ~(1u << move);
        mine &= bit;
        pool &= bit;
        future -= weights[move];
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
        future = saved.Future;
        counts = saved.Counts;
        mine = saved.Mine;
        pool = saved.Pool;
        goldCaptured = saved.Gold;
        redCaptured = saved.Red;
        pot = saved.Pot;
        table = saved.Table;
        tableCount = saved.TableCount;
        leader = saved.Leader;
        turn = saved.Turn;
        asked = saved.Asked;
        trick = saved.Trick;
    }

    void FinishTrick()
    {
        uint cards = pot;
        int best = -1, bestStrength = -1, fusion = -1;
        for (int i = 0; i < Seats.Count; i++)
        {
            var card = TableCard(i);
            cards |= 1u << card;
            if (fusion < 0 && (FastState.Fusions >> card & 1) != 0)
                fusion = i;
            if (FastState.Strength(card) > bestStrength)
                (best, bestStrength) = (i, FastState.Strength(card));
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

    public void Load(PlayerView view)
    {
        top = 0;
        me = view.Seat;
        ownClan = view.Rules.Play == PlayRule.OwnClanOrAsk;
        winnerLeads = view.Rules.Lead == LeadRule.Winner;
        firstClan = (int)view.Clan ^ view.Seat & 1;
        (leader, turn, trick) = (view.Leader, view.Turn, view.Trick);
        asked = view.Asked is null ? -1 : AskMe;
        mine = Mask(view.Hand);
        goldCaptured = Mask(view.GoldCaptured);
        redCaptured = Mask(view.RedCaptured);
        pot = Mask(view.Pot);
        table = 0;
        tableCount = view.Table.Count;
        uint seen = mine | goldCaptured | redCaptured | pot;
        for (int i = 0; i < tableCount; i++)
        {
            table |= (uint)view.Table[i].Card.Id << 5 * i;
            seen |= 1u << view.Table[i].Card.Id;
        }
        pool = All & ~seen;
        for (int seat = 0; seat < Seats.Count; seat++)
            colors[seat] = (view.Backs[seat].Gold > 0 ? Gold : 0) | (view.Backs[seat].Red > 0 ? Red : 0);
        var gold = Math.Max(1, BitOperations.PopCount(pool & Gold));
        var red = Math.Max(1, BitOperations.PopCount(pool & Red));
        for (int seat = 0; seat < Seats.Count; seat++)
        {
            var (g, r) = ((float)view.Backs[seat].Gold, (float)view.Backs[seat].Red);
            if (ownClan && Seats.Partner(seat) != me)
            {
                // O parceiro oculto coopera com o pedido.
                var partner = view.Backs[Seats.Partner(seat)];
                (g, r) = (g + partner.Gold, r + partner.Red);
            }
            (chance[2 * seat], chance[2 * seat + 1]) = (g / gold, r / red);
        }
        counts = 0;
        if (CountColors && !ownClan)
            for (int seat = 0; seat < Seats.Count; seat++)
                if (seat != me)
                    counts |= (uint)view.Backs[seat].Gold << 8 * seat | (uint)view.Backs[seat].Red << 8 * seat + 4;
        SetWeights(view);
    }

    /// <summary>
    /// O peso de cada carta na expectativa futura, com campos lado a lado para uma só subtração por jogada:
    /// força dourada (0), força vermelha (16), pontos (32), multiplicadores dourados com o dourado (40),
    /// vermelhos com o vermelho (48), total dourado (56) e vermelho (59). Frações usam ponto fixo.
    /// </summary>
    void SetWeights(PlayerView view)
    {
        var partner = view.Backs[Seats.Partner(me)];
        var hiddenGold = BitOperations.PopCount(pool & Gold);
        var hiddenRed = BitOperations.PopCount(pool & Red);
        future = 0;
        for (int card = 0; card < Deck.Size; card++)
        {
            var bit = 1u << card;
            weights[card] = 0;
            if (((mine | pool) & bit) == 0)
                continue;

            var gold = card < 14;
            // A chance de a carta estar com o meu time, e daí com o time da cor dela.
            var friendly = (mine & bit) != 0 ? 1f
                : gold ? partner.Gold / (float)hiddenGold : partner.Red / (float)hiddenRed;
            var home = MyClan == (gold ? 0 : 1) ? friendly : 1 - friendly;
            var strength = FastState.Strength(card);
            // Na mão do rival, uma carta forte só sai quando convém a ele.
            var power = 0.25f * strength * strength * (ownClan ? 1 : home + 0.45f * (1 - home));
            var multiplier = gold ? FastState.GoldMultiplier(bit) : FastState.RedMultiplier(bit);
            weights[card] = (ulong)MathF.Round(power * 64) << (gold ? 0 : 16)
                | (ulong)FastState.Points(bit) << 32
                | (ulong)MathF.Round(multiplier * home * 16) << (gold ? 40 : 48)
                | (ulong)multiplier << (gold ? 56 : 59);
            future += weights[card];
        }
    }

    static uint Mask(IReadOnlyList<GameCard> cards)
    {
        uint mask = 0;
        foreach (var card in cards)
            mask |= 1u << card.Id;
        return mask;
    }

    /// <summary>A chance de quem decide ter a carta; certeza para mim e para pedidos.</summary>
    public float ChanceOf(int move)
        => ActorIsMe || move >= Deck.Size ? 1
        : CountColors && !ownClan ? CountOf(turn, move < 14 ? 0 : 1)
            / (float)BitOperations.PopCount(pool & (move < 14 ? Gold : Red))
        : Math.Min(1, chance[2 * Actor + (move < 14 ? 0 : 1)]);

    public void CopyFrom(BlindState other)
    {
        CountColors = other.CountColors;
        counts = other.counts;
        other.chance.CopyTo(chance, 0);
        other.weights.CopyTo(weights, 0);
        other.colors.CopyTo(colors, 0);
        (top, me, firstClan, ownClan, winnerLeads) = (0, other.me, other.firstClan, other.ownClan, other.winnerLeads);
        (mine, pool, goldCaptured, redCaptured) = (other.mine, other.pool, other.goldCaptured, other.redCaptured);
        (pot, table, future, tableCount) = (other.pot, other.table, other.future, other.tableCount);
        (leader, turn, asked, trick) = (other.leader, other.turn, other.asked, other.trick);
    }

    /// <summary>Mãos, mesa e totais do passado bastam: capturas com os mesmos totais têm o mesmo futuro.</summary>
    public ulong Key()
    {
        var past = (ulong)(uint)FastState.Points(goldCaptured) | (ulong)(uint)FastState.Points(redCaptured) << 6
            | (ulong)(uint)FastState.Points(pot) << 12
            | (ulong)(uint)FastState.GoldMultiplier(goldCaptured) << 18
            | (ulong)(uint)FastState.RedMultiplier(redCaptured) << 21
            | (ulong)(uint)FastState.GoldMultiplier(pot) << 24 | (ulong)(uint)FastState.RedMultiplier(pot) << 27
            | (ulong)(uint)leader << 30 | (ulong)(uint)turn << 32 | (ulong)(uint)(asked + 1) << 34
            | (ulong)(uint)trick << 39 | (ulong)(uint)tableCount << 42;
        return Mix(Mix(((ulong)mine | (ulong)pool << 32) ^ 0x9E3779B97F4A7C15) ^ past
            ^ Mix((ulong)table << 32 ^ counts ^ 0xD1B54A32D192ED03));
    }

    static ulong Mix(ulong value)
    {
        value = (value ^ value >> 30) * 0xBF58476D1CE4E5B9;
        value = (value ^ value >> 27) * 0x94D049BB133111EB;
        return value ^ value >> 31;
    }

    /// <summary>As contas dos ocultos somam as não vistas de cada cor.</summary>
    public bool CountsMatch()
    {
        uint gold = 0, red = 0;
        for (int seat = 0; seat < Seats.Count; seat++)
            (gold, red) = (gold + CountOf(seat, 0), red + CountOf(seat, 1));
        return ownClan || !CountColors
            || gold == BitOperations.PopCount(pool & Gold) && red == BitOperations.PopCount(pool & Red);
    }

    public (ulong, uint, uint, uint, uint, uint, uint, uint, int, int, int, int, int) Snapshot()
        => (future, counts, mine, pool, goldCaptured, redCaptured, pot, table, tableCount, leader, turn, asked, trick);

    /// <summary>A soma refeita do zero, para conferir a incremental.</summary>
    public ulong RecomputeFuture()
    {
        ulong sum = 0;
        for (var rest = mine | pool; rest != 0; rest &= rest - 1)
            sum += weights[BitOperations.TrailingZeroCount(rest)];
        return sum;
    }
}
