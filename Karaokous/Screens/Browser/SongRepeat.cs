using System.Diagnostics;

namespace Karaokous;

/// <summary>One held arrow, independent of the operating system's key repeat settings.</summary>
internal sealed class SongRepeat(Key key)
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    int repeats;
    double last;

    public Key Key => key;

    public bool Due() => Due(clock.Elapsed.TotalSeconds);

    /// <summary>Repeat at most once per frame, preserving the fractional remainder.</summary>
    internal bool Due(double elapsed)
    {
        // Match performous-rs up to one song per rendered frame.
        double delay = 2d / (10 + repeats);
        if (elapsed - last < delay)
            return false;

        // Don't queue a burst of missed steps after a stall.
        last = elapsed - last - delay > .05 ? elapsed : last + delay;
        repeats++;
        return true;
    }
}
