using System.Windows;
using ChessGame.App.Services;
using ChessGame.App.ViewModels;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;
using ChessGame.Core.Services.Network;

namespace ChessGame.App;

public partial class App : Application
{
    private const int DefaultFullHdWidth = 1920;
    private const int DefaultFullHdHeight = 1080;
    private NAudioService? _audioService;

    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settingsService = new SettingsService();
        UserSettings initialSettings = settingsService.Load();

        Rect workArea = SystemParameters.WorkArea;
        int maxWidth = Math.Max(800, (int)Math.Floor(workArea.Width));
        int maxHeight = Math.Max(600, (int)Math.Floor(workArea.Height));

        int startupWidth = initialSettings.WindowWidth > 0 ? initialSettings.WindowWidth : DefaultFullHdWidth;
        int startupHeight = initialSettings.WindowHeight > 0 ? initialSettings.WindowHeight : DefaultFullHdHeight;

        startupWidth = Math.Min(startupWidth, maxWidth);
        startupHeight = Math.Min(startupHeight, maxHeight);

        var mainWindow = new MainWindow
        {
            Width = startupWidth,
            Height = startupHeight,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        Func<int, CancellationToken, Task<IGameSession>>? hostSessionFactory =
            (port, ct) =>
            {
                var session = new NetworkSession(isHost: true, port: port);
                var tc = new TimeControl(settingsService.Load().TimeControlMinutes);
                session.SetTimeControl(tc);
                return Task.FromResult<IGameSession>(session);
            };

        Func<string, int, CancellationToken, Task<IGameSession>>? joinSessionFactory =
            (ip, port, ct) =>
            {
                var session = new NetworkSession(isHost: false, hostIp: ip, port: port);
                var tc = new TimeControl(settingsService.Load().TimeControlMinutes);
                session.SetTimeControl(tc);
                return Task.FromResult<IGameSession>(session);
            };

        _audioService = new NAudioService();
        _audioService.SetEffectsVolume(initialSettings.EffectsVolume);
        _audioService.SetMusicVolume(initialSettings.MusicVolume);
        _audioService.SetEffectsEnabled(initialSettings.EffectsEnabled);
        _audioService.SetMusicEnabled(initialSettings.MusicEnabled);
        IAudioService audioService = _audioService;

        _mainViewModel = new MainViewModel(
            audioService,
            hostSessionFactory: hostSessionFactory,
            joinSessionFactory: joinSessionFactory,
            settingsService: settingsService,
            applyWindowSize: (width, height) =>
            {
                if (mainWindow.WindowState == WindowState.Maximized)
                    mainWindow.WindowState = WindowState.Normal;

                Rect area = SystemParameters.WorkArea;
                mainWindow.Width = Math.Min(width, Math.Max(800, area.Width));
                mainWindow.Height = Math.Min(height, Math.Max(600, area.Height));
                CenterWindowOnWorkArea(mainWindow);
            },
            fileDialogService: new WpfFileDialogService());

        mainWindow.DataContext = _mainViewModel;
        mainWindow.Show();
    }

    private static void CenterWindowOnWorkArea(Window window)
    {
        Rect workArea = SystemParameters.WorkArea;
        double actualWidth = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        double actualHeight = window.ActualHeight > 0 ? window.ActualHeight : window.Height;

        window.Left = workArea.Left + Math.Max(0, (workArea.Width - actualWidth) / 2.0);
        window.Top = workArea.Top + Math.Max(0, (workArea.Height - actualHeight) / 2.0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        _audioService?.Dispose();
        base.OnExit(e);
    }
}