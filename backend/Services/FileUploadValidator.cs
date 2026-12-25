using System.Text;
using Microsoft.AspNetCore.Http;

namespace FixoApi.Services;

public sealed record ValidatedUpload(
    byte[] Bytes,
    string ContentType,
    string Extension,
    string SafeFileName,
    bool IsImage);

/// <summary>
/// Central upload validator (BE-11): enforces size limit, detects file type from
/// magic bytes (ignoring client-supplied Content-Type/extension), chooses server
/// extension and MIME type, sanitizes display names, and strips JPEG/PNG EXIF/GPS
/// metadata without external dependencies.
/// </summary>
public static class FileUploadValidator
{
    public const long MaxFileBytes = 10 * 1024 * 1024; // 10 MB

    private static readonly string[] HeicBrands =
    [
        "heic", "heix", "hevc", "hevx", "mif1", "msf1", "heif"
    ];

    public static async Task<ValidatedUpload> ValidateAsync(
        IFormFile file,
        bool allowPdf,
        long maxBytes = MaxFileBytes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length <= 0)
            throw new ArgumentException("Uploaded file is empty.");
        if (file.Length > maxBytes)
            throw new ArgumentException($"File exceeds the {maxBytes / (1024 * 1024)} MB limit.");

        await using var ms = new MemoryStream((int)Math.Min(file.Length, maxBytes));
        await using var stream = file.OpenReadStream();
        await stream.CopyToAsync(ms, ct);
        return ValidateBytes(ms.ToArray(), file.FileName, allowPdf, maxBytes);
    }

    public static ValidatedUpload ValidateBytes(
        byte[] bytes,
        string? originalFileName,
        bool allowPdf,
        long maxBytes = MaxFileBytes)
    {
        if (bytes is null || bytes.Length == 0)
            throw new ArgumentException("Uploaded file is empty.");
        if (bytes.Length > maxBytes)
            throw new ArgumentException($"File exceeds the {maxBytes / (1024 * 1024)} MB limit.");

        var (contentType, extension, isImage) = DetectFromMagicBytes(bytes)
            ?? throw new ArgumentException(allowPdf
                ? "Unsupported file type. Upload a JPEG, PNG, WEBP, HEIC, or PDF file."
                : "Unsupported file type. Upload a JPEG, PNG, WEBP, or HEIC image.");

        if (!allowPdf && !isImage)
            throw new ArgumentException("PDF files are not allowed here. Upload a JPEG, PNG, WEBP, or HEIC image.");

        var cleanedBytes = contentType switch
        {
            "image/jpeg" => StripJpegExif(bytes),
            "image/png" => StripPngExif(bytes),
            _ => bytes
        };

        var safeName = SanitizeFileName(originalFileName, extension);
        return new ValidatedUpload(cleanedBytes, contentType, extension, safeName, isImage);
    }

    public static string SanitizeFileName(string? fileName, string fallbackExtension = ".bin")
    {
        var baseName = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(baseName))
            return $"upload{fallbackExtension}";

        var sb = new StringBuilder(Math.Min(baseName.Length, 100));
        foreach (var ch in baseName)
        {
            if (sb.Length >= 100) break;
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' or ' ')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        var cleaned = sb.ToString().Trim().TrimStart('.');
        return string.IsNullOrWhiteSpace(cleaned) ? $"upload{fallbackExtension}" : cleaned;
    }

    private static (string ContentType, string Extension, bool IsImage)? DetectFromMagicBytes(ReadOnlySpan<byte> b)
    {
        // JPEG: FF D8 FF
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return ("image/jpeg", ".jpg", true);

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (b.Length >= 8 &&
            b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
            return ("image/png", ".png", true);

        // WEBP: "RIFF" .... "WEBP"
        if (b.Length >= 12 &&
            b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F' &&
            b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P')
            return ("image/webp", ".webp", true);

        // HEIC / HEIF: ISO BMFF box "ftyp" at offset 4, known brand at offset 8..11
        if (b.Length >= 12 &&
            b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p')
        {
            var brand = Encoding.ASCII.GetString(b.Slice(8, 4));
            if (HeicBrands.Contains(brand, StringComparer.Ordinal))
                return ("image/heic", ".heic", true);
        }

        // PDF: "%PDF-"
        if (b.Length >= 5 &&
            b[0] == (byte)'%' && b[1] == (byte)'P' && b[2] == (byte)'D' && b[3] == (byte)'F' && b[4] == (byte)'-')
            return ("application/pdf", ".pdf", false);

        return null;
    }

    /// <summary>Strips APP1 (0xFFE1) Exif segments (which carry GPS/camera metadata) from JPEG.</summary>
    internal static byte[] StripJpegExif(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
            return bytes;

        using var outStream = new MemoryStream(bytes.Length);
        outStream.Write(bytes, 0, 2); // SOI

        var i = 2;
        while (i + 1 < bytes.Length)
        {
            if (bytes[i] != 0xFF)
            {
                // Unexpected structure; return original safely.
                return bytes;
            }

            // Skip fill 0xFF bytes
            while (i + 1 < bytes.Length && bytes[i + 1] == 0xFF) i++;
            if (i + 1 >= bytes.Length) break;

            var marker = bytes[i + 1];
            // SOS (0xDA) or EOI (0xD9): copy remainder verbatim
            if (marker == 0xDA || marker == 0xD9)
            {
                outStream.Write(bytes, i, bytes.Length - i);
                return outStream.ToArray();
            }

            // Standalone markers (RST0..RST7, TEM)
            if (marker is >= 0xD0 and <= 0xD7 || marker == 0x01)
            {
                outStream.Write(bytes, i, 2);
                i += 2;
                continue;
            }

            if (i + 3 >= bytes.Length) return bytes;
            var segLen = (bytes[i + 2] << 8) | bytes[i + 3];
            if (segLen < 2 || i + 2 + segLen > bytes.Length) return bytes;

            // Drop APP1 Exif segments ("Exif\0\0")
            var isExif = marker == 0xE1 && segLen >= 8 &&
                         bytes[i + 4] == (byte)'E' && bytes[i + 5] == (byte)'x' &&
                         bytes[i + 6] == (byte)'i' && bytes[i + 7] == (byte)'f' &&
                         bytes[i + 8] == 0 && bytes[i + 9] == 0;

            if (!isExif)
                outStream.Write(bytes, i, 2 + segLen);

            i += 2 + segLen;
        }

        return outStream.ToArray();
    }

    /// <summary>Strips eXIf chunks from PNG files.</summary>
    internal static byte[] StripPngExif(byte[] bytes)
    {
        if (bytes.Length < 8) return bytes;
        using var outStream = new MemoryStream(bytes.Length);
        outStream.Write(bytes, 0, 8); // PNG signature

        var i = 8;
        while (i + 12 <= bytes.Length)
        {
            var len = (bytes[i] << 24) | (bytes[i + 1] << 16) | (bytes[i + 2] << 8) | bytes[i + 3];
            if (len < 0 || i + 12L + len > bytes.Length) return bytes;

            var isExif = bytes[i + 4] == (byte)'e' && bytes[i + 5] == (byte)'X' &&
                         bytes[i + 6] == (byte)'I' && bytes[i + 7] == (byte)'f';

            var totalChunk = 12 + len;
            if (!isExif)
                outStream.Write(bytes, i, totalChunk);

            i += totalChunk;
        }

        return outStream.ToArray();
    }
}
