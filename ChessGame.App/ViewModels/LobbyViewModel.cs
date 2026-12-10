using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class LobbyViewModel : ViewModelBase
{
    private readonly Func<Task> _startLocalGame;
    private readonly Func<int, CancellationToken, Task>? _hostNetworkGame;
    private readonly Func<string, int, CancellationToken, Task>? _joinNetworkGame;
    private readonly Action? _openSettings;

    private string _hostIpAddress = "127.0.0.1";
    private int _port = 5000;
    private bool _isConnecting;
    private string _statusMessage = "Выберите режим игры";
    private CancellationTokenSource? _connectCts;

    public LobbyViewModel(
        Func<Task> startLocalGame,
        Func<int, CancellationToken, Task>? hostNetworkGame = null,
        Func<string, int, CancellationToken, Task>? joinNetworkGame = null,
        Action? openSettings = null,
        IScheduler? mainScheduler = null)
    {
        _startLocalGame = startLocalGame ?? throw new ArgumentNullException(nameof(startLocalGame));
        _hostNetworkGame = hostNetworkGame;
        _joinNetworkGame = joinNetworkGame;
        _openSettings = openSettings;

        IScheduler scheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        IObservable<bool> canStart = this.WhenAnyValue(x => x.IsConnecting).Select(c => !c);
        IObservable<bool> canCancel = this.WhenAnyValue(x => x.IsConnecting);

        StartLocalGameCommand = ReactiveCommand.CreateFromTask(StartLocalGameAsync, canStart, scheduler);
        HostNetworkGameCommand = ReactiveCommand.CreateFromTask(HostNetworkGameAsync, canStart, scheduler);
        JoinNetworkGameCommand = ReactiveCommand.CreateFromTask(JoinNetworkGameAsync, canStart, scheduler);
        OpenSettingsCommand = ReactiveCommand.Create(() => _openSettings?.Invoke(), canStart, scheduler);
        CancelConnectingCommand = ReactiveCommand.Create(CancelConnecting, canCancel, scheduler);

        StartLocalGameCommand.ThrownExceptions
            .Merge(HostNetworkGameCommand.ThrownExceptions)
            .Merge(JoinNetworkGameCommand.ThrownExceptions)
            .Merge(OpenSettingsCommand.ThrownExceptions)
            .ObserveOn(scheduler)
            .Subscribe(ex =>
            {
                IsConnecting = false;
                StatusMessage = $"Ошибка запуска: {ex.Message}";
            })
            .DisposeWith(Disposables);
    }

    public string HostIpAddress
    {
        get => _hostIpAddress;
        set => this.RaiseAndSetIfChanged(ref _hostIpAddress, value);
    }

    public int Port
    {
        get => _port;
        set => this.RaiseAndSetIfChanged(ref _port, value);
    }

    public bool IsConnecting
    {
        get => _isConnecting;
        private set => this.RaiseAndSetIfChanged(ref _isConnecting, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => this.RaiseAndSetIfChanged(ref _statusMessage, value);
    }

    public ReactiveCommand<Unit, Unit> StartLocalGameCommand { get; }
    public ReactiveCommand<Unit, Unit> HostNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> JoinNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelConnectingCommand { get; }

    private async Task StartLocalGameAsync()
    {
        StatusMessage = "Запуск локальной партии...";
        await _startLocalGame();
    }

    private async Task HostNetworkGameAsync()
    {
        if (_hostNetworkGame is null)
        {
            StatusMessage = "Сетевой режим ещё не реализован.";
            return;
        }
        if (Port <= 0 || Port > 65535)
        {
            StatusMessage = "Укажите порт 1–65535.";
            return;
        }
        await RunNetworkActionAsync(async ct =>
        {
            StatusMessage = $"Ожидание соперника на порту {Port}...";
            await _hostNetworkGame(Port, ct);
        });
    }

    private async Task JoinNetworkGameAsync()
    {
        if (_joinNetworkGame is null)
        {
            StatusMessage = "Сетевой режим ещё не реализован.";
            return;
        }
        if (string.IsNullOrWhiteSpace(HostIpAddress))
        {
            StatusMessage = "Введите IP-адрес.";
            return;
        }
        if (Port <= 0 || Port > 65535)
        {
            StatusMessage = "Укажите порт 1–65535.";
            return;
        }
        await RunNetworkActionAsync(async ct =>
        {
            StatusMessage = $"Подключение к {HostIpAddress}:{Port}...";
            await _joinNetworkGame(HostIpAddress.Trim(), Port, ct);
        });
    }

    private async Task RunNetworkActionAsync(Func<CancellationToken, Task> action)
    {
        _connectCts?.Cancel();
        _connectCts?.Dispose();
        _connectCts = new CancellationTokenSource();
        IsConnecting = true;
        try
        {
            await action(_connectCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Подключение отменено.";
        }
        finally
        {
            IsConnecting = false;
            _connectCts?.Dispose();
            _connectCts = null;
        }
    }

    private void CancelConnecting() => _connectCts?.Cancel();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connectCts?.Cancel();
            _connectCts?.Dispose();
            _connectCts = null;
        }
        base.Dispose(disposing);
    }
}