using System.Runtime.InteropServices;
using System.Threading.Channels;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// One reusable, pinned BGRA buffer. A skipped frame goes straight back to the decoder.
/// Displayed frames stay borrowed until Skia releases the last image reference.
/// </summary>
internal sealed class VideoFrame(int width, int height, ChannelWriter<VideoFrame> pool)
{
    public byte[] Pixels { get; } = GC.AllocateArray<byte>(width * height * 4, pinned: true);

    /// <summary>Returns the buffer to the decoder once its final consumer is finished.</summary>
    public void Recycle() => pool.TryWrite(this);

    /// <summary>Wraps the pinned buffer without copying it. The caller must dispose the returned image.</summary>
    public unsafe StageImage BorrowImage()
    {
        // Most recordings are opaque. Let Skia skip alpha conversion and blending in that case.
        var bgra = MemoryMarshal.Cast<byte, uint>(Pixels);
        bool transparent = bgra.ContainsAnyInRange(0u, 0xfeffffffu);
        var alpha = transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque;
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, alpha);

        fixed (byte* address = Pixels)
            return new StageImage(info, (nint)address, (_, _) => Recycle());
    }
}
