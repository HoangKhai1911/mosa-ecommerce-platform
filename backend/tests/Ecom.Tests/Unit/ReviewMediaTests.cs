using Ecom.Api.Reviews;
using Xunit;

namespace Ecom.Tests.Unit;

public sealed class ReviewMediaTests
{
    private static VideoInfo? Read(byte[] bytes)
    {
        using var s = new MemoryStream(bytes);
        return MediaProbe.ReadVideo(s);
    }

    [Theory]
    [InlineData(12.0)]
    [InlineData(14.9)]
    [InlineData(30.0)]
    public void The_video_length_is_read_from_the_movie_header(double seconds)
    {
        var v = Read(Mp4Builder.Create(seconds));
        Assert.NotNull(v);
        Assert.Equal(seconds, v!.Seconds, 3);
        Assert.Equal(".mp4", v.Extension);
        Assert.Equal("video/mp4", v.ContentType);
    }

    [Fact]
    public void Sixty_four_bit_headers_and_a_movie_box_after_the_media_data_are_understood()
    {
        Assert.Equal(9.5, Read(Mp4Builder.Create(9.5, version: 1))!.Seconds, 3);
        Assert.Equal(9.5, Read(Mp4Builder.Create(9.5, moovLast: true))!.Seconds, 3);
        Assert.Equal(9.5, Read(Mp4Builder.Create(9.5, version: 1, moovLast: true))!.Seconds, 3);
    }

    [Fact]
    public void A_quicktime_file_is_stored_as_mov()
    {
        var v = Read(Mp4Builder.Create(5, brand: "qt  "));
        Assert.Equal(".mov", v!.Extension);
        Assert.Equal("video/quicktime", v.ContentType);
    }

    [Fact]
    public void Files_that_are_not_playable_videos_are_refused()
    {
        Assert.Null(Read(Mp4Builder.FakeHeic()));                                  // an ftyp box, but a picture
        Assert.Null(Read(Mp4Builder.Jpeg.Concat(new byte[100]).ToArray()));        // not a video at all
        Assert.Null(Read(new byte[8]));                                            // too short
        var cut = Mp4Builder.Create(10, moovLast: true);
        Assert.Null(Read(cut[..(cut.Length - 1500)]));                             // cut off in the middle of the media data (the movie box is lost)
        Assert.Null(Read(Mp4Builder.Create(0)));                                   // a zero length movie
    }

    [Fact]
    public void A_box_that_claims_to_be_bigger_than_the_file_is_not_followed()
    {
        var bytes = Mp4Builder.Create(10);
        bytes[20] = 0x7F;           // the box after ftyp (20 bytes long) now claims to be about 2 GB
        Assert.Null(Read(bytes));
    }

    [Fact]
    public void Photos_are_recognised_by_their_first_bytes_not_by_name()
    {
        Assert.Equal((".jpg", "image/jpeg"), MediaProbe.SniffImage(Mp4Builder.Jpeg)!.Value);
        Assert.Equal((".png", "image/png"), MediaProbe.SniffImage(Mp4Builder.Png)!.Value);
        var webp = new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' };
        Assert.Equal((".webp", "image/webp"), MediaProbe.SniffImage(webp)!.Value);
        Assert.Null(MediaProbe.SniffImage(new byte[] { (byte)'<', (byte)'s', (byte)'v', (byte)'g', 0, 0, 0, 0, 0, 0, 0, 0 }));   // svg could carry scripts
        Assert.Null(MediaProbe.SniffImage(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0, 0, 0, 0, 0, 0 }));                    // gif is not accepted
        Assert.True(MediaProbe.LooksLikeVideo(Mp4Builder.Create(3)));
        Assert.False(MediaProbe.LooksLikeVideo(Mp4Builder.Png));
    }

    [Theory]
    [InlineData("Nguyễn Văn An", "N*** An")]
    [InlineData("An", "A***")]
    [InlineData("  Trần   Thị  Bích Ngọc ", "T*** Ngọc")]
    [InlineData("", "***")]
    [InlineData(null, "***")]
    public void Reviewers_are_shown_with_a_masked_name(string? name, string expected) =>
        Assert.Equal(expected, ReviewsService.MaskName(name));
}
