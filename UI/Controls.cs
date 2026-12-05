using Tatsu.Game;

namespace Tatsu.UI;

/// <summary>Um botão que acende suavemente sob o mouse.</summary>
public interface PushButton : View
{
    [Required] string Label { get; set; }
    [Default(200f)] float W { get; set; }
    [Default(50f)] float H { get; set; }
    [Default(18f)] float FontSize { get; set; }
    [Default(0xF2C14E)] int Tint { get; set; }
    bool Primary { get; set; }
    [Private] float Heat { get; set; }
    [Private, Untracked] bool Hover { get; set; }
    [Untracked] Action? Clicked { get; set; }

    Area Area => new(0, 0, W, H);

    void Design() => Show(() =>
    {
        Brush.Glow(0, 0, W, H, Tint, H / 2, 18, 0.15f + 0.5f * Heat);
        var fill = Primary ? Tint : Palette.PanelTop;
        Brush.Box(0, 0, W, H, fill, Primary ? Tint : Palette.Panel, H / 2, 1, Tint, 1.5f);
        if (Heat > 0.01f)
            Brush.Box(0, 0, W, H, 0xFFFFFF, Tint, H / 2, 0.25f * Heat);
        Brush.Text(Label, Brush.Body, FontSize, Primary ? Palette.Ink : Palette.Ivory, W / 2, H / 2 - FontSize * 0.34f, Align.Center);
    });

    void Behaviour()
    {
        OnMouseEnter += () => { Hover = true; Window.Cursor = Cursor.Hand; };
        OnMouseLeave += () => { Hover = false; Window.Cursor = Cursor.Arrow; };
        OnMouseDown += _ => Clicked?.Invoke();
    }

    void Tick(float dt) => Heat = Motion.Approach(Heat, Hover ? 1 : 0, dt, 12);
}

/// <summary>Uma opção do menu, com título e descrição.</summary>
public interface OptionCard : View
{
    [Required] string Title { get; set; }
    [Required] string Detail { get; set; }
    [Default(330f)] float W { get; set; }
    [Default(84f)] float H { get; set; }
    [Default(0xF2C14E)] int Tint { get; set; }
    bool Selected { get; set; }
    [Private] float Heat { get; set; }
    [Private, Untracked] bool Hover { get; set; }
    [Untracked] Action? Clicked { get; set; }

    Area Area => new(0, 0, W, H);

    void Design() => Show(() =>
    {
        Brush.Glow(0, 0, W, H, Tint, 14, 20, 0.45f * Heat);
        Brush.Box(0, 0, W, H, Palette.PanelTop, Palette.Panel, 14, 0.95f, Selected ? Tint : Palette.Line, Selected ? 2.5f : 1.2f);
        Brush.Box(20, H / 2 - 8, 16, 16, Palette.Ink, Palette.Ink, 8, 1, Selected ? Tint : Palette.Muted, 1.5f);
        if (Selected)
            Brush.Box(24, H / 2 - 4, 8, 8, Tint, Tint, 4);
        Brush.Text(Title, Brush.Body, 18, Selected ? Palette.Ivory : Palette.Muted, 52, H - 33);
        Brush.Text(Detail, Brush.Body, 13, Palette.Muted, 52, 24, Align.Left, 0.85f);
    });

    void Behaviour()
    {
        OnMouseEnter += () => { Hover = true; Window.Cursor = Cursor.Hand; };
        OnMouseLeave += () => { Hover = false; Window.Cursor = Cursor.Arrow; };
        OnMouseDown += _ => Clicked?.Invoke();
    }

    void Tick(float dt) => Heat = Motion.Approach(Heat, Selected ? 1 : Hover ? 0.5f : 0, dt, 10);
}

public static class Motion
{
    /// <summary>Aproxima exponencialmente, parando de vez perto do alvo.</summary>
    public static float Approach(float value, float target, float dt, float speed, float epsilon = 0.004f)
    {
        var next = target + (value - target) * MathF.Exp(-speed * MathF.Min(dt, 0.05f));
        return MathF.Abs(next - target) < epsilon ? target : next;
    }
}
