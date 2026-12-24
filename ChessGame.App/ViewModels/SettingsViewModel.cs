using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChessGame.App.Services;
using ReactiveUI;
using ChessGame.Core.Services.Audio;
using ChessGame.Core.Services.GameModes;

namespace ChessGame.App.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    private const int AvatarSizePx = 256;

    private readonly SettingsService _settingsService;
    private readonly IFileDialogService _fileDialogService;
    private readonly Action<int, int>? _applyWindowSize;
    private readonly Action? _navigateBack;

    private string _accountName;
    private string _bio;
    private string? _avatarImagePath;
    private BitmapImage? _avatarPreview;
    private ScreenResolutionOption _selectedResolution;
    private string _statusMessage = string.Empty;

    private readonly IAudioService? _audioService;
    private readonly int _gamesPlayed;
    private readonly int _wins;
    private readonly int _losses;
    private readonly int _draws;

    public int GamesPlayed => _gamesPlayed;
    public int Wins => _wins;
    public int Losses => _losses;
    public int Draws => _draws;

    private bool _musicEnabled;
    private bool _effectsEnabled;
    private float _musicVolume;
    private float _effectsVolume;

    private TimeControl _selectedTimeControl = TimeControl.None;
    public IReadOnlyList<TimeControl> TimeControls => TimeControl.Available;
    public TimeControl SelectedTimeControl
    {
        get => _selectedTimeControl;
        set => this.RaiseAndSetIfChanged(ref _selectedTimeControl, value);
    }

    public bool MusicEnabled
    {
        get => _musicEnabled;
        set { this.RaiseAndSetIfChanged(ref _musicEnabled, value); _audioService?.SetMusicEnabled(value); }
    }
    public bool EffectsEnabled
    {
        get => _effectsEnabled;
        set { this.RaiseAndSetIfChanged(ref _effectsEnabled, value); _audioService?.SetEffectsEnabled(value); }
    }
    public float MusicVolume
    {
        get => _musicVolume;
        set { this.RaiseAndSetIfChanged(ref _musicVolume, value); _audioService?.SetMusicVolume(value); }
    }
    public float EffectsVolume
    {
        get => _effectsVolume;
        set { this.RaiseAndSetIfChanged(ref _effectsVolume, value); _audioService?.SetEffectsVolume(value); }
    }

    public SettingsViewModel(
        SettingsService settingsService,
        Action<int, int>? applyWindowSize = null,
        Action? navigateBack = null,
        IScheduler? mainScheduler = null,
        IAudioService? audioService = null,
        IFileDialogService? fileDialogService = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _fileDialogService = fileDialogService ?? new WpfFileDialogService();
        _applyWindowSize = applyWindowSize;
        _navigateBack = navigateBack;

        IScheduler scheduler = mainScheduler ?? RxApp.MainThreadScheduler;
        UserSettings current = _settingsService.Load();

        _accountName = current.AccountName;
        _bio = current.Bio;
        _avatarImagePath = current.AvatarImagePath;
        _avatarPreview = AvatarService.FromFileOrDefault(_avatarImagePath);
        _selectedResolution = UserSettings.AvailableResolutions.FirstOrDefault(r =>
            r.Width == current.WindowWidth && r.Height == current.WindowHeight)
            ?? UserSettings.AvailableResolutions[0];

        ChooseAvatarCommand = ReactiveCommand.Create(ChooseAndCropAvatar, outputScheduler: scheduler);
        SaveCommand = ReactiveCommand.Create(SaveSettings, outputScheduler: scheduler);
        BackCommand = ReactiveCommand.Create(() => _navigateBack?.Invoke(), outputScheduler: scheduler);

        _audioService = audioService;
        _gamesPlayed = current.GamesPlayed;
        _wins = current.Wins;
        _losses = current.Losses;
        _draws = current.Draws;
        _musicEnabled = current.MusicEnabled;
        _effectsEnabled = current.EffectsEnabled;
        _musicVolume = current.MusicVolume;
        _effectsVolume = current.EffectsVolume;
        _selectedTimeControl = TimeControl.Available
            .FirstOrDefault(t => t.Minutes == current.TimeControlMinutes) ?? TimeControl.None;
    }

    public IReadOnlyList<ScreenResolutionOption> Resolutions => UserSettings.AvailableResolutions;

    public string AccountName
    {
        get => _accountName;
        set => this.RaiseAndSetIfChanged(ref _accountName, value);
    }

    public string Bio
    {
        get => _bio;
        set => this.RaiseAndSetIfChanged(ref _bio, value);
    }

    public string? AvatarImagePath
    {
        get => _avatarImagePath;
        private set => this.RaiseAndSetIfChanged(ref _avatarImagePath, value);
    }

    public BitmapImage? AvatarPreview
    {
        get => _avatarPreview;
        private set => this.RaiseAndSetIfChanged(ref _avatarPreview, value);
    }

    public ScreenResolutionOption SelectedResolution
    {
        get => _selectedResolution;
        set => this.RaiseAndSetIfChanged(ref _selectedResolution, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => this.RaiseAndSetIfChanged(ref _statusMessage, value);
    }

    public ReactiveCommand<Unit, Unit> ChooseAvatarCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> BackCommand { get; }

    private void ChooseAndCropAvatar()
    {
        string? selectedFile = _fileDialogService.PickImageFile("Выберите изображение для профиля");
        if (string.IsNullOrWhiteSpace(selectedFile))
            return;

        try
        {
            string targetPath = GetAvatarOutputPath();
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            BitmapSource croppedSquare = ScaleAndCropCenterSquare(selectedFile, AvatarSizePx);
            SavePng(croppedSquare, targetPath);

            AvatarImagePath = targetPath;
            AvatarPreview = AvatarService.FromFileOrDefault(targetPath);
            StatusMessage = "Фото загружено и обрезано.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось обработать фото: {ex.Message}";
        }
    }

    private void SaveSettings()
    {
        string cleanName = string.IsNullOrWhiteSpace(_accountName)
            ? "Игрок"
            : _accountName.Trim();

        var updated = new UserSettings
        {
            AccountName = cleanName,
            Bio = _bio ?? string.Empty,
            AvatarImagePath = _avatarImagePath,
            WindowWidth = _selectedResolution.Width,
            WindowHeight = _selectedResolution.Height,
            MusicEnabled = _musicEnabled,
            EffectsEnabled = _effectsEnabled,
            MusicVolume = _musicVolume,
            EffectsVolume = _effectsVolume,
            GamesPlayed = _gamesPlayed,
            Wins = _wins,
            Losses = _losses,
            Draws = _draws,
            TimeControlMinutes = _selectedTimeControl.Minutes
        };

        _settingsService.Save(updated);
        AccountName = cleanName;
        _applyWindowSize?.Invoke(updated.WindowWidth, updated.WindowHeight);
        StatusMessage = "Настройки сохранены.";
    }

    private static string GetAvatarOutputPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "ChessGame", "avatar.png");
    }

    private static BitmapSource ScaleAndCropCenterSquare(string sourcePath, int targetSize)
    {
        var original = new BitmapImage();
        original.BeginInit();
        original.CacheOption = BitmapCacheOption.OnLoad;
        original.UriSource = new Uri(sourcePath, UriKind.Absolute);
        original.EndInit();
        original.Freeze();

        int srcWidth = original.PixelWidth;
        int srcHeight = original.PixelHeight;
        if (srcWidth <= 0 || srcHeight <= 0)
            throw new InvalidOperationException("Некорректный размер изображения.");

        double scale = (double)targetSize / Math.Min(srcWidth, srcHeight);
        var scaled = new TransformedBitmap(original, new ScaleTransform(scale, scale));
        scaled.Freeze();

        int scaledWidth = scaled.PixelWidth;
        int scaledHeight = scaled.PixelHeight;
        int offsetX = Math.Max(0, (scaledWidth - targetSize) / 2);
        int offsetY = Math.Max(0, (scaledHeight - targetSize) / 2);
        int cropWidth = Math.Min(targetSize, scaledWidth);
        int cropHeight = Math.Min(targetSize, scaledHeight);

        var cropped = new CroppedBitmap(scaled, new System.Windows.Int32Rect(offsetX, offsetY, cropWidth, cropHeight));
        cropped.Freeze();
        return cropped;
    }

    private static void SavePng(BitmapSource source, string outputPath)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        encoder.Save(stream);
    }
}