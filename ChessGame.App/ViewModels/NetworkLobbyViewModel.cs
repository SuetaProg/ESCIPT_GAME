using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Media.Imaging;
using ChessGame.App.Services;
using ChessGame.Core.Services.Network;
using ReactiveUI;
using ChessGame.Core.Services.GameModes;
using ChessGame.Core.Services.Audio;

namespace ChessGame.App.ViewModels;

public sealed class LobbyPlayerItemViewModel : ViewModelBase
{
    private string _nickname;
    private string _bio;
    private string _ip;
    private int _gamePort;
    private bool _isHostReady;
    private DateTime _lastSeenUtc;
    private int _gamesPlayed;
    private int _wins;
    private int _losses;
    private int _draws;
    private BitmapImage? _avatarImage;

    public LobbyPlayerItemViewModel(LobbyPlayerProfile profile)
    {
        Profile = profile;
        _nickname = profile.Nickname;
        _bio = profile.Bio;
        _ip = profile.Ip;
        _gamePort = profile.GamePort;
        _isHostReady = profile.IsHostReady;
        _lastSeenUtc = profile.LastSeenUtc;
        _gamesPlayed = profile.GamesPlayed;
        _wins = profile.Wins;
        _losses = profile.Losses;
        _draws = profile.Draws;
        _avatarImage = AvatarService.FromBase64OrDefault(profile.AvatarBase64);
    }

    public LobbyPlayerProfile Profile { get; private set; }
    public string PlayerId => Profile.PlayerId;

    public string Nickname
    {
        get => _nickname;
        private set => this.RaiseAndSetIfChanged(ref _nickname, value);
    }

    public string Bio
    {
        get => _bio;
        private set => this.RaiseAndSetIfChanged(ref _bio, value);
    }

    public string Ip
    {
        get => _ip;
        private set => this.RaiseAndSetIfChanged(ref _ip, value);
    }

    public int GamePort
    {
        get => _gamePort;
        private set => this.RaiseAndSetIfChanged(ref _gamePort, value);
    }

    public bool IsHostReady
    {
        get => _isHostReady;
        private set => this.RaiseAndSetIfChanged(ref _isHostReady, value);
    }

    public DateTime LastSeenUtc
    {
        get => _lastSeenUtc;
        private set => this.RaiseAndSetIfChanged(ref _lastSeenUtc, value);
    }

    public int GamesPlayed
    {
        get => _gamesPlayed;
        private set => this.RaiseAndSetIfChanged(ref _gamesPlayed, value);
    }

    public int Wins
    {
        get => _wins;
        private set => this.RaiseAndSetIfChanged(ref _wins, value);
    }

    public int Losses
    {
        get => _losses;
        private set => this.RaiseAndSetIfChanged(ref _losses, value);
    }

    public int Draws
    {
        get => _draws;
        private set => this.RaiseAndSetIfChanged(ref _draws, value);
    }

    public BitmapImage? AvatarImage
    {
        get => _avatarImage;
        private set => this.RaiseAndSetIfChanged(ref _avatarImage, value);
    }

    public void UpdateFrom(LobbyPlayerProfile profile)
    {
        string? prevBase64 = Profile.AvatarBase64;
        Profile = profile;
        Nickname = profile.Nickname;
        Bio = profile.Bio;
        Ip = profile.Ip;
        GamePort = profile.GamePort;
        IsHostReady = profile.IsHostReady;
        LastSeenUtc = profile.LastSeenUtc;
        GamesPlayed = profile.GamesPlayed;
        Wins = profile.Wins;
        Losses = profile.Losses;
        Draws = profile.Draws;

        string? nextBase64 = profile.AvatarBase64;
        if (!string.Equals(nextBase64, prevBase64, StringComparison.Ordinal))
        {
            AvatarImage = AvatarService.FromBase64OrDefault(nextBase64);
        }
        else if (AvatarImage is null)
        {
            AvatarImage = AvatarService.FromBase64OrDefault(nextBase64);
        }
    }
}

public sealed class IncomingInviteViewModel : ViewModelBase
{
    private readonly TaskCompletionSource<bool> _decisionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IncomingInviteViewModel(GameInviteMessage invite)
    {
        Invite = invite;
        FromNickname = invite.FromNickname;
        FromBio = invite.FromBio;
        FromIp = invite.FromIp;
        GamePort = invite.GamePort;
        FromGamesPlayed = invite.FromGamesPlayed;
        FromWins = invite.FromWins;
        FromLosses = invite.FromLosses;
        FromDraws = invite.FromDraws;
        FromAvatarImage = AvatarService.FromBase64OrDefault(invite.FromAvatarBase64);

        AcceptCommand = ReactiveCommand.Create(() => { _decisionTcs.TrySetResult(true); });
        DeclineCommand = ReactiveCommand.Create(() => { _decisionTcs.TrySetResult(false); });
    }

