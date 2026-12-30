using System.Globalization;

namespace Tanque;

/// <summary>Gasto de hoje (dia local), das últimas 5 h e dos últimos 7 dias.</summary>
public record Totals(Tokens Today, Tokens FiveHours, Tokens SevenDays)
{
    public static Totals Of(IEnumerable<Spend> spends, DateTime utcNow, TimeZoneInfo zone)
    {
        Tokens today = default, five = default, seven = default;
        // Os registros são em UTC, mas "hoje" vira à meia-noite do relógio da pessoa.
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
        var now = Day(utcNow);
        foreach (var s in spends)
        {
            if (Day(s.Utc) == now) today += s.Tokens;
            if (s.Utc > utcNow.AddHours(-5)) five += s.Tokens;
            if (s.Utc > utcNow.AddDays(-7)) seven += s.Tokens;
        }
        return new(today, five, seven);
    }

    /// <summary>Junta por projeto ou por modelo, do maior gasto para o menor.</summary>
    public static List<(string Name, Tokens Tokens)> Group(IEnumerable<Spend> spends, Func<Spend, string> key) =>
        [.. spends.GroupBy(key).Select(g => (g.Key, g.Aggregate(new Tokens(), (a, s) => a + s.Tokens))).OrderByDescending(g => g.Item2.All)];
}

public enum Zone { Green, Yellow, Red }

/// <summary>Quanto resta no tanque: a porcentagem que o Claude Code mostrou no terminal.</summary>
/// <param name="Level">De 0 a 1, ou nulo quando não há leitura que ainda valha.</param>
/// <param name="ResetsUtc">Quando renova, ou nulo se já renovou.</param>
/// <param name="ReadUtc">Quando a leitura foi anotada.</param>
public record Gauge(double? Level, DateTime? ResetsUtc = null, DateTime? ReadUtc = null)
{
    public static Gauge Of(IEnumerable<Spend> spends, RateLimits? limits, Meter meter, DateTime utcNow)
    {
        var length = meter == Meter.Session ? RateLimits.Session : RateLimits.Week;
        if (limits?.Windows.FirstOrDefault(w => w.Length == length) is not { } window) return new(Level: null);
        if (window.ResetsUtc > utcNow) return new((100 - Math.Clamp(window.UsedPercent, 0, 100)) / 100, window.ResetsUtc, limits.Utc);
        // Renovou: está cheio se nada foi gasto depois. Se foi, só uma leitura nova diz quanto resta.
        return new(spends.Any(s => s.Utc >= window.ResetsUtc) ? null : 1, null, limits.Utc);
    }

    public static Zone ZoneOf(double level) => level > 0.5 ? Zone.Green : level >= 0.2 ? Zone.Yellow : Zone.Red;
}

static class Alerts
{
    // Só volta a avisar depois de reabastecer de verdade, não quando o nível oscila em volta do limite.
    const double Refueled = 0.3;

    /// <summary>Diz se é hora de avisar (20 ou 5) e qual foi o último aviso dado, que deve ser guardado.</summary>
    public static (int? Fire, int Warned) Next(double? level, int warned)
    {
        if (level is not { } l) return (null, warned);
        if (l >= Refueled) return (null, 0);
        int due = l <= 0.05 ? 5 : l <= 0.2 ? 20 : 0;
        return due != 0 && (warned == 0 || due < warned) ? (due, due) : (null, warned);
    }
}

static class Text
{
    public static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static readonly (string Name, decimal Value)[] Units = [("bi", 1_000_000_000), ("mi", 1_000_000), ("mil", 1_000)];

    /// <summary>1.234.567 vira "1,2 mi".</summary>
    public static string Short(long n)
    {
        foreach (var (name, value) in Units)
            // Compara já arredondado: 999.960 é "1 mi", não "1000 mil".
            if (Math.Round(n / value, 1, MidpointRounding.AwayFromZero) is >= 1 and var x && (name != "mil" || n >= 1000))
                return x.ToString("0.#", Br) + " " + name;
        return n.ToString(Br);
    }
}
