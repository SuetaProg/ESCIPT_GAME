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
    
    TimeSpan? WhiteRemaining { get; }
    TimeSpan? BlackRemaining { get; }
    // Аргумент — цвет стороны, проигравшей по времени
    event EventHandler<PieceColor>? TimeExpired;
    
    event EventHandler<Move>? MoveReceived;
    event EventHandler<string>? ConnectionClosed;

    void SetTimeControl(TimeControl timeControl);
    Task StartAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Position>> GetLegalMovesAsync(Position from, CancellationToken cancellationToken = default);
    Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default);
}
