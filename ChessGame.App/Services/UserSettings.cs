namespace ChessGame.App.Services;

public sealed record ScreenResolutionOption(string Label, int Width, int Height);

public sealed class UserSettings
{
    public string AccountName { get; set; } = "Игрок";
    public string Bio { get; set; } = string.Empty;
    public string? AvatarImagePath { get; set; }

    public int WindowWidth { get; set; } = 950;
    public int WindowHeight { get; set; } = 650;
    
    // Звук
    public bool MusicEnabled { get; set; } = true;
    public bool EffectsEnabled { get; set; } = true;
    public float MusicVolume { get; set; } = 0.5f;
    public float EffectsVolume { get; set; } = 0.8f;

    // Статистика профиля
    public int GamesPlayed { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }

    // Время
    public int TimeControlMinutes { get; set; }

    public static IReadOnlyList<ScreenResolutionOption> AvailableResolutions { get; } =
    [
        new("950 × 650 ", 950, 650),
        new("1280 × 720 (HD)", 1280, 720),
        new("1600 × 900 (HD+)", 1600, 900),
        new("1920 × 1080 (Full HD)", 1920, 1080)
    ];
}