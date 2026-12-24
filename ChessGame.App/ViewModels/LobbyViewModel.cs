using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ChessGame.Core.Services.GameModes;
using ChessGame.Core.Services.Audio;

namespace ChessGame.App.ViewModels;

public sealed class LobbyViewModel : ViewModelBase
{
    private readonly Func<Task> _startLocalGame;
    private readonly Func<Task>? _startBotGame;
    private readonly Action? _openNetworkLobby;
    private readonly Action? _openSettings;
    private readonly Action? _exitGame;
    private readonly IAudioService? _audio;

    private bool _isBusy;
    private string _statusMessage = " ";

    public LobbyViewModel(
        Func<Task> startLocalGame,
        Action? openNetworkLobby = null,
        Action? openSettings = null,
        IScheduler? mainScheduler = null,
        Action? exitGame = null,
        IAudioService? audioService = null,
        Func<Task>? startBotGame = null)
    {
        _startLocalGame = startLocalGame ?? throw new ArgumentNullException(nameof(startLocalGame));
        _startBotGame = startBotGame;
        _openNetworkLobby = openNetworkLobby;
        _openSettings = openSettings;
        _exitGame = exitGame;
        _audio = audioService;

        IScheduler scheduler = mainScheduler ?? RxApp.MainThreadScheduler;
        IObservable<bool> canStart = this.WhenAnyValue(x => x.IsBusy).Select(b => !b);

        StartLocalGameCommand = ReactiveCommand.CreateFromTask(StartLocalGameAsync, canStart, scheduler);
        StartBotGameCommand = ReactiveCommand.CreateFromTask(StartBotGameAsync, canStart, scheduler);
        OpenNetworkLobbyCommand = ReactiveCommand.Create(OpenNetworkLobbySafe, canStart, scheduler);
        OpenSettingsCommand = ReactiveCommand.Create(OpenSettingsSafe, canStart, scheduler);
        ExitGameCommand = ReactiveCommand.Create(() => _exitGame?.Invoke(), canStart, scheduler);

        StartLocalGameCommand.ThrownExceptions
            .Merge(StartBotGameCommand.ThrownExceptions)
            .Merge(OpenNetworkLobbyCommand.ThrownExceptions)
            .Merge(OpenSettingsCommand.ThrownExceptions)
            .Merge(ExitGameCommand.ThrownExceptions)
            .ObserveOn(scheduler)
            .Subscribe(ex =>
            {
                IsBusy = false;
                StatusMessage = $"Ошибка: {ex.Message}";
            })
            .DisposeWith(Disposables);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => this.RaiseAndSetIfChanged(ref _isBusy, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => this.RaiseAndSetIfChanged(ref _statusMessage, value);
    }

    public ReactiveCommand<Unit, Unit> StartLocalGameCommand { get; }
    public ReactiveCommand<Unit, Unit> StartBotGameCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenNetworkLobbyCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> ExitGameCommand { get; }

    private async Task StartLocalGameAsync()
    {
        IsBusy = true;
        try
        {
            StatusMessage = "Запуск локальной партии...";
            await _startLocalGame();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StartBotGameAsync()
    {
        if (_startBotGame is null) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Запуск партии против бота...";
            await _startBotGame();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenNetworkLobbySafe()
    {
        _audio?.PlayMenuClick();
        _openNetworkLobby?.Invoke();
    }

    private void OpenSettingsSafe()
    {
        _audio?.PlayMenuClick();
        _openSettings?.Invoke();
    }
}