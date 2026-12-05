using System.Numerics;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>
/// O estado do modelo Mestre, visto de um assento, na variante "sua mão". Cabe em poucos inteiros:
/// <list type="bullet">
/// <item>Cards: bits 0 a 27 são as cartas ainda não jogadas, 32 a 59 as minhas.</item>
/// <item>Counts: 4 bits por assento e clã, quantas cartas daquele clã cada jogador ainda tem.</item>
/// <item>Table: 8 bits por posição da mesa, a carta mais um (0 é vazio).</item>
/// <item>Score: 16 bits por clã, pontos (10) e soma dos multiplicadores (6).</item>
/// <item>Trick: o que a mesa dá a quem vencer (pontos e multiplicadores de cada clã, já com o acumulado
/// das fusões), a carta que faz a mesa e quem a jogou, a fusão, posição, vez e número da vasa.</item>
/// <item>Pot: o acumulado de fusões com que a vasa começou; Avail: pontos ainda nas mãos.</item>
/// </list>
/// Um oculto pode ter qualquer carta não jogada fora da minha mão, nas cores que ainda tem.
/// </summary>
public sealed class MasterState
{
    const uint Gold = FastState.Gold, Red = FastState.Red, All = Gold | Red;
    public const uint Fusions = FastState.Fusions;
    /// <summary>As cartas fortes, de força maior que 2: 6, 5, 4 e 3 de cada clã.</summary>
    public const uint Strong = 0xFu | 0xFu << 14;

    struct Core
    {
        public ulong Cards, Key;
        public uint Table, Counts, Score, Trick, Pot;
        public int Avail;
    }

    // Trick: pontos 0-7, melhor carta + 1 8-12, assento dela 13-14, fusão 15, assento dela 16-17,
    // multiplicadores dourados 18-20, vermelhos 21-23, posição 24-26, vez 27-28, vasa 29-31.
    const int BestShift = 8, BestSeatShift = 13, FusedBit = 15, FusionSeatShift = 16, GoldMultShift = 18,
        RedMultShift = 21, CountShift = 24, TurnShift = 27, TrickShift = 29;

    static readonly Random sequence = new(20261205);
    static readonly ulong[] zUnplayed = Keys(28), zMine = Keys(28), zSlot = Keys(4 * 28), zCount = Keys(8 * 16),
        zTurn = Keys(4), zScore = Keys(4 * 64), zPot = Keys(3 * 64);

    readonly Core[] stack = new Core[Deck.Size + 4];
    Core core;
    int top, me, firstClan;
    bool winnerLeads;

    public int Me => me;
    public int MyClan => ClanOf(me);
    public int ClanOf(int seat) => seat & 1 ^ firstClan;
    public uint Unplayed => (uint)core.Cards & All;
    public uint Mine => (uint)(core.Cards >> 32);
    /// <summary>As cartas que um oculto pode ter: não jogadas e fora da minha mão.</summary>
    public uint Hidden => Unplayed & ~Mine;
    public ulong Key => core.Key;
    public int Avail => core.Avail;

    public int TablePoints => (int)(core.Trick & 255);
    public int Best => (int)(core.Trick >> BestShift & 31) - 1;
    public int BestSeat => (int)(core.Trick >> BestSeatShift & 3);
    public bool Fused => (core.Trick >> FusedBit & 1) != 0;
    public int TableGoldMultiplier => (int)(core.Trick >> GoldMultShift & 7);
    public int TableRedMultiplier => (int)(core.Trick >> RedMultShift & 7);
    public int TableCount => (int)(core.Trick >> CountShift & 7);
    public int Turn => (int)(core.Trick >> TurnShift & 3);
    public int Trick => (int)(core.Trick >> TrickShift & 7);
    public bool IsOver => Trick == GameState.TrickCount;
    public int TableCard(int slot) => (int)(core.Table >> 8 * slot & 255) - 1;

    public int Points(int clan) => (int)(core.Score >> 16 * clan & 1023);
    public int Multiplier(int clan) => (int)(core.Score >> 16 * clan + 10 & 63);
    public int Difference => Points(0) * Multiplier(0) - Points(1) * Multiplier(1);
    public int CountOf(int seat, int clan) => (int)(core.Counts >> 4 * (2 * seat + clan) & 15);
    public int Actor => Turn;
    public bool ActorIsMe => Turn == me;

    public static int Strength(int card) => FastState.Strength(card);
    public static int CardPoints(int card) => FastState.Points(1u << card);
    public static int ColorOf(int card) => card < 14 ? 0 : 1;

