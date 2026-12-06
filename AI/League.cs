using System.Diagnostics;
using System.Text.Json;

namespace Tatsu.AI;

/// <summary>
/// A liga das redes. Cada geração: os modelos ativos jogam entre si para gerar um dataset, uma rede nova
/// é treinada com os datasets mais recentes e entra na liga, e um torneio atualiza o ELO. Acima de 6
/// ativos, o mais fraco se aposenta, mas fica guardado. No fim, --estrelas dá aos modelos nomes de
/// estrelas pelo tamanho: do mais fraco ao mais forte.
/// </summary>
public static class League
{
    /// <summary>Das menores às maiores.</summary>
    public static readonly string[] Stars =
    [
        "Próxima Centauri", "Barnard", "Sol", "Alfa Centauri", "Sírius", "Vega", "Arcturo", "Aldebarã",
        "Pólux", "Rigel", "Deneb", "Antares", "Betelgeuse", "VY Canis Majoris", "UY Scuti", "Stephenson 2-18"
    ];

    const int MaxActive = 6;
    const string Folder = "Redes", StateFile = "Redes/liga.json", RatingsFile = "Redes/liga-elo.json";

    sealed class State
    {
        public int Generation { get; set; }
        public List<string> Active { get; set; } = [];
        public List<string> Retired { get; set; } = [];
        public List<string> Datasets { get; set; } = [];
    }

    static readonly JsonSerializerOptions options = new() { WriteIndented = true };

    /// <summary>--liga gerações [--partidas 40000] [--torneio 4000] [--camadas 128 64] [--mundos 16] [modelos iniciais...]</summary>
    public static void Run(string[] args)
    {
        var generations = int.Parse(args[0]);
        int games = 40000, tournament = 4000, h1 = 128, h2 = 64, worlds = 16;
        List<string> initial = [];
        for (int i = 1; i < args.Length; i++)
            switch (args[i])
            {
                case "--partidas": games = int.Parse(args[++i]); break;
                case "--torneio": tournament = int.Parse(args[++i]); break;
                case "--camadas": (h1, h2) = (int.Parse(args[++i]), int.Parse(args[++i])); break;
                case "--mundos": worlds = int.Parse(args[++i]); break;
                default: initial.Add(args[i]); break;
            }

        var state = File.Exists(StateFile) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile))! : new();
        foreach (var spec in initial.Where(s => !state.Active.Contains(s) && !state.Retired.Contains(s)))
            state.Active.Add(spec);
        var store = new ModelStore(RatingsFile);
        var variant = Variant.All.First(v => v.Rules == UI.Features.Focus);
        for (int g = 0; g < generations; g++)
        {
            var number = ++state.Generation;
            var clock = Stopwatch.StartNew();
            AiModel[] active = [.. state.Active.Select(TournamentCli.Parse)];
            Log($"geração {number}: {string.Join(", ", state.Active)}");

            var dataset = $"resultados/redes/liga{number}.bin";
            Dataset.Save(dataset, Dataset.Generate(games, active, 0.03, number * 1009));
            state.Datasets.Add(dataset);
            var recent = state.Datasets.TakeLast(3).Where(File.Exists).ToArray();
            Log($"  dataset {games} partidas; treino com {recent.Length} datasets");

            var name = $"n{number}";
            var network = Trainer.Train(Dataset.Load(recent), h1, h2, 14, 1e-3f, number, line => { });
            network.Save(Network.FileOf(name));
            var model = $"Neural-{name}-{worlds}-1";
            state.Active.Add(model);
            active = [.. state.Active.Select(TournamentCli.Parse)];

            foreach (var m in active)
                store.Add(m);
            var t = new Tournament(store, active, variant, tournament);
            t.Completion.Wait();
            var ratings = store.RatingsOf(variant.Key);
            var ranked = active.OrderByDescending(m => ratings[m.Key].Elo).ToList();
            foreach (var m in ranked)
                Log($"  {ratings[m.Key].Elo,6:0} ±{ratings[m.Key].Margin,3:0}  {m.Key}");
            while (state.Active.Count > MaxActive)
            {
                var weakest = ranked[^1];
                ranked.RemoveAt(ranked.Count - 1);
                state.Active.Remove(state.Active.First(s => TournamentCli.Parse(s) == weakest));
                state.Retired.Add(Spec(weakest));
                Log($"  aposentado: {weakest.Key}");
            }
            Directory.CreateDirectory(Folder);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state, options));
            Log($"  {clock.Elapsed.TotalMinutes:0.0} min");
        }
    }

    /// <summary>O texto que recria o modelo no --duel, --rate e na liga.</summary>
    static string Spec(AiModel model) => model.Evaluator switch
    {
        EvaluatorKind.Random => "Random",
        EvaluatorKind.Neural => $"Neural-{model.Net}-{model.Worlds}-{model.Depth}",
        EvaluatorKind.Master => $"Master-{model.Depth}-{model.Width}-{model.Middle}-{model.Endgame}" + (model.Options == 0 ? "" : $"-{(int)model.Options}"),
        EvaluatorKind.Expectation => $"Expectation-{model.Depth}-{model.Width}-{(int)model.Options}-{model.Millis}",
        _ => $"{model.Evaluator}-{model.Depth}-{model.Worlds}"
    };

    /// <summary>
    /// --estrelas [modelos...]: dá nomes de estrelas pelo ELO aos modelos escolhidos (sem nenhum, a todos
    /// os da liga), grava Redes/estrelas.json só com eles e soma tudo ao arquivo do usuário.
    /// </summary>
    public static void Name(string[] extras)
    {
        var league = new ModelStore(RatingsFile);
        AiModel[] chosen = extras.Length > 0 ? [.. extras.Select(TournamentCli.Parse)] : [.. league.Models];
        var variant = Variant.All.First(v => v.Rules == UI.Features.Focus);
        var ratings = league.RatingsOf(variant.Key);
        // O produto leva só os escolhidos, com os confrontos entre eles.
        var product = Path.Combine(Folder, "estrelas.json");
        File.Delete(product);
        var store = new ModelStore(product);
        foreach (var model in store.Models.ToList())
            store.Remove(model);
        foreach (var model in chosen)
            store.Add(model);
        store.Merge(league);
        foreach (var model in store.Models.Except(chosen).ToList())
            store.Remove(model);
        var ranked = chosen.Where(m => m != AiModel.Random && ratings.TryGetValue(m.Key, out var r) && r.Games > 0)
            .OrderBy(m => ratings[m.Key].Elo).ToList();
        // Espalha as estrelas: o mais fraco é a menor e o mais forte, a maior.
        for (int i = 0; i < ranked.Count; i++)
        {
            var star = Stars[ranked.Count == 1 ? Stars.Length - 1 : i * (Stars.Length - 1) / (ranked.Count - 1)];
            store.SetName(ranked[i], star);
            Log($"{ratings[ranked[i].Key].Elo,6:0}  {star,-18} {ranked[i].Label}");
        }
        store.Save();
        ModelStore.Shared.Merge(store);
        Log($"→ {Folder}/estrelas.json e o arquivo do usuário");
    }

    static void Log(string line) => Console.WriteLine(line);
}
