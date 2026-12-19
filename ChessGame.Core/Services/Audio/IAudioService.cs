namespace ChessGame.Core.Services.Audio;

public interface IAudioService
{
    void PlayMove();
    void PlayCapture();
    void PlayCheck();
    void PlayInvalidClick();
    void PlayGameOver();
    void PlayGameStart();
    void PlayPromotion();
    void PlayWin();
    void PlayLose();
    void PlayMenuClick();

    void SetMusicEnabled(bool enabled);
    void SetEffectsEnabled(bool enabled);
    void SetMusicVolume(float volume);
    void SetEffectsVolume(float volume);
}