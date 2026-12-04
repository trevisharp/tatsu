using Tatsu.Game;

namespace Tatsu.Players;

/// <summary>
/// Escolhe uma entre as jogadas legais, conhecendo só a visão do próprio assento.
/// Também é chamado para responder a um pedido (view.Asked == view.Seat).
/// </summary>
public interface IBot
{
    Move Choose(PlayerView view, IReadOnlyList<Move> moves);
}

public sealed class RandomBot(Random random) : IBot
{
    public Move Choose(PlayerView view, IReadOnlyList<Move> moves)
        => moves[random.Next(moves.Count)];
}
