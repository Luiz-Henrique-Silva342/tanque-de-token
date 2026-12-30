namespace Tanque.Tests;

public class TankTests
{
    static readonly TimeZoneInfo Brasilia = TimeZoneInfo.CreateCustomTimeZone("teste", TimeSpan.FromHours(-3), "teste", "teste");
    static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    static Spend At(DateTime utc, long output = 10, string project = "loja", string model = "m", long cache = 0) =>
        new(utc, project, model, new Tokens(0, output, 0, cache));

    // ---- Períodos

    [Fact]
    public void Today_TurnsAtLocalMidnight_NotAtUtcMidnight()
    {
        // 23h59 e 00h01 em Brasília: 02h59 e 03h01 em UTC.
        Spend[] s = [At(new(2026, 3, 10, 2, 59, 0, DateTimeKind.Utc), 1), At(new(2026, 3, 10, 3, 1, 0, DateTimeKind.Utc), 20)];
        Assert.Equal(1, Totals.Of(s[..1], new(2026, 3, 10, 2, 59, 30, DateTimeKind.Utc), Brasilia).Today.Output);
        Assert.Equal(20, Totals.Of(s, new(2026, 3, 10, 3, 2, 0, DateTimeKind.Utc), Brasilia).Today.Output);
    }

    [Fact]
    public void FiveHours_CrossMidnight()
    {
        var justAfterMidnight = new DateTime(2026, 3, 10, 3, 5, 0, DateTimeKind.Utc);
        var t = Totals.Of([At(justAfterMidnight.AddHours(-4))], justAfterMidnight, Brasilia);
        Assert.Equal((0, 10), (t.Today.Output, t.FiveHours.Output));
    }

    [Fact]
    public void Totals_RespectTheEdges()
    {
        var t = Totals.Of([At(Now.AddHours(-5), 1), At(Now.AddHours(-5).AddSeconds(1), 2), At(Now.AddDays(-7), 4), At(Now.AddDays(-7).AddSeconds(1), 8)], Now, Brasilia);
        Assert.Equal((2, 11), (t.FiveHours.Output, t.SevenDays.Output));
    }

    [Fact]
    public void Totals_KeepCacheApart()
    {
        var t = Totals.Of([At(Now, 10, cache: 500)], Now, Brasilia);
        Assert.Equal((10, 500), (t.Today.Fresh, t.Today.Cache));
    }

    [Fact]
    public void Group_SortsByMostSpent()
    {
        var g = Totals.Group([At(Now, 1, "a"), At(Now, 5, "b"), At(Now, 7, "a")], s => s.Project);
        Assert.Equal([("a", 8L), ("b", 5L)], g.Select(x => (x.Name, x.Tokens.Output)));
    }

    // ---- Nível

    static RateLimits Limits(double session, double week) =>
        new(Now, [new(session, RateLimits.Session, Now.AddHours(1)), new(week, RateLimits.Week, Now.AddDays(2))]);

    [Fact]
    public void Gauge_EachTankShowsItsOwnWindow()
    {
        var l = Limits(35, 21);
        Assert.Equal(new Gauge(0.65, Now.AddHours(1), Now), Gauge.Of([At(Now)], l, Meter.Session, Now));
        Assert.Equal(new Gauge(0.79, Now.AddDays(2), Now), Gauge.Of([At(Now)], l, Meter.Week, Now));
    }

    [Fact]
    public void Gauge_WithoutAReading_DoesNotInventALevel()
    {
        Assert.Null(Gauge.Of([At(Now)], null, Meter.Session, Now).Level);
        Assert.Null(Gauge.Of([], new(Now, [new(10, RateLimits.Week, Now.AddDays(1))]), Meter.Session, Now).Level);
    }

    [Fact]
    public void Gauge_OverTheLimit_IsEmpty_NotNegative() => Assert.Equal(0, Gauge.Of([], Limits(130, 0), Meter.Session, Now).Level);

    [Theory]
    [InlineData(1, Zone.Green), InlineData(0.501, Zone.Green), InlineData(0.5, Zone.Yellow)]
    [InlineData(0.2, Zone.Yellow), InlineData(0.199, Zone.Red), InlineData(0, Zone.Red)]
    public void Zone_FollowsTheLevel(double level, Zone expected) => Assert.Equal(expected, Gauge.ZoneOf(level));

