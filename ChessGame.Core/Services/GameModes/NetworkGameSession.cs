namespace ChessGame.Core.Services.Network.Protocol;

internal abstract class NetworkMessage
{
    public abstract string Type { get; }
}

internal sealed class MoveMessage : NetworkMessage
{
    public override string Type => "move";
    public string From { get; init; } = "";         // "e2"
    public string To { get; init; } = "";           // "e4"
    public string? Promotion { get; init; }         // "Queen" | null
}

internal sealed class ResignMessage : NetworkMessage
{
    public override string Type => "resign";
}