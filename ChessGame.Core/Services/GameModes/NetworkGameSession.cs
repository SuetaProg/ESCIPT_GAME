using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Board;
using ChessGame.Core.Rules;
using ChessGame.Core.Services.GameModes;
using ChessGame.Core.Services.Network.Protocol;

namespace ChessGame.Core.Services.Network;

public sealed class NetworkSession : IGameSession
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    // Поля
    private readonly bool _isHost;
    private readonly string _hostIp;
    private readonly int _port;
    private readonly RuleEngine _ruleEngine = new();
    private readonly List<Move> _moveHistory = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly SynchronizationContext? _ui;
    
    private TimeControl _timeControl = TimeControl.None;
    private ChessClock? _clock;
    
    private TcpListener? _listener;
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private bool _connected;
    private bool _disposed;

    // Свойства
    public ChessBoard Board { get; private set; }
    public GameStatus Status { get; private set; }
    public IReadOnlyList<Move> MoveHistory => _moveHistory;
    public Move? LastMove { get; private set; }
    public bool LastMoveWasCapture { get; private set; }

    public PieceColor? LocalPlayerColor { get; }
    public bool IsMyTurn => LocalPlayerColor is null || SideToMove == LocalPlayerColor.Value;

    public event EventHandler<Move>? MoveReceived;
    public event EventHandler<string>? ConnectionClosed;

    public TimeSpan? WhiteRemaining => _clock?.WhiteRemaining;
    public TimeSpan? BlackRemaining => _clock?.BlackRemaining;
    public event EventHandler<PieceColor>? TimeExpired;

    private PieceColor SideToMove => _moveHistory.Count % 2 == 0
        ? PieceColor.White
        : PieceColor.Black;

    // Конструктор
    public NetworkSession(bool isHost, string hostIp = "127.0.0.1", int port = 5055)
    {
        _isHost = isHost;
        _hostIp = hostIp;
        _port = port;
        _ui = SynchronizationContext.Current;

        LocalPlayerColor = isHost ? PieceColor.White : PieceColor.Black;

        Board = new ChessBoard();
        Board.SetupStandardPosition(PieceColor.White);
        Status = _ruleEngine.GetGameStatus(Board);
    }

    // Методы
    public void SetTimeControl(TimeControl timeControl) => _timeControl = timeControl;

    private static bool IsTerminal(GameStatus s) =>
        s is GameStatus.Checkmate or GameStatus.Stalemate or GameStatus.Draw or GameStatus.Timeout;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_connected) return;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);

        try
        {
            if (_isHost)
            {
                _listener = new TcpListener(IPAddress.Any, _port);
                _listener.Start();

                _client = await _listener.AcceptTcpClientAsync(linkedCts.Token).ConfigureAwait(false);
            }
            else
            {
                _client = new TcpClient();
                await _client.ConnectAsync(_hostIp, _port, linkedCts.Token).ConfigureAwait(false);
            }

            if (_disposed || linkedCts.IsCancellationRequested)
                throw new OperationCanceledException(linkedCts.Token);

            _client.NoDelay = true;

            var stream = _client.GetStream();
            _reader = new StreamReader(stream, Encoding.UTF8);
            _writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
            if (_isHost) {
                await SendAsync(new HelloMessage { TimeControlMinutes = _timeControl.Minutes }, linkedCts.Token)
                    .ConfigureAwait(false);
            }
            else
            {
                string? helloLine = await _reader.ReadLineAsync(linkedCts.Token).ConfigureAwait(false);
                if (helloLine is not null && DeserializeMessage(helloLine) is HelloMessage hello)
                    _timeControl = new TimeControl(hello.TimeControlMinutes);
            }
            RestartClock();
            _connected = true;

            CancellationToken loopToken = _cts.Token;
            _ = Task.Run(() => ReadLoopAsync(loopToken));
        }
        catch (OperationCanceledException)
        {
            Dispose();
            throw;
        }
        catch (Exception ex)
        {
            Dispose();
            throw new InvalidOperationException($"Не удалось установить соединение: {ex.Message}", ex);
        }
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
        _clock?.Pause();

        // Флаг заявляет только владелец часов
        if (loser != LocalPlayerColor) return;

        Status = GameStatus.Timeout;
        _ = Task.Run(async () =>
        {
            try { await SendAsync(new FlagMessage { Color = loser.ToString() }, CancellationToken.None)
                .ConfigureAwait(false); }
            catch { /* соединение уже закрыто */ }
        });
        Post(() => TimeExpired?.Invoke(this, loser));
    }

    private void ApplyRemoteFlag(FlagMessage msg)
    {
        if (_disposed || IsTerminal(Status)) return;
        if (!Enum.TryParse<PieceColor>(msg.Color, out PieceColor loser)) return;
        _clock?.Pause();
        Status = GameStatus.Timeout;
        Post(() => TimeExpired?.Invoke(this, loser));
    }

    // Ходы
    public async Task<IReadOnlyList<Position>> GetLegalMovesAsync(
        Position from, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsTerminal(Status))
                return Array.Empty<Position>();

            if (!IsMyTurn)
                return Array.Empty<Position>();

            return _ruleEngine.GetLegalMoves(Board, from);
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> TryMakeMoveAsync(Move move, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        bool moved = false;
        try
        {
            if (_writer is null) return false;
            if (!IsMyTurn) return false;
            if (IsTerminal(Status)) return false;

            var legal = _ruleEngine.GetLegalMoves(Board, move.From);
            if (!legal.Contains(move.To)) return false;

            long? remainingMs = null;
            if (_clock is not null && LocalPlayerColor is not null)
            {
                TimeSpan remaining = LocalPlayerColor == PieceColor.White
                    ? _clock.WhiteRemaining : _clock.BlackRemaining;
                remainingMs = (long)Math.Max(0, remaining.TotalMilliseconds);
            }

            // Сначала отправляем; если TCP порвался, board не тронут
            await SendAsync(new MoveMessage
            {
                From = move.From.ToAlgebraic(),
                To = move.To.ToAlgebraic(),
                Promotion = move.PromotionPiece?.ToString(),
                RemainingMs = remainingMs,
            }, cancellationToken).ConfigureAwait(false);

            // Теперь применяем локально
            LastMoveWasCapture = Board.WillBeCapture(move);
            Board.ApplyMove(move);
            LastMove = move;
            _moveHistory.Add(move);
            Status = _ruleEngine.GetGameStatus(Board);
            _clock?.Switch();
            moved = true;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            RaiseConnectionClosed(ex.Message);
            return false;
        }
        finally { _gate.Release(); }

        // Уведомляем
        if (moved) MoveReceived?.Invoke(this, move);
        return moved;
    }

    // Приём
    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !_disposed && _reader is not null)
            {
                var line = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    RaiseConnectionClosed("Соперник отключился");
                    return;
                }

                NetworkMessage? msg = DeserializeMessage(line);
                switch (msg)
                {
                    case MoveMessage m:
                        await ApplyRemoteMoveAsync(m, ct).ConfigureAwait(false);
                        break;
                    case FlagMessage f:
                        ApplyRemoteFlag(f);
                        return;
                    case ResignMessage:
                        RaiseConnectionClosed("Соперник сдался");
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Нормальное завершение при отмене или закрытии сессии
        }
        catch (ObjectDisposedException)
        {
            // Сессия уже закрыта
        }
        catch (Exception ex)
        {
            RaiseConnectionClosed(ex.Message);
        }
    }

    private async Task ApplyRemoteMoveAsync(MoveMessage m, CancellationToken ct)
    {
        Move move;
        if (!Move.TryFromNotation(m.From, m.To, out move,
                m.Promotion is null ? null : Enum.Parse<PieceType>(m.Promotion)))
        {
            RaiseConnectionClosed("Некорректный ход от соперника");
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Доверяем отправителю
            LastMoveWasCapture = Board.WillBeCapture(move);
            Board.ApplyMove(move);
            LastMove = move;
            _moveHistory.Add(move);
            Status = _ruleEngine.GetGameStatus(Board);
            if (_clock is not null && LocalPlayerColor is not null)
            {
                if (m.RemainingMs is long ms)
                    _clock.SetRemaining(LocalPlayerColor.Value.Opponent(), TimeSpan.FromMilliseconds(ms));
                _clock.Switch();
            }
        }
        finally { _gate.Release(); }

        Post(() => MoveReceived?.Invoke(this, move));
    }

    // Утилиты
    private async Task SendAsync(NetworkMessage msg, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(msg, msg.GetType(), JsonOpts);
        await _writer!.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false);
    }

    private static NetworkMessage? DeserializeMessage(string line)
    {
        using var doc = JsonDocument.Parse(line);
        if (!doc.RootElement.TryGetProperty("Type", out var typeEl)) return null;
        return typeEl.GetString() switch
        {
            "move" => JsonSerializer.Deserialize<MoveMessage>(line, JsonOpts),
            "resign" => JsonSerializer.Deserialize<ResignMessage>(line, JsonOpts),
            "hello" => JsonSerializer.Deserialize<HelloMessage>(line, JsonOpts),
            "flag" => JsonSerializer.Deserialize<FlagMessage>(line, JsonOpts),
            _ => null,
        };
    }

    private void RaiseConnectionClosed(string reason)
    {
        if (_disposed) return;
        Post(() =>
        {
            if (!_disposed)
                ConnectionClosed?.Invoke(this, reason);
        });
    }

    private void Post(Action a)
    {
        if (_disposed) return;
        if (_ui is not null) _ui.Post(_ => a(), null);
        else a();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _cts.Cancel(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _cts.Dispose(); } catch { }
        try { _gate.Dispose(); } catch { }
        try { _clock?.Dispose(); } catch { }
    }
}