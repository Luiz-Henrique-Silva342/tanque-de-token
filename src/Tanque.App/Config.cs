using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Tanque;

/// <summary>Preferências de um tanque.</summary>
/// <param name="Warned">Último aviso dado (20 ou 5), para não repetir ao reabrir o programa.</param>
public record TankConfig(bool Show = true, int Warned = 0)
{
    internal TankConfig Valid() => this with { Warned = Warned is 20 or 5 ? Warned : 0 };
}

/// <summary>Tudo o que o programa grava: só preferências, nada dos registros.</summary>
public record Config(double? Left = null, double? Top = null, int Scale = 0)
{
    public const int MaxScale = 6;

    // Fora da pasta do programa, que o instalador troca inteira a cada atualização.
    static string FilePath => Path.Combine(Env.LocalAppData, "Tanque", "config.json");

    public TankConfig Session { get; init; } = new();
    public TankConfig Week { get; init; } = new();

    public TankConfig Of(Meter meter) => meter == Meter.Session ? Session : Week;
    public Config With(Meter meter, TankConfig tank) => meter == Meter.Session ? this with { Session = tank } : this with { Week = tank };

    /// <summary>Com os dois escondidos, a sessão fica: sem nenhum tanque não haveria onde clicar para trazê-los de volta.</summary>
    public bool Shows(Meter meter) => Of(meter).Show || meter == Meter.Session && !Week.Show;

    /// <summary>Um arquivo estragado nunca impede de abrir.</summary>
    public static Config Parse(string json) => TryParse(json) ?? new();

    static Config? TryParse(string json)
    {
        try
        {
            var c = JsonSerializer.Deserialize<Config>(json) ?? new();
            return c with { Left = Finite(c.Left), Top = Finite(c.Top), Scale = Math.Clamp(c.Scale, 0, MaxScale), Session = (c.Session ?? new()).Valid(), Week = (c.Week ?? new()).Valid() };
        }
        catch (JsonException) { return null; }
    }

    // Uma janela ainda sem lugar tem posição NaN, que não cabe em JSON.
    public string ToJson() => JsonSerializer.Serialize(this with { Left = Finite(Left), Top = Finite(Top) });

    static double? Finite(double? n) => n is { } v && double.IsFinite(v) ? v : null;

    public static Config Load()
    {
        for (int tries = 0; File.Exists(FilePath); tries++)
        {
            try
            {
                if (TryParse(File.ReadAllText(FilePath)) is { } config) return config;
                // Estragado: guarda uma cópia, porque a próxima gravação passa por cima.
                File.Copy(FilePath, FilePath + ".bad", overwrite: true);
                return new();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Preso por outro programa (antivírus, backup): insiste um pouco e, se não der, não grava por cima.
                if (tries == 5) { _unreadable = true; break; }
                Thread.Sleep(100);
            }
        }
        return new();
    }

    static bool _unreadable;

    /// <summary>Falso se não deu para gravar.</summary>
    public bool Save()
    {
        if (_unreadable) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Grava à parte e troca: desligar o PC no meio não estraga o arquivo.
            File.WriteAllText(FilePath + ".new", ToJson());
            File.Move(FilePath + ".new", FilePath, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e.GetType().Name); return false; }
    }
}