    // ---- Avisos

    [Fact]
    public void Alert_FiresOnceAt20_AndOnceAt5()
    {
        int warned = 0;
        var fired = new List<int>();
        foreach (var level in (double[])[0.6, 0.21, 0.20, 0.19, 0.1, 0.05, 0.04, 0])
        {
            (var fire, warned) = Alerts.Next(level, warned);
            if (fire is { } f) fired.Add(f);
        }
        Assert.Equal([20, 5], fired);
    }

    [Fact]
    public void Alert_StraightToTheBottom_FiresOnlyTheWorst() => Assert.Equal((5, 5), Alerts.Next(0.03, 0));

    [Fact]
    public void Alert_DoesNotRepeat_WhenTheLevelWobbles()
    {
        Assert.Equal((null, 20), Alerts.Next(0.21, 20));
        Assert.Equal((null, 5), Alerts.Next(0.07, 5));
    }

    [Fact]
    public void Alert_RearmsAfterRefuel()
    {
        var (fire, warned) = Alerts.Next(0.9, 5);
        Assert.Equal((null, 0), (fire, warned));
        Assert.Equal((20, 20), Alerts.Next(0.2, warned));
    }

    [Fact]
    public void Alert_WithoutLevel_KeepsQuiet() => Assert.Equal((null, 20), Alerts.Next(null, 20));

    // ---- Números

    [Theory]
    [InlineData(0, "0"), InlineData(999, "999"), InlineData(1500, "1,5 mil"), InlineData(12_340, "12,3 mil")]
    [InlineData(999_960, "1 mi"), InlineData(3_082_814, "3,1 mi"), InlineData(2_500_000_000, "2,5 bi")]
    public void Short_IsReadable(long n, string expected) => Assert.Equal(expected, Text.Short(n));

    // ---- Configurações

    [Theory]
    [InlineData(""), InlineData("{"), InlineData("[]"), InlineData("null"), InlineData("{\"Scale\":\"x\"}"), InlineData("{\"Session\":null,\"Week\":null}")]
    public void Config_BrokenFile_StillOpens(string json)
    {
        var c = Config.Parse(json);
        Assert.NotNull(c.Session);
        Assert.NotNull(c.Week);
    }

    [Fact]
    public void Config_BrokenFile_IsKeptAside_AndAFailedSaveIsReported()
    {
        var file = Sandbox.Write("local/Tanque/config.json", "{quebrado");
        Assert.Equal(new Config(), Config.Load());
        Assert.StartsWith("{quebrado", File.ReadAllText(file + ".bad"));
        Assert.True(new Config(Scale: 2).Save());
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try { Assert.False(new Config(Scale: 3).Save()); }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
    }

    [Fact]
    public void Config_WithoutAPosition_StillSaves()
    {
        new Config(Left: double.NaN, Top: double.PositiveInfinity, Scale: 3).Save();
        Assert.Equal((null, null, 3), (Config.Load().Left, Config.Load().Top, Config.Load().Scale));
    }

    [Fact]
    public void Config_RoundTrips_AndClampsNonsense()
    {
        var c = new Config(Left: 10, Top: 20, Scale: 2) { Session = new(Show: false, Warned: 20), Week = new(Warned: 5) };
        Assert.Equal(c, Config.Parse(c.ToJson()));
        Assert.Null(Config.Parse("{\"Left\":1e999}").Left);
        var bad = Config.Parse("{\"Scale\":99,\"Week\":{\"Warned\":42}}");
        Assert.Equal((Config.MaxScale, 0), (bad.Scale, bad.Week.Warned));
        // Da versão com um tanque por IA, aproveita o lugar e o tamanho da janela.
        Assert.Equal(new Config(Left: 7, Scale: 3), Config.Parse("{\"Left\":7,\"Scale\":3,\"Claude\":{\"Size\":5},\"Codex\":{}}"));
    }

    [Fact]
    public void Config_HidingBothTanks_KeepsTheSessionOnScreen()
    {
        var none = new Config() { Session = new(Show: false), Week = new(Show: false) };
        Assert.Equal((true, false), (none.Shows(Meter.Session), none.Shows(Meter.Week)));
        var week = none.With(Meter.Week, new());
        Assert.Equal((false, true), (week.Shows(Meter.Session), week.Shows(Meter.Week)));
    }
}
