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
    private static readonly TimeSpan InvalidShakeDuration = TimeSpan.FromMilliseconds(280);
    private static readonly TimeSpan InvalidFlashDuration = TimeSpan.FromMilliseconds(320);

    private GameViewModel? _subscribedViewModel;
    private Position? _activeMoveTarget;
    private int _moveAnimVersion;
    private Position? _activeInvalidShakeTarget;
    private int _invalidAnimVersion;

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
            _subscribedViewModel.InvalidMoveAnimationRequested -= OnInvalidMoveAnimationRequested;
            _subscribedViewModel = null;
        }

        if (DataContext is GameViewModel vm)
        {
            _subscribedViewModel = vm;
            _subscribedViewModel.MoveAnimationRequested += OnMoveAnimationRequested;
            _subscribedViewModel.InvalidMoveAnimationRequested += OnInvalidMoveAnimationRequested;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.MoveAnimationRequested -= OnMoveAnimationRequested;
            _subscribedViewModel.InvalidMoveAnimationRequested -= OnInvalidMoveAnimationRequested;
            _subscribedViewModel = null;
        }
    }

    private void OnMoveAnimationRequested(PieceMoveAnimationRequest request)
    {
        if (DataContext is not GameViewModel vm || request.PieceImage is null)
            return;

        if (_activeMoveTarget.HasValue)
        {
            vm.CompleteMoveAnimation(_activeMoveTarget.Value);
        }

        int version = ++_moveAnimVersion;
        _activeMoveTarget = request.Move.To;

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
            if (version != _moveAnimVersion)
                return;

            AnimatedPieceImage.Visibility = Visibility.Collapsed;
            PieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
            PieceTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);
            PieceTranslateTransform.X = 0;
            PieceTranslateTransform.Y = 0;
            _activeMoveTarget = null;
            vm.CompleteMoveAnimation(request.Move.To);
        };

        PieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, animX);
        PieceTranslateTransform.BeginAnimation(TranslateTransform.YProperty, animY);
    }

    private void OnInvalidMoveAnimationRequested(InvalidMoveAnimationRequest request)
    {
        if (DataContext is not GameViewModel vm)
            return;

        if (_activeInvalidShakeTarget.HasValue)
        {
            vm.CompleteMoveAnimation(_activeInvalidShakeTarget.Value);
            _activeInvalidShakeTarget = null;
        }

        int version = ++_invalidAnimVersion;
        bool isFlipped = vm.IsFlipped;

        // 1. Красная вспышка + лёгкое встряхивание на нажатой клетке
        Point clickedTopLeft = GetCellTopLeft(request.ClickedPosition, isFlipped);
        Canvas.SetLeft(InvalidCellFlash, clickedTopLeft.X);
        Canvas.SetTop(InvalidCellFlash, clickedTopLeft.Y);
        InvalidCellFlash.Visibility = Visibility.Visible;
        InvalidCellFlash.BeginAnimation(OpacityProperty, null);
        InvalidCellTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
        InvalidCellTranslateTransform.X = 0;

        var cellFlashAnim = new DoubleAnimation(0.95, 0.0, InvalidFlashDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        cellFlashAnim.Completed += (_, _) =>
        {
            if (version != _invalidAnimVersion)
                return;

            InvalidCellFlash.Visibility = Visibility.Collapsed;
            InvalidCellTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
            InvalidCellTranslateTransform.X = 0;
        };

        var cellShakeAnim = CreateHorizontalShakeAnimation(5.0, InvalidShakeDuration);
        InvalidCellFlash.BeginAnimation(OpacityProperty, cellFlashAnim);
        InvalidCellTranslateTransform.BeginAnimation(TranslateTransform.XProperty, cellShakeAnim);

        // 2. Встряхивание фигуры (как на chess.com)
        if (request.ShakePiecePosition.HasValue && request.ShakePieceImage is not null)
        {
            Position shakePos = request.ShakePiecePosition.Value;
            _activeInvalidShakeTarget = shakePos;

            Point pieceTopLeft = GetPieceTopLeft(shakePos, isFlipped);
            Canvas.SetLeft(AnimatedInvalidPieceImage, pieceTopLeft.X);
            Canvas.SetTop(AnimatedInvalidPieceImage, pieceTopLeft.Y);
            AnimatedInvalidPieceImage.Source = request.ShakePieceImage;
            AnimatedInvalidPieceImage.Visibility = Visibility.Visible;

            InvalidPieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
            InvalidPieceTranslateTransform.X = 0;

            var pieceShakeAnim = CreateHorizontalShakeAnimation(7.0, InvalidShakeDuration);
            pieceShakeAnim.Completed += (_, _) =>
            {
                if (version != _invalidAnimVersion)
                    return;

                AnimatedInvalidPieceImage.Visibility = Visibility.Collapsed;
                InvalidPieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, null);
                InvalidPieceTranslateTransform.X = 0;
                _activeInvalidShakeTarget = null;
                vm.CompleteMoveAnimation(shakePos);
            };

            InvalidPieceTranslateTransform.BeginAnimation(TranslateTransform.XProperty, pieceShakeAnim);
        }

        // 3. Если король под шахом — двойная красная пульсация на клетке короля
        if (request.CheckedKingPosition.HasValue)
        {
            Point kingTopLeft = GetCellTopLeft(request.CheckedKingPosition.Value, isFlipped);
            Canvas.SetLeft(InvalidKingFlash, kingTopLeft.X);
            Canvas.SetTop(InvalidKingFlash, kingTopLeft.Y);
            InvalidKingFlash.Visibility = Visibility.Visible;
            InvalidKingFlash.BeginAnimation(OpacityProperty, null);

            var kingPulse = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(420)
            };
            kingPulse.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromPercent(0.0)));
            kingPulse.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromPercent(0.2)));
            kingPulse.KeyFrames.Add(new LinearDoubleKeyFrame(0.2, KeyTime.FromPercent(0.45)));
            kingPulse.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromPercent(0.7)));
            kingPulse.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromPercent(1.0)));

            kingPulse.Completed += (_, _) =>
            {
                if (version != _invalidAnimVersion)
                    return;

                InvalidKingFlash.Visibility = Visibility.Collapsed;
            };

            InvalidKingFlash.BeginAnimation(OpacityProperty, kingPulse);
        }
    }

    private static DoubleAnimationUsingKeyFrames CreateHorizontalShakeAnimation(double amplitude, TimeSpan duration)
    {
        var anim = new DoubleAnimationUsingKeyFrames { Duration = duration };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-amplitude, KeyTime.FromPercent(0.16)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(amplitude, KeyTime.FromPercent(0.32)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-amplitude * 0.7, KeyTime.FromPercent(0.50)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(amplitude * 0.7, KeyTime.FromPercent(0.68)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-amplitude * 0.35, KeyTime.FromPercent(0.84)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
        return anim;
    }

    private static Point GetCellTopLeft(Position pos, bool isFlipped)
    {
        int visualRow = isFlipped ? 7 - pos.Row : pos.Row;
        int visualCol = isFlipped ? 7 - pos.Col : pos.Col;

        return new Point(visualCol * CellSize, visualRow * CellSize);
    }

    private static Point GetPieceTopLeft(Position pos, bool isFlipped)
    {
        Point cellTopLeft = GetCellTopLeft(pos, isFlipped);
        return new Point(cellTopLeft.X + PieceOffset, cellTopLeft.Y + PieceOffset);
    }
}