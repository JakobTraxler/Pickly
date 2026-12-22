namespace UltraFastRawCuller.Core.Models;

/// <summary>Ein dekodiertes Vorschaubild als rohe BGRA-Pixel (UI-unabhängig).</summary>
public sealed class DecodedImage
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] BgraPixels { get; init; } = Array.Empty<byte>();

    public int Stride => Width * 4;
}
