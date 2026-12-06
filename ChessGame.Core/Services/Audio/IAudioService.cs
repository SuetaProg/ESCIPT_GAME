namespace ChessGame.Core.Services.Audio;

public interface IAudioService
{
    void PlayMove();
    void PlayCapture();
    void PlayCheck();
    void PlayInvalidClick();
    void PlayGameOver();
}
