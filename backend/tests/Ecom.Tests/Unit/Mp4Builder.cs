using System.Text;

namespace Ecom.Tests.Unit;

/// <summary>Builds tiny but structurally valid MP4/MOV files (ftyp, moov with mvhd, mdat) with a chosen length, for the review upload tests.</summary>
public static class Mp4Builder
{
    private static byte[] Be32(long v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
    private static byte[] Be64(long v) => Be32(v >> 32).Concat(Be32(v & 0xFFFFFFFF)).ToArray();
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Box(string type, params byte[][] parts)
    {
        var body = parts.SelectMany(p => p).ToArray();
        return Be32(8 + body.Length).Concat(Ascii(type)).Concat(body).ToArray();
    }

    /// <param name="seconds">The movie length written in the mvhd header (time scale 1000).</param>
    /// <param name="version">0 = 32-bit times, 1 = 64-bit times.</param>
    /// <param name="moovLast">Phones and editors often write the movie box after the media data.</param>
    /// <param name="brand">"isom"/"mp42" for MP4, "qt  " for a QuickTime MOV.</param>
    public static byte[] Create(double seconds, int version = 0, bool moovLast = false, string brand = "isom")
    {
        var duration = (long)Math.Round(seconds * 1000);
        var mvhdBody = version == 0
            ? new byte[] { 0, 0, 0, 0 }.Concat(Be32(0)).Concat(Be32(0)).Concat(Be32(1000)).Concat(Be32(duration)).Concat(new byte[80]).ToArray()
            : new byte[] { 1, 0, 0, 0 }.Concat(Be64(0)).Concat(Be64(0)).Concat(Be32(1000)).Concat(Be64(duration)).Concat(new byte[80]).ToArray();
        var ftyp = Box("ftyp", Ascii(brand), Be32(512), Ascii("isom"));
        var moov = Box("moov", Box("mvhd", mvhdBody));
        var mdat = Box("mdat", new byte[2000]);
        return moovLast ? ftyp.Concat(mdat).Concat(moov).ToArray() : ftyp.Concat(moov).Concat(mdat).ToArray();
    }

    /// <summary>A HEIC-like file: starts with an ftyp box but holds no movie (it is a picture, not a video).</summary>
    public static byte[] FakeHeic() =>
        Box("ftyp", Ascii("heic"), Be32(0), Ascii("mif1")).Concat(Box("meta", new byte[64])).Concat(Box("mdat", new byte[500])).ToArray();

    public static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };
    public static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52 };
}
