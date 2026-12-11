using System;
using System.Windows;
using System.Windows.Controls;

namespace ChessGame.App.Views
{
    public partial class LobbyView : UserControl
    {
        private const double BaseWidth = 1920.0;
        private const double BaseHeight = 1080.0;

        // Ѕазовый масштаб на 1920x1080
        private const double BaseScaleAtFullHd = 3.0;

        // ћеньшее по модулю отрицательное число Ч блок кнопок ниже (не перекрывает ЂЎахматыї и значок)
        private const double BaseOffsetYAtFullHd = -35.0;

        public LobbyView()
        {
            InitializeComponent();
            SizeChanged += OnLobbyViewSizeChanged;
        }

        private void OnLobbyViewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (ActualWidth <= 0 || ActualHeight <= 0)
            {
                return;
            }

            double resolutionFactor = Math.Min(ActualWidth / BaseWidth, ActualHeight / BaseHeight);
            double finalScale = BaseScaleAtFullHd * resolutionFactor;

            MenuScaleTransform.ScaleX = finalScale;
            MenuScaleTransform.ScaleY = finalScale;
            MenuTranslateTransform.Y = BaseOffsetYAtFullHd * resolutionFactor;
        }
    }
}