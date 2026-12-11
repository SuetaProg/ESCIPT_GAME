using System.Windows;

namespace ChessGame.App;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    public const int FullHdWidth = 1920;
    public const int FullHdHeight = 1080;

    public MainWindow()
    {
        InitializeComponent();
        Width = FullHdWidth;
        Height = FullHdHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }
}