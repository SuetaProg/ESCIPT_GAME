namespace ChessGame.Core.Services.Network.Protocol;

internal abstract class NetworkMessage
{
    public abstract string Type { get; }
}

internal sealed class MoveMessage : NetworkMessage
{
    public override string Type => "move";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string? Promotion { get; init; }
    public long? RemainingMs { get; init; }
}

internal sealed class ResignMessage : NetworkMessage
{
    public override string Type => "resign";
}

internal sealed class HelloMessage : NetworkMessage
{
    public override string Type => "hello";
    public int TimeControlMinutes { get; init; }
}

internal sealed class FlagMessage : NetworkMessage
{
    public override string Type => "flag";
    public string Color { get; init; } = "";
}