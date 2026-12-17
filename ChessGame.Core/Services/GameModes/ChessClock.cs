using ChessGame.Core.Models;

namespace ChessGame.Core.Services.GameModes;

public sealed class ChessClock : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);
    private readonly object _lock = new();

    private TimeSpan _white;
    private TimeSpan _black;
    private PieceColor? _runningSide;
    private DateTime _lastTickUtc;
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;

    // У какой стороны закончилось время
    public event EventHandler<PieceColor>? FlagFell;

    public ChessClock(TimeSpan initialTime)
    {
        _white = initialTime;
        _black = initialTime;
    }

    public TimeSpan WhiteRemaining { get { lock (_lock) return _white; } }
    public TimeSpan BlackRemaining { get { lock (_lock) return _black; } }
    public PieceColor? RunningSide { get { lock (_lock) return _runningSide; } }

    public void Start(PieceColor side)
    {
        lock (_lock)
        {
            _runningSide = side;
            _lastTickUtc = DateTime.UtcNow;
            if (_timer is null)
            {
                _cts = new CancellationTokenSource();
                _timer = new PeriodicTimer(TickInterval);
                _ = TickLoopAsync(_timer, _cts.Token);
            }
        }
    }

    // Переключение часов после хода
    public void Switch()
    {
        lock (_lock)
        {
            if (_runningSide is null) return;
            SubtractElapsed();
            _runningSide = _runningSide.Value.Opponent();
            _lastTickUtc = DateTime.UtcNow;
        }
    }

    // Коррекция времени (синхронизация по сети)
    public void SetRemaining(PieceColor side, TimeSpan remaining)
    {
        lock (_lock)
        {
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            if (side == PieceColor.White) _white = remaining; else _black = remaining;
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_runningSide is not null) SubtractElapsed();
            _runningSide = null;
        }
    }

    private async Task TickLoopAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                PieceColor? flagged = null;
                lock (_lock)
                {
                    if (_runningSide is null) continue;
                    SubtractElapsed();
                    if (_runningSide == PieceColor.White && _white <= TimeSpan.Zero)
                        flagged = PieceColor.White;
                    else if (_runningSide == PieceColor.Black && _black <= TimeSpan.Zero)
                        flagged = PieceColor.Black;
                    if (flagged is not null) _runningSide = null;
                }
                if (flagged is not null)
                {
                    FlagFell?.Invoke(this, flagged.Value);
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void SubtractElapsed()
    {
        DateTime now = DateTime.UtcNow;
        TimeSpan elapsed = now - _lastTickUtc;
        _lastTickUtc = now;
        if (elapsed <= TimeSpan.Zero || _runningSide is null) return;

        if (_runningSide == PieceColor.White)
            _white = _white > elapsed ? _white - elapsed : TimeSpan.Zero;
        else
            _black = _black > elapsed ? _black - elapsed : TimeSpan.Zero;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _timer?.Dispose();
        _cts?.Dispose();
        _cts = null;
        _timer = null;
    }
}