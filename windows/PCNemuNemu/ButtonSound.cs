using System.Diagnostics;
using System.IO;
using System.Media;

namespace PCNemuNemu;

internal static class ButtonSound
{
    private static readonly SoundPlayer Player = new(
        Path.Combine(AppContext.BaseDirectory, "Assets", "ButtonClick.wav"));

    public static void Play(bool finishBeforeExit = false)
    {
        try
        {
            if (finishBeforeExit)
                Player.PlaySync();
            else
                Player.Play();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
        {
            // A missing or unreadable effect must not block the button's action.
            Debug.WriteLine($"Could not play button sound: {ex.Message}");
        }
    }
}
