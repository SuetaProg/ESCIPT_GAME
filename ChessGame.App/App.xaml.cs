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

        var settingsService = new SettingsService();
        UserSettings initialSettings = settingsService.Load();

        var mainWindow = new MainWindow
        {
            Width = initialSettings.WindowWidth,
            Height = initialSettings.WindowHeight
        };

        IAudioService audioService = new WpfAudioService();
        _mainViewModel = new MainViewModel(
            audioService,
            settingsService: settingsService,
            applyWindowSize: (width, height) =>
            {
                if (mainWindow.WindowState == WindowState.Maximized)
                    mainWindow.WindowState = WindowState.Normal;

                mainWindow.Width = width;
                mainWindow.Height = height;
            });

        mainWindow.DataContext = _mainViewModel;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        base.OnExit(e);
    }
}