    public GameInviteMessage Invite { get; }
    public string FromNickname { get; }
    public string FromBio { get; }
    public string FromIp { get; }
    public int GamePort { get; }
    public int FromGamesPlayed { get; }
    public int FromWins { get; }
    public int FromLosses { get; }
    public int FromDraws { get; }
    public BitmapImage? FromAvatarImage { get; }

    public ReactiveCommand<Unit, Unit> AcceptCommand { get; }
    public ReactiveCommand<Unit, Unit> DeclineCommand { get; }

    public Task<bool> WaitDecisionAsync(CancellationToken ct)
    {
        if (ct.CanBeCanceled)
        {
            ct.Register(() => _decisionTcs.TrySetCanceled(ct));
        }
        return _decisionTcs.Task;
    }

    public void CancelDecision() => _decisionTcs.TrySetCanceled();
}

public sealed class NetworkLobbyViewModel : ViewModelBase
{
    private static readonly TimeSpan ActiveGracePeriod = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan InviteResponseTimeout = TimeSpan.FromSeconds(25);

    private readonly Func<int, CancellationToken, Task>? _hostNetworkGame;
    private readonly Func<string, int, CancellationToken, Task>? _joinNetworkGame;
    private readonly Func<LobbyPlayerProfile>? _localProfileProvider;
    private readonly Action? _navigateBack;
    private readonly IScheduler _scheduler;

    private readonly string _sessionPlayerId = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _lobbyCts = new();
    private readonly object _seenLock = new();
    private readonly Dictionary<string, LobbyPlayerProfile> _seenPlayers = new(StringComparer.Ordinal);

    private string _hostIpAddress = "127.0.0.1";
    private int _port = 5055;
    private bool _isConnecting;
    private string _statusMessage = "Укажите IP и порт или выберите игрока справа";
    private LobbyPlayerItemViewModel? _selectedPlayer;
    private IncomingInviteViewModel? _incomingInvite;
    private CancellationTokenSource? _connectCts;

    private readonly IAudioService? _audio;

    public NetworkLobbyViewModel(
        Func<int, CancellationToken, Task>? hostNetworkGame = null,
        Func<string, int, CancellationToken, Task>? joinNetworkGame = null,
        Action? navigateBack = null,
        IScheduler? mainScheduler = null,
        Func<LobbyPlayerProfile>? localProfileProvider = null,
        IAudioService? audioService = null)
    {
        _hostNetworkGame = hostNetworkGame;
        _joinNetworkGame = joinNetworkGame;
        _navigateBack = navigateBack;
        _localProfileProvider = localProfileProvider;
        _audio = audioService;
        _scheduler = mainScheduler ?? RxApp.MainThreadScheduler;

        ActivePlayers = new ObservableCollection<LobbyPlayerItemViewModel>();

        IObservable<bool> canStart = this.WhenAnyValue(
                x => x.IsConnecting,
                x => x.IncomingInvite,
                (connecting, invite) => !connecting && invite is null)
            .ObserveOn(_scheduler);

        IObservable<bool> canInvite = this.WhenAnyValue(
                x => x.IsConnecting,
                x => x.SelectedPlayer,
                x => x.IncomingInvite,
                (connecting, selected, invite) => !connecting && selected is not null && invite is null)
            .ObserveOn(_scheduler);

        IObservable<bool> canCancel = this.WhenAnyValue(x => x.IsConnecting)
            .ObserveOn(_scheduler);

        HostNetworkGameCommand = ReactiveCommand.CreateFromTask(HostNetworkGameAsync, canStart, _scheduler);
        JoinNetworkGameCommand = ReactiveCommand.CreateFromTask(JoinNetworkGameAsync, canStart, _scheduler);
        InviteSelectedPlayerCommand = ReactiveCommand.CreateFromTask(InviteSelectedPlayerAsync, canInvite, _scheduler);
        ClearSelectedPlayerCommand = ReactiveCommand.Create(() => { SelectedPlayer = null; });
        CancelConnectingCommand = ReactiveCommand.Create(CancelConnecting, canCancel, _scheduler);
        BackCommand = ReactiveCommand.Create(() =>
        {
            CancelConnecting();
            _navigateBack?.Invoke();
        }, canStart, _scheduler);

        HostNetworkGameCommand.ThrownExceptions
            .Merge(JoinNetworkGameCommand.ThrownExceptions)
            .Merge(InviteSelectedPlayerCommand.ThrownExceptions)
            .ObserveOn(_scheduler)
            .Subscribe(ex =>
            {
                IsConnecting = false;
                StatusMessage = $"Ошибка сетевого подключения: {ex.Message}";
            })
            .DisposeWith(Disposables);

        StartPresenceLoops();
    }

