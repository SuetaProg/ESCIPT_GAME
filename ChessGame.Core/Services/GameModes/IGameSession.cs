using ChessGame.Core.Models;
using ChessGame.Core.Models.Board;

namespace ChessGame.Core.Services.GameModes;

public interface IGameSession : IDisposable
{
    ChessBoard Board { get; }
    GameStatus Status { get; }
    IReadOnlyList<Move> MoveHistory { get; }
    Move? LastMove { get; }
    bool LastMoveWasCapture { get; }

    PieceColor? LocalPlayerColor { get; }
    bool IsMyTurn { get; }

    event EventHandler<Move>? MoveReceived;
    event EventHandler<string>? ConnectionClosed;

    Task StartAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Position>> GetLegalMovesAsync(Position from, CancellationToken cancellationToken = default);
    Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default);
}
