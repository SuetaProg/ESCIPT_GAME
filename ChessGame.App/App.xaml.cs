using System.Windows;
using ChessGame.App.Services;
using ChessGame.App.ViewModels;
using ChessGame.Core.Services.Audio;
<<<<<<< HEAD
using ChessGame.Core.Services.GameModes;
=======
using ChessGame.Core.Services.GameModes;    // для IGameSession
using ChessGame.Core.Services.Network;      // для NetworkSession
>>>>>>> origin/network

namespace ChessGame.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

<<<<<<< HEAD
        var settingsService = new SettingsService();
        UserSettings initialSettings = settingsService.Load();

=======
        IAudioService audioService = new WpfAudioService();
        
        //_mainViewModel = new MainViewModel(audioService);
        _mainViewModel = new MainViewModel(
            audioService,
            hostSessionFactory: (port, ct) => Task.FromResult<IGameSession>(new NetworkSession(isHost: true, port: port)),
            joinSessionFactory: (ip, port, ct) => Task.FromResult<IGameSession>(new NetworkSession(isHost: false, hostIp: ip, port: port)));
        
>>>>>>> origin/network
        var mainWindow = new MainWindow
        {
            Width = initialSettings.WindowWidth,
            Height = initialSettings.WindowHeight
        };

        Func<int, CancellationToken, Task<IGameSession>>? hostSessionFactory = null;
        Func<string, int, CancellationToken, Task<IGameSession>>? joinSessionFactory = null;

        IAudioService audioService = new WpfAudioService();
        _mainViewModel = new MainViewModel(
            audioService,
            hostSessionFactory: hostSessionFactory,
            joinSessionFactory: joinSessionFactory,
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