using System.Windows;
using ChessGame.App.Services;
using ChessGame.App.ViewModels;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;    // для IGameSession
using ChessGame.Core.Services.Network;      // для NetworkSession

namespace ChessGame.App;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        IAudioService audioService = new WpfAudioService();
        
        //_mainViewModel = new MainViewModel(audioService);
        _mainViewModel = new MainViewModel(
            audioService,
            hostSessionFactory: (port, ct) => Task.FromResult<IGameSession>(new NetworkSession(isHost: true, port: port)),
            joinSessionFactory: (ip, port, ct) => Task.FromResult<IGameSession>(new NetworkSession(isHost: false, hostIp: ip, port: port)));
        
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

