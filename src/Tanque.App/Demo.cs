namespace Tanque;

/// <summary>Gastos de mentira (--demo): os tanques esvaziam em um minuto e reabastecem.</summary>
sealed class DemoUsage(Func<double> seconds) : IUsageSource
{
    const double Cycle = 60;
    readonly List<Spend> _spends = [];

    public IEnumerable<Spend> Spends => _spends;
    public RateLimits? Limits { get; private set; }
    public bool Partial => false;

    public void Update(DateTime utcNow)
    {
        // A semana começa quase meio ciclo adiantada, para os dois tanques não andarem juntos.
        double session = seconds() / Cycle % 1, week = (seconds() / Cycle + 0.45) % 1;
        _spends.Clear();
        string[] projects = ["Site da loja", "Aplicativo", "Planilha"], models = ["claude-opus", "claude-haiku"];
        for (int i = 0; i < 24; i++)
            _spends.Add(Fake(utcNow.AddHours(-6 - i * 6), projects[i % 3], models[i % 4 == 0 ? 1 : 0], 1_500_000 + i % 5 * 700_000));
        for (int i = 0; i < 3; i++)
            _spends.Add(Fake(utcNow, projects[i], models[i == 2 ? 1 : 0], (long)(50_000_000 * session * (3 - i) / 6)));
        Limits = new(utcNow, [new(session * 100, RateLimits.Session, utcNow.AddHours(5 * (1 - session))), new(week * 100, RateLimits.Week, utcNow.AddDays(7 * (1 - week)))]);
    }

    static Spend Fake(DateTime utc, string project, string model, long all) =>
        new(utc, project, model, new(all / 100, all / 50, all / 10, all - all / 100 - all / 50 - all / 10));
}
