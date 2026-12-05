namespace Tatsu.UI;

/// <summary>Um valor com setas: clicar na metade esquerda diminui, na direita aumenta.</summary>
public interface Stepper : View
{
    [Required] string Title { get; set; }
    string Value { get; set; }
    [Default(300f)] float W { get; set; }
    [Private] int Side { get; set; }
    [Untracked] Action<int>? Changed { get; set; }

    const float H = 46;
    Area Area => new(0, 0, W, H);

    void Design() => Show(() =>
    {
        Brush.Text(Title, Brush.Body, 12, Palette.Gold, 2, H + 8);
        Brush.Box(0, 0, W, H, Palette.PanelTop, Palette.Panel, 12, 0.95f, Palette.Line, 1.2f);
        Brush.Text("‹", Brush.Body, 26, Side < 0 ? Palette.Gold : Palette.Muted, 22, 15, Align.Center);
        Brush.Text("›", Brush.Body, 26, Side > 0 ? Palette.Gold : Palette.Muted, W - 22, 15, Align.Center);
        Brush.Text(Value ?? "", Brush.Body, 16, Palette.Ivory, W / 2, 17, Align.Center);
    });

    void Behaviour()
    {
        OnMouseMove += p => Side = p.x < W / 2 ? -1 : 1;
        OnMouseEnter += () => Window.Cursor = Cursor.Hand;
        OnMouseLeave += () => { Side = 0; Window.Cursor = Cursor.Arrow; };
        OnMouseDown += _ => Changed?.Invoke(Side < 0 ? -1 : 1);
    }
}

/// <summary>Um modelo na classificação: clicar o inclui no torneio, e o fim da linha o apaga.</summary>
public interface ModelRow : View
{
    const float H = 40;

    string Label { get; set; }
    string Elo { get; set; }
    string Margin { get; set; }
    string Record { get; set; }
    string Cost { get; set; }
    int Place { get; set; }
    [Default(800f)] float W { get; set; }
    bool Chosen { get; set; }
    bool Removable { get; set; }
    bool Confirming { get; set; }
    [Private] bool Hover { get; set; }
    [Private, Untracked] float MouseX { get; set; }
    [Untracked] Action? Toggled { get; set; }
    [Untracked] Action? Removed { get; set; }

    Area Area => new(0, 0, W, H);

    void Design() => Show(() =>
    {
        Brush.Box(0, 0, W, H, Hover ? 0x26354F : Palette.PanelTop, Palette.Panel, 10, 0.92f,
            Chosen ? Palette.GoldDark : Palette.Line, 1.2f);
        Brush.Box(14, 12, 16, 16, Palette.Ink, Palette.Ink, 4, 1, Chosen ? Palette.Gold : Palette.Muted, 1.4f);
        if (Chosen)
            Brush.Box(18, 16, 8, 8, Palette.Gold, Palette.Gold, 2);
        Brush.Text($"{Place}º", Brush.Body, 14, Place == 1 ? Palette.Gold : Palette.Muted, 64, 14, Align.Right);
        Brush.Text(Label ?? "", Brush.Body, 15, Chosen ? Palette.Ivory : Palette.Muted, 80, 14);
        Brush.Text(Elo ?? "", Brush.Title, 20, Palette.Gold, W - 385, 12, Align.Right);
        Brush.Text(Margin ?? "", Brush.Body, 12, Palette.Muted, W - 377, 14);
        Brush.Text(Record ?? "", Brush.Body, 13, Palette.Ivory, W - 170, 14, Align.Right);
        Brush.Text(Cost ?? "", Brush.Body, 13, Palette.Muted, W - 66, 14, Align.Right);
        if (Removable)
            Brush.Text(Confirming ? "apagar?" : "×", Brush.Body, Confirming ? 13 : 20,
                Confirming ? Palette.Red : Palette.Muted, W - 28, Confirming ? 14 : 13, Align.Center);
    });

    void Behaviour()
    {
        OnMouseMove += p => MouseX = p.x;
        OnMouseEnter += () => { Hover = true; Window.Cursor = Cursor.Hand; };
        OnMouseLeave += () => { Hover = false; Window.Cursor = Cursor.Arrow; };
        OnMouseDown += _ =>
        {
            if (Removable && MouseX > W - 58)
                Removed?.Invoke();
            else Toggled?.Invoke();
        };
    }
}
