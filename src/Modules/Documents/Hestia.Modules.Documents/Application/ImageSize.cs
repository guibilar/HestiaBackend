using System.Buffers.Binary;
using SkiaSharp;

namespace Hestia.Modules.Documents.Application;

/// <summary>
/// The size in pixels of an image file, read from its header without decoding it. A small file can say that it is a
/// huge image (a "decompression bomb"): a 300 KB PNG of 50,000 × 50,000 pixels needs 10 GB once decoded. Documents
/// refuses an image over <see cref="DocumentsOptions.MaxImageMegapixels"/> at upload, and the thumbnails and the OCR
/// check again before they decode a file.
/// </summary>
public static class ImageSize
{
    /// <summary>The number of pixels of the image, or null when the type is not an image or the size cannot be read.</summary>
    public static long? PixelsOf(string path, string contentType)
    {
        try
        {
            switch (contentType)
            {
                case FileTypes.Jpeg or FileTypes.Png or FileTypes.Webp:
                    using (var codec = SKCodec.Create(path))
                    {
                        return codec is null ? null : (long)codec.Info.Width * codec.Info.Height;
                    }
                case FileTypes.Heic:
                    return HeifPixels(File.ReadAllBytes(path));
                default:
                    return null;
            }
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>True when the file is an image larger than <paramref name="maxPixels"/>.</summary>
    public static bool IsTooLarge(string path, string contentType, long maxPixels) => PixelsOf(path, contentType) > maxPixels;

    /// <summary>
    /// The largest size in the <c>ispe</c> (image spatial extents) boxes of a HEIF file: the whole image and each of its
    /// tiles has one. Null when there is none.
    /// </summary>
    public static long? HeifPixels(ReadOnlySpan<byte> content)
    {
        long? largest = null;
        // An ispe box: size (4), "ispe" (4), version and flags (4), width (4), height (4).
        var start = 0;
        while (start < content.Length)
        {
            var found = content[start..].IndexOf("ispe"u8);
            if (found < 0)
            {
                break;
            }
            var at = start + found;
            if (at + 4 + 4 + 8 <= content.Length)
            {
                var width = BinaryPrimitives.ReadUInt32BigEndian(content.Slice(at + 8, 4));
                var height = BinaryPrimitives.ReadUInt32BigEndian(content.Slice(at + 12, 4));
                var pixels = (long)width * height;
                if (largest is null || pixels > largest)
                {
                    largest = pixels;
                }
            }
            start = at + 4;
        }
        return largest;
    }
}
