using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ChessGame.Core.Models;
using ChessGame.Core.Models.Board;
using ChessGame.Core.Models.Pieces;

namespace ChessGame.Core.Rules;

public enum GameStatus
{
    InProgress, //Все норм
    Check,   // Шах
    Checkmate, // Мат
    Stalemate, // Пат 
    Draw  // Ничья 
}

public class RuleEngine
{
    public bool IsSquareAttacked(ChessBoard board, Position square, PieceColor attackerColor)
    {
        List<(Position Pos, Piece Piece)> enemies = board.GetPieces(attackerColor);

        foreach (var item in enemies)
        {
            Piece piece = item.Piece;
            Position from = item.Pos;

            if (piece is Pawn)
            {
                int dir;
                if (piece.Color == board.UpwardColor)
                {
                    dir = -1;
                }
                else
                {
                    dir = 1;
                }

                int colDiff = from.Col - square.Col;
                if (colDiff < 0)
                {
                    colDiff = -colDiff;
                }

                if (from.Row + dir == square.Row && colDiff == 1)
                {
                    return true;
                }
            }
            else
            {
                foreach (Position move in piece.GetPseudoLegalMoves(board))
                {
                    if (move == square)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public bool IsKingInCheck(ChessBoard board, PieceColor kingColor)
    {
        Position? kingPos = board.FindKing(kingColor);
        if (kingPos == null)
        {
            return false;
        }

        PieceColor enemyColor;
        if (kingColor == PieceColor.White)
        {
            enemyColor = PieceColor.Black;
        }
        else
        {
            enemyColor = PieceColor.White;
        }

        return IsSquareAttacked(board, kingPos.Value, enemyColor);
    }

    public List<Position> GetLegalMoves(ChessBoard board, Position from)
    {
        var legalMoves = new List<Position>();
        Piece? piece = board[from];

        if (piece == null)
        {
            return legalMoves;
        }

        if (piece.Color != board.ActiveColor)
        {
            return legalMoves;
        }

        var candidates = new List<Position>();

        foreach (Position target in piece.GetPseudoLegalMoves(board))
        {
            candidates.Add(target);
        }

        if (piece is Pawn && board.EnPassantTarget != null)
        {
            int dir;
            if (piece.Color == board.UpwardColor)
            {
                dir = -1;
            }
            else
            {
                dir = 1;
            }

            Position ep = board.EnPassantTarget.Value;
            int colDiff = from.Col - ep.Col;
            if (colDiff < 0)
            {
                colDiff = -colDiff;
            }

            if (from.Row + dir == ep.Row && colDiff == 1)
            {
                candidates.Add(ep);
            }
        }

        if (piece is King)
        {
            AddCastlingMoves(board, piece, from, candidates);
        }

        foreach (Position to in candidates)
        {
            ChessBoard copy = board.Clone();
            copy.ApplyMove(new Move(from, to));

            if (!IsKingInCheck(copy, piece.Color))
            {
                legalMoves.Add(to);
            }
        }

        return legalMoves;
    }

    private void AddCastlingMoves(ChessBoard board, Piece king, Position from, List<Position> candidates)
    {
        if (IsKingInCheck(board, king.Color))
        {
            return;
        }

        PieceColor enemy;
        if (king.Color == PieceColor.White)
        {
            enemy = PieceColor.Black;
        }
        else
        {
            enemy = PieceColor.White;
        }

        bool isWhite;
        if (king.Color == PieceColor.White)
        {
            isWhite = true;
        }
        else
        {
            isWhite = false;
        }

        bool isFlipped;
        if (board.UpwardColor == PieceColor.Black)
        {
            isFlipped = true;
        }
        else
        {
            isFlipped = false;
        }

        bool canShort;
        bool canLong;
        if (isWhite)
        {
            canShort = board.WhiteCanCastleShort;
            canLong = board.WhiteCanCastleLong;
        }
        else
        {
            canShort = board.BlackCanCastleShort;
            canLong = board.BlackCanCastleLong;
        }

        int shortDir;
        int longDir;
        if (isFlipped)
        {
            shortDir = -1;
            longDir = 1;
        }
        else
        {
            shortDir = 1;
            longDir = -1;
        }

        if (canShort)
        {
            if (CanCastleDirection(board, from, shortDir, 2, enemy))
            {
                candidates.Add(new Position(from.Row, from.Col + shortDir * 2));
            }
        }

        if (canLong)
        {
            if (CanCastleDirection(board, from, longDir, 3, enemy))
            {
                candidates.Add(new Position(from.Row, from.Col + longDir * 2));
            }
        }
    }

    private bool CanCastleDirection(ChessBoard board, Position kingPos, int colDir, int emptySquaresCount, PieceColor enemy)
    {
        for (int i = 1; i <= emptySquaresCount; i++)
        {
            int col = kingPos.Col + colDir * i;
            if (!ChessBoard.IsInside(kingPos.Row, col))
            {
                return false;
            }

            if (board[kingPos.Row, col] != null)
            {
                return false;
            }
        }

        Position step1 = new Position(kingPos.Row, kingPos.Col + colDir);
        Position step2 = new Position(kingPos.Row, kingPos.Col + colDir * 2);

        if (IsSquareAttacked(board, step1, enemy))
        {
            return false;
        }

        if (IsSquareAttacked(board, step2, enemy))
        {
            return false;
        }

        return true;
    }

    public bool HasAnyLegalMoves(ChessBoard board, PieceColor color)
    {
        PieceColor savedColor = board.ActiveColor;
        board.ActiveColor = color;

        List<(Position Pos, Piece Piece)> pieces = board.GetPieces(color);
        foreach (var item in pieces)
        {
            if (GetLegalMoves(board, item.Pos).Count > 0)
            {
                board.ActiveColor = savedColor;
                return true;
            }
        }

        board.ActiveColor = savedColor;
        return false;
    }

    public GameStatus GetGameStatus(ChessBoard board)
    {
        if (board.HalfMoveClock >= 100)
        {
            return GameStatus.Draw;
        }

        List<(Position Pos, Piece Piece)> allPieces = board.GetPieces();
        if (allPieces.Count == 2)
        {
            return GameStatus.Draw;
        }

        PieceColor current = board.ActiveColor;
        bool inCheck = IsKingInCheck(board, current);
        bool hasMoves = HasAnyLegalMoves(board, current);

        if (!hasMoves)
        {
            if (inCheck)
            {
                return GameStatus.Checkmate;
            }
            else
            {
                return GameStatus.Stalemate;
            }
        }

        if (inCheck)
        {
            return GameStatus.Check;
        }
        else
        {
            return GameStatus.InProgress;
        }
    }
}