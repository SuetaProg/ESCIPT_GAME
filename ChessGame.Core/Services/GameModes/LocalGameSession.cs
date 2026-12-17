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
    // Поля
    private readonly RuleEngine _ruleEngine = new RuleEngine();
    private readonly List<Move> _moveHistory = new List<Move>();
    private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
    private TimeControl _timeControl = TimeControl.None;
    private ChessClock? _clock;
    private bool _disposed;

    // Свойства
    public ChessBoard Board { get; private set; }
    public GameStatus Status { get; private set; }
    public IReadOnlyList<Move> MoveHistory => _moveHistory;
    public Move? LastMove { get; private set; }
    public bool LastMoveWasCapture { get; private set; }

    public PieceColor? LocalPlayerColor => null;
    public bool IsMyTurn => true;

    public TimeSpan? WhiteRemaining => _clock?.WhiteRemaining;
    public TimeSpan? BlackRemaining => _clock?.BlackRemaining;
    
    // События
    public event EventHandler<PieceColor>? TimeExpired;
    public event EventHandler<Move>? MoveReceived;
    public event EventHandler<string>? ConnectionClosed;

    // Конструтор
    public LocalGameSession(PieceColor upwardColor = PieceColor.White)
    {
        Board = new ChessBoard();
        StartNewGame(upwardColor);
    }

    // Методы
    public void StartNewGame(PieceColor upwardColor = PieceColor.White)
    {
        _moveHistory.Clear();
        LastMove = null;
        LastMoveWasCapture = false;
        Board.SetupStandardPosition(upwardColor);
        Status = _ruleEngine.GetGameStatus(Board);
        RestartClock();
    }

    private void RestartClock()
    {
        _clock?.Dispose();
        _clock = null;
        if (_timeControl.IsEnabled)
        {
            _clock = new ChessClock(_timeControl.InitialTime);
            _clock.FlagFell += OnFlagFell;
            _clock.Start(PieceColor.White); // часы белых идут со старта партии
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => StartNewGame(Board.UpwardColor), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public List<Position> GetLegalMovesForSquare(Position from)
    {
        if (Status == GameStatus.Checkmate || Status == GameStatus.Stalemate || Status == GameStatus.Draw)
        {
            return new List<Position>();
        }

        return _ruleEngine.GetLegalMoves(Board, from);
    }
    
    public async Task<IReadOnlyList<Position>> GetLegalMovesAsync(Position from, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => (IReadOnlyList<Position>)GetLegalMovesForSquare(from), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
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

        LastMoveWasCapture = Board.WillBeCapture(move);
        Board.ApplyMove(move);
        LastMove = move;
        _moveHistory.Add(move);
        Status = _ruleEngine.GetGameStatus(Board);
        MoveReceived?.Invoke(this, move);

        return true;
    }

    public async Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool moved = false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            moved = await Task.Run(() =>
            {
                if (Status == GameStatus.Checkmate || Status == GameStatus.Stalemate || Status == GameStatus.Draw)
                {
                    return false;
                }

                List<Position> legalTargets = _ruleEngine.GetLegalMoves(Board, move.From);
                if (!legalTargets.Contains(move.To))
                {
                    return false;
                }

                LastMoveWasCapture = Board.WillBeCapture(move);
                Board.ApplyMove(move);
                LastMove = move;
                _moveHistory.Add(move);
                Status = _ruleEngine.GetGameStatus(Board);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (moved)
        {
            MoveReceived?.Invoke(this, move);
        }

        return moved;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}