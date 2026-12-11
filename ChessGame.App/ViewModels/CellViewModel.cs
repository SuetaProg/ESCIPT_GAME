using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Pieces;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class CellViewModel : ViewModelBase
{
    private static readonly ConcurrentDictionary<(ChessGame.Core.Models.PieceColor, ChessGame.Core.Models.PieceType), BitmapImage?> ImageCache = new();

    private ChessGame.Core.Models.PieceType? _pieceType;
    private ChessGame.Core.Models.PieceColor? _pieceColor;
    private bool _isSelected;
    private bool _isLegalMoveTarget;
    private bool _isCaptureTarget;
    private bool _isLastMove;
    private bool _isInCheck;
    private bool _isPieceHiddenForAnimation;
    private BitmapImage? _pieceImage;

    public CellViewModel(Position position)
    {
        Position = position;
    }

    public Position Position { get; }
    public string Notation => Position.ToAlgebraic();
    public bool IsLightSquare => (Position.Row + Position.Col) % 2 == 0;

    public ChessGame.Core.Models.PieceType? PieceType
    {
        get => _pieceType;
        set
        {
            if (_pieceType == value)
                return;

            _pieceType = value;
            this.RaisePropertyChanged(nameof(PieceType));
            this.RaisePropertyChanged(nameof(HasPiece));
            PieceImage = GetPieceImage(_pieceType, _pieceColor);
        }
    }

    public ChessGame.Core.Models.PieceColor? PieceColor
    {
        get => _pieceColor;
        set
        {
            if (_pieceColor == value)
                return;

            _pieceColor = value;
            this.RaisePropertyChanged(nameof(PieceColor));
            PieceImage = GetPieceImage(_pieceType, _pieceColor);
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    public bool IsLegalMoveTarget
    {
        get => _isLegalMoveTarget;
        set => this.RaiseAndSetIfChanged(ref _isLegalMoveTarget, value);
    }

    public bool IsCaptureTarget
    {
        get => _isCaptureTarget;
        set => this.RaiseAndSetIfChanged(ref _isCaptureTarget, value);
    }

    public bool IsLastMove
    {
        get => _isLastMove;
        set => this.RaiseAndSetIfChanged(ref _isLastMove, value);
    }

    public bool IsInCheck
    {
        get => _isInCheck;
        set => this.RaiseAndSetIfChanged(ref _isInCheck, value);
    }

    public bool IsPieceHiddenForAnimation
    {
        get => _isPieceHiddenForAnimation;
        set => this.RaiseAndSetIfChanged(ref _isPieceHiddenForAnimation, value);
    }

    public bool HasPiece => _pieceType.HasValue;

    public BitmapImage? PieceImage
    {
        get => _pieceImage;
        private set => this.RaiseAndSetIfChanged(ref _pieceImage, value);
    }

    public void UpdatePiece(Piece? piece)
    {
        ChessGame.Core.Models.PieceType? nextType = piece?.Type;
        ChessGame.Core.Models.PieceColor? nextColor = piece?.Color;

        bool typeChanged = _pieceType != nextType;
        bool colorChanged = _pieceColor != nextColor;

        if (!typeChanged && !colorChanged)
            return;

        _pieceType = nextType;
        _pieceColor = nextColor;

        if (typeChanged)
        {
            this.RaisePropertyChanged(nameof(PieceType));
            this.RaisePropertyChanged(nameof(HasPiece));
        }

        if (colorChanged)
        {
            this.RaisePropertyChanged(nameof(PieceColor));
        }

        PieceImage = GetPieceImage(_pieceType, _pieceColor);
    }

    public void ClearHighlights()
    {
        IsSelected = false;
        IsLegalMoveTarget = false;
        IsCaptureTarget = false;
    }

    private static BitmapImage? GetPieceImage(
        ChessGame.Core.Models.PieceType? type,
        ChessGame.Core.Models.PieceColor? color)
    {
        if (!type.HasValue || !color.HasValue)
            return null;

        return ImageCache.GetOrAdd((color.Value, type.Value), static key => LoadPieceImage(key.Item1, key.Item2));
    }

    private static BitmapImage? LoadPieceImage(
        ChessGame.Core.Models.PieceColor color,
        ChessGame.Core.Models.PieceType type)
    {
        string colorPrefix = color == ChessGame.Core.Models.PieceColor.White ? "w" : "b";
        string pieceName = type switch
        {
            ChessGame.Core.Models.PieceType.King => "king",
            ChessGame.Core.Models.PieceType.Queen => "queen",
            ChessGame.Core.Models.PieceType.Rook => "rook",
            ChessGame.Core.Models.PieceType.Bishop => "bishop",
            ChessGame.Core.Models.PieceType.Knight => "knight",
            ChessGame.Core.Models.PieceType.Pawn => "pawn",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(pieceName))
            return null;

        string uriString = $"pack://application:,,,/ChessGame.App;component/Assets/Pieces/{colorPrefix}_{pieceName}.png";

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(uriString, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}