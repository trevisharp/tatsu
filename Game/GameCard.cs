namespace Tatsu.Game;

public enum Clan { Gold, Red }

/// <summary>
/// Uma carta. A cor é pública (frente e verso); o resto só é visto por quem a segura.
/// </summary>
public sealed record GameCard(int Id, Clan Clan, int Strength, int Points, int Multiplier, bool IsFusion = false);

public static class Deck
{
    public const int Size = 28;

    /// <summary>
    /// Cria as 28 cartas, 14 por clã.
    /// </summary>
    public static List<GameCard> Create()
    {
        List<GameCard> cards = [];
        foreach (var clan in Enum.GetValues<Clan>())
        {
            void Add(int strength, int points, int multiplier, bool fusion = false)
                => cards.Add(new(cards.Count, clan, strength, points, multiplier, fusion));

            for (int strength = 6; strength >= 2; strength--)
                Add(strength, 1, 0);
            for (int points = 3; points <= 7; points++)
                Add(1, points, 0);
            for (int multiplier = 1; multiplier <= 3; multiplier++)
                Add(0, 0, multiplier);
            Add(0, 0, 0, fusion: true);
        }
        return cards;
    }
}
