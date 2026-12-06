using Tatsu.AI;
using Tatsu.Game;
using Tatsu.Players;

namespace Tatsu.UI;

/// <summary>Uma carta na tela, sempre a caminho do seu alvo.</summary>
public sealed class CardMotion(GameCard card, CardView view)
{
    public GameCard Card => card;
    public CardView View => view;

    public float X, Y, W = CardView.Small, Flip;
    public float TargetX, TargetY, TargetW = CardView.Small, TargetFlip;
    public float Dim, Glow;
    public float Delay;
    public float Order;
    public bool HideOnArrival;
    public bool Visible = true;

    public void Update(float dt)
    {
        view.Dim = Motion.Approach(view.Dim, Dim, dt, 10);
        view.Glow = Motion.Approach(view.Glow, Glow, dt, 10);
        if ((Delay -= dt) > 0)
            return;

        X = Motion.Approach(X, TargetX, dt, 9, 0.2f);
        Y = Motion.Approach(Y, TargetY, dt, 9, 0.2f);
        W = Motion.Approach(W, TargetW, dt, 9, 0.2f);
        Flip = Motion.Approach(Flip, TargetFlip, dt, 8, 0.01f);
        if (HideOnArrival && MathF.Abs(X - TargetX) + MathF.Abs(Y - TargetY) < 14)
            Visible = false;

        // A posição fica no centro da carta, para crescer sem deslocar.
        view.W = W;
        view.Flip = Flip;
        view.LocalX = MathF.Round(X - W / 2);
        view.LocalY = MathF.Round(Y - W * CardView.Ratio / 2);
    }
}

public sealed class Pulse(float x, float y, int tint, float size)
{
    public float X => x;
    public float Y => y;
    public int Tint => tint;
    public float Size => size;
    public float Age;
}

/// <summary>
/// Conduz uma partida na tela: ritmo, bots, escolhas do humano e alvos das cartas.
/// </summary>
public sealed class Match
{
    enum Phase { Deal, Turn, Reveal, Collect, Over }

    public const int Human = 0;
    static readonly string[] names = ["Você", "Ryu", "Mizu", "Kaen"];

    readonly IBot[] bots;
    readonly Dictionary<int, CardMotion> motions;
    readonly List<CardMotion> order;
    Phase phase = Phase.Deal;
    TrickResult? result;
    readonly CancellationTokenSource source = new();
    Task<Move>? thinking;
    float timer = 1.9f;

    public Match(GameState state, IReadOnlyList<CardView> views, IReadOnlyList<AiModel> models, Random random)
    {
        State = state;
        bots = [.. Enumerable.Range(0, Seats.Count).Select(seat => models[seat].CreateBot(new Random(random.Next()), source.Token,
                // Só um bot pensa por vez; sobra um núcleo para a tela.
                Math.Max(1, Environment.ProcessorCount - 1)))];
        motions = views.ToDictionary(view => view.Card.Id, view => new CardMotion(view.Card, view));
        order = [.. motions.Values];

        var (w, h) = (Window.Width, Window.Height);
        int index = 0;
        for (int round = 0; round < GameState.TrickCount; round++)
            for (int seat = 0; seat < Seats.Count; seat++)
            {
                var motion = motions[Sorted(seat)[round].Id];
                (motion.X, motion.Y) = (w / 2f, h / 2f + 10);
                motion.Delay = 0.25f + index * 0.045f;
                motion.Order = index++;
                motion.View.LocalX = motion.X - motion.W / 2;
                motion.View.LocalY = motion.Y - motion.W * CardView.Ratio / 2;
                (motion.View.Flip, motion.View.Dim, motion.View.Glow, motion.View.Hover) = (0, 0, 0, false);
                var card = motion.Card;
                motion.View.Clicked = () => Play(card);
            }
        Say("Distribuindo as cartas", Palette.Ivory, 1.6f);
    }

    public GameState State { get; }
    public List<Pulse> Pulses { get; } = [];
    public string Toast { get; private set; } = "";
    public int ToastTint { get; private set; }
    public float ToastTime { get; private set; }
    public float SwirlPower { get; private set; }
    public bool Finished => phase == Phase.Over;

    /// <summary>A vasa terminou mas ainda está exposta: o placar espera a coleta.</summary>
    public bool Revealing => phase == Phase.Reveal;
    public int TrickNumber => Math.Min(GameState.TrickCount, State.Trick + (Revealing ? 0 : 1));
    public bool Choosing => phase == Phase.Turn && State.Actor == Human;

    /// <summary>O assento que deve agir, ou -1 fora da hora de jogar.</summary>
    public int ActiveSeat => phase == Phase.Turn ? State.Actor : -1;
    public IEnumerable<CardView> Visible => order.Where(m => m.Visible).Select(m => m.View);
    public static string NameOf(int seat) => names[seat];
    public bool CanAsk(int seat) => Choosing && State.LegalMoves().Contains(new AskPlayer(seat));