    /// <summary>O multiplicador da carta, que só vale para o clã da própria cor.</summary>
    public static int CardMultiplier(int card)
        => card < 14 ? FastState.GoldMultiplier(1u << card) : FastState.RedMultiplier(1u << card);

    /// <summary>As cores que um assento ainda tem, como máscara de cartas.</summary>
    public uint ColorsOf(int seat) => (CountOf(seat, 0) > 0 ? Gold : 0) | (CountOf(seat, 1) > 0 ? Red : 0);

    public void Load(PlayerView view)
    {
        if (view.Rules.Play != PlayRule.OwnHand)
            throw new NotSupportedException("O modelo Mestre joga só a variante \"sua mão\".");

        top = 0;
        me = view.Seat;
        winnerLeads = view.Rules.Lead == LeadRule.Winner;
        firstClan = (int)view.Clan ^ me & 1;
        var mine = Mask(view.Hand);
        var played = Mask(view.GoldCaptured) | Mask(view.RedCaptured) | Mask(view.Pot);
        foreach (var play in view.Table)
            played |= 1u << play.Card.Id;
        // A última vasa anulada perde as cartas; antes do fim do jogo isso não acontece.
        core = new() { Cards = (All & ~played) | (ulong)mine << 32 };
        core.Avail = FastState.Points(Unplayed);
        uint gold = Mask(view.GoldCaptured), red = Mask(view.RedCaptured), pot = Mask(view.Pot);
        core.Score = (uint)(FastState.Points(gold) | FastState.GoldMultiplier(gold) << 10)
            | (uint)(FastState.Points(red) | FastState.RedMultiplier(red) << 10) << 16;
        core.Pot = (uint)(FastState.Points(pot) | FastState.GoldMultiplier(pot) << 8 | FastState.RedMultiplier(pot) << 11);
        for (int seat = 0; seat < Seats.Count; seat++)
            if (seat != me)
                core.Counts |= (uint)(view.Backs[seat].Gold | view.Backs[seat].Red << 4) << 8 * seat;

        var leader = view.Leader;
        core.Trick = (uint)view.Trick << TrickShift | (uint)leader << TurnShift;
        StartTrick();
        // A mesa é refeita como se as cartas fossem jogadas agora, sem mexer nas mãos.
        for (int i = 0; i < view.Table.Count; i++)
            Place(view.Table[i].Card.Id, leader + i & 3);
        core.Trick = core.Trick & ~(3u << TurnShift) | (uint)view.Turn << TurnShift;
        core.Key = Recompute();
    }

    static uint Mask(IReadOnlyList<GameCard> cards)
    {
        uint mask = 0;
        foreach (var card in cards)
            mask |= 1u << card.Id;
        return mask;
    }

    /// <summary>Uma vasa começa valendo o acumulado das fusões.</summary>
    void StartTrick()
    {
        var pot = core.Pot;
        core.Trick = core.Trick & (3u << TurnShift | 7u << TrickShift)
            | pot & 255 | (pot >> 8 & 7) << GoldMultShift | (pot >> 11 & 7) << RedMultShift;
    }

    /// <summary>Põe a carta na mesa: valor, carta que faz a mesa e fusão.</summary>
    void Place(int card, int seat)
    {
        var trick = core.Trick;
        var slot = (int)(trick >> CountShift & 7);
        core.Table |= (uint)(card + 1) << 8 * slot;
        trick += (uint)CardPoints(card);
        var multiplier = (uint)CardMultiplier(card);
        trick += multiplier << (card < 14 ? GoldMultShift : RedMultShift);
        if ((Fusions >> card & 1) != 0 && (trick >> FusedBit & 1) == 0)
            trick |= 1u << FusedBit | (uint)seat << FusionSeatShift;
        var best = (int)(trick >> BestShift & 31) - 1;
        // Empate fica com quem jogou antes.
        if (best < 0 || Strength(card) > Strength(best))
            trick = trick & ~(31u << BestShift | 3u << BestSeatShift)
                | (uint)(card + 1) << BestShift | (uint)seat << BestSeatShift;
        core.Trick = trick + (1u << CountShift);
    }

    public void Apply(int card)
    {
        stack[top++] = core;
        var seat = Turn;
        var bit = 1ul << card;
        core.Cards &= ~bit;
        core.Key ^= zUnplayed[card];
        if ((core.Cards >> 32 & bit) != 0)
        {
            core.Cards &= ~(bit << 32);
            core.Key ^= zMine[card];
        }
        else
        {
            var index = 2 * seat + ColorOf(card);
            var count = (int)(core.Counts >> 4 * index & 15);
            core.Key ^= zCount[16 * index + count] ^ zCount[16 * index + count - 1];
            core.Counts -= 1u << 4 * index;
        }
        core.Avail -= CardPoints(card);
        core.Key ^= zSlot[28 * TableCount + card];
        Place(card, seat);
        var next = seat + 1 & 3;
        core.Key ^= zTurn[seat] ^ zTurn[next];
        core.Trick = core.Trick & ~(3u << TurnShift) | (uint)next << TurnShift;
        if (TableCount == Seats.Count)
            Finish();
    }

