using System.Text;

namespace Ecom.Api.Reviews;

/// <summary>A video the review form accepted: how it is stored and served, and its real length.</summary>
public sealed record VideoInfo(string Extension, string ContentType, double Seconds);

/// <summary>
/// Reads what an uploaded review file really is from its bytes, never from the file name or the type the browser claims.
/// Photos: JPEG, PNG, WebP. Videos: MP4 or QuickTime (MOV), whose length is read from the movie header, so a 15 second limit
/// cannot be dodged by lying in the form.
/// </summary>
public static class MediaProbe
{
    public static (string Ext, string Type)? SniffImage(byte[] h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return (".jpg", "image/jpeg");
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return (".png", "image/png");
        if (h.Length >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return (".webp", "image/webp");
        return null;
    }

    /// <summary>True when the first bytes look like an MP4/MOV file (an "ftyp" box right at the start).</summary>
    public static bool LooksLikeVideo(byte[] h) =>
        h.Length >= 12 && h[4] == 'f' && h[5] == 't' && h[6] == 'y' && h[7] == 'p';

    /// <summary>
    /// The video's type and length, or null when the stream is not an MP4/MOV file or its length cannot be read
    /// (a truncated or unusual file is refused rather than guessed at). The stream must be seekable.
    /// </summary>
    public static VideoInfo? ReadVideo(Stream s)
    {
        if (!s.CanSeek || s.Length < 16) return null;
        try
        {
            s.Position = 0;
            var head = ReadBytes(s, 12);
            if (!LooksLikeVideo(head)) return null;
            var brand = Encoding.ASCII.GetString(head, 8, 4);
            var seconds = FindMovieSeconds(s, 0, s.Length, 0);
            if (seconds is not { } sec || double.IsNaN(sec) || sec <= 0) return null;
            return brand == "qt  " ? new VideoInfo(".mov", "video/quicktime", sec) : new VideoInfo(".mp4", "video/mp4", sec);
        }
        catch (EndOfStreamException) { return null; }
    }

    /// <summary>Walks the box tree: moov (top level) holds mvhd, which has the time scale and the duration. moov may come after mdat.</summary>
    private static double? FindMovieSeconds(Stream s, long start, long end, int depth)
    {
        var pos = start;
        while (pos + 8 <= end)
        {
            s.Position = pos;
            var h = ReadBytes(s, 8);
            ulong size = U32(h, 0);
            var type = Encoding.ASCII.GetString(h, 4, 4);
            long header = 8;
            if (size == 1) { size = U64(ReadBytes(s, 8), 0); header = 16; }
            else if (size == 0) size = (ulong)(end - pos);    // the box runs to the end of the file
            if (size < (ulong)header || size > (ulong)(end - pos)) return null;   // broken or cut-off file
            var bodyStart = pos + header;
            var bodyEnd = pos + (long)size;

            if (depth == 0 && type == "moov")
            {
                var inner = FindMovieSeconds(s, bodyStart, bodyEnd, 1);
                if (inner is not null) return inner;
            }
            else if (depth == 1 && type == "mvhd")
            {
                s.Position = bodyStart;
                var version = ReadBytes(s, 1)[0];
                s.Position = bodyStart + 4;                       // version (1) + flags (3)
                if (version == 1)
                {
                    var b = ReadBytes(s, 28);                      // created 8, modified 8, time scale 4, duration 8
                    var scale = U32(b, 16);
                    return scale == 0 ? null : (double)U64(b, 20) / scale;
                }
                else
                {
                    var b = ReadBytes(s, 16);                      // created 4, modified 4, time scale 4, duration 4
                    var scale = U32(b, 8);
                    return scale == 0 ? null : (double)U32(b, 12) / scale;
                }
            }
            pos = bodyEnd;
        }
        return null;
    }

    private static byte[] ReadBytes(Stream s, int count)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = s.Read(buffer, read, count - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
        return buffer;
    }

    private static uint U32(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
    private static ulong U64(byte[] b, int o) => ((ulong)U32(b, o) << 32) | U32(b, o + 4);
}
