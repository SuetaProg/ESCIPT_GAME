using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Pieces;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class GameViewModel : ViewModelBase
{
    private readonly IGameSession _session;
    private readonly IAudioService _audioService;
    private readonly Action? _navigateToLobby;
    private readonly IScheduler _mainScheduler;
    private readonly Dictionary<Position, CellViewModel> _cellMap = new();

    private IReadOnlyList<Position> _currentLegalMoves = Array.Empty<Position>();
    private CellViewModel? _selectedCell;
    private PieceColor _activeColor;
    private GameStatus _status;
    private bool _isMyTurn;
    private bool _isBusy;
    private bool _isConnectionLost;
    private string? _connectionClosedReason;
    private bool _isFlipped;
    private string _feedbackMessage = string.Empty;
    private PieceType _selectedPromotionPiece = PieceType.Queen;

    private readonly ObservableAsPropertyHelper<bool> _isGameOver;
    private readonly ObservableAsPropertyHelper<bool> _canMakeMove;
    private readonly ObservableAsPropertyHelper<string> _activeColorText;
    private readonly ObservableAsPropertyHelper<string> _playerRoleText;
    private readonly ObservableAsPropertyHelper<string> _turnIndicatorText;
    private readonly ObservableAsPropertyHelper<string> _gameStatusBanner;
    private readonly ObservableAsPropertyHelper<string> _gameResultTitle;
    private readonly ObservableAsPropertyHelper<string> _gameResultDescription;

    public GameViewModel(
        IGameSession session,
        IAudioService audioService,
        Action? navigateToLobby = null,
        IScheduler? mainScheduler = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _navigateToLobby = navigateToLobby;
        _mainScheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        _isFlipped = _session.LocalPlayerColor == PieceColor.Black;

        InitializeCells();
        RebuildCellsOrder();

        _isGameOver = this.WhenAnyValue(x => x.Status, x => x.IsConnectionLost)
            .Select(t => IsTerminalStatus(t.Item1) || t.Item2)
            .ToProperty(this, x => x.IsGameOver, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _canMakeMove = this.WhenAnyValue(x => x.IsGameOver, x => x.IsMyTurn, x => x.IsBusy)
            .Select(t => !t.Item1 && t.Item2 && !t.Item3)
            .ToProperty(this, x => x.CanMakeMove, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _activeColorText = this.WhenAnyValue(x => x.ActiveColor)
            .Select(c => c == PieceColor.White ? "РҐРѕРґ Р±РµР»С‹С…" : "РҐРѕРґ С‡С‘СЂРЅС‹С…")
            .ToProperty(this, x => x.ActiveColorText, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _playerRoleText = Observable.Return(GetPlayerRoleText(_session.LocalPlayerColor))
            .ToProperty(this, x => x.PlayerRoleText, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _gameResultTitle = this.WhenAnyValue(x => x.Status, x => x.ActiveColor, x => x.IsConnectionLost)
            .Select(t => BuildResultTitle(t.Item1, t.Item2, t.Item3, _session.LocalPlayerColor))
            .ToProperty(this, x => x.GameResultTitle, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _gameResultDescription = this.WhenAnyValue(x => x.Status, x => x.ActiveColor, x => x.IsConnectionLost)
            .Select(t => BuildResultDescription(t.Item1, t.Item2, t.Item3, _connectionClosedReason))
            .ToProperty(this, x => x.GameResultDescription, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _turnIndicatorText = this.WhenAnyValue(
                x => x.IsGameOver,
                x => x.IsMyTurn,
                x => x.ActiveColorText,
                x => x.GameResultTitle)
            .Select(t =>
            {
                if (t.Item1)
                    return t.Item4;

                if (_session.LocalPlayerColor is null)
                    return t.Item3;

                return t.Item2 ? $"Р’Р°С€ С…РѕРґ ({t.Item3.ToLowerInvariant()})" : "РћР¶РёРґР°РЅРёРµ С…РѕРґР° СЃРѕРїРµСЂРЅРёРєР°...";
            })
            .ToProperty(this, x => x.TurnIndicatorText, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        _gameStatusBanner = this.WhenAnyValue(
                x => x.Status,
                x => x.IsConnectionLost,
                x => x.TurnIndicatorText,
                x => x.ActiveColorText,
                x => x.GameResultTitle)
            .Select(t =>
            {
                if (t.Item2)
                    return "РЎРІСЏР·СЊ СЃ СЃРѕРїРµСЂРЅРёРєРѕРј РїСЂРµСЂРІР°РЅР°";

                return t.Item1 switch
                {
                    GameStatus.Check => $"РЁР°С…! {t.Item4}",
                    GameStatus.Checkmate => t.Item5,
                    GameStatus.Stalemate => "РќРёС‡СЊСЏ вЂ” РїР°С‚",
                    GameStatus.Draw => "РќРёС‡СЊСЏ",
                    _ => t.Item3
                };
            })
            .ToProperty(this, x => x.GameStatusBanner, scheduler: _mainScheduler)
            .DisposeWith(Disposables);

        IObservable<bool> notBusy = this.WhenAnyValue(x => x.IsBusy).Select(b => !b);
        IObservable<bool> canRestartLocal = this.WhenAnyValue(x => x.IsBusy)
            .Select(b => !b && _session.LocalPlayerColor is null);

        CellClickCommand = ReactiveCommand.CreateFromTask<Position>(OnCellClickedAsync, notBusy, _mainScheduler);
        NewGameCommand = ReactiveCommand.CreateFromTask(StartNewGameAsync, canRestartLocal, _mainScheduler);
        FlipBoardCommand = ReactiveCommand.Create(FlipBoard, notBusy, _mainScheduler);
        BackToMenuCommand = ReactiveCommand.Create(() => _navigateToLobby?.Invoke(), outputScheduler: _mainScheduler);

        CellClickCommand.ThrownExceptions
            .Merge(NewGameCommand.ThrownExceptions)
            .ObserveOn(_mainScheduler)
            .Subscribe(ex =>
            {
                IsBusy = false;
                _audioService.PlayInvalidClick();
                FeedbackMessage = $"РћС€РёР±РєР°: {ex.Message}";
            })
            .DisposeWith(Disposables);

        Observable.FromEventPattern<Move>(
                h => _session.MoveReceived += h,
                h => _session.MoveReceived -= h)
            .Select(e => e.EventArgs)
            .ObserveOn(_mainScheduler)
            .Subscribe(OnMoveApplied)
            .DisposeWith(Disposables);

        Observable.FromEventPattern<string>(
                h => _session.ConnectionClosed += h,
                h => _session.ConnectionClosed -= h)
            .Select(e => e.EventArgs)
            .ObserveOn(_mainScheduler)
            .Subscribe(OnConnectionClosed)
            .DisposeWith(Disposables);

        SyncBoardFromSession();
        FeedbackMessage = ActiveColorText;
    }

    public ObservableCollection<CellViewModel> Cells { get; } = new();
    public ObservableCollection<string> MoveHistory { get; } = new();

    public CellViewModel? SelectedCell
    {
        get => _selectedCell;
        private set => this.RaiseAndSetIfChanged(ref _selectedCell, value);
    }

    public PieceColor ActiveColor
    {
        get => _activeColor;
        private set => this.RaiseAndSetIfChanged(ref _activeColor, value);
    }

    public GameStatus Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    public bool IsMyTurn
    {
        get => _isMyTurn;
        private set => this.RaiseAndSetIfChanged(ref _isMyTurn, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => this.RaiseAndSetIfChanged(ref _isBusy, value);
    }

    public bool IsConnectionLost
    {
        get => _isConnectionLost;
        private set => this.RaiseAndSetIfChanged(ref _isConnectionLost, value);
    }

    public bool IsFlipped
    {
        get => _isFlipped;
        private set => this.RaiseAndSetIfChanged(ref _isFlipped, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => this.RaiseAndSetIfChanged(ref _feedbackMessage, value);
    }

    public PieceType SelectedPromotionPiece
    {
        get => _selectedPromotionPiece;
        set => this.RaiseAndSetIfChanged(ref _selectedPromotionPiece, value);
    }

    public bool IsGameOver => _isGameOver.Value;
    public bool CanMakeMove => _canMakeMove.Value;
    public string ActiveColorText => _activeColorText.Value;
    public string PlayerRoleText => _playerRoleText.Value;
    public string TurnIndicatorText => _turnIndicatorText.Value;
    public string GameStatusBanner => _gameStatusBanner.Value;
    public string GameResultTitle => _gameResultTitle.Value;
    public string GameResultDescription => _gameResultDescription.Value;

    public ReactiveCommand<Position, Unit> CellClickCommand { get; }
    public ReactiveCommand<Unit, Unit> NewGameCommand { get; }
    public ReactiveCommand<Unit, Unit> FlipBoardCommand { get; }
    public ReactiveCommand<Unit, Unit> BackToMenuCommand { get; }

    private void InitializeCells()
    {
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var pos = new Position(row, col);
                var cell = new CellViewModel(pos).DisposeWith(Disposables);
                _cellMap[pos] = cell;
            }
        }
    }

    private void RebuildCellsOrder()
    {
        Cells.Clear();
        if (IsFlipped)
        {
            for (int row = 7; row >= 0; row--)
            {
                for (int col = 7; col >= 0; col--)
                {
                    Cells.Add(_cellMap[new Position(row, col)]);
                }
            }
        }
        else
        {
            for (int row = 0; row < 8; row++)
            {
                for (int col = 0; col < 8; col++)
                {
                    Cells.Add(_cellMap[new Position(row, col)]);
                }
            }
        }
    }

    private void FlipBoard()
    {
        IsFlipped = !IsFlipped;
        RebuildCellsOrder();
    }

    private async Task StartNewGameAsync()
    {
        IsBusy = true;
        try
        {
            await _session.StartAsync();
            IsConnectionLost = false;
            _connectionClosedReason = null;
            ClearSelection();
            MoveHistory.Clear();
            SyncBoardFromSession();
            FeedbackMessage = "РќРѕРІР°СЏ РїР°СЂС‚РёСЏ РЅР°С‡Р°Р»Р°СЃСЊ. РҐРѕРґ Р±РµР»С‹С….";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OnCellClickedAsync(Position pos)
    {
        if (IsBusy)
            return;

        if (IsGameOver)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = IsConnectionLost
                ? "РЎРѕРµРґРёРЅРµРЅРёРµ СЃ СЃРѕРїРµСЂРЅРёРєРѕРј Р·Р°РєСЂС‹С‚Рѕ."
                : "РџР°СЂС‚РёСЏ СѓР¶Рµ Р·Р°РІРµСЂС€РµРЅР°. РќР°С‡РЅРёС‚Рµ РЅРѕРІСѓСЋ РёРіСЂСѓ РёР»Рё РІРµСЂРЅРёС‚РµСЃСЊ РІ РјРµРЅСЋ.";
            return;
        }

        if (!IsMyTurn)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = "РЎРµР№С‡Р°СЃ С…РѕРґ СЃРѕРїРµСЂРЅРёРєР°. РџРѕРґРѕР¶РґРёС‚Рµ.";
            return;
        }

        if (SelectedCell is null)
        {
            await TrySelectPieceAsync(pos);
            return;
        }

        if (SelectedCell.Position == pos)
        {
            ClearSelection();
            FeedbackMessage = ActiveColorText;
            return;
        }

        if (_currentLegalMoves.Contains(pos))
        {
            var piece = _session.Board[SelectedCell.Position];
            PieceType? promotion = piece is Pawn && (pos.Row == 0 || pos.Row == 7)
                ? SelectedPromotionPiece
                : null;

            var move = new Move(SelectedCell.Position, pos, promotion);

            IsBusy = true;
            bool moved;
            try
            {
                moved = await _session.TryMakeMoveAsync(move);
            }
            finally
            {
                IsBusy = false;
            }

            if (!moved)
            {
                _audioService.PlayInvalidClick();
                ClearSelection();
                FeedbackMessage = "РҐРѕРґ РѕС‚РєР»РѕРЅС‘РЅ РїСЂР°РІРёР»Р°РјРё РёРіСЂС‹.";
            }

            return;
        }

        Piece? clickedPiece = _session.Board[pos];
        if (clickedPiece is not null && clickedPiece.Color == _session.Board.ActiveColor)
        {
            ClearSelection();
            await TrySelectPieceAsync(pos);
            return;
        }

        _audioService.PlayInvalidClick();
        ClearSelection();
        FeedbackMessage = "РќРµРґРѕРїСѓСЃС‚РёРјС‹Р№ С…РѕРґ РґР»СЏ РІС‹Р±СЂР°РЅРЅРѕР№ С„РёРіСѓСЂС‹.";
    }

    private async Task TrySelectPieceAsync(Position pos)
    {
        Piece? piece = _session.Board[pos];
        if (piece is null)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = "РџСѓСЃС‚Р°СЏ РєР»РµС‚РєР°. Р’С‹Р±РµСЂРёС‚Рµ С„РёРіСѓСЂСѓ.";
            return;
        }

        if (piece.Color != _session.Board.ActiveColor)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = $"РЎРµР№С‡Р°СЃ {_activeColorText.Value.ToLowerInvariant()}. Р’С‹Р±РµСЂРёС‚Рµ СЃРІРѕСЋ С„РёРіСѓСЂСѓ.";
            return;
        }

        IReadOnlyList<Position> legalMoves;
        IsBusy = true;
        try
        {
            legalMoves = await _session.GetLegalMovesAsync(pos);
        }
        finally
        {
            IsBusy = false;
        }

        if (legalMoves.Count == 0)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = "РЈ РІС‹Р±СЂР°РЅРЅРѕР№ С„РёРіСѓСЂС‹ РЅРµС‚ РґРѕРїСѓСЃС‚РёРјС‹С… С…РѕРґРѕРІ.";
            return;
        }

        SelectedCell = _cellMap[pos];
        SelectedCell.IsSelected = true;
        _currentLegalMoves = legalMoves;

        foreach (Position target in legalMoves)
        {
            CellViewModel targetCell = _cellMap[target];
            bool isCapture = _session.Board.WillBeCapture(new Move(pos, target));
            targetCell.IsCaptureTarget = isCapture;
            targetCell.IsLegalMoveTarget = !isCapture;
        }

        FeedbackMessage = $"Р’С‹Р±СЂР°РЅР° С„РёРіСѓСЂР° РЅР° {pos.ToAlgebraic()} (С…РѕРґРѕРІ: {legalMoves.Count}).";
    }

    private void ClearSelection()
    {
        SelectedCell = null;
        _currentLegalMoves = Array.Empty<Position>();

        foreach (CellViewModel cell in _cellMap.Values)
        {
            cell.ClearHighlights();
        }
    }

    private void OnMoveApplied(Move move)
    {
        ClearSelection();
        SyncBoardFromSession();

        PieceColor moverColor = ActiveColor.Opponent();
        int fullMoveNumber = (_session.MoveHistory.Count + 1) / 2;
        string colorLabel = moverColor == PieceColor.White ? "Р‘РµР»С‹Рµ" : "Р§С‘СЂРЅС‹Рµ";
        string separator = _session.LastMoveWasCapture ? "Г—" : "в†’";
        string suffix = Status switch
        {
            GameStatus.Checkmate => "#",
            GameStatus.Check => "+",
            _ => string.Empty
        };

        MoveHistory.Add($"{fullMoveNumber}. {colorLabel}: {move.FromNotation} {separator} {move.ToNotation}{suffix}");

        if (IsTerminalStatus(Status))
        {
            _audioService.PlayGameOver();
            FeedbackMessage = GameResultTitle;
        }
        else if (Status == GameStatus.Check)
        {
            _audioService.PlayCheck();
            FeedbackMessage = $"РЁР°С…! {ActiveColorText}.";
        }
        else if (_session.LastMoveWasCapture)
        {
            _audioService.PlayCapture();
            FeedbackMessage = ActiveColorText;
        }
        else
        {
            _audioService.PlayMove();
            FeedbackMessage = ActiveColorText;
        }
    }

    private void OnConnectionClosed(string reason)
    {
        _connectionClosedReason = reason;
        IsConnectionLost = true;
        ClearSelection();
        _audioService.PlayGameOver();
        FeedbackMessage = string.IsNullOrWhiteSpace(reason)
            ? "РЎРѕРµРґРёРЅРµРЅРёРµ СЃ СЃРѕРїРµСЂРЅРёРєРѕРј РїСЂРµСЂРІР°РЅРѕ."
            : reason;
    }

    private void SyncBoardFromSession()
    {
        ActiveColor = _session.Board.ActiveColor;
        Status = _session.Status;
        IsMyTurn = _session.IsMyTurn;

        Move? lastMove = _session.LastMove;
        Position? checkedKingPos = Status is GameStatus.Check or GameStatus.Checkmate
            ? _session.Board.FindKing(ActiveColor)
            : null;

        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var pos = new Position(row, col);
                CellViewModel cell = _cellMap[pos];
                cell.UpdatePiece(_session.Board[pos]);
                cell.IsLastMove = lastMove.HasValue && (lastMove.Value.From == pos || lastMove.Value.To == pos);
                cell.IsInCheck = checkedKingPos.HasValue && checkedKingPos.Value == pos;
            }
        }
    }

    private static bool IsTerminalStatus(GameStatus status) =>
        status is GameStatus.Checkmate or GameStatus.Stalemate or GameStatus.Draw;

    private static string GetPlayerRoleText(PieceColor? localPlayerColor) => localPlayerColor switch
    {
        PieceColor.White => "Р’С‹ РёРіСЂР°РµС‚Рµ Р±РµР»С‹РјРё",
        PieceColor.Black => "Р’С‹ РёРіСЂР°РµС‚Рµ С‡С‘СЂРЅС‹РјРё",
        _ => "Р›РѕРєР°Р»СЊРЅР°СЏ РёРіСЂР° (1 РЅР° 1)"
    };

    private static string BuildResultTitle(
        GameStatus status,
        PieceColor activeColor,
        bool isConnectionLost,
        PieceColor? localPlayerColor)
    {
        if (isConnectionLost)
            return "РЎРѕРµРґРёРЅРµРЅРёРµ РїРѕС‚РµСЂСЏРЅРѕ";

        if (status == GameStatus.Checkmate)
        {
            PieceColor winner = activeColor.Opponent();
            if (localPlayerColor.HasValue)
            {
                return winner == localPlayerColor.Value ? "Р’С‹ РїРѕР±РµРґРёР»Рё!" : "Р’С‹ РїСЂРѕРёРіСЂР°Р»Рё";
            }

            return winner == PieceColor.White ? "РџРѕР±РµРґР° Р±РµР»С‹С…!" : "РџРѕР±РµРґР° С‡С‘СЂРЅС‹С…!";
        }

        return status switch
        {
            GameStatus.Stalemate => "РќРёС‡СЊСЏ (РїР°С‚)",
            GameStatus.Draw => "РќРёС‡СЊСЏ",
            _ => string.Empty
        };
    }

    private static string BuildResultDescription(
        GameStatus status,
        PieceColor activeColor,
        bool isConnectionLost,
        string? connectionClosedReason)
    {
        if (isConnectionLost)
        {
            return string.IsNullOrWhiteSpace(connectionClosedReason)
                ? "РЎРµС‚РµРІР°СЏ СЃРµСЃСЃРёСЏ Р±С‹Р»Р° Р·Р°РєСЂС‹С‚Р°."
                : connectionClosedReason;
        }

        return status switch
        {
            GameStatus.Checkmate => activeColor == PieceColor.White
                ? "Р§С‘СЂРЅС‹Рµ РїРѕСЃС‚Р°РІРёР»Рё РјР°С‚ Р±РµР»РѕРјСѓ РєРѕСЂРѕР»СЋ."
                : "Р‘РµР»С‹Рµ РїРѕСЃС‚Р°РІРёР»Рё РјР°С‚ С‡С‘СЂРЅРѕРјСѓ РєРѕСЂРѕР»СЋ.",
            GameStatus.Stalemate => "РЈ Р°РєС‚РёРІРЅРѕРіРѕ РёРіСЂРѕРєР° РЅРµ РѕСЃС‚Р°Р»РѕСЃСЊ РґРѕРїСѓСЃС‚РёРјС‹С… С…РѕРґРѕРІ, РЅРѕ РєРѕСЂРѕР»СЊ РЅРµ РїРѕРґ С€Р°С…РѕРј.",
            GameStatus.Draw => "РџР°СЂС‚РёСЏ Р·Р°РІРµСЂС€РµРЅР° РІРЅРёС‡СЊСЋ (РїСЂР°РІРёР»Рѕ 50 С…РѕРґРѕРІ РёР»Рё РЅРµРґРѕСЃС‚Р°С‚РѕС‡РЅРѕ С„РёРіСѓСЂ РґР»СЏ РјР°С‚Р°).",
            _ => string.Empty
        };
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _session.Dispose();
        }
    }

}

