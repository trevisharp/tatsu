namespace Tatsu.AI;

/// <summary>O confronto direto de dois modelos numa variante.</summary>
public sealed class Pairing
{
    public string Variant { get; set; } = "";
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public int WinsA { get; set; }
    public int Draws { get; set; }
    public int WinsB { get; set; }

    public int Games => WinsA + Draws + WinsB;
}

/// <summary>Margin é o meio intervalo aproximado de 95%.</summary>
public sealed record Rating(double Elo, double Margin, int Games, int Wins, int Draws, int Losses);

/// <summary>
/// ELO de máxima verossimilhança sobre todos os confrontos (Bradley-Terry): não depende da ordem das
/// partidas nem de fator K, e resultados antigos somam com os novos.
/// </summary>
public static class Ratings
{
    const double Center = 1500, Scale = 2.302585092994046 / 400;

    public static Dictionary<string, Rating> Compute(IEnumerable<string> models, IEnumerable<Pairing> pairings)
    {
        string[] keys = [.. models.Distinct()];
        var index = keys.Select((key, i) => (key, i)).ToDictionary(p => p.key, p => p.i);
        Pairing[] known = [.. pairings.Where(p => index.ContainsKey(p.A) && index.ContainsKey(p.B))];
        var elo = new double[keys.Length];
        var hessian = new double[keys.Length];
        Array.Fill(elo, Center);

        for (int round = 0; round < 2000; round++)
        {
            var gradient = new double[keys.Length];
            Array.Clear(hessian);
            void Add(int i, double rival, double score, double games)
            {
                var expected = 1 / (1 + Math.Pow(10, (rival - elo[i]) / 400));
                gradient[i] += (score - games * expected) * Scale;
                hessian[i] += games * expected * (1 - expected) * Scale * Scale;
            }

            // Dois empates virtuais contra 1500 fixam a escala e evitam ELO infinito.
            for (int i = 0; i < keys.Length; i++)
                Add(i, Center, 1, 2);
            foreach (var p in known)
            {
                var (a, b) = (index[p.A], index[p.B]);
                Add(a, elo[b], p.WinsA + 0.5 * p.Draws, p.Games);
                Add(b, elo[a], p.WinsB + 0.5 * p.Draws, p.Games);
            }

            var change = 0.0;
            for (int i = 0; i < keys.Length; i++)
            {
                var step = Math.Clamp(0.5 * gradient[i] / hessian[i], -60, 60);
                elo[i] += step;
                change = Math.Max(change, Math.Abs(step));
            }
            if (change < 0.005)
                break;
        }

        var result = new Dictionary<string, Rating>();
        for (int i = 0; i < keys.Length; i++)
        {
            int wins = 0, draws = 0, losses = 0;
            foreach (var p in known)
            {
                if (p.A != keys[i] && p.B != keys[i])
                    continue;
                wins += p.A == keys[i] ? p.WinsA : p.WinsB;
                losses += p.A == keys[i] ? p.WinsB : p.WinsA;
                draws += p.Draws;
            }
            result[keys[i]] = new(elo[i], 1.96 / Math.Sqrt(hessian[i]), wins + draws + losses, wins, draws, losses);
        }
        return result;
    }
}
