using System.IO;
using ChessGame.Core.Services.Audio;
using NAudio.Wave;

namespace ChessGame.App.Services;

public sealed class NAudioService : IAudioService, IDisposable
{
    private static readonly string[] MusicCandidates = ["music.mp3", "beating_heart.mp3"];

    private readonly string _audioFolder;
    private readonly object _sync = new();

    private WaveOutEvent? _musicOutput;
    private AudioFileReader? _musicReader;
    private LoopStream? _musicLoop;

    private bool _effectsEnabled = true;
    private float _musicVolume = 0.5f;
    private float _effectsVolume = 0.8f;

    public NAudioService(string? audioFolder = null)
    {
        _audioFolder = audioFolder ?? Path.Combine(AppContext.BaseDirectory, "Assets", "Audio");
    }

    public void PlayMove() => PlayEffect("piece_placing.mp3");
    public void PlayCapture() => PlayEffect("piece_beating.mp3");
    public void PlayCheck() => PlayEffect("chad_alert.mp3");
    public void PlayInvalidClick() => PlayEffect("angry.mp3");
    public void PlayGameOver() => PlayEffect("end_game.mp3");
    public void PlayGameStart() => PlayEffect("start_game.mp3");
    public void PlayPromotion() => PlayEffect("zamena_peschki.mp3");
    public void PlayWin() => PlayEffect("win.mp3");
    public void PlayLose() => PlayEffect("crowd_laughter.mp3");
    public void PlayMenuClick() => PlayEffect("option_in_menu.mp3");
    public void PlayRoleReveal() => PlayEffect("among-us-role-reveal-sound.mp3");
    public void PlayCastling() => PlayEffect("hehehe.mp3");
    public void PlayWow() => PlayEffect("omgwow.mp3");
    public void PlayQueenLost() => PlayEffect("oh-my-god-my-shayla.mp3");
    public void PlayRookLost() => PlayEffect("oh_my_god_meme.mp3");
    public void PlayThinking() => PlayEffect("Zadumalsa.mp3");
    public void PlayMockLaugh() => PlayEffect("single_laughter.mp3");
    public void PlayWaiting() => PlayEffect("a-few-moments-later-sponge-bob-sfx-fun.mp3");

    public void SetMusicEnabled(bool enabled)
    {
        lock (_sync)
        {
            if (enabled) StartMusicCore(); else StopMusicCore();
        }
    }

    public void SetEffectsEnabled(bool enabled) { lock (_sync) _effectsEnabled = enabled; }

    public void SetMusicVolume(float volume)
    {
        lock (_sync)
        {
            _musicVolume = Math.Clamp(volume, 0f, 1f);
            if (_musicOutput is not null) _musicOutput.Volume = _musicVolume;
        }
    }

    public void SetEffectsVolume(float volume) { lock (_sync) _effectsVolume = Math.Clamp(volume, 0f, 1f); }

    private void StartMusicCore()
    {
        if (_musicOutput is not null) return;
        string? path = MusicCandidates
            .Select(f => Path.Combine(_audioFolder, f))
            .FirstOrDefault(File.Exists);
        if (path is null) return;
        try
        {
            _musicReader = new AudioFileReader(path);
            _musicLoop = new LoopStream(_musicReader);
            _musicOutput = new WaveOutEvent { Volume = _musicVolume };
            _musicOutput.Init(_musicLoop);
            _musicOutput.Play();
        }
        catch { StopMusicCore(); }
    }

    private void StopMusicCore()
    {
        _musicOutput?.Stop();
        _musicOutput?.Dispose();
        _musicOutput = null;
        if (_musicLoop is not null)
        {
            _musicLoop.Dispose();
            _musicLoop = null;
            _musicReader = null;
        }
        else
        {
            _musicReader?.Dispose();
            _musicReader = null;
        }
    }

    private void PlayEffect(string fileName)
    {
        bool enabled; float volume;
        lock (_sync) { enabled = _effectsEnabled; volume = _effectsVolume; }
        if (!enabled || volume <= 0f) return;

        string path = Path.Combine(_audioFolder, fileName);
        if (!File.Exists(path)) return;
        try
        {
            var reader = new AudioFileReader(path) { Volume = volume };
            var output = new WaveOutEvent();
            output.PlaybackStopped += (_, _) => { output.Dispose(); reader.Dispose(); };
            output.Init(reader);
            output.Play();
        }
        catch { }
    }

    public void Dispose() { lock (_sync) StopMusicCore(); }
}