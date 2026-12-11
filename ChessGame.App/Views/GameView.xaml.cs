using ChessGame.App.ViewModels;
using ChessGame.Core.Models;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ChessGame.App.Views;

public partial class GameView : UserControl
{
    private const double CellSize = 60.0;
    private const double PieceSize = 48.0;
    private const double PieceOffset = (CellSize - PieceSize) / 2.0;
    private static readonly TimeSpan MoveDuration = TimeSpan.FromMilliseconds(160);

    private GameViewModel? _subscribedViewModel;

    public GameView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.MoveAnimationRequested -= OnMoveAnimationRequested;
            _subscribedViewModel = null;
        }

        if (DataContext is GameViewModel vm)
        {
            _subscribedViewModel = vm;
            _subscribedViewModel.MoveAnimationRequested += OnMoveAnimationRequested;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.MoveAnimationRequested -= OnMoveAnimationRequested;
            _subscribedViewModel = null;
        }
    }

    private void OnMoveAnimationRequested(PieceMoveAnimationRequest request)
    {
        if (DataContext is not GameViewModel vm || request.PieceImage is null)
            return;

        bool isFlipped = vm.IsFlipped;
        Point start = GetPieceTopLeft(request.Move.From, isFlipped);
        Point end = GetPieceTopLeft(request.Move.To, isFlipped);

        Canvas.SetLeft(AnimatedPieceImage, start.X);
        Canvas.SetTop(AnimatedPieceImage, start.Y);
        AnimatedPieceImage.Source = request.PieceImage;
        AnimatedPieceImage.Visibility = Visibility.Visible;

        PieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
        PieceTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);
        PieceTranslateTransform.X = 0;
        PieceTranslateTransform.Y = 0;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var animX = new DoubleAnimation(0, end.X - start.X, MoveDuration) { EasingFunction = easing };
        var animY = new DoubleAnimation(0, end.Y - start.Y, MoveDuration) { EasingFunction = easing };

        animY.Completed += (_, _) =>
        {
            AnimatedPieceImage.Visibility = Visibility.Collapsed;
            PieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
            PieceTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);
            PieceTranslateTransform.X = 0;
            PieceTranslateTransform.Y = 0;
            vm.CompleteMoveAnimation(request.Move.To);
        };

        PieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, animX);
        PieceTranslateTransform.BeginAnimation(TranslateTransform.YProperty, animY);
    }

    private static Point GetPieceTopLeft(Position pos, bool isFlipped)
    {
        int visualRow = isFlipped ? 7 - pos.Row : pos.Row;
        int visualCol = isFlipped ? 7 - pos.Col : pos.Col;

        return new Point(
            visualCol * CellSize + PieceOffset,
            visualRow * CellSize + PieceOffset);
    }
}