    public ObservableCollection<LobbyPlayerItemViewModel> ActivePlayers { get; }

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

    public LobbyPlayerItemViewModel? SelectedPlayer
    {
        get => _selectedPlayer;
        set => this.RaiseAndSetIfChanged(ref _selectedPlayer, value);
    }

    public IncomingInviteViewModel? IncomingInvite
    {
        get => _incomingInvite;
        private set => this.RaiseAndSetIfChanged(ref _incomingInvite, value);
    }

    public ReactiveCommand<Unit, Unit> HostNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> JoinNetworkGameCommand { get; }
    public ReactiveCommand<Unit, Unit> InviteSelectedPlayerCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearSelectedPlayerCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelConnectingCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

    private void StartPresenceLoops()
    {
        CancellationToken ct = _lobbyCts.Token;

        _ = Task.Run(() => LanLobbyPresenceService.ListenAsync(
            localProfileProvider: BuildCurrentLocalProfile,
            onPlayerSeen: RegisterSeenPlayer,
            onInviteReceived: HandleIncomingInviteAsync,
            onInviteResponseReceived: resp => _scheduler.Schedule(() =>
            {
                if (!resp.Accepted)
                {
                    StatusMessage = $"{resp.ResponderNickname} отклонил приглашение.";
                }
            }),
            ct: ct), ct);

        _ = Task.Run(() => LanLobbyPresenceService.BroadcastPresenceLoopAsync(
            localProfileProvider: BuildCurrentLocalProfile,
            pollIntervalMs: LanLobbyPresenceService.PollIntervalMs,
            ct: ct), ct);

        _ = Task.Run(() => SyncActivePlayersLoopAsync(ct), ct);
    }

    private void RegisterSeenPlayer(LobbyPlayerProfile profile)
    {
        DateTime now = DateTime.UtcNow;
        LobbyPlayerProfile normalized = profile with { LastSeenUtc = now };

        lock (_seenLock)
        {
            _seenPlayers[normalized.PlayerId] = normalized;
        }

        _scheduler.Schedule(() => UpsertActivePlayer(normalized));
    }

    private async Task SyncActivePlayersLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                DateTime cutoff = DateTime.UtcNow - ActiveGracePeriod;

                HashSet<string> activeIds;
                lock (_seenLock)
                {
                    var expiredIds = new List<string>();
                    foreach (var pair in _seenPlayers)
                    {
                        if (pair.Value.LastSeenUtc < cutoff)
                        {
                            expiredIds.Add(pair.Key);
                        }
                    }

                    foreach (string id in expiredIds)
                    {
                        _seenPlayers.Remove(id);
                    }

                    activeIds = new HashSet<string>(_seenPlayers.Keys, StringComparer.Ordinal);
                }

