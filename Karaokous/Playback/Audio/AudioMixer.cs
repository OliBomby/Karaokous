using static Karaokous.AudioStream;

namespace Karaokous;

/// <summary>
/// Combines backing and optional vocals in place on the audio reader thread.
/// </summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="mode">Playback context used to select the volume control.</param>
internal sealed class AudioMixer(Settings settings, AudioMode mode = AudioMode.Performance)
{
    double gain;

    /// <summary>
    /// Applies the current effects and volume to interleaved stereo frames with a short gain
    /// ramp.
    /// </summary>
    /// <param name="audio">Backing samples, overwritten with the mixed output.</param>
    /// <param name="vocals">Aligned vocal samples, or an empty span when using a complete mix.</param>
    /// <param name="level">Linear gain for the recording before the volume control.</param>
    /// <param name="start">Playback time in seconds at the first frame, used for the menu fade.</param>
    public void Mix(Span<float> audio, ReadOnlySpan<float> vocals, double level, double start)
    {
        int volume = mode == AudioMode.Performance ? settings.Volume : settings.MenuVolume;
        double targetGain = level * volume * .01;

        for (int i = 0; i < audio.Length / 2; i++)
        {
            int sample = i * 2;
            double left = audio[sample];
            double right = audio[sample + 1];

            if (settings.Suppress && mode != AudioMode.Menu)
                (left, right) = ((left - right) * .5, (right - left) * .5);

            if (!settings.MutedVocals && sample < vocals.Length)
            {
                left += vocals[sample];
                right += vocals[sample + 1];
            }

            if (mode == AudioMode.Menu)
            {
                const double fadeSeconds = .5;
                double time = start + i / (double)Rate;
                double fade = Math.Min(1, time / fadeSeconds);
                left *= fade;
                right *= fade;
            }

            // Ease volume changes to avoid clicks, then clip to SDL's float range.
            gain += .005 * (targetGain - gain);
            audio[sample] = (float)Math.Clamp(left * gain, -1, 1);
            audio[sample + 1] = (float)Math.Clamp(right * gain, -1, 1);
        }
    }
}
