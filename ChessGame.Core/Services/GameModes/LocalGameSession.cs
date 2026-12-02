using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Board;
using ChessGame.Core.Rules;

namespace ChessGame.Core.Services.GameModes;

public class LocalGameSession : IGameSession
{
    private readonly RuleEngine _ruleEngine = new RuleEngine();
    private readonly List<Move> _moveHistory = new List<Move>();

    public ChessBoard Board { get; private set; }
    public GameStatus Status { get; private set; }
    public IReadOnlyList<Move> MoveHistory => _moveHistory;

    public PieceColor? LocalPlayerColor => null;
    public bool IsMyTurn => true;

    public event EventHandler<Move>? MoveReceived;
    public event EventHandler<string>? ConnectionClosed;

    public LocalGameSession(PieceColor upwardColor = PieceColor.White)
    {
        Board = new ChessBoard();
        StartNewGame(upwardColor);
    }

    public void StartNewGame(PieceColor upwardColor = PieceColor.White)
    {
        _moveHistory.Clear();
        Board.SetupStandardPosition(upwardColor);
        Status = _ruleEngine.GetGameStatus(Board);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        StartNewGame(Board.UpwardColor);
        return Task.CompletedTask;
    }

    public List<Position> GetLegalMovesForSquare(Position from)
    {
        if (Status == GameStatus.Checkmate || Status == GameStatus.Stalemate || Status == GameStatus.Draw)
        {
            return new List<Position>();
        }

        return _ruleEngine.GetLegalMoves(Board, from);
    }

    public bool TryMakeMove(Move move)
    {
        if (Status == GameStatus.Checkmate || Status == GameStatus.Stalemate || Status == GameStatus.Draw)
        {
            return false;
        }

        List<Position> legalTargets = _ruleEngine.GetLegalMoves(Board, move.From);
        bool isLegal = false;

        foreach (Position target in legalTargets)
        {
            if (target == move.To)
            {
                isLegal = true;
                break;
            }
        }

        if (!isLegal)
        {
            return false;
        }

        Board.ApplyMove(move);
        _moveHistory.Add(move);
        Status = _ruleEngine.GetGameStatus(Board);
        MoveReceived?.Invoke(this, move);

        return true;
    }

    public Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default)
    {
        bool result = TryMakeMove(move);
        return Task.FromResult(result);
    }

    public void Dispose()
    {
        ConnectionClosed?.Invoke(this, "Local session disposed");
    }
}