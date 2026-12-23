using System.Globalization;
using System.Text;

namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Aufnahmedaten eines Fotos (alles optional).</summary>
public sealed record PhotoMetadata
{
    public DateTime? CaptureTime { get; init; }
    public string Camera { get; init; } = "";
    public string Lens { get; init; } = "";
    public double? ExposureSeconds { get; init; }
    public double? Aperture { get; init; }
    public int? Iso { get; init; }
    public double? FocalLength { get; init; }
    public double? ExposureBias { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public string ExposureText => ExposureSeconds switch
    {
        null or <= 0 => "",
        < 0.3 => $"1/{Math.Round(1 / ExposureSeconds.Value)} s",
        _ => ExposureSeconds.Value.ToString("0.#", De) + " s",
    };

    public string ApertureText => Aperture is > 0 ? "f/" + Aperture.Value.ToString("0.#", De) : "";
    public string IsoText => Iso is > 0 ? "ISO " + Iso : "";
    public string FocalText => FocalLength is > 0 ? Math.Round(FocalLength.Value) + " mm" : "";
    public string BiasText => ExposureBias is { } b && Math.Abs(b) >= 0.05 ? b.ToString("+0.#;−0.#", De) + " EV" : "";
    public string TimeText => CaptureTime?.ToString("dddd, d. MMMM yyyy · HH:mm:ss", De) ?? "";
    public string SizeText => Width > 0 && Height > 0
        ? $"{Width} × {Height} ({(Width * (double)Height / 1e6).ToString("0", De)} MP)" : "";
}

/// <summary>Liest die Aufnahmedaten direkt aus den Datei-Köpfen (wenige KB pro Datei).</summary>
public static class MetadataReader
{
    public static PhotoMetadata? Read(string path)
    {
        try
        {
            using var reader = new FileByteReader(path);
            return Read(reader);
        }
        catch
        {
            return null;
        }
    }