                _scheduler.Schedule(() =>
                {
                    for (int i = ActivePlayers.Count - 1; i >= 0; i--)
                    {
                        if (!activeIds.Contains(ActivePlayers[i].PlayerId))
                        {
                            if (ReferenceEquals(SelectedPlayer, ActivePlayers[i]))
                            {
                                SelectedPlayer = null;
                            }
                            ActivePlayers.RemoveAt(i);
                        }
                    }
                });
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // Продолжаем синхронизацию списка
            }
        }
    }

    private void UpsertActivePlayer(LobbyPlayerProfile profile)
    {
        LobbyPlayerItemViewModel? existing = null;
        foreach (var item in ActivePlayers)
        {
            if (item.PlayerId == profile.PlayerId)
            {
                existing = item;
                break;
            }
        }

        if (existing is not null)
        {
            existing.UpdateFrom(profile);
        }
        else
        {
            ActivePlayers.Add(new LobbyPlayerItemViewModel(profile));
        }
    }

    private async Task<bool> HandleIncomingInviteAsync(GameInviteMessage invite)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _scheduler.Schedule(() =>
        {
            if (IsConnecting || IncomingInvite is not null)
            {
                tcs.TrySetResult(false);
                return;
            }

            var vm = new IncomingInviteViewModel(invite);
            IncomingInvite = vm;
            StatusMessage = $"Входящее приглашение от {invite.FromNickname}...";

            _ = Task.Run(async () =>
            {
                bool accepted = false;
                try
                {
                    accepted = await vm.WaitDecisionAsync(_lobbyCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    accepted = false;
                }

                _scheduler.Schedule(() =>
                {
                    if (ReferenceEquals(IncomingInvite, vm))
                    {
                        IncomingInvite = null;
                    }
                    vm.Dispose();
                });

                if (accepted)
                {
                    _scheduler.Schedule(() =>
                    {
                        HostIpAddress = invite.FromIp;
                        if (invite.GamePort is > 0 and <= 65535)
                        {
                            Port = invite.GamePort;
                        }

                        _ = JoinAfterInviteAcceptedAsync();
                    });
                }
                else
                {
                    _scheduler.Schedule(() =>
                    {
                        StatusMessage = $"Приглашение от {invite.FromNickname} отклонено.";
                    });
                }

                tcs.TrySetResult(accepted);
            });
        });

        return await tcs.Task.ConfigureAwait(false);
    }

    private async Task InviteSelectedPlayerAsync()
    {
        LobbyPlayerItemViewModel? target = SelectedPlayer;
        if (target is null) return;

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

        _connectCts?.Cancel();
        _connectCts?.Dispose();
        _connectCts = new CancellationTokenSource();
        IsConnecting = true;
        _audio?.PlayWaiting();

        try
        {
            var local = BuildCurrentLocalProfile();
            var invite = new GameInviteMessage(
                InviteId: Guid.NewGuid().ToString("N"),
                FromPlayerId: local.PlayerId,
                FromNickname: local.Nickname,
                FromBio: local.Bio,
                FromAvatarBase64: local.AvatarBase64,
                FromIp: local.Ip,
                GamePort: Port,
                FromGamesPlayed: local.GamesPlayed,
                FromWins: local.Wins,
                FromLosses: local.Losses,
                FromDraws: local.Draws);

            StatusMessage = $"Приглашение отправлено {target.Nickname}. Ожидание ответа...";

            Task hostTask = _hostNetworkGame(Port, _connectCts.Token);
            GameInviteResponse? reply = await LanLobbyPresenceService.SendInviteAndWaitAsync(
                targetIp: target.Ip,
                invite: invite,
                timeout: InviteResponseTimeout,
                ct: _connectCts.Token);

            if (reply is null)
            {
                _connectCts.Cancel();
                await ObserveCanceledTaskAsync(hostTask);
                StatusMessage = $"Игрок {target.Nickname} не ответил на приглашение.";
                return;
            }

            if (!reply.Accepted)
            {
                _connectCts.Cancel();
                await ObserveCanceledTaskAsync(hostTask);
                StatusMessage = $"{reply.ResponderNickname} отклонил приглашение.";
                return;
            }

            StatusMessage = $"{reply.ResponderNickname} принял приглашение! Запуск партии...";
            await hostTask;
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

    private async Task JoinAfterInviteAcceptedAsync()
    {
        try
        {
            await JoinNetworkGameAsync();
        }
        catch (Exception ex)
        {
            IsConnecting = false;
            StatusMessage = $"Ошибка подключения к партии: {ex.Message}";
        }
    }

    private static async Task ObserveCanceledTaskAsync(Task task)
    {
        try
        {
            await task;
        }
        catch
        {
            // Ожидаемая отмена/закрытие слушателя при отклонении или таймауте приглашения
        }
    }

    private LobbyPlayerProfile BuildCurrentLocalProfile()
    {
        LobbyPlayerProfile? provided = null;
        try
        {
            provided = _localProfileProvider?.Invoke();
        }
        catch
        {
            provided = null;
        }

        return new LobbyPlayerProfile(
            PlayerId: string.IsNullOrWhiteSpace(provided?.PlayerId) ? _sessionPlayerId : provided.PlayerId,
            Nickname: string.IsNullOrWhiteSpace(provided?.Nickname) ? "Игрок" : provided.Nickname,
            Bio: provided?.Bio ?? string.Empty,
            AvatarBase64: provided?.AvatarBase64,
            Ip: string.IsNullOrWhiteSpace(provided?.Ip) ? "127.0.0.1" : provided.Ip,
            GamePort: provided?.GamePort is > 0 and <= 65535 ? provided.GamePort : Port,
            IsHostReady: !IsConnecting,
            LastSeenUtc: DateTime.UtcNow,
            GamesPlayed: provided?.GamesPlayed ?? 0,
            Wins: provided?.Wins ?? 0,
            Losses: provided?.Losses ?? 0,
            Draws: provided?.Draws ?? 0);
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
        _audio?.PlayWaiting();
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
            _lobbyCts.Cancel();
            _lobbyCts.Dispose();

            _connectCts?.Cancel();
            _connectCts?.Dispose();
            _connectCts = null;

            IncomingInvite?.CancelDecision();
            IncomingInvite?.Dispose();
        }
        base.Dispose(disposing);
    }
}