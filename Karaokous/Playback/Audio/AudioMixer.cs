using static Karaokous.AudioStream;

namespace Karaokous;

/// <summary>
/// Combines backing, optional vocals and guide tone in place on the audio reader thread.
/// </summary>
/// <param name="settings">Active profile and playback preferences.</param>
/// <param name="part">Optional singer supplying guide pitches.</param>
/// <param name="mode">Playback context used to select the volume control.</param>
internal sealed class AudioMixer(Settings settings, Part? part, AudioMode mode = AudioMode.Performance)
{
    readonly Syllable[] notes = part?.Lines.SelectMany(line => line.Notes).ToArray() ?? [];
    double gain;
    int noteIndex;

    /// <summary>
    /// Applies the current effects and volume to interleaved stereo frames with a short gain
    /// ramp.
    /// </summary>
    /// <param name="audio">Backing samples, overwritten with the mixed output.</param>
    /// <param name="vocals">Aligned vocal samples, or an empty span when using a complete mix.</param>
    /// <param name="level">Linear gain for the recording before the volume control.</param>
    /// <param name="start">Lyric time in seconds at the first frame of the block.</param>
    /// <param name="guide">Whether to add a guide tone for the selected part.</param>
    public void Mix(Span<float> audio, ReadOnlySpan<float> vocals, double level, double start, bool guide)
    {
        // A seek or gap change can move the guide back to a previous note.
        while (noteIndex > 0 && notes[noteIndex - 1].End >= start)
            noteIndex--;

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

            double time = start + i / (double)Rate;

            if (mode == AudioMode.Menu)
            {
                const double fadeSeconds = .5;
                double fade = Math.Min(1, time / fadeSeconds);
                left *= fade;
                right *= fade;
            }

            while (noteIndex < notes.Length && notes[noteIndex].End < time)
                noteIndex++;

            if (guide && noteIndex < notes.Length && notes[noteIndex].Pitch != null && notes[noteIndex].Start <= time)
            {
                double tone = GuideSample(notes[noteIndex], time);
                left += tone;
                right += tone;
            }

            // Ease volume changes to avoid clicks, then clip to SDL's float range.
            gain += .005 * (targetGain - gain);
            audio[sample] = (float)Math.Clamp(left * gain, -1, 1);
            audio[sample + 1] = (float)Math.Clamp(right * gain, -1, 1);
        }
    }

    /// <summary>Computes the guide tone for one note at the supplied song time.</summary>
    /// <param name="note">Pitched syllable being played.</param>
    /// <param name="time">Lyric time in seconds.</param>
    /// <returns>Guide tone sample at the requested time.</returns>
    static double GuideSample(Syllable note, double time)
    {
        // Pitch 33 is A440 in the chart. Fade for 10 ms at both ends.
        double frequency = 440 * Math.Pow(2, (note.Pitch.GetValueOrDefault() - 33) / 12);
        double envelope = Math.Min(1, 100 * Math.Min(time - note.Start, note.End - time));

        return .18 * envelope * Math.Sin(Math.Tau * frequency * (time - note.Start));
    }
}
