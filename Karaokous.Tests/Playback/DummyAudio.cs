using static SDL2.SDL;

namespace Karaokous.Tests;

/// <summary>Keeps the real SDL clock and queue without sending sound to an output device.</summary>
internal sealed class DummyAudio : IDisposable
{
    public DummyAudio()
    {
        SDL_SetMainReady();
        SDL_SetHint("SDL_AUDIODRIVER", "dummy");
        Assert.Equal(0, SDL_Init(SDL_INIT_AUDIO));
    }

    public void Dispose() => SDL_Quit();
}
