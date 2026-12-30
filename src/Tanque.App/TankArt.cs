namespace Tanque;

/// <summary>O que a tela mostra de um tanque.</summary>
public record TankView(Meter Meter, Gauge Gauge, Totals Totals, IReadOnlyList<Spend> Spends, bool Loading = false, bool Partial = false)
{
    public string Name => Meter == Meter.Session ? "Sessão" : "Semana";

    /// <summary>Arredonda para baixo: 19,9% ainda não é 20%.</summary>
    public string Percent => Gauge.Level is { } l ? (int)Math.Floor(l * 100 + 1e-9) + "%" : "?";
}

/// <summary>Desenha os tanques em pixel art, um ao lado do outro.</summary>
static class TankArt
{
    public const int TankW = 56, H = 80;
    const int GlassX = 14, GlassY = 24, GlassW = 26, GlassH = 32;
    const uint Panel = 0x2A2438, Line = 0x120E1C, Metal = 0x8E93A8, MetalLight = 0xC3C7D6, MetalDark = 0x5C6078, Glass = 0x1B1726, White = 0xF4F1FA, Dim = 0xB9B2D0;

    public static PixelCanvas Canvas(int tanks) => new(TankW * tanks + 2, H);

    /// <param name="t">Segundos, para a onda e o piscar.</param>
    public static void Draw(PixelCanvas c, IReadOnlyList<TankView> views, double t, bool waves = true)
    {
        Array.Clear(c.Px);
        c.Box(0, 0, c.W, c.H, Panel, Line);
        for (int i = 0; i < views.Count; i++) Tank(c, views[i], 1 + i * TankW, t, waves);
    }

    static (uint Fuel, uint Light, uint Dark) Colors(Zone zone) => zone switch
    {
        Zone.Green => (0x4CC46A, 0x9BF0A8, 0x2B8A4B),
        Zone.Yellow => (0xF2C230, 0xFFE98A, 0xB9851A),
        _ => (0xE8433F, 0xFF9A8C, 0x9C2230),
    };

    static void Tank(PixelCanvas c, TankView v, int x, double t, bool waves)
    {
        Center(c, v.Name, x, 6, v.Meter == Meter.Session ? 0xF0946Cu : 0x8FD8C4u);

        // Alça, bico e corpo.
        c.Box(x + 23, 14, 18, 7, Metal, Line);
        c.Rect(x + 26, 17, 12, 4, Panel);
        c.Box(x + 12, 14, 9, 7, 0xD8483E, Line);
        c.Rect(x + 13, 15, 2, 4, 0xFF8C78);
        c.Box(x + 9, 19, 37, 42, Metal, Line);
        c.Rect(x + 10, 20, 35, 1, MetalLight);
        c.Rect(x + 10, 21, 1, 38, MetalLight);
        c.Rect(x + 44, 21, 1, 39, MetalDark);
        c.Rect(x + 10, 59, 35, 1, MetalDark);
        c.Box(x + GlassX - 1, GlassY - 1, GlassW + 2, GlassH + 2, Glass, Line);

        var level = v.Gauge.Level;
        var zone = Gauge.ZoneOf(level ?? 1);
        // Pisca devagar (uma vez por segundo), e a cor escura continua legível.
        bool off = level != null && zone == Zone.Red && t % 1 >= 0.5;
        if (level is { } l) Fuel(c, x + GlassX, l, Colors(zone), off, waves ? t : 0);
        else Big(c, "?", x, 0x6B6488);

        // Marcas de 1/4, 1/2 e 3/4.
        for (int q = 1; q < 4; q++) c.Rect(x + GlassX + GlassW - (q == 2 ? 6 : 4), GlassY + GlassH * q / 4, q == 2 ? 6 : 4, 1, MetalLight);

        if (level != null) Center(c, v.Percent, x, 65, off ? Colors(zone).Light : White);
        Center(c, Note(v), x, level == null ? 68 : 73, Dim);
    }

    static string Note(TankView v)
    {
        if (v.Loading) return "Lendo";
        if (v.Gauge.Level == null) return "Sem leitura";
        if (v.Gauge.ResetsUtc is not { } utc) return "Renovado";
        var at = utc.ToLocalTime();
        return "Volta " + at.ToString(v.Meter == Meter.Session || at.Date == DateTime.Today ? "HH:mm" : "dd/MM", Text.Br);
    }

    static void Fuel(PixelCanvas c, int x, double level, (uint Fuel, uint Light, uint Dark) k, bool off, double t)
    {
        // Uma gota que seja continua visível enquanto não zerar.
        int h = level <= 0 ? 0 : Math.Clamp((int)Math.Round(level * GlassH), 1, GlassH);
        if (h == 0) return;
        c.Clip(x, GlassY, GlassW, GlassH);
        var (fuel, light) = off ? (k.Dark, k.Fuel) : (k.Fuel, k.Light);
        int bottom = GlassY + GlassH;
        for (int i = 0; i < GlassW; i++)
        {
            int wave = h > 2 && h < GlassH && Math.Sin(i * 0.5 + t * 3) > 0.3 ? 1 : 0;
            int top = bottom - h + wave;
            c.Rect(x + i, top, 1, bottom - top, fuel);
            c.Dot(x + i, top, light);
        }
        c.Rect(x + 2, bottom - h + 4, 2, h - 7, light);
        if (h > 4) c.Rect(x, bottom - 2, GlassW, 2, k.Dark); // quase vazio, a sombra esconderia a cor
        // Bolhas subindo.
        for (int b = 0; b < 3; b++)
        {
            int rise = (int)(t * 5 + b * 11) % GlassH;
            if (rise < h - 3 && rise > 2) c.Dot(x + 8 + b * 6, bottom - rise, light);
        }
        c.NoClip();
    }

    static void Center(PixelCanvas c, string s, int x, int y, uint color) => c.Text(s, x + (TankW - PixelCanvas.TextWidth(s)) / 2, y, color);

    /// <summary>Uma letra três vezes maior, no meio do vidro.</summary>
    static void Big(PixelCanvas c, string s, int x, uint color)
    {
        var small = new PixelCanvas(8, 5);
        small.Text(s, 0, 0, color);
        int w = PixelCanvas.TextWidth(s) * 3;
        for (int j = 0; j < 5; j++)
            for (int i = 0; i < small.W; i++)
                if (small.Px[j * small.W + i] != 0)
                    c.Rect(x + GlassX + (GlassW - w) / 2 + i * 3, GlassY + (GlassH - 15) / 2 + j * 3, 3, 3, color);
    }
}
