using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ChessGame.App.Services;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly IAudioService _audioService;
    private readonly SettingsService _settingsService;
    private readonly Action<int, int>? _applyWindowSize;
    private readonly IScheduler _mainScheduler;
    private ViewModelBase _currentViewModel;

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
        _settingsService = settingsService ?? new SettingsService();
        _applyWindowSize = applyWindowSize;
        _mainScheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        Func<int, CancellationToken, Task>? hostHandler = hostSessionFactory is null
            ? null
            : async (port, ct) =>
            {
                var session = await hostSessionFactory(port, ct);
                await StartGameSessionAsync(session, ct);
            };

        Func<string, int, CancellationToken, Task>? joinHandler = joinSessionFactory is null
            ? null
            : async (ip, port, ct) =>
            {
                var session = await joinSessionFactory(ip, port, ct);
                await StartGameSessionAsync(session, ct);
            };

        Lobby = new LobbyViewModel(StartLocalGameAsync, hostHandler, joinHandler, OpenSettings, _mainScheduler)
            .DisposeWith(Disposables);

        _currentViewModel = Lobby;

        _windowTitle = this.WhenAnyValue(x => x.CurrentViewModel)
            .Select(vm => vm switch
            {
                GameViewModel => "Шахматы — Партия",
                SettingsViewModel => "Шахматы — Настройки",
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
        var session = new LocalGameSession();
        return StartGameSessionAsync(session);
    }

    public async Task StartGameSessionAsync(IGameSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await session.StartAsync(cancellationToken);
        var gameVm = new GameViewModel(session, _audioService, NavigateToLobby, _mainScheduler);
        SwitchTo(gameVm);
    }

    public void OpenSettings()
    {
        var settingsVm = new SettingsViewModel(
            _settingsService,
            _applyWindowSize,
            NavigateToLobby,
            _mainScheduler);
        SwitchTo(settingsVm);
    }

    public void NavigateToLobby() => SwitchTo(Lobby);

    private void SwitchTo(ViewModelBase nextViewModel)
    {
        if (ReferenceEquals(_currentViewModel, nextViewModel)) return;
        if (_currentViewModel is IDisposable oldDisposable && !ReferenceEquals(_currentViewModel, Lobby))
            oldDisposable.Dispose();
        CurrentViewModel = nextViewModel;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _currentViewModel is IDisposable activeDisposable && !ReferenceEquals(_currentViewModel, Lobby))
            activeDisposable.Dispose();
        base.Dispose(disposing);
    }
}