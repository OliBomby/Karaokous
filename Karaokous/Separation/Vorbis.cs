using OggVorbisEncoder;
using System.Runtime.InteropServices;

namespace Karaokous;

// The worker produces stereo interleaved floats. Encode a block at a time
// so exports use the same Vorbis quality and tags on every platform.
internal static class Vorbis
{
    public static void Encode(string pcm, string destination, Loudness.Level level, CancellationToken token)
    {
        using var input = File.OpenRead(pcm);
        using var output = new FileStream(destination, FileMode.CreateNew);
        var format = VorbisInfo.InitVariableBitRate(2, 44100, .6f);
        var encoder = ProcessingState.Create(format);
        var stream = new OggStream(Random.Shared.Next());
        var tags = new Comments();
        tags.AddTag("REPLAYGAIN_TRACK_GAIN", FormattableString.Invariant($"{level.Db:F2} dB"));
        tags.AddTag("REPLAYGAIN_TRACK_PEAK", FormattableString.Invariant($"{level.Peak:F8}"));

        void Flush(bool force)
        {
            while (stream.PageOut(out var page, force))
            {
                output.Write(page.Header);
                output.Write(page.Body);
            }
        }

        stream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(format));
        stream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(tags));
        stream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(format));
        Flush(true);

        const int block = 4096;
        float[][] channels = [new float[block], new float[block]];

        // Version 1.2.2 uses the first half-window for pre-extrapolation.
        // Reserve those samples so the encoder retains frame zero.
        encoder.WriteData(channels, 1024);

        var samples = new float[block * 2];
        var bytes = MemoryMarshal.AsBytes(samples.AsSpan());
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = input.ReadAtLeast(bytes, bytes.Length, false);
            if (read % 8 != 0) throw new InvalidDataException("Incomplete stereo frame");
            int count = read / 8;
            for (int i = 0; i < count; i++)
            {
                channels[0][i] = samples[2 * i];
                channels[1][i] = samples[2 * i + 1];
            }

            if (count == 0) encoder.WriteEndOfStream();
            else encoder.WriteData(channels, count);
            while (encoder.PacketOut(out var packet)) stream.PacketIn(packet);
            Flush(count == 0);
            if (count == 0) break;
        }
    }
}
