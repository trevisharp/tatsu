using System.Numerics;

namespace Tatsu.AI;

/// <summary>
/// Estima, a favor do dourado e entre -1 e 1, quem vai ganhar. O fim de jogo é exato e não passa por aqui.
/// </summary>
public abstract class Evaluator
{
    public abstract float Evaluate(FastState state);

    /// <summary>Fim de jogo: vencer vale muito mais que a margem.</summary>
    public static float Final(int difference)
        => MathF.Sign(difference) * 0.5f + 0.5f * Squash(difference);

    protected static float Squash(float difference)
        => difference / (MathF.Abs(difference) + 60);

    public static Evaluator Create(EvaluatorKind kind) => kind switch
    {
        EvaluatorKind.Score => new ScoreEvaluator(),
        EvaluatorKind.Potential => new PotentialEvaluator(),
        EvaluatorKind.Strategist => new StrategistEvaluator(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public enum EvaluatorKind { Random, Score, Potential, Strategist, Expectation, Master, Neural }

/// <summary>Nível 1: só o placar atual. Sem multiplicador não enxerga valor nos pontos.</summary>
public sealed class ScoreEvaluator : Evaluator
{
    public override float Evaluate(FastState state) => Squash(state.Difference);
}

/// <summary>
/// Nível 2: supõe que cada lado conquista metade do que falta, e que a vasa na mesa tende a
/// ficar com a cor que a lidera.
/// </summary>
public sealed class PotentialEvaluator : Evaluator
{
    const float Lead = 0.75f;

    public override float Evaluate(FastState state)
    {
        var rest = ~(state.GoldCaptured | state.RedCaptured) & (FastState.Gold | FastState.Red);
        uint disputed = state.Pot;
        var fused = false;
        int best = -1, bestStrength = -1;
        for (int i = 0; i < state.TableCount; i++)
        {
            var card = state.TableCard(i);
            disputed |= 1u << card;
            fused |= (FastState.Fusions >> card & 1) != 0;
            if (FastState.Strength(card) > bestStrength)
                (best, bestStrength) = (card, FastState.Strength(card));
        }
        rest &= ~disputed;
        var share = best < 0 || fused ? 0.5f : best < 14 ? Lead : 1 - Lead;
        var tablePoints = FastState.Points(disputed);
        var handPoints = FastState.Points(rest) * 0.5f;

        var gold = (FastState.Points(state.GoldCaptured) + tablePoints * share + handPoints)
            * (FastState.GoldMultiplier(state.GoldCaptured)
                + FastState.GoldMultiplier(disputed) * share + FastState.GoldMultiplier(rest) * 0.5f);
        var red = (FastState.Points(state.RedCaptured) + tablePoints * (1 - share) + handPoints)
            * (FastState.RedMultiplier(state.RedCaptured)
                + FastState.RedMultiplier(disputed) * (1 - share) + FastState.RedMultiplier(rest) * 0.5f);
        return Squash(gold - red);
    }
}

/// <summary>
/// Nível 3: estima quem controla as próximas vasas pelas forças restantes e por quem as segura,
/// e a chance de a vasa atual ficar com quem lidera.
/// </summary>
public sealed class StrategistEvaluator : Evaluator
{
    public override float Evaluate(FastState state)
    {
        uint goldHands = 0, redHands = 0;
        for (int seat = 0; seat < 4; seat++)
            if (state.ClanOf(seat) == 0)
                goldHands |= state.Hand(seat);
            else redHands |= state.Hand(seat);
        var all = goldHands | redHands;

        // Uma carta forte na mão do adversário só será jogada quando convier a ele.
        var foreign = state.OwnClanOnly ? 1f : 0.45f;
        var goldPower = Power(goldHands & FastState.Gold) + foreign * Power(redHands & FastState.Gold);
        var redPower = Power(redHands & FastState.Red) + foreign * Power(goldHands & FastState.Red);
        var control = 0.5f + 0.45f * (goldPower - redPower) / (goldPower + redPower + 6);

        uint disputed = state.Pot;
        var fused = false;
        int best = -1, bestStrength = -1;
        for (int i = 0; i < state.TableCount; i++)
        {
            var card = state.TableCard(i);
            disputed |= 1u << card;
            fused |= (FastState.Fusions >> card & 1) != 0;
            if (FastState.Strength(card) > bestStrength)
                (best, bestStrength) = (card, FastState.Strength(card));
        }

        // Chance de o que está em disputa ir para o dourado.
        var disputedGold = control;
        if (best >= 0 && !fused)
        {
            var threats = 0f;
            for (var rest = all & (best < 14 ? FastState.Red : FastState.Gold); rest != 0; rest &= rest - 1)
                if (FastState.Strength(BitOperations.TrailingZeroCount(rest)) > bestStrength)
                    threats++;
            var open = (4 - state.TableCount) / 4f;
            var hold = 1 - open * threats / (threats + 1.2f);
            disputedGold = best < 14 ? hold : 1 - hold;
        }
        // Vasa final anulada: o que está em disputa se perde.
        var alive = fused && state.Trick == 6 ? 0f : 1f;

        var tablePoints = FastState.Points(disputed) * alive;
        var handPoints = FastState.Points(all);
        var tilt = state.OwnClanOnly ? 0f : 0.15f;
        var gold = (FastState.Points(state.GoldCaptured) + tablePoints * disputedGold + handPoints * control)
            * (FastState.GoldMultiplier(state.GoldCaptured)
                + FastState.GoldMultiplier(disputed) * disputedGold * alive
                + FastState.GoldMultiplier(goldHands) * Share(control + tilt)
                + FastState.GoldMultiplier(redHands) * Share(control - tilt));
        var red = (FastState.Points(state.RedCaptured) + tablePoints * (1 - disputedGold) + handPoints * (1 - control))
            * (FastState.RedMultiplier(state.RedCaptured)
                + FastState.RedMultiplier(disputed) * (1 - disputedGold) * alive
                + FastState.RedMultiplier(redHands) * Share(1 - control + tilt)
                + FastState.RedMultiplier(goldHands) * Share(1 - control - tilt));
        return Squash(gold - red);
    }

    static float Share(float value) => Math.Clamp(value, 0.05f, 0.95f);

    static float Power(uint cards)
    {
        var power = 0f;
        for (; cards != 0; cards &= cards - 1)
        {
            var strength = FastState.Strength(BitOperations.TrailingZeroCount(cards));
            power += strength * strength * 0.25f;
        }
        return power;
    }
}
