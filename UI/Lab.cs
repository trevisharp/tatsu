using Tatsu.AI;

namespace Tatsu.UI;

/// <summary>O que o laboratório guarda fora do desenho.</summary>
public sealed class LabState
{
    public static readonly int[] GameCounts = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000];
    public static readonly int[] WorldCounts = [1, 2, 4, 8, 16, 32, 64];

    public ModelStore Store => ModelStore.Shared;
    public HashSet<AiModel> Chosen = [.. ModelStore.Shared.Models];
    public Dictionary<string, Rating> Ratings = [];
    public Tournament? Tournament;
    public AiModel? Confirming;
    public int Evaluator = (int)EvaluatorKind.Strategist, Depth = 6, Worlds = 3, Games = 4, Variant;
    public int Scroll;
    public float Elapsed, Refresh;
    public bool Announced = true;
    public string Status = "";

    public bool Running => Tournament is { Completion.IsCompleted: false };
    public Variant Mode => AI.Variant.All[Variant];
    public AiModel Draft => new((EvaluatorKind)Evaluator, Depth, WorldCounts[Worlds]);
}

/// <summary>Modo IA: cria modelos, roda torneios e mostra o ELO de cada um.</summary>
public interface Lab : View
{
    const int MaxRows = 16;
    const float Away = -5000, Left = 30, Column = 300, Content = 362;

    [Private] float Time { get; set; }
    [Private, Untracked] LabState S { get; set; }
    [Private, Untracked] OptionCard[] Evaluators { get; set; }
    [Private, Untracked] Stepper[] Steppers { get; set; }
    [Private, Untracked] ModelRow[] Rows { get; set; }
    [Private, Untracked] PushButton Add { get; set; }
    [Private, Untracked] PushButton Run { get; set; }
    [Private, Untracked] PushButton Back { get; set; }

    void Design()
    {
        S = new();
        Evaluators =
        [
            OptionCard("Placar", "Só os pontos atuais", w: Column, h: 72),
            OptionCard("Potencial", "Soma o que ainda pode conquistar", w: Column, h: 72),
            OptionCard("Estrategista", "Força das mãos e controle da vasa", w: Column, h: 72),
        ];
        Steppers =
        [
            Stepper("PROFUNDIDADE MÁXIMA (CARTAS)"), Stepper("MUNDOS SORTEADOS POR DECISÃO"),
            Stepper("VARIANTE", w: 270f), Stepper("PARTIDAS", w: 180f),
        ];
        Rows = [.. Enumerable.Range(0, MaxRows).Select(_ => ModelRow())];
        Add = PushButton("Adicionar modelo", w: Column, h: 46);
        Run = PushButton("Iniciar torneio", w: 200, h: 46, primary: true);
        Back = PushButton("Menu", w: 100, h: 36, fontSize: 14, tint: Palette.Muted);

        for (int i = 0; i < Evaluators.Length; i++)
        {
            var kind = i + 1;
            Evaluators[i].Clicked = () => S.Evaluator = kind;
        }
        Steppers[0].Changed = d => S.Depth = Math.Clamp(S.Depth + d, 1, AiModel.MaxDepth);
        Steppers[1].Changed = d => S.Worlds = Math.Clamp(S.Worlds + d, 0, LabState.WorldCounts.Length - 1);
        Steppers[2].Changed = d =>
        {
            if (S.Running)
                return;
            S.Variant = (S.Variant + d + Variant.All.Count) % Variant.All.Count;
            Rate();
        };
        Steppers[3].Changed = d => S.Games = Math.Clamp(S.Games + (S.Running ? 0 : d), 0, LabState.GameCounts.Length - 1);
        Add.Clicked = AddModel;
        Run.Clicked = Toggle;
        Back.Clicked = Leave;

        Show(() =>
        {
            float w = Window.Width, h = Window.Height;
            Brush.Backdrop(w, h, Time);
            Brush.Text("Modo IA", Brush.Title, 38, Palette.Ivory, Left, h - 62);
            Brush.Text("expectiminimax · alpha-beta · ELO por torneio Monte Carlo", Brush.Body, 14, Palette.Muted, 205, h - 57);
            Brush.Text("NOVO MODELO", Brush.Body, 12, Palette.Gold, Left, h - 104);

            var right = w - 30;
            Brush.Text($"CLASSIFICAÇÃO · {S.Mode.Label.ToUpper()}", Brush.Body, 12, Palette.Gold, Content, h - 104);
            Brush.Text("ELO ± 95%", Brush.Body, 12, Palette.Muted, right - 385, h - 104, Align.Right);
            Brush.Text("V / E / D", Brush.Body, 12, Palette.Muted, right - 170, h - 104, Align.Right);
            Brush.Text("ms/jogada", Brush.Body, 12, Palette.Muted, right - 66, h - 104, Align.Right);

            Brush.Text(S.Status, Brush.Body, 13, Palette.Muted, Content, 48);
            Brush.Box(Content, 28, right - Content, 10, Palette.Ink, Palette.Ink, 5, 1, Palette.Line, 1);
            if (S.Tournament is { } t && t.Finished > 0)
                Brush.Box(Content, 28, MathF.Max(10, (right - Content) * t.Finished / t.Total), 10,
                    Palette.Gold, Palette.GoldDark, 5);
        });
        Show(() =>
        {
            Show(Evaluators);
            Show(Steppers);
            Show(Rows);
            Show(Add);
            Show(Run);
            Show(Back);
        });
    }

