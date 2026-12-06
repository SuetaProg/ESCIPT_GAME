using System.Media;
using ChessGame.Core.Services.Audio;

namespace ChessGame.App.Services;

public sealed class WpfAudioService : IAudioService
{
    public void PlayMove() => PlaySafe(SystemSounds.Beep);
    public void PlayCapture() => PlaySafe(SystemSounds.Asterisk);
    public void PlayCheck() => PlaySafe(SystemSounds.Exclamation);
    public void PlayInvalidClick() => PlaySafe(SystemSounds.Hand);
    public void PlayGameOver() => PlaySafe(SystemSounds.Exclamation);

    private static void PlaySafe(SystemSound sound)
    {
        try { sound.Play(); } catch { }
    }
}
