namespace Tatsu.Game;

/// <summary>Variante A: que cartas podem ser jogadas.</summary>
public enum PlayRule
{
    /// <summary>Só cartas do próprio clã, da mão ou pedindo a outro jogador.</summary>
    OwnClanOrAsk,

    /// <summary>Qualquer carta, mas apenas da própria mão.</summary>
    OwnHand
}

/// <summary>Variante B: quem inicia a próxima vasa.</summary>
public enum LeadRule
{
    /// <summary>O início roda em sentido horário.</summary>
    Clockwise,

    /// <summary>Inicia quem jogou a carta vencedora, ou a primeira fusão.</summary>
    Winner
}

public sealed record Rules(PlayRule Play, LeadRule Lead);

/// <summary>Os assentos em sentido horário. Parceiros ficam frente a frente.</summary>
public static class Seats
{
    public const int Count = 4;

    public static int Next(int seat) => (seat + 1) % Count;
    public static int Partner(int seat) => (seat + 2) % Count;
}

public abstract record Move;

/// <summary>Jogar uma carta da mão. Também é a resposta a um pedido.</summary>
public sealed record PlayCard(GameCard Card) : Move;

/// <summary>Pedir que outro jogador escolha e jogue, na sua vez, uma carta do seu clã.</summary>
public sealed record AskPlayer(int Seat) : Move;

/// <summary>Uma carta na mesa. Owner é o dono da vez; Holder é de quem era a carta.</summary>
public sealed record TablePlay(GameCard Card, int Owner, int Holder);

/// <summary>
/// O fim de uma vasa. Winner é nulo quando houve fusão; Lost indica cartas descartadas na última.
/// </summary>
public sealed record TrickResult(
    IReadOnlyList<TablePlay> Plays,
    IReadOnlyList<GameCard> Cards,
    Clan? Winner,
    TablePlay Decisive,
    bool Lost);

public sealed record Score(int Simple, int Multiplier)
{
    public int Total => Simple * Multiplier;

    public static Score Of(Clan clan, IReadOnlyCollection<GameCard> captured) => new(
        captured.Sum(c => c.Points),
        captured.Where(c => c.Clan == clan).Sum(c => c.Multiplier));
}