    void Load()
    {
        Rate();
        S.Status = "Escolha ao menos 2 modelos. Resultados anteriores continuam valendo.";
        Place();
        Focus(this);
    }

    void Unload()
    {
        S.Tournament?.Stop();
        S.Store.Save();
    }

    void Behaviour()
    {
        OnMouseWheel += delta => S.Scroll -= MathF.Sign(delta);
        OnKeyDown += (key, _) =>
        {
            if (key == Input.Escape)
                Leave();
        };
    }

    private void Leave()
    {
        Window.Cursor = Cursor.Arrow;
        App.Pop();
    }

    private void Rate() => S.Ratings = S.Store.RatingsOf(S.Mode.Key);

    private void AddModel()
    {
        var model = S.Draft;
        if (!S.Store.Add(model))
        {
            S.Status = $"{model.Label} já existe.";
            return;
        }
        S.Chosen.Add(model);
        S.Status = $"{model.Label} salvo.";
        Rate();
    }

    private void Toggle()
    {
        if (S.Running)
        {
            S.Tournament!.Stop();
            return;
        }
        AiModel[] models = [.. S.Store.Models.Where(S.Chosen.Contains)];
        if (models.Length < 2)
        {
            S.Status = "Escolha ao menos 2 modelos.";
            return;
        }
        S.Confirming = null;
        S.Elapsed = 0;
        S.Announced = false;
        S.Tournament = new(S.Store, models, S.Mode, LabState.GameCounts[S.Games]);
    }

    private void Remove(AiModel model)
    {
        if (S.Running)
            return;
        if (S.Confirming != model)
        {
            S.Confirming = model;
            return;
        }
        S.Confirming = null;
        S.Chosen.Remove(model);
        S.Store.Remove(model);
        S.Status = $"{model.Label} apagado.";
        Rate();
    }

    void Tick(float dt)
    {
        Time += dt; // invalida a tela
        if (S.Tournament is { } t)
        {
            var running = S.Running;
            if (running)
                S.Elapsed += dt;
            if ((S.Refresh -= dt) <= 0 && running)
            {
                S.Refresh = 0.5f;
                Rate();
                S.Status = $"{t.Finished} de {t.Total} partidas · {t.Finished / MathF.Max(0.1f, S.Elapsed):0.0} por segundo";
            }
            if (!running && !S.Announced)
            {
                S.Announced = true;
                Rate();
                S.Status = t.Error is { } error ? $"Torneio interrompido: {error}"
                    : $"{t.Finished} partidas concluídas em {S.Elapsed:0.0} s. Configurações e ELO salvos.";
            }
        }
        Place();
    }

    private void Place()
    {
        float w = Window.Width, h = Window.Height;
        Back.LocalX = w - 130;
        Back.LocalY = h - 70;
        for (int i = 0; i < Evaluators.Length; i++)
        {
            Evaluators[i].LocalX = Left;
            Evaluators[i].LocalY = h - 190 - i * 82;
            Evaluators[i].Selected = S.Evaluator == i + 1;
        }
        (float X, float Y)[] spots = [(Left, h - 440), (Left, h - 518), (Content, 74), (Content + 290, 74)];
        for (int i = 0; i < Steppers.Length; i++)
            (Steppers[i].LocalX, Steppers[i].LocalY) = spots[i];
        Steppers[0].Value = S.Depth.ToString();
        Steppers[1].Value = LabState.WorldCounts[S.Worlds].ToString();
        Steppers[2].Value = S.Mode.Label;
        Steppers[3].Value = LabState.GameCounts[S.Games].ToString();
        Add.LocalX = Left;
        Add.LocalY = h - 590;
        Run.LocalX = w - 230;
        Run.LocalY = 74;
        Run.Label = S.Running ? "Parar" : "Iniciar torneio";

        AiModel[] models = [.. S.Store.Models.OrderByDescending(m => S.Ratings.GetValueOrDefault(m.Key)?.Elo ?? 0)];
        var visible = Math.Clamp((int)((h - 120 - 165) / 46), 1, MaxRows);
        S.Scroll = Math.Clamp(S.Scroll, 0, Math.Max(0, models.Length - visible));
        for (int i = 0; i < MaxRows; i++)
        {
            var row = Rows[i];
            var index = i + S.Scroll;
            if (i >= visible || index >= models.Length)
            {
                row.LocalX = Away;
                continue;
            }
            var model = models[index];
            var rating = S.Ratings.GetValueOrDefault(model.Key);
            var ms = S.Tournament?.CostOf(model).Ms ?? 0;
            row.LocalX = Content;
            row.LocalY = h - 160 - i * 46;
            row.W = w - 30 - Content;
            row.Place = index + 1;
            row.Label = model.Label;
            row.Elo = rating is { Games: > 0 } ? $"{rating.Elo:0}" : "–";
            row.Margin = rating is { Games: > 0 } ? $"± {rating.Margin:0}" : "";
            row.Record = rating is { Games: > 0 } ? $"{rating.Wins} / {rating.Draws} / {rating.Losses}" : "";
            row.Cost = ms > 0 ? ms < 10 ? $"{ms:0.00}" : $"{ms:0}" : "";
            row.Chosen = S.Chosen.Contains(model);
            row.Removable = model != AiModel.Random && !S.Running;
            row.Confirming = S.Confirming == model;
            row.Toggled = () =>
            {
                S.Confirming = null;
                if (!S.Running && !S.Chosen.Remove(model))
                    S.Chosen.Add(model);
            };
            row.Removed = () => Remove(model);
        }
    }
}
