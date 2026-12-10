using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;

namespace ChessGame.App.ViewModels;

public sealed class NetworkLobbyViewModel : ViewModelBase
{
    private readonly Func<int, CancellationToken, Task>? _hostNetworkGame;
    private readonly Func<string, int, CancellationToken, Task>? _joinNetworkGame;
    private readonly Action? _navigateBack;

    private string _hostIpAddress = "127.0.0.1";
    private int _port = 5000;
    private bool _isConnecting;
    private string _statusMessage = "Укажите IP и порт или создайте игру";
    private CancellationTokenSource? _connectCts;

    public NetworkLobbyViewModel(
        Func<int, CancellationToken, Task>? hostNetworkGame = null,
        Func<string, int, CancellationToken, Task>? joinNetworkGame = null,
        Action? navigateBack = null,
        IScheduler? mainScheduler = null)
    {
        _hostNetworkGame = hostNetworkGame;
        _joinNetworkGame = joinNetworkGame;
        _navigateBack = navigateBack;

        IScheduler scheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        IObservable<bool> canStart = this.WhenAnyValue(x => x.IsConnecting).Select(c => !c);
        IObservable<bool> canCancel = this.WhenAnyValue(x => x.IsConnecting);

        HostNetworkGameCommand = ReactiveCommand.CreateFromTask(HostNetworkGameAsync, canStart, scheduler);
        JoinNetworkGameCommand = ReactiveCommand.CreateFromTask(JoinNetworkGameAsync, canStart, scheduler);
        CancelConnectingCommand = ReactiveCommand.Create(CancelConnecting, canCancel, scheduler);
        BackCommand = ReactiveCommand.Create(() =>
        {
            CancelConnecting();
            _navigateBack?.Invoke();
        }, canStart, scheduler);

        HostNetworkGameCommand.ThrownExceptions
            .Merge(JoinNetworkGameCommand.ThrownExceptions)
            .ObserveOn(scheduler)
            .Subscribe(ex =>
            {
                IsConnecting = false;
                StatusMessage = $"Ошибка сетевого подключения: {ex.Message}";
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

    public ReactiveCommand<Unit, Unit> HostNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> JoinNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelConnectingCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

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