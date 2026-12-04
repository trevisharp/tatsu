using Tatsu.Players;

if (args is ["--simulate", ..])
{
    Simulation.Run(args.Length > 1 ? int.Parse(args[1]) : 2000);
    return;
}
