using System.IO;
using System.Text.Json;
using TrafikRuler.Core;
using TrafikRuler.Localization;

namespace TrafikRuler.Config;

public sealed class RuleGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string AdapterId { get; set; } = "";
    public string AdapterName { get; set; } = "";
    public bool KillSwitch { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class AppSettings
{
    public List<RuleGroup> Groups { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    public Rule DefaultRule { get; set; } = new() { IsDefault = true, Enabled = false, KillSwitch = true };

    /// <summary>Не перенаправлять трафик в локальные подсети исходного адаптера (принтеры, NAS, роутер).</summary>
    public bool ExcludeLocalNetworks { get; set; } = true;

    /// <summary>При включении правила разрывать уже открытые соединения программы.</summary>
    public bool ResetExistingConnections { get; set; } = true;

    /// <summary>Глобальная пауза всех правил.</summary>
    public bool Paused { get; set; }

    /// <summary>Язык интерфейса: "auto" (по языку Windows) или код языка ("en", "ru").</summary>
    public string Language { get; set; } = Loc.Auto;
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string Directory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TrafikRuler");

    public static string FilePath { get; } = Path.Combine(Directory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Logger.Write(Loc.T("LogSettingsReadFailed", ex.Message));
            TryBackupBroken();
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }

    private static void TryBackupBroken()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".broken", overwrite: true);
        }
        catch (IOException) { }
    }
}
