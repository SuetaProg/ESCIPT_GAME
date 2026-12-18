namespace ChessGame.Core.Services.Audio;

public interface IAudioService
{
    void PlayMove();
    void PlayCapture();
    void PlayCheck();
    void PlayInvalidClick();
    void PlayGameOver();

    void SetMusicEnabled(bool enabled);
    void SetEffectsEnabled(bool enabled);
    void SetMusicVolume(float volume);   // 0..1
    void SetEffectsVolume(float volume); // 0..1
}