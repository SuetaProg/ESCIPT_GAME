using System.IO;
using System.Text.Json;

namespace ChessGame.App.Services;

public sealed class SettingsService
{
    public const int DefaultWidth = 1920;
    public const int DefaultHeight = 1080;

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
                return CreateDefaultSettings();

            string json = File.ReadAllText(_settingsFilePath);
            UserSettings? loaded = JsonSerializer.Deserialize<UserSettings>(json);
            if (loaded is null)
                return CreateDefaultSettings();

            if (loaded.WindowWidth <= 0 || loaded.WindowHeight <= 0)
            {
                loaded.WindowWidth = DefaultWidth;
                loaded.WindowHeight = DefaultHeight;
            }

            return loaded;
        }
        catch
        {
            return CreateDefaultSettings();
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

    public void RecordGameResult(GameOutcome outcome)
    {
        UserSettings settings = Load();
        settings.GamesPlayed++;
        switch (outcome)
        {
            case GameOutcome.Win: settings.Wins++; break;
            case GameOutcome.Loss: settings.Losses++; break;
            case GameOutcome.Draw: settings.Draws++; break;
        }
        Save(settings);
    }

    private static UserSettings CreateDefaultSettings() => new()
    {
        WindowWidth = DefaultWidth,
        WindowHeight = DefaultHeight
    };
}