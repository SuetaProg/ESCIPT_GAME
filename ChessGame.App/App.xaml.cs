using System.Windows;
using ChessGame.App.Services;
using ChessGame.App.ViewModels;
using ChessGame.Core.Services.Audio;

namespace ChessGame.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        IAudioService audioService = new WpfAudioService();
        _mainViewModel = new MainViewModel(audioService);

        var mainWindow = new MainWindow
        {
            DataContext = _mainViewModel
        };
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        base.OnExit(e);
    }
}

