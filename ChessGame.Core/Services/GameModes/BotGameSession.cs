using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Board;
using ChessGame.Core.Rules;
using Lynx;
using Lynx.Model;
using Lynx.UCI.Commands.GUI;
using Position = ChessGame.Core.Models.Position;

namespace ChessGame.Core.Services.GameModes;

public sealed class BotGameSession : IGameSession
{
    private const int DefaultSearchDepth = 4;
    private const int NaturalMoveDelayMs = 320;

    private readonly RuleEngine _ruleEngine = new();
    private readonly List<Move> _moveHistory = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Channel<object> _engineChannel = Channel.CreateBounded<object>(
        new BoundedChannelOptions(16)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = false
        });
    private readonly Engine _engine;
    private readonly int _searchDepth;

    private TimeControl _timeControl = TimeControl.None;
    private ChessClock? _clock;
    private CancellationTokenSource? _botCts;
    private volatile bool _isBotThinking;
    private bool _disposed;

    public ChessBoard Board { get; } = new();
    public GameStatus Status { get; private set; }
    public IReadOnlyList<Move> MoveHistory => _moveHistory;
    public Move? LastMove { get; private set; }
    public bool LastMoveWasCapture { get; private set; }

    public PieceColor? LocalPlayerColor => PieceColor.White;
    public bool IsMyTurn => !_isBotThinking && !IsTerminal(Status) && Board.ActiveColor == PieceColor.White;

    public TimeSpan? WhiteRemaining => _clock?.WhiteRemaining;
    public TimeSpan? BlackRemaining => _clock?.BlackRemaining;

    public event EventHandler<PieceColor>? TimeExpired;
    public event EventHandler<Move>? MoveReceived;
    public event EventHandler<string>? ConnectionClosed;

    public BotGameSession(int searchDepth = DefaultSearchDepth)
    {
        _searchDepth = Math.Clamp(searchDepth, 1, 8);
        _engine = new Engine(_engineChannel.Writer);
        ResetGameCore();
    }

    public void SetTimeControl(TimeControl timeControl) => _timeControl = timeControl;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        CancelPendingBotTurn();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(ResetGameCore, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<Position>> GetLegalMovesAsync(Position from, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsTerminal(Status) || !IsMyTurn)
                return Array.Empty<Position>();

            return await Task.Run(() => (IReadOnlyList<Position>)_ruleEngine.GetLegalMoves(Board, from), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool moved = false;
        bool shouldTriggerBot = false;
        CancellationToken botToken = CancellationToken.None;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsTerminal(Status) || !IsMyTurn)
                return false;

            if (!_ruleEngine.GetLegalMoves(Board, move.From).Contains(move.To))
                return false;

            ApplyMoveInternal(move);
            moved = true;

            if (!IsTerminal(Status) && Board.ActiveColor == PieceColor.Black)
            {
                _isBotThinking = true;
                _botCts?.Cancel();
                _botCts?.Dispose();
                _botCts = new CancellationTokenSource();
                botToken = _botCts.Token;
                shouldTriggerBot = true;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (moved)
        {
            MoveReceived?.Invoke(this, move);
        }

        if (shouldTriggerBot)
        {
            _ = Task.Run(() => RunBotTurnAsync(botToken), CancellationToken.None);
        }

        return moved;
    }

    private async Task RunBotTurnAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(NaturalMoveDelayMs, ct).ConfigureAwait(false);

            string positionCommand;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_disposed || ct.IsCancellationRequested || IsTerminal(Status) || Board.ActiveColor != PieceColor.Black)
                {
                    _isBotThinking = false;
                    return;
                }

                string uciMoves = string.Join(' ', _moveHistory.Select(ToUciMove));
                positionCommand = string.IsNullOrEmpty(uciMoves)
                    ? "position startpos"
                    : $"position startpos moves {uciMoves}";
            }
            finally
            {
                _gate.Release();
            }

            // Поиск лучшего хода в движке Lynx в фоновом потоке
            string bestMoveUci = await Task.Run(() =>
            {
                _engine.AdjustPosition(positionCommand.AsSpan());
                SearchResult result = _engine.BestMove(new GoCommand($"go depth {_searchDepth}"));
                return result.BestMove.UCIString();
            }, ct).ConfigureAwait(false);

            Move? chosenMove = null;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_disposed || ct.IsCancellationRequested || IsTerminal(Status) || Board.ActiveColor != PieceColor.Black)
                {
                    _isBotThinking = false;
                    return;
                }

                if (TryParseUciMove(bestMoveUci, out Move parsed) &&
                    _ruleEngine.GetLegalMoves(Board, parsed.From).Contains(parsed.To))
                {
                    chosenMove = parsed;
                }
                else
                {
                    chosenMove = FindFallbackLegalMove(PieceColor.Black);
                }

                if (chosenMove.HasValue)
                {
                    ApplyMoveInternal(chosenMove.Value);
                }

                _isBotThinking = false;
            }
            finally
            {
                _gate.Release();
            }

            if (chosenMove.HasValue && !_disposed)
            {
                MoveReceived?.Invoke(this, chosenMove.Value);
            }
        }
        catch (OperationCanceledException)
        {
            _isBotThinking = false;
        }
        catch
        {
            _isBotThinking = false;
        }
    }

    private void ApplyMoveInternal(Move move)
    {
        LastMoveWasCapture = Board.WillBeCapture(move);
        Board.ApplyMove(move);
        LastMove = move;
        _moveHistory.Add(move);
        Status = _ruleEngine.GetGameStatus(Board);
        if (IsTerminal(Status))
            _clock?.Pause();
        else
            _clock?.Switch();
    }

    private Move? FindFallbackLegalMove(PieceColor color)
    {
        foreach (var (pos, piece) in Board.GetPieces(color))
        {
            List<Position> targets = _ruleEngine.GetLegalMoves(Board, pos);
            if (targets.Count > 0)
            {
                Position target = targets[0];
                PieceType? promo = piece.Type == PieceType.Pawn && (target.Row == 0 || target.Row == 7)
                    ? PieceType.Queen
                    : null;
                return new Move(pos, target, promo);
            }
        }

        return null;
    }

    private void ResetGameCore()
    {
        _isBotThinking = false;
        _moveHistory.Clear();
        LastMove = null;
        LastMoveWasCapture = false;
        Board.SetupStandardPosition(PieceColor.White);
        Status = _ruleEngine.GetGameStatus(Board);
        _engine.NewGame();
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
            _clock.Start(PieceColor.White);
        }
    }

    private void OnFlagFell(object? sender, PieceColor loser)
    {
        if (_disposed || IsTerminal(Status)) return;
        CancelPendingBotTurn();
        _clock?.Pause();
        Status = GameStatus.Timeout;
        TimeExpired?.Invoke(this, loser);
    }

    private void CancelPendingBotTurn()
    {
        _isBotThinking = false;
        try { _botCts?.Cancel(); } catch { }
        try { _botCts?.Dispose(); } catch { }
        _botCts = null;
    }

    private static bool IsTerminal(GameStatus s) =>
        s is GameStatus.Checkmate or GameStatus.Stalemate or GameStatus.Draw or GameStatus.Timeout;

    private static string ToUciMove(Move move)
    {
        string promo = move.PromotionPiece switch
        {
            PieceType.Queen => "q",
            PieceType.Rook => "r",
            PieceType.Bishop => "b",
            PieceType.Knight => "n",
            _ => string.Empty
        };

        return $"{move.FromNotation.ToLowerInvariant()}{move.ToNotation.ToLowerInvariant()}{promo}";
    }

    private static bool TryParseUciMove(string? uci, out Move move)
    {
        move = default;
        if (string.IsNullOrWhiteSpace(uci) || uci.Length < 4)
            return false;

        PieceType? promotion = null;
        if (uci.Length >= 5)
        {
            promotion = char.ToLowerInvariant(uci[4]) switch
            {
                'q' => PieceType.Queen,
                'r' => PieceType.Rook,
                'b' => PieceType.Bishop,
                'n' => PieceType.Knight,
                _ => null
            };
        }

        return Move.TryFromNotation(uci[..2], uci[2..4], out move, promotion);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CancelPendingBotTurn();
        _clock?.Dispose();
        _engine.Dispose();
        _gate.Dispose();
    }
}