    public void Undo() => core = stack[--top];

    void Finish()
    {
        for (int slot = 0; slot < Seats.Count; slot++)
            core.Key ^= zSlot[28 * slot + TableCard(slot)];
        core.Key ^= PotKey(core.Pot);
        var trick = core.Trick;
        var number = (int)(trick >> TrickShift & 7) + 1;
        int leader;
        if ((trick >> FusedBit & 1) != 0)
        {
            leader = (int)(trick >> FusionSeatShift & 3);
            // Anulada: tudo vai para a próxima vasa, ou se perde na última.
            core.Pot = number == GameState.TrickCount ? 0
                : trick & 255 | (trick >> GoldMultShift & 7) << 8 | (trick >> RedMultShift & 7) << 11;
        }
        else
        {
            leader = (int)(trick >> BestSeatShift & 3);
            var clan = ColorOf((int)(trick >> BestShift & 31) - 1);
            core.Key ^= ScoreKey(core.Score);
            var multiplier = trick >> (clan == 0 ? GoldMultShift : RedMultShift) & 7;
            core.Score += (trick & 255 | multiplier << 10) << 16 * clan;
            core.Key ^= ScoreKey(core.Score);
            core.Pot = 0;
        }
        core.Key ^= PotKey(core.Pot);
        if (!winnerLeads)
            // Depois de quatro cartas a vez voltou a quem começou; inicia o próximo.
            leader = (int)(trick >> TurnShift & 3) + 1 & 3;
        core.Key ^= zTurn[trick >> TurnShift & 3] ^ zTurn[leader];
        core.Table = 0;
        core.Trick = (uint)number << TrickShift | (uint)leader << TurnShift;
        StartTrick();
    }

    static ulong ScoreKey(uint score) => zScore[score & 63] ^ zScore[64 + (score >> 10 & 63)]
        ^ zScore[128 + (score >> 16 & 63)] ^ zScore[192 + (score >> 26 & 63)];

    static ulong PotKey(uint pot) => zPot[pot & 63] ^ zPot[64 + (pot >> 8 & 7)] ^ zPot[128 + (pot >> 11 & 7)];

    /// <summary>A chave refeita do zero, para conferir a incremental. A vasa sai da contagem das cartas.</summary>
    public ulong Recompute()
    {
        ulong key = zTurn[Turn] ^ ScoreKey(core.Score) ^ PotKey(core.Pot);
        for (var rest = Unplayed; rest != 0; rest &= rest - 1)
            key ^= zUnplayed[BitOperations.TrailingZeroCount(rest)];
        for (var rest = Mine; rest != 0; rest &= rest - 1)
            key ^= zMine[BitOperations.TrailingZeroCount(rest)];
        for (int slot = 0; slot < TableCount; slot++)
            key ^= zSlot[28 * slot + TableCard(slot)];
        for (int index = 0; index < 8; index++)
            key ^= zCount[16 * index + (int)(core.Counts >> 4 * index & 15)];
        return key;
    }

    /// <summary>Uma sequência só para todas as tabelas: duas do mesmo tamanho não podem coincidir.</summary>
    static ulong[] Keys(int count)
    {
        var random = sequence;
        var keys = new ulong[count];
        foreach (ref var key in keys.AsSpan())
            key = (ulong)random.NextInt64() ^ (ulong)random.NextInt64() << 32;
        return keys;
    }

    public void CopyFrom(MasterState other)
    {
        (core, top, me, firstClan, winnerLeads) = (other.core, 0, other.me, other.firstClan, other.winnerLeads);
    }

    public object Snapshot() => (core.Cards, core.Key, core.Table, core.Counts, core.Score, core.Trick, core.Pot, core.Avail);

    /// <summary>A contagem dos ocultos soma as cartas que podem estar com eles.</summary>
    public bool CountsMatch()
    {
        int gold = 0, red = 0;
        for (int seat = 0; seat < Seats.Count; seat++)
            (gold, red) = (gold + CountOf(seat, 0), red + CountOf(seat, 1));
        return gold == BitOperations.PopCount(Hidden & Gold) && red == BitOperations.PopCount(Hidden & Red);
    }
}
