using System.Text.Json;
using System.Text.Json.Serialization;
using Tatsu.Game;

namespace Tatsu.AI;

/// <summary>As 4 variantes, e "todas", que sorteia uma a cada par de partidas. Cada uma tem ELO próprio.</summary>
public sealed record Variant(string Key, string Label, Rules? Rules)
{
    public static readonly IReadOnlyList<Variant> All =
    [
        new("Todas", "Todas (sorteadas)", null),
        .. from play in Enum.GetValues<PlayRule>()
           from lead in Enum.GetValues<LeadRule>()
           select new Variant($"{play}-{lead}",
               (play == PlayRule.OwnClanOrAsk ? "Clã ou pedir" : "Sua mão")
               + (lead == LeadRule.Clockwise ? " · horário" : " · quem venceu"), new(play, lead))
    ];
}

/// <summary>Modelos e confrontos salvos em disco. Seguro entre threads.</summary>
public sealed class ModelStore
{
    sealed class Data
    {
        public List<AiModel> Models { get; set; } = [];
        public List<Pairing> Pairings { get; set; } = [];
        /// <summary>Nome de estrela de cada modelo, pela chave.</summary>
        public Dictionary<string, string> Names { get; set; } = [];
    }

    static readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        IgnoreReadOnlyProperties = true
    };

    readonly Lock gate = new();
    readonly string? file;
    readonly Data data = new();

    /// <summary>O melhor Mestre medido: profundidade 8, larguras 3 e 5, fim de jogo a 12 cartas, cartas ponderadas.</summary>
    public static readonly AiModel Master = new(EvaluatorKind.Master, 8, 0, 3,
        (BlindOptions)(MasterOptions.WeightedRivals | MasterOptions.WeightedPartner), Middle: 5, Endgame: 12);

    /// <summary>O arquivo do usuário, compartilhado pelas telas.</summary>
    public static ModelStore Shared => field ??= new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tatsu", "modelos.json"));

    /// <summary>Sem arquivo, guarda só na memória.</summary>
    public ModelStore(string? file)
    {
        this.file = file;
        if (file is not null && File.Exists(file))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<Data>(File.ReadAllText(file), options) ?? new();
                data.Models = [.. loaded.Models.Where(m => m.IsValid).Distinct()];
                data.Pairings = loaded.Pairings;
                data.Names = loaded.Names ?? [];
                return;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // Preserva o arquivo ilegível em vez de sobrescrevê-lo.
                File.Move(file, $"{file}.{DateTime.Now:yyyyMMddHHmmss}.invalido");
            }
        }
        data.Models =
        [
            AiModel.Random,
            new(EvaluatorKind.Score, 4, 8),
            new(EvaluatorKind.Potential, 4, 8),
            new(EvaluatorKind.Strategist, 4, 8),
            Master
        ];
        // Um arquivo novo já vem com as estrelas da liga que acompanham o jogo.
        var stars = Path.Combine(AppContext.BaseDirectory, "Redes", "estrelas.json");
        if (file is not null && File.Exists(stars))
            Merge(new ModelStore(stars));
    }

    /// <summary>O nome de estrela do modelo, se tiver.</summary>
    public string? NameOf(AiModel model)
    {
        lock (gate)
            return data.Names.GetValueOrDefault(model.Key);
    }

    /// <summary>Nome e descrição, para mostrar na tela.</summary>
    public string Display(AiModel model) => NameOf(model) is { } name ? $"{name} · {model.Label}" : model.Label;

    public void SetName(AiModel model, string name)
    {
        lock (gate)
            data.Names[model.Key] = name;
    }

    /// <summary>Soma os modelos, nomes e confrontos de outro arquivo a este.</summary>
    public void Merge(ModelStore other)
    {
        lock (other.gate)
            lock (gate)
            {
                foreach (var model in other.data.Models.Where(m => !data.Models.Contains(m)))
                    data.Models.Add(model);
                foreach (var (key, name) in other.data.Names)
                    data.Names[key] = name;
                foreach (var pairing in other.data.Pairings)
                {
                    var mine = data.Pairings.Find(p => p.Variant == pairing.Variant && p.A == pairing.A && p.B == pairing.B);
                    if (mine is null)
                        data.Pairings.Add(mine = new() { Variant = pairing.Variant, A = pairing.A, B = pairing.B });
                    mine.WinsA += pairing.WinsA;
                    mine.Draws += pairing.Draws;
                    mine.WinsB += pairing.WinsB;
                }
            }
        Save();
    }

    public IReadOnlyList<AiModel> Models
    {
        get { lock (gate) return [.. data.Models]; }
    }

    public bool Add(AiModel model)
    {
        lock (gate)
        {
            if (!model.IsValid || data.Models.Contains(model))
                return false;
            data.Models.Add(model);
        }
        Save();
        return true;
    }

    /// <summary>Remove o modelo e os seus confrontos.</summary>
    public void Remove(AiModel model)
    {
        lock (gate)
        {
            data.Models.Remove(model);
            data.Pairings.RemoveAll(p => p.A == model.Key || p.B == model.Key);
        }
        Save();
    }

    /// <summary>Soma uma partida. Winner: 1 para a, -1 para b, 0 no empate.</summary>
    public void Record(string variant, AiModel a, AiModel b, int winner)
    {
        if (string.CompareOrdinal(a.Key, b.Key) > 0)
            (a, b, winner) = (b, a, -winner);
        lock (gate)
        {
            var pairing = data.Pairings.Find(p => p.Variant == variant && p.A == a.Key && p.B == b.Key);
            if (pairing is null)
                data.Pairings.Add(pairing = new() { Variant = variant, A = a.Key, B = b.Key });
            if (winner > 0)
                pairing.WinsA++;
            else if (winner < 0)
                pairing.WinsB++;
            else pairing.Draws++;
        }
    }

    public Dictionary<string, Rating> RatingsOf(string variant)
    {
        string[] models;
        Pairing[] pairings;
        lock (gate)
        {
            models = [.. data.Models.Select(m => m.Key)];
            pairings = [.. data.Pairings.Where(p => p.Variant == variant).Select(p => new Pairing
            {
                A = p.A, B = p.B, WinsA = p.WinsA, Draws = p.Draws, WinsB = p.WinsB
            })];
        }
        return Ratings.Compute(models, pairings);
    }

    public void Save()
    {
        if (file is null)
            return;
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // Grava ao lado e troca, para uma queda no meio não corromper o arquivo.
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, options));
            File.Move(file + ".tmp", file, overwrite: true);
        }
    }
}
