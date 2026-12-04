using System.Numerics;

namespace Tatsu.AI;

/// <summary>
/// As jogadas mais promissoras em ordem, achadas por posição de bit e sem dar nota a cada carta.
/// Em cada clã: bits 0 a 4 são forças 6 a 2, 5 a 9 os uns de 3 a 7 pontos, 10 a 12 ×1 a ×3 e 13 a fusão.
/// </summary>
public static class Candidates
{
    const uint Strong = 0x1F, Ones = 0x1F << 5, Multipliers = 7 << 10;

    /// <summary>Uma lista curta montada sem alocação; repetidas e ausentes são ignoradas.</summary>
    ref struct Builder(Span<byte> output, uint available, int limit)
    {
        readonly Span<byte> output = output;
        uint left = available;
        public int Count;

        /// <summary>A carta de menor bit do grupo.</summary>
        public void First(uint group)
        {
            if ((group & left) is var hit and not 0)
                Take(BitOperations.TrailingZeroCount(hit));
        }

        /// <summary>A carta de maior bit do grupo.</summary>
        public void Last(uint group)
        {
            if ((group & left) is var hit and not 0)
                Take(31 - BitOperations.LeadingZeroCount(hit));
        }

        void Take(int move)
        {
            if (Count >= limit)
                return;
            output[Count++] = (byte)move;
            left &= ~(1u << move);
        }

        public void Rest()
        {
            while (left != 0 && Count < limit)
                Take(BitOperations.TrailingZeroCount(left));
        }
    }

    /// <summary>Preenche a saída e devolve quantas são. Largura 0 devolve todas, na mesma ordem.</summary>
    public static int Fill(BlindState state, Span<byte> output, int width)
    {
        var cards = state.Cards();
        var asks = state.Asks();

        int best = -1, strength = -1;
        uint disputed = state.Pot;
        var fused = false;
        for (int i = 0; i < state.TableCount; i++)
        {
            var card = state.TableCard(i);
            disputed |= 1u << card;
            fused |= (FastState.Fusions >> card & 1) != 0;
            if (FastState.Strength(card) > strength)
                (best, strength) = (card, FastState.Strength(card));
        }
        var clan = state.ActorClan;
        int shift = clan == 0 ? 0 : 14, other = 14 - shift;
        var last = state.TableCount == 3;
        var rich = FastState.Points(disputed)
            + 4 * (FastState.GoldMultiplier(disputed) + FastState.RedMultiplier(disputed)) >= 7;

        // Forças que superam a líder são os bits mais baixos; a força 0 perde também para os uns.
        var above = strength switch
        {
            < 0 => Strong | Ones | Multipliers,
            0 => Strong | Ones,
            _ => (1u << 6 - strength) - 1
        } << shift;
        uint strong = Strong << shift, ones = Ones << shift, multipliers = Multipliers << shift;
        uint rivalStrong = Strong << other, rivalOnes = Ones << other, rivalMultipliers = Multipliers << other;
        var fusions = FastState.Fusions;
        var list = new Builder(output, cards | asks, width == 0 ? 32 : width);

        // Pedir ao parceiro abre outra mão, então sempre entra; deixar um rival escolher é o último recurso.
        if (state.ActorClan == state.MyClan && width != 1)
            list.First(asks & (1u << BlindState.AskFriend | 1u << BlindState.AskMe));

        if (fused)
        {
            list.First(ones);
            list.First(rivalOnes);
            list.Last(strong);
            list.First(rivalStrong);
            list.First(multipliers);
        }
        else if (best >= 0 && best / 14 == clan)
        {
            // Minha cor já ganha: põe pontos, e reforça se alguém ainda joga.
            list.Last(ones);
            if (!last)
                list.First(strong);
            list.Last(multipliers);
            list.Last(rivalMultipliers);
            list.Last(rivalOnes);
            list.Last(strong);
            list.First(ones);
        }
        else if ((cards & above) != 0 && (rich || last))
        {
            if (last)
                list.Last(strong & above);
            else list.First(strong & above);
            list.Last(ones & above);
            list.First(fusions);
            list.Last(strong & above);
            list.First(rivalStrong);
            list.First(ones);
            list.Last(multipliers & above);
        }
        else if (rich)
        {
            // Não dá para vencer: anula, ou descarta o que custa menos.
            list.First(fusions);
            list.First(rivalStrong);
            list.First(ones);
            list.Last(strong);
            list.First(rivalOnes);
            list.First(multipliers);
        }
        else
        {
            // Mesa barata: guarda força, ou queima a força do rival.
            if (best >= 0)
                list.First(rivalStrong);
            list.Last(strong);
            list.First(ones);
            list.First(strong);
            list.First(rivalOnes);
            list.Last(rivalStrong);
            list.Last(ones);
            list.First(fusions);
        }
        list.Rest();
        return list.Count;
    }
}