    /// <summary>O pedido do turno, como texto sobre a mesa.</summary>
    public string Prompt
    {
        get
        {
            if (phase != Phase.Turn)
                return "";
            if (State.Asked == Human)
                return $"{NameOf(State.Turn)} pediu: escolha uma carta {Adjective(State.ClanOf(State.Turn))} da sua mão";
            if (State.Asked is int asked)
                return $"{NameOf(State.Turn)} pediu uma carta a {NameOf(asked)}...";
            if (State.Turn != Human)
                return $"{NameOf(State.Turn)} está pensando...";
            var moves = State.LegalMoves();
            if (moves.All(m => m is AskPlayer))
                return "Sua vez: você não tem cartas do seu clã, peça a outro jogador";
            return moves.Any(m => m is AskPlayer)
                ? "Sua vez: jogue uma carta do seu clã ou peça a outro jogador"
                : "Sua vez: jogue qualquer carta";
        }
    }

    static string Adjective(Clan clan) => clan == Clan.Gold ? "dourada" : "vermelha";

    /// <summary>Avança o tempo. Devolve se a ordem ou a visibilidade das cartas mudou.</summary>
    public bool Update(float dt)
    {
        ToastTime = MathF.Max(0, ToastTime - dt);
        foreach (var pulse in Pulses)
            pulse.Age += dt;
        Pulses.RemoveAll(p => p.Age > 1.2f);
        SwirlPower = Motion.Approach(SwirlPower, State.Pot.Count > 0 && !Revealing ? 1 : 0, dt, 4);

        if ((timer -= dt) <= 0)
            Step();

        Arrange();
        var before = order.Where(m => m.Visible).Select(m => m.Card.Id).ToArray();
        foreach (var motion in order)
            motion.Update(dt);
        order.Sort((a, b) => a.Order.CompareTo(b.Order));
        return !before.SequenceEqual(order.Where(m => m.Visible).Select(m => m.Card.Id));
    }

    void Step()
    {
        switch (phase)
        {
            case Phase.Deal:
                BeginTurn();
                break;

            case Phase.Turn when State.Actor != Human:
                // Pensa fora da thread da janela; a vez só anda quando a resposta chega.
                if (thinking is null)
                {
                    var bot = bots[State.Actor];
                    var view = State.ViewFor(State.Actor);
                    var moves = State.LegalMoves();
                    thinking = Task.Run(() => bot.Choose(view, moves), source.Token);
                }
                else if (thinking.IsCompleted)
                {
                    var move = thinking.Result;
                    thinking = null;
                    Do(move);
                }
                break;

            case Phase.Reveal:
                phase = Phase.Collect;
                timer = 0.95f;
                Collect();
                break;

            case Phase.Collect:
                result = null;
                if (State.IsOver)
                    phase = Phase.Over;
                else BeginTurn();
                break;
        }
    }

    /// <summary>Abandona a partida, interrompendo um bot que esteja pensando.</summary>
    public void Cancel() => source.Cancel();

    void BeginTurn()
    {
        phase = Phase.Turn;
        timer = 0.95f;
    }

    void Play(GameCard card)
    {
        if (Choosing && State.LegalMoves().Contains(new PlayCard(card)))
            Do(new PlayCard(card));
    }

    public void Ask(int seat)
    {
        if (CanAsk(seat))
            Do(new AskPlayer(seat));
    }

    void Do(Move move)
    {
        var owner = State.Turn;
        var ended = State.Apply(move);
        BeginTurn();
        if (move is AskPlayer ask)
        {
            Say($"{NameOf(owner)} pede uma carta a {(ask.Seat == Human ? "você" : NameOf(ask.Seat))}", Palette.Tone(State.ClanOf(owner)), 1.1f);
            timer = 1.3f;
            return;
        }

        var motion = motions[((PlayCard)move).Card.Id];
        motion.Order = 100 + State.Trick * 10 + (ended?.Plays.Count ?? State.Table.Count);
        if (motion.Card.IsFusion)
        {
            var (x, y) = Spot(owner);
            Pulses.Add(new(x, y, Palette.Gold, 210));
            Pulses.Add(new(x, y, Palette.Red, 150));
        }
        if (ended is null)
            return;

        result = ended;
        phase = Phase.Reveal;
        timer = 2f;
        Announce(ended);
    }

