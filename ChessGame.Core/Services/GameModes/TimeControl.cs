namespace ChessGame.Core.Services.GameModes;

public sealed record TimeControl(int Minutes)
{
    public static TimeControl None { get; } = new(0);
    public static TimeControl Minutes3 { get; } = new(3);
    public static TimeControl Minutes5 { get; } = new(5);
    public static TimeControl Minutes10 { get; } = new(10);

    public static IReadOnlyList<TimeControl> Available { get; } = [None, Minutes3, Minutes5, Minutes10];

    public bool IsEnabled => Minutes > 0;
    public TimeSpan InitialTime => TimeSpan.FromMinutes(Minutes);
    public string Label => IsEnabled ? $"{Minutes} мин" : "Без времени";
}