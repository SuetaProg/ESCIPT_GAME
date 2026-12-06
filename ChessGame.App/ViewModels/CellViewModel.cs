using System.Reactive.Disposables;
using System.Reactive.Linq;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Pieces;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class CellViewModel : ViewModelBase
{
    private PieceType? _pieceType;
    private PieceColor? _pieceColor;
    private bool _isSelected;
    private bool _isLegalMoveTarget;
    private bool _isCaptureTarget;
    private bool _isLastMove;
    private bool _isInCheck;

    private readonly ObservableAsPropertyHelper<bool> _hasPiece;
    private readonly ObservableAsPropertyHelper<string> _pieceSymbol;

    public CellViewModel(Position position)
    {
        Position = position;

        _hasPiece = this.WhenAnyValue(x => x.PieceType)
            .Select(t => t.HasValue)
            .ToProperty(this, x => x.HasPiece)
            .DisposeWith(Disposables);

        _pieceSymbol = this.WhenAnyValue(x => x.PieceType, x => x.PieceColor)
            .Select(t => GetPieceSymbol(t.Item1, t.Item2))
            .ToProperty(this, x => x.PieceSymbol)
            .DisposeWith(Disposables);
    }

    public Position Position { get; }
    public string Notation => Position.ToAlgebraic();
    public bool IsLightSquare => (Position.Row + Position.Col) % 2 == 0;

    public PieceType? PieceType
    {
        get => _pieceType;
        set => this.RaiseAndSetIfChanged(ref _pieceType, value);
    }

    public PieceColor? PieceColor
    {
        get => _pieceColor;
        set => this.RaiseAndSetIfChanged(ref _pieceColor, value);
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

    public bool HasPiece => _hasPiece.Value;
    public string PieceSymbol => _pieceSymbol.Value;

    public void UpdatePiece(Piece? piece)
    {
        PieceType = piece?.Type;
        PieceColor = piece?.Color;
    }

    public void ClearHighlights()
    {
        IsSelected = false;
        IsLegalMoveTarget = false;
        IsCaptureTarget = false;
    }

    private static string GetPieceSymbol(ChessGame.Core.Models.PieceType? type, ChessGame.Core.Models.PieceColor? color)
    {
        if (!type.HasValue || !color.HasValue) return string.Empty;
        return (color.Value, type.Value) switch
        {
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.King) => "♔",
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.Queen) => "♕",
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.Rook) => "♖",
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.Bishop) => "♗",
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.Knight) => "♘",
            (ChessGame.Core.Models.PieceColor.White, ChessGame.Core.Models.PieceType.Pawn) => "♙",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.King) => "♚",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.Queen) => "♛",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.Rook) => "♜",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.Bishop) => "♝",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.Knight) => "♞",
            (ChessGame.Core.Models.PieceColor.Black, ChessGame.Core.Models.PieceType.Pawn) => "♟",
            _ => string.Empty
        };
    }
}
