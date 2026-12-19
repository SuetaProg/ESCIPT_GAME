using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChessGame.App.Services;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;
using ChessGame.Core.Services.Network;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private const int NetworkAvatarSizePx = 96;
    private const int NetworkAvatarJpegQuality = 75;
    private const int MaxAvatarBase64Chars = 28_000;

    private readonly IAudioService _audioService;
    private readonly SettingsService _settingsService;
    private readonly Func<int, CancellationToken, Task<IGameSession>>? _hostSessionFactory;
    private readonly Func<string, int, CancellationToken, Task<IGameSession>>? _joinSessionFactory;
    private readonly Action<int, int>? _applyWindowSize;
    private readonly IScheduler _mainScheduler;
    private readonly string _machinePlayerId = $"{Environment.MachineName}-{Environment.UserName}-{Guid.NewGuid().ToString("N")[..8]}";
    private ViewModelBase _currentViewModel;
    private CompositeDisposable? _lobbySubscriptions;

    private TimeControl _pendingTimeControl = TimeControl.None;

    private string? _pendingOpponentNickname;
    private string? _pendingOpponentBio;
    private string? _pendingOpponentAvatarBase64;

    private readonly ObservableAsPropertyHelper<string> _windowTitle;

    public MainViewModel(
        IAudioService audioService,
        Func<int, CancellationToken, Task<IGameSession>>? hostSessionFactory = null,
        Func<string, int, CancellationToken, Task<IGameSession>>? joinSessionFactory = null,
        SettingsService? settingsService = null,
        Action<int, int>? applyWindowSize = null,
        IScheduler? mainScheduler = null)
    {
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _hostSessionFactory = hostSessionFactory;
        _joinSessionFactory = joinSessionFactory;
        _settingsService = settingsService ?? new SettingsService();
        _applyWindowSize = applyWindowSize;
        _mainScheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        Lobby = new LobbyViewModel(StartLocalGameAsync, OpenNetworkLobby, OpenSettings, _mainScheduler,
            exitGame: () => System.Windows.Application.Current?.Shutdown(),
            audioService: _audioService).DisposeWith(Disposables); ;

        _currentViewModel = Lobby;

        _windowTitle = this.WhenAnyValue(x => x.CurrentViewModel)
            .Select(vm => vm switch
            {
                GameViewModel => "Шахматы — Партия",
                SettingsViewModel => "Шахматы — Настройки",
                NetworkLobbyViewModel => "Шахматы — Сетевая игра",
                _ => "Шахматы — Главное меню"
            })
            .ToProperty(this, x => x.WindowTitle, scheduler: _mainScheduler)
            .DisposeWith(Disposables);
    }

    public LobbyViewModel Lobby { get; }

    public ViewModelBase CurrentViewModel
    {
        get => _currentViewModel;
        private set => this.RaiseAndSetIfChanged(ref _currentViewModel, value);
    }

    public string WindowTitle => _windowTitle.Value;

    public Task StartLocalGameAsync()
    {
        ClearPendingOpponent();
        _pendingTimeControl = Lobby.SelectedTimeControl;
        var session = new LocalGameSession();
        return StartGameSessionAsync(session);
    }

    public async Task StartGameSessionAsync(IGameSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.SetTimeControl(_pendingTimeControl);
        await session.StartAsync(cancellationToken);

        string? nickname = _pendingOpponentNickname;
        string? bio = _pendingOpponentBio;
        string? avatarBase64 = _pendingOpponentAvatarBase64;
        ClearPendingOpponent();

        var gameVm = new GameViewModel(
            session,
            _audioService,
            NavigateToLobby,
            _mainScheduler,
            nickname,
            bio,
            avatarBase64,
            settingsService: _settingsService);
        SwitchTo(gameVm);
    }

    public void OpenNetworkLobby()
    {
        ClearPendingOpponent();
        ResetLobbySubscriptions();

        Func<int, CancellationToken, Task>? hostHandler = _hostSessionFactory is null
            ? null
            : async (port, ct) =>
            {
                IGameSession session = await _hostSessionFactory(port, ct);
                await StartGameSessionAsync(session, ct);
            };

        Func<string, int, CancellationToken, Task>? joinHandler = _joinSessionFactory is null
            ? null
            : async (ip, port, ct) =>
            {
                IGameSession session = await _joinSessionFactory(ip, port, ct);
                await StartGameSessionAsync(session, ct);
            };

        var networkVm = new NetworkLobbyViewModel(
            hostHandler,
            joinHandler,
            NavigateToLobby,
            _mainScheduler,
            BuildLocalLobbyProfile);

        var lobbySubs = new CompositeDisposable();

        networkVm.WhenAnyValue(x => x.SelectedPlayer)
            .Subscribe(player =>
            {
                if (player is not null)
                {
                    _pendingOpponentNickname = player.Nickname;
                    _pendingOpponentBio = player.Bio;
                    _pendingOpponentAvatarBase64 = player.Profile.AvatarBase64;
                }
            })
            .DisposeWith(lobbySubs);

        networkVm.WhenAnyValue(x => x.IncomingInvite)
            .Subscribe(invite =>
            {
                if (invite is not null)
                {
                    _pendingOpponentNickname = invite.FromNickname;
                    _pendingOpponentBio = invite.FromBio;
                    _pendingOpponentAvatarBase64 = invite.Invite.FromAvatarBase64;
                }
            })
            .DisposeWith(lobbySubs);

        networkVm.WhenAnyValue(x => x.SelectedTimeControl)
            .Subscribe(tc => _pendingTimeControl = tc)
            .DisposeWith(lobbySubs);

        _lobbySubscriptions = lobbySubs;

        SwitchTo(networkVm);
    }

    private void ResetLobbySubscriptions()
    {
        _lobbySubscriptions?.Dispose();
        _lobbySubscriptions = null;
    }

    private void ClearPendingOpponent()
    {
        _pendingOpponentNickname = null;
        _pendingOpponentBio = null;
        _pendingOpponentAvatarBase64 = null;
    }

    private LobbyPlayerProfile BuildLocalLobbyProfile()
    {
        string nickname = "Игрок";
        string bio = string.Empty;
        string? avatarBase64 = null;

        try
        {
            var settings = _settingsService.Load();
            if (!string.IsNullOrWhiteSpace(settings.AccountName))
                nickname = settings.AccountName.Trim();

            bio = settings.Bio ?? string.Empty;

            string? avatarPath = !string.IsNullOrWhiteSpace(settings.AvatarImagePath) && File.Exists(settings.AvatarImagePath)
                ? settings.AvatarImagePath
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ChessGame",
                    "avatar.png");

            avatarBase64 = EncodeAvatarForNetwork(avatarPath);
        }
        catch
        {
            // При ошибке чтения настроек оставляем значения по умолчанию
        }

        return new LobbyPlayerProfile(
            PlayerId: _machinePlayerId,
            Nickname: nickname,
            Bio: bio,
            AvatarBase64: avatarBase64,
            Ip: GetLocalIPv4(),
            GamePort: 5055,
            IsHostReady: true,
            LastSeenUtc: DateTime.UtcNow);
    }

    private static string? EncodeAvatarForNetwork(string? avatarPath)
    {
        if (string.IsNullOrWhiteSpace(avatarPath) || !File.Exists(avatarPath))
            return null;

        try
        {
            var original = new BitmapImage();
            original.BeginInit();
            original.CacheOption = BitmapCacheOption.OnLoad;
            original.UriSource = new Uri(avatarPath, UriKind.Absolute);
            original.EndInit();
            original.Freeze();

            if (original.PixelWidth <= 0 || original.PixelHeight <= 0)
                return null;

            double scale = (double)NetworkAvatarSizePx / Math.Max(original.PixelWidth, original.PixelHeight);
            BitmapSource frame = scale < 1.0
                ? CreateFrozenScaledBitmap(original, scale)
                : original;

            var encoder = new JpegBitmapEncoder { QualityLevel = NetworkAvatarJpegQuality };
            encoder.Frames.Add(BitmapFrame.Create(frame));

            using var ms = new MemoryStream();
            encoder.Save(ms);
            string base64 = Convert.ToBase64String(ms.ToArray());

            return base64.Length <= MaxAvatarBase64Chars ? base64 : null;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource CreateFrozenScaledBitmap(BitmapSource source, double scale)
    {
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        scaled.Freeze();
        return scaled;
    }

    private static string GetLocalIPv4()
    {
        try
        {
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                {
                    return ip.ToString();
                }
            }
        }
        catch
        {
            // Fallback на loopback
        }

        return "127.0.0.1";
    }

    public void OpenSettings()
    {
        var settingsVm = new SettingsViewModel(
            _settingsService,
            _applyWindowSize,
            NavigateToLobby,
            _mainScheduler, 
            _audioService);
        SwitchTo(settingsVm);
    }

    public void NavigateToLobby() => SwitchTo(Lobby);

    private void SwitchTo(ViewModelBase nextViewModel)
    {
        if (ReferenceEquals(_currentViewModel, nextViewModel)) return;
        if (_currentViewModel is NetworkLobbyViewModel)
            ResetLobbySubscriptions();
        if (_currentViewModel is IDisposable oldDisposable && !ReferenceEquals(_currentViewModel, Lobby))
            oldDisposable.Dispose();
        CurrentViewModel = nextViewModel;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetLobbySubscriptions();
            if (_currentViewModel is IDisposable activeDisposable && !ReferenceEquals(_currentViewModel, Lobby))
                activeDisposable.Dispose();
        }
        base.Dispose(disposing);
    }
}