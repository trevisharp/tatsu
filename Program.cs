using Tatsu.AI;
using Tatsu.Players;
using Tatsu.UI;

if (args.Contains("--variantes"))
{
    Features.AllVariants = true;
    args = [.. args.Where(arg => arg != "--variantes")];
}

if (args is ["--liga", ..])
{
    League.Run(args[1..]);
    return;
}

if (args is ["--estrelas", ..])
{
    League.Name(args[1..]);
    return;
}

if (args is ["--dataset", ..])
{
    Dataset.Run(args[1..]);
    return;
}

if (args is ["--train", ..])
{
    Dataset.Train(args[1..]);
    return;
}

if (args is ["--rate", ..])
{
    TournamentCli.Rate(args[1..]);
    return;
}

if (args is ["--simulate", ..])
{
    Simulation.Run(args.Length > 1 ? int.Parse(args[1]) : 2000);
    return;
}

if (args is ["--tournament", ..])
{
    int Arg(int index, int value) => args.Length > index ? int.Parse(args[index]) : value;
    TournamentCli.Run(Arg(1, 400), Arg(2, 4), Arg(3, 8), Arg(4, 0));
    return;
}

if (args is ["--luck", ..])
{
    LuckStudy.Run(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4..]);
    return;
}

if (args is ["--duel", ..])
{
    TournamentCli.Duel(int.Parse(args[1]), int.Parse(args[2]), args[3..]);
    return;
}

if (args is ["--bench", ..])
{
    Benchmark.Run(args.Length > 1 ? [.. args[1..].Select(int.Parse)] : [4, 6, 8, 10]);
    return;
}

App.Run<Menu>(app =>
{
    app.Title = "Tatsu";
    app.Size = (1280, 800);
    app.Background = new(0.02f, 0.03f, 0.05f, 1);
    Window.MinimumSize = (1100, 720);
});
