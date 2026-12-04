using Tatsu.Players;
using Tatsu.UI;

if (args is ["--simulate", ..])
{
    Simulation.Run(args.Length > 1 ? int.Parse(args[1]) : 2000);
    return;
}

App.Run<Menu>(app =>
{
    app.Title = "Tatsu";
    app.Size = (1280, 800);
    app.Background = new(0.02f, 0.03f, 0.05f, 1);
    Window.MinimumSize = (1100, 720);
});
