using ChessGame.Core.Models;
using ChessGame.Core.Models.Pieces;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;
using ReactiveUI;
using System.Collections.ObjectModel;
using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Media.Imaging;

namespace ChessGame.App.ViewModels;

public sealed record PieceMoveAnimationRequest(
    Move Move,
    BitmapImage? PieceImage,
    bool WasCapture);

public sealed class GameViewModel : ViewModelBase
{
    private const string DefaultAvatarPackUri = "pack://application:,,,/ChessGame.App;component/Assets/default-avatar.png";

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

    public event Action<PieceMoveAnimationRequest>? MoveAnimationRequested;

    public GameViewModel(
        IGameSession session,
        IAudioService audioService,
        Action? navigateToLobby = null,
        IScheduler? mainScheduler = null,
        string? opponentNickname = null,
        string? opponentBio = null,
        string? opponentAvatarBase64 = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _navigateToLobby = navigateToLobby;
        _mainScheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        IsNetworkGame = _session.LocalPlayerColor.HasValue;
        OpponentNickname = IsNetworkGame
            ? (string.IsNullOrWhiteSpace(opponentNickname) ? "Соперник" : opponentNickname.Trim())
            : string.Empty;
        OpponentBio = IsNetworkGame ? (opponentBio ?? string.Empty).Trim() : string.Empty;
        OpponentAvatar = IsNetworkGame ? ResolveOpponentAvatar(opponentAvatarBase64) : null;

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
            .Select(c => c == PieceColor.White ? "Ход белых" : "Ход чёрных")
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

                return t.Item2 ? $"Ваш ход ({(t.Item3 ?? "Белые").ToLowerInvariant()})" : "Ожидание хода соперника...";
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
                    return "Связь с соперником прервана";

                return t.Item1 switch
                {
                    GameStatus.Check => $"Шах! {t.Item4}",
                    GameStatus.Checkmate => t.Item5,
                    GameStatus.Stalemate => "Ничья — пат",
                    GameStatus.Draw => "Ничья",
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
                FeedbackMessage = $"Ошибка: {ex.Message}";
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

    public bool IsNetworkGame { get; }
    public string OpponentNickname { get; }
    public string OpponentBio { get; }
    public BitmapImage? OpponentAvatar { get; }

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

    public void CompleteMoveAnimation(Position targetPos)
    {
        if (_cellMap.TryGetValue(targetPos, out CellViewModel? cell))
        {
            cell.IsPieceHiddenForAnimation = false;
        }
    }

    private static BitmapImage? ResolveOpponentAvatar(string? base64)
    {
        if (!string.IsNullOrWhiteSpace(base64))
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                var image = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = ms;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                // Переходим к изображению по умолчанию
            }
        }

        return TryLoadDefaultAvatar();
    }

    private static BitmapImage? TryLoadDefaultAvatar()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(DefaultAvatarPackUri, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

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
            FeedbackMessage = "Новая партия началась. Ход белых.";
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
                ? "Соединение с соперником закрыто."
                : "Партия уже завершена. Начните новую игру или вернитесь в меню.";
            return;
        }

        if (!IsMyTurn)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = "Сейчас ход соперника. Подождите.";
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
                FeedbackMessage = "Ход отклонён правилами игры.";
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
        FeedbackMessage = "Недопустимый ход для выбранной фигуры.";
    }

    private async Task TrySelectPieceAsync(Position pos)
    {
        Piece? piece = _session.Board[pos];
        if (piece is null)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = "Пустая клетка. Выберите фигуру.";
            return;
        }

        if (piece.Color != _session.Board.ActiveColor)
        {
            _audioService.PlayInvalidClick();
            FeedbackMessage = $"Сейчас {_activeColorText.Value.ToLowerInvariant()}. Выберите свою фигуру.";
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
            FeedbackMessage = "У выбранной фигуры нет допустимых ходов.";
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

        FeedbackMessage = $"Выбрана фигура на {pos.ToAlgebraic()} (ходов: {legalMoves.Count}).";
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
        BitmapImage? movingImage = _cellMap.TryGetValue(move.From, out CellViewModel? fromCell)
            ? fromCell.PieceImage
            : null;
        bool wasCapture = _session.LastMoveWasCapture;

        ClearSelection();
        SyncBoardFromSession();

        if (movingImage is not null && _cellMap.TryGetValue(move.To, out CellViewModel? toCell))
        {
            toCell.IsPieceHiddenForAnimation = true;
            MoveAnimationRequested?.Invoke(new PieceMoveAnimationRequest(move, movingImage, wasCapture));
        }

        PieceColor moverColor = ActiveColor.Opponent();
        int fullMoveNumber = (_session.MoveHistory.Count + 1) / 2;
        string colorLabel = moverColor == PieceColor.White ? "Белые" : "Чёрные";
        string separator = wasCapture ? "×" : "→";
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
            FeedbackMessage = $"Шах! {ActiveColorText}.";
        }
        else if (wasCapture)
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
            ? "Соединение с соперником прервано."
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
        PieceColor.White => "Вы играете белыми",
        PieceColor.Black => "Вы играете чёрными",
        _ => "Локальная игра (1 на 1)"
    };

    private static string BuildResultTitle(
        GameStatus status,
        PieceColor activeColor,
        bool isConnectionLost,
        PieceColor? localPlayerColor)
    {
        if (isConnectionLost)
            return "Соединение потеряно";

        if (status == GameStatus.Checkmate)
        {
            PieceColor winner = activeColor.Opponent();
            if (localPlayerColor.HasValue)
            {
                return winner == localPlayerColor.Value ? "Вы победили!" : "Вы проиграли";
            }

            return winner == PieceColor.White ? "Победа белых!" : "Победа чёрных!";
        }

        return status switch
        {
            GameStatus.Stalemate => "Ничья (пат)",
            GameStatus.Draw => "Ничья",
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
                ? "Сетевая сессия была закрыта."
                : connectionClosedReason;
        }

        return status switch
        {
            GameStatus.Checkmate => activeColor == PieceColor.White
                ? "Чёрные поставили мат белому королю."
                : "Белые поставили мат чёрному королю.",
            GameStatus.Stalemate => "У активного игрока не осталось допустимых ходов, но король не под шахом.",
            GameStatus.Draw => "Партия завершена вничью (правило 50 ходов или недостаточно фигур для мата).",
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