    void Announce(TrickResult trick)
    {
        var (x, y) = Spot(trick.Decisive.Owner);
        if (trick.Winner is Clan winner)
        {
            var bonus = trick.Cards.Count > Seats.Count ? $" · {trick.Cards.Count} cartas!" : "";
            Say($"Clã {Palette.Name(winner)} vence a vasa{bonus}", Palette.Tone(winner), 2f);
            Pulses.Add(new(x, y, Palette.Tone(winner), 220));
            return;
        }
        Say(trick.Lost ? $"Fusão na última vasa: {trick.Cards.Count} cartas perdidas"
            : $"Fusão! {trick.Cards.Count} cartas em disputa", 0xFF9D5C, 2f);
    }

    void Collect()
    {
        if (result is not { } trick)
            return;

        var (w, h) = (Window.Width, Window.Height);
        for (int i = 0; i < trick.Cards.Count; i++)
        {
            var motion = motions[trick.Cards[i].Id];
            motion.Delay = i * 0.04f;
            motion.Glow = 0;
            if (trick.Winner is null && !trick.Lost)
                continue;

            motion.HideOnArrival = true;
            motion.TargetW = CardView.Small;
            motion.TargetFlip = 0;
            (motion.TargetX, motion.TargetY) = trick.Winner is not Clan winner
                ? (w / 2f, -120f)
                : (winner == State.ClanOf(Human) ? 145 : w - 145, h - 95);
        }
    }

    /// <summary>O centro da carta jogada na vez de um assento.</summary>
    static (float X, float Y) Spot(int seat)
    {
        var (x, y) = (Window.Width / 2f, Window.Height / 2f + 22);
        return seat switch
        {
            0 => (x, y - 76),
            1 => (x - 150, y),
            2 => (x, y + 76),
            _ => (x + 150, y)
        };
    }

    List<GameCard> Sorted(int seat) => seat == Human
        ? [.. State.Hand(seat).OrderBy(c => c.Clan == State.ClanOf(Human) ? 0 : 1)
            .ThenBy(c => c.IsFusion ? 9 : c.Strength == 0 ? 8 : 6 - c.Strength).ThenBy(c => c.Points + c.Multiplier)]
        // Não ordena por força: revelaria informação oculta.
        : [.. State.Hand(seat).OrderBy(c => c.Clan).ThenBy(c => c.Id * 37 % 101)];

    void Arrange()
    {
        float w = Window.Width, h = Window.Height;
        var choosing = Choosing;
        var moves = choosing ? State.LegalMoves() : [];

        for (int seat = 0; seat < Seats.Count; seat++)
        {
            var hand = Sorted(seat);
            for (int i = 0; i < hand.Count; i++)
            {
                var motion = motions[hand[i].Id];
                var slot = i - (hand.Count - 1) / 2f;
                motion.Glow = 0;
                if (seat == Human)
                {
                    var legal = moves.Contains(new PlayCard(hand[i]));
                    motion.TargetX = w / 2 + slot * 106;
                    motion.TargetY = 96 + (legal && motion.View.Hover ? 22 : 0);
                    motion.TargetW = CardView.Big;
                    motion.TargetFlip = 1;
                    motion.Dim = choosing && !legal ? 1 : 0;
                    motion.Glow = legal ? motion.View.Hover ? 1 : 0.4f : 0;
                    if (phase != Phase.Deal)
                        motion.Order = 50 + i;
                    continue;
                }

                motion.TargetW = CardView.Small;
                (motion.TargetX, motion.TargetY) = seat switch
                {
                    1 => (60, h / 2 + 22 - slot * 34),
                    2 => (w / 2 + slot * 54, h - 56),
                    _ => (w - 60, h / 2 + 22 - slot * 34)
                };
                motion.Order = phase == Phase.Deal ? motion.Order : i;
                motion.Dim = 0;
            }
        }

        if (phase == Phase.Collect)
        {
            ArrangePot();
            return;
        }

        foreach (var play in result?.Plays ?? State.Table)
        {
            var motion = motions[play.Card.Id];
            (motion.TargetX, motion.TargetY) = Spot(play.Owner);
            motion.TargetW = CardView.Big;
            motion.TargetFlip = 1;
            motion.Dim = result is not null && play != result.Decisive && !play.Card.IsFusion ? 0.6f : 0;
            motion.Glow = result is not null && (play == result.Decisive || play.Card.IsFusion) ? 1 : 0;
        }
        if (result is null)
            ArrangePot();
    }

    void ArrangePot()
    {
        for (int i = 0; i < State.Pot.Count; i++)
        {
            var motion = motions[State.Pot[i].Id];
            motion.TargetX = Window.Width / 2f - 330 + i % 4 * 26;
            motion.TargetY = Window.Height / 2f + 50 - i / 4 * 50;
            motion.TargetW = CardView.Small;
            motion.TargetFlip = 1;
            motion.Order = 60 + i;
            motion.Dim = motion.Glow = 0;
        }
    }

    void Say(string text, int tint, float seconds)
        => (Toast, ToastTint, ToastTime) = (text, tint, seconds);
}
