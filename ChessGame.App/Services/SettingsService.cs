using System.IO;
using System.Text.Json;

namespace ChessGame.App.Services;

public sealed class SettingsService
{
    public const int FullHdWidth = 1920;
    public const int FullHdHeight = 1080;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;

    public SettingsService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string folder = Path.Combine(appData, "ChessGame");
        _settingsFilePath = Path.Combine(folder, "settings.json");
    }

    public UserSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
                return CreateDefaultFullHdSettings();

            string json = File.ReadAllText(_settingsFilePath);
            UserSettings? loaded = JsonSerializer.Deserialize<UserSettings>(json);
            if (loaded is null)
                return CreateDefaultFullHdSettings();

            if (loaded.WindowWidth < FullHdWidth || loaded.WindowHeight < FullHdHeight)
            {
                loaded.WindowWidth = FullHdWidth;
                loaded.WindowHeight = FullHdHeight;
            }

            return loaded;
        }
        catch
        {
            return CreateDefaultFullHdSettings();
        }
    }

    public void Save(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string? directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsFilePath, json);
    }

    private static UserSettings CreateDefaultFullHdSettings() => new()
    {
        WindowWidth = FullHdWidth,
        WindowHeight = FullHdHeight
    };
}