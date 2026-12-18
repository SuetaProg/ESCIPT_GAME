using System.IO;
using ChessGame.Core.Services.Audio;
using NAudio.Wave;

namespace ChessGame.App.Services;

public sealed class NAudioAudioService : IAudioService, IDisposable
{
    private readonly string _audioFolder;
    private readonly object _sync = new();

    private WaveOutEvent? _musicOutput;
    private AudioFileReader? _musicReader;
    private LoopStream? _musicLoop;

    private bool _musicEnabled;
    private bool _effectsEnabled = true;
    private float _musicVolume = 0.5f;
    private float _effectsVolume = 0.8f;

    public NAudioAudioService(string? audioFolder = null)
    {
        _audioFolder = audioFolder ?? Path.Combine(AppContext.BaseDirectory, "Assets", "Audio");
    }

    public void PlayMove() => PlayEffect("move.wav");
    public void PlayCapture() => PlayEffect("capture.wav");
    public void PlayCheck() => PlayEffect("check.wav");
    public void PlayInvalidClick() => PlayEffect("invalid.wav");
    public void PlayGameOver() => PlayEffect("game_over.wav");

    public void SetMusicEnabled(bool enabled)
    {
        lock (_sync)
        {
            _musicEnabled = enabled;
            if (enabled) StartMusicCore(); else StopMusicCore();
        }
    }

    public void SetEffectsEnabled(bool enabled)
    {
        lock (_sync) _effectsEnabled = enabled;
    }

    public void SetMusicVolume(float volume)
    {
        lock (_sync)
        {
            _musicVolume = Math.Clamp(volume, 0f, 1f);
            if (_musicOutput is not null) _musicOutput.Volume = _musicVolume;
        }
    }

    public void SetEffectsVolume(float volume)
    {
        lock (_sync) _effectsVolume = Math.Clamp(volume, 0f, 1f);
    }

    private void StartMusicCore()
    {
        if (_musicOutput is not null) return;
        string path = Path.Combine(_audioFolder, "music.mp3");
        if (!File.Exists(path)) return;
        try
        {
            _musicReader = new AudioFileReader(path);
            _musicLoop = new LoopStream(_musicReader);
            _musicOutput = new WaveOutEvent { Volume = _musicVolume };
            _musicOutput.Init(_musicLoop);
            _musicOutput.Play();
        }
        catch
        {
            StopMusicCore();
        }
    }

    private void StopMusicCore()
    {
        _musicOutput?.Stop();
        _musicOutput?.Dispose();
        _musicOutput = null;
        if (_musicLoop is not null)
        {
            _musicLoop.Dispose(); //disposing и _musicReader внутри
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
            // Новый экземпляр на каждое воспроизведение — звуки могут накладываться
            var reader = new AudioFileReader(path) { Volume = volume };
            var output = new WaveOutEvent();
            output.PlaybackStopped += (_, _) => { output.Dispose(); reader.Dispose(); };
            output.Init(reader);
            output.Play();
        }
        catch { /* звук не критичен для игры */ }
    }

    public void Dispose()
    {
        lock (_sync) StopMusicCore();
    }
}