    internal static PhotoMetadata? Read(IByteReader r)
    {
        Span<byte> head = stackalloc byte[16];
        if (!r.Read(0, head))
            return null;

        var tags = new Tags();
        if (head[0] == 0xFF && head[1] == 0xD8)
            ReadJpeg(r, 0, tags);
        else if (head.SequenceEqual("FUJIFILMCCD-RAW "u8))
        {
            if (r.TryU32(84, true, out uint offset))
                ReadJpeg(r, offset, tags);
        }
        else if (head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p')
        {
            foreach (IByteReader block in EmbeddedJpegLocator.Cr3MetadataBlocks(r))
                ReadTiff(block, tags);
        }
        else
        {
            ReadTiff(r, tags);
        }
        return tags.Any ? tags.Build() : null;
    }

    private static void ReadJpeg(IByteReader r, long start, Tags tags)
    {
        Span<byte> id = stackalloc byte[6];
        long pos = start + 2;
        for (int guard = 0; guard < 64; guard++)
        {
            if (!r.TryU16(pos, true, out ushort marker) || (marker & 0xFF00) != 0xFF00 || marker == 0xFFDA ||
                !r.TryU16(pos + 2, true, out ushort length) || length < 2)
                return;
            if (marker == 0xFFE1 && r.Read(pos + 4, id) && id.SequenceEqual("Exif\0\0"u8))
            {
                ReadTiff(new SubByteReader(r, pos + 10, length - 8), tags);
                return;
            }
            pos += 2 + length;
        }
    }

    private static void ReadTiff(IByteReader r, Tags tags)
    {
        if (!TiffParser.TryReadHeader(r, out bool be, out uint ifd0))
            return;
        long exif = ReadIfd(r, ifd0, be, tags);
        if (exif > 0 && exif < r.Length)
            ReadIfd(r, exif, be, tags);
    }

    /// <summary>Ein IFD lesen; liefert den Zeiger auf das EXIF-IFD (0 = keins).</summary>
    private static long ReadIfd(IByteReader r, long ifd, bool be, Tags tags)
    {
        long exif = 0;
        if (!r.TryU16(ifd, be, out ushort count) || count > 1024)
            return 0;
        for (int i = 0; i < count; i++)
        {
            long e = ifd + 2 + i * 12L;
            if (!r.TryU16(e, be, out ushort tag) || !r.TryU16(e + 2, be, out ushort type) || !r.TryU32(e + 4, be, out uint n))
                break;
            switch (tag)
            {
                case 0x010F: tags.Make ??= Ascii(r, e, n, be); break;
                case 0x0110: tags.Model ??= Ascii(r, e, n, be); break;
                case 0x0132: tags.Modified ??= Ascii(r, e, n, be); break;
                case 0x8769: exif = Number(r, e, type, be) ?? 0; break;
                case 0x829A: tags.Exposure ??= Rational(r, e, type, be); break;
                case 0x829D: tags.FNumber ??= Rational(r, e, type, be); break;
                case 0x8827: tags.Iso ??= (int?)Number(r, e, type, be); break;
                case 0x8832: tags.IsoLong ??= (int?)Number(r, e, type, be); break;
                case 0x9003: tags.Original ??= Ascii(r, e, n, be); break;
                case 0x9291: tags.SubSec ??= Ascii(r, e, n, be); break;
                case 0x9204: tags.Bias ??= Rational(r, e, type, be); break;
                case 0x920A: tags.Focal ??= Rational(r, e, type, be); break;
                case 0xA002: tags.Width ??= (int?)Number(r, e, type, be); break;
                case 0xA003: tags.Height ??= (int?)Number(r, e, type, be); break;
                case 0xA434: tags.Lens ??= Ascii(r, e, n, be); break;
            }
        }
        return exif;
    }

    private static long? Number(IByteReader r, long entry, ushort type, bool be) => type switch
    {
        3 => r.TryU16(entry + 8, be, out ushort s) ? s : null,
        4 or 9 or 13 => r.TryU32(entry + 8, be, out uint l) ? l : null,
        _ => null,
    };

    private static double? Rational(IByteReader r, long entry, ushort type, bool be)
    {
        if (type is not (5 or 10) || !r.TryU32(entry + 8, be, out uint at) ||
            !r.TryU32(at, be, out uint a) || !r.TryU32(at + 4, be, out uint b) || b == 0)
            return null;
        return type == 10 ? (int)a / (double)(int)b : a / (double)b;
    }

    private static string? Ascii(IByteReader r, long entry, uint count, bool be)
    {
        if (count == 0 || count > 256)
            return null;
        long at = entry + 8;
        if (count > 4)
        {
            if (!r.TryU32(entry + 8, be, out uint pointer))
                return null;
            at = pointer;
        }
        var bytes = new byte[count];
        if (!r.Read(at, bytes))
            return null;
        string text = Encoding.UTF8.GetString(bytes);
        int end = text.IndexOf('\0');
        text = (end >= 0 ? text[..end] : text).Trim();
        return text.Length == 0 ? null : text;
    }

    private sealed class Tags
    {
        public string? Make, Model, Modified, Original, SubSec, Lens;
        public double? Exposure, FNumber, Bias, Focal;
        public int? Iso, IsoLong, Width, Height;

        public bool Any => Model is not null || Original is not null || Exposure is not null || Modified is not null;

        public PhotoMetadata Build() => new()
        {
            CaptureTime = Time(Original, SubSec) ?? Time(Modified, null),
            Camera = CameraName(Make, Model),
            Lens = Lens is null || Lens.All(c => c is '-' or ' ') ? "" : Lens,
            ExposureSeconds = Exposure,
            Aperture = FNumber,
            Iso = Iso is > 0 and < 65535 ? Iso : IsoLong ?? Iso,
            FocalLength = Focal,
            ExposureBias = Bias,
            Width = Width ?? 0,
            Height = Height ?? 0,
        };

        private static DateTime? Time(string? text, string? subSec)
        {
            if (text is null || !DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t))
                return null;
            if (subSec is not null && double.TryParse("0." + subSec, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double part))
                t = t.AddSeconds(part);
            return t;
        }

        private static string CameraName(string? make, string? model)
        {
            if (model is null)
                return make ?? "";
            string brand = (make ?? "").Split(' ')[0];
            brand = brand.Length > 3 ? brand[..1] + brand[1..].ToLowerInvariant() : brand;
            return brand.Length == 0 || model.StartsWith(brand, StringComparison.OrdinalIgnoreCase) ? model : $"{brand} {model}";
        }
    }
}
