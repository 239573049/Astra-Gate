using System.Buffers;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Models;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Gif;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Webp;

namespace Astra.Gateway.Pipeline;

/// <summary>Outcome of compressing inline request images for a GitHub Copilot upstream call.</summary>
public readonly record struct ImageCompressionSummary(int CompressedCount, long BytesBefore, long BytesAfter);

/// <summary>
/// Compresses large inline base64 images inside requests headed for GitHub Copilot (whose vision endpoints enforce
/// a 5 MB per-image limit). Runs only for Copilot providers when enabled (<see cref="CopilotImageCompression"/>),
/// leaves small images untouched, and adapts quality and resolution to stay within the configured target ceiling.
/// </summary>
public static class CopilotImageCompressor
{
    /// <summary>Guard against decompression bombs (64 MP, matching WebP decoder limit).</summary>
    private const long MaxDecodedPixels = 67_108_864;

    /// <summary>Hard dimension cap of the VP8/WebP format.</summary>
    private const int WebpMaxDimension = 16_383;

    /// <summary>Minimum longest edge during adaptive dimension step-down.</summary>
    private const int AdaptiveMinDimension = 256;

    /// <summary>
    /// Fast, allocation-light check for pass-through requests: returns <c>true</c> only when compression is enabled
    /// for <paramref name="provider"/> and <paramref name="body"/> contains at least one inline base64 image large
    /// enough to trigger compression (so pool/binding failover knows to clone the request tree before mutating).
    /// </summary>
    public static bool MayRewrite(Provider provider, ApiProtocol protocol, JsonObject body)
    {
        if (CopilotImageCompression.For(provider) is not { Enabled: true } options)
            return false;
        var found = false;
        VisitImages(protocol, body, (_, base64, _) =>
        {
            if (!found && MightTrigger(base64.Length, options))
                found = true;
            return null;
        });
        return found;
    }

    /// <summary>
    /// Compresses eligible inline images in <paramref name="tree"/> in place for <paramref name="provider"/>.
    /// Non-Copilot providers or disabled configs are an immediate no-op.
    /// </summary>
    public static ImageCompressionSummary Apply(Provider provider, ApiProtocol protocol, JsonObject tree)
    {
        if (CopilotImageCompression.For(provider) is not { Enabled: true } options)
            return default;
        var count = 0;
        long before = 0;
        long after = 0;
        VisitImages(protocol, tree, (_, base64, _) =>
        {
            if (!MightTrigger(base64.Length, options))
                return null;
            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                return null;
            }
            if (CompressBytes(raw, options) is not { } result)
                return null;
            count++;
            before += raw.Length;
            after += result.Bytes.Length;
            return (result.MediaType, Convert.ToBase64String(result.Bytes));
        });
        return new ImageCompressionSummary(count, before, after);
    }

    /// <summary>
    /// Compresses raw image bytes according to <paramref name="options"/>. Returns <c>null</c> when the image is
    /// below the trigger threshold, cannot be decoded, or cannot be made smaller while already within target size.
    /// </summary>
    public static (byte[] Bytes, string MediaType)? CompressBytes(ReadOnlySpan<byte> raw, CopilotImageCompressionOptions options)
    {
        if (!options.Enabled || raw.Length == 0)
            return null;
        var thresholdBytes = options.ThresholdBytes;
        var targetMaxBytes = options.TargetMaxBytes;
        if (raw.Length < thresholdBytes && raw.Length <= targetMaxBytes)
            return null;

        var format = options.Format == CopilotImageCompression.FormatWebp
            ? CopilotImageCompression.FormatWebp
            : CopilotImageCompression.FormatJpeg;
        var mediaType = format == CopilotImageCompression.FormatWebp ? "image/webp" : "image/jpeg";

        if (!TryDecodeRgba(raw, options.MaxDimension, format == CopilotImageCompression.FormatWebp, out var pixels, out var width, out var height))
            return null;

        try
        {
            var currentPixels = pixels;
            var currentW = width;
            var currentH = height;
            byte[]? ownedResized = null;

            try
            {
                // Initial proactive downscale to MaxDimension (and WebP's 16383 limit when needed).
                var initialCap = options.MaxDimension > 0 ? options.MaxDimension : int.MaxValue;
                if (format == CopilotImageCompression.FormatWebp)
                    initialCap = Math.Min(initialCap, WebpMaxDimension);
                if (Math.Max(currentW, currentH) > initialCap)
                {
                    var (nextW, nextH) = FitDimensions(currentW, currentH, initialCap);
                    ownedResized = ResizeAreaRgba32(currentPixels, currentW, currentH, nextW, nextH);
                    currentPixels = ownedResized;
                    currentW = nextW;
                    currentH = nextH;
                }

                // Pass 1: encode at configured quality.
                var best = Encode(currentPixels, currentW, currentH, format, options.Quality);
                if (best is null) return null;

                // Phase 1: if still above target, step quality down.
                if (best.Length > targetMaxBytes)
                {
                    var q = options.Quality;
                    while (q > CopilotImageCompression.MinQuality && best.Length > targetMaxBytes)
                    {
                        q = Math.Max(CopilotImageCompression.MinQuality, q - 15);
                        if (Encode(currentPixels, currentW, currentH, format, q) is { } candidate && candidate.Length < best.Length)
                            best = candidate;
                    }
                }

                // Phase 2: if still above target, progressively shrink dimensions and re-encode.
                var scaleRounds = 0;
                while (best.Length > targetMaxBytes && Math.Max(currentW, currentH) > AdaptiveMinDimension && scaleRounds++ < 6)
                {
                    var nextCap = Math.Max(AdaptiveMinDimension, (int)Math.Round(Math.Max(currentW, currentH) * 0.75));
                    var (nextW, nextH) = FitDimensions(currentW, currentH, nextCap);
                    if (nextW == currentW && nextH == currentH) break;

                    var shrunk = ResizeAreaRgba32(currentPixels, currentW, currentH, nextW, nextH);
                    if (ownedResized is not null) ArrayPool<byte>.Shared.Return(ownedResized);
                    ownedResized = shrunk;
                    currentPixels = shrunk;
                    currentW = nextW;
                    currentH = nextH;

                    var q = Math.Min(options.Quality, 60);
                    while (true)
                    {
                        if (Encode(currentPixels, currentW, currentH, format, q) is { } candidate && candidate.Length < best.Length)
                            best = candidate;
                        if (best.Length <= targetMaxBytes || q <= CopilotImageCompression.MinQuality) break;
                        q = Math.Max(CopilotImageCompression.MinQuality, q - 20);
                    }
                }

                // Never bloat an image that was already within the target ceiling.
                if (raw.Length <= targetMaxBytes && best.Length >= raw.Length)
                    return null;

                return (best, mediaType);
            }
            finally
            {
                if (ownedResized is not null) ArrayPool<byte>.Shared.Return(ownedResized);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    private static bool MightTrigger(int base64Length, CopilotImageCompressionOptions options)
    {
        if (base64Length <= 0) return false;
        // Exact decoded upper bound: 3 bytes per 4 base64 chars (rounding up).
        var estimatedBytes = ((long)base64Length + 3) / 4 * 3;
        return estimatedBytes >= options.ThresholdBytes
               || estimatedBytes > options.TargetMaxBytes
               || base64Length > CopilotImageCompression.HardBase64LimitBytes;
    }

    private static bool TryDecodeRgba(
        ReadOnlySpan<byte> raw, int maxDimension, bool webpTarget,
        out byte[] pooledBuffer, out int width, out int height)
    {
        pooledBuffer = [];
        width = 0;
        height = 0;

        try
        {
            if (JpegImageDecoder.CanDecode(raw))
                return DecodeWith(raw, maxDimension, webpTarget, isJpeg: true,
                    JpegImageDecoder.TryReadInfo, JpegImageDecoder.TryDecodeInto, out pooledBuffer, out width, out height);
            if (PngImageDecoder.CanDecode(raw))
                return DecodeWith(raw, maxDimension, webpTarget, isJpeg: false,
                    PngImageDecoder.TryReadInfo, PngImageDecoder.TryDecodeInto, out pooledBuffer, out width, out height);
            if (WebpImageDecoder.CanDecode(raw))
                return DecodeWith(raw, maxDimension, webpTarget, isJpeg: false,
                    WebpImageDecoder.TryReadInfo, WebpImageDecoder.TryDecodeInto, out pooledBuffer, out width, out height);
            if (GifImageDecoder.CanDecode(raw))
                return DecodeWith(raw, maxDimension, webpTarget, isJpeg: false,
                    GifImageDecoder.TryReadInfo, GifImageDecoder.TryDecodeInto, out pooledBuffer, out width, out height);
            return false;
        }
        catch
        {
            // Corrupt or unsupported stream: leave the original image untouched rather than failing the request.
            return false;
        }
    }

    private delegate bool TryReadInfoFn(ReadOnlySpan<byte> data, out ImageInfo info);
    private delegate bool TryDecodeIntoFn(ReadOnlySpan<byte> data, Span<byte> destination, int stride, PixelFormat format, DecodeOptions? options, CancellationToken ct);

    private static bool DecodeWith(
        ReadOnlySpan<byte> raw, int maxDimension, bool webpTarget, bool isJpeg,
        TryReadInfoFn tryReadInfo, TryDecodeIntoFn tryDecodeInto,
        out byte[] pooledBuffer, out int width, out int height)
    {
        pooledBuffer = [];
        width = 0;
        height = 0;

        if (!tryReadInfo(raw, out var info))
            return false;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxDecodedPixels)
            return false;

        // JPEG supports native 1/2, 1/4, 1/8 DCT-domain downscaling during decode, slashing CPU and RAM on huge photos.
        var scaleDenominator = 1;
        if (isJpeg)
        {
            var cap = maxDimension > 0 ? maxDimension : (webpTarget ? WebpMaxDimension : 0);
            if (cap > 0)
            {
                var longest = Math.Max(info.Width, info.Height);
                foreach (var d in new[] { 8, 4, 2 })
                {
                    if ((longest + d - 1) / d >= cap)
                    {
                        scaleDenominator = d;
                        break;
                    }
                }
            }
        }

        var decodeOptions = new DecodeOptions { ApplyOrientation = true, ScaleDenominator = scaleDenominator };
        var (outW, outH) = decodeOptions.GetOutputSize(in info);
        if (outW <= 0 || outH <= 0 || (long)outW * outH > MaxDecodedPixels)
            return false;

        var stride = outW * 4;
        var byteCount = stride * outH;
        var rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            if (!tryDecodeInto(raw, rented.AsSpan(0, byteCount), stride, PixelFormat.Rgba32, decodeOptions, CancellationToken.None))
            {
                ArrayPool<byte>.Shared.Return(rented);
                return false;
            }
            pooledBuffer = rented;
            width = outW;
            height = outH;
            return true;
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(rented);
            return false;
        }
    }

    private static byte[]? Encode(byte[] rgba, int width, int height, string format, int quality)
    {
        var clampedQuality = Math.Clamp(quality, 1, 100);
        if (format == CopilotImageCompression.FormatWebp)
        {
            return WebpEncoder.EncodeLossy(
                rgba.AsSpan(0, width * height * 4), width, height, PixelFormat.Rgba32,
                new WebpLossyEncodeOptions { Quality = clampedQuality, Effort = 4 });
        }

        // Flatten alpha over white into RGB24 so transparent PNG/WebP/GIF images do not turn black in JPEG.
        var rgbLen = width * height * 3;
        var rgb = ArrayPool<byte>.Shared.Rent(rgbLen);
        try
        {
            FlattenRgbaOverWhite(rgba.AsSpan(0, width * height * 4), rgb.AsSpan(0, rgbLen));
            return JpegEncoder.Encode(
                rgb.AsSpan(0, rgbLen), width, height, 3,
                new JpegEncodeOptions { Quality = clampedQuality, OptimizeHuffman = true });
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rgb);
        }
    }

    private static void FlattenRgbaOverWhite(ReadOnlySpan<byte> rgba, Span<byte> rgb)
    {
        var pixelCount = rgba.Length / 4;
        for (var i = 0; i < pixelCount; i++)
        {
            var s = i * 4;
            var d = i * 3;
            var a = rgba[s + 3];
            if (a == 255)
            {
                rgb[d] = rgba[s];
                rgb[d + 1] = rgba[s + 1];
                rgb[d + 2] = rgba[s + 2];
            }
            else if (a == 0)
            {
                rgb[d] = 255;
                rgb[d + 1] = 255;
                rgb[d + 2] = 255;
            }
            else
            {
                var inv = 255 - a;
                rgb[d] = (byte)((rgba[s] * a + 255 * inv + 127) / 255);
                rgb[d + 1] = (byte)((rgba[s + 1] * a + 255 * inv + 127) / 255);
                rgb[d + 2] = (byte)((rgba[s + 2] * a + 255 * inv + 127) / 255);
            }
        }
    }

    private static (int Width, int Height) FitDimensions(int width, int height, int maxEdge)
    {
        var longest = Math.Max(width, height);
        if (longest <= maxEdge) return (width, height);
        var scale = (double)maxEdge / longest;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>
    /// High-quality area-averaging downscaler for RGBA32 (premultiplied accumulation so transparent borders
    /// never bleed dark halos). Returns a buffer rented from <see cref="ArrayPool{T}.Shared"/>.
    /// </summary>
    private static byte[] ResizeAreaRgba32(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = ArrayPool<byte>.Shared.Rent(dstW * dstH * 4);
        var scaleX = (double)srcW / dstW;
        var scaleY = (double)srcH / dstH;

        for (var dy = 0; dy < dstH; dy++)
        {
            var sy0 = dy * scaleY;
            var sy1 = (dy + 1) * scaleY;
            var iy0 = Math.Clamp((int)Math.Floor(sy0), 0, srcH - 1);
            var iy1 = Math.Clamp((int)Math.Ceiling(sy1) - 1, iy0, srcH - 1);

            var dstRow = dy * dstW * 4;
            for (var dx = 0; dx < dstW; dx++)
            {
                var sx0 = dx * scaleX;
                var sx1 = (dx + 1) * scaleX;
                var ix0 = Math.Clamp((int)Math.Floor(sx0), 0, srcW - 1);
                var ix1 = Math.Clamp((int)Math.Ceiling(sx1) - 1, ix0, srcW - 1);

                double sumR = 0, sumG = 0, sumB = 0, sumA = 0, totalArea = 0;
                for (var sy = iy0; sy <= iy1; sy++)
                {
                    var wy = Math.Min(sy + 1.0, sy1) - Math.Max(sy, sy0);
                    if (wy <= 0) continue;
                    var srcRow = sy * srcW * 4;
                    for (var sx = ix0; sx <= ix1; sx++)
                    {
                        var wx = Math.Min(sx + 1.0, sx1) - Math.Max(sx, sx0);
                        if (wx <= 0) continue;
                        var area = wx * wy;
                        var p = srcRow + sx * 4;
                        var a = src[p + 3] / 255.0;
                        var wa = area * a;
                        sumR += src[p] * wa;
                        sumG += src[p + 1] * wa;
                        sumB += src[p + 2] * wa;
                        sumA += wa;
                        totalArea += area;
                    }
                }

                var d = dstRow + dx * 4;
                if (totalArea <= 0 || sumA <= 1e-9)
                {
                    dst[d] = 0;
                    dst[d + 1] = 0;
                    dst[d + 2] = 0;
                    dst[d + 3] = 0;
                }
                else
                {
                    dst[d] = (byte)Math.Clamp((int)Math.Round(sumR / sumA), 0, 255);
                    dst[d + 1] = (byte)Math.Clamp((int)Math.Round(sumG / sumA), 0, 255);
                    dst[d + 2] = (byte)Math.Clamp((int)Math.Round(sumB / sumA), 0, 255);
                    dst[d + 3] = (byte)Math.Clamp((int)Math.Round(sumA / totalArea * 255.0), 0, 255);
                }
            }
        }
        return dst;
    }

    private delegate (string MediaType, string Base64)? ImageVisitor(string? mediaType, string base64, Action<string, string> apply);

    private static void VisitImages(ApiProtocol protocol, JsonObject tree, ImageVisitor visit)
    {
        switch (protocol)
        {
            case ApiProtocol.OpenAIChat:
                VisitChat(tree, visit);
                break;
            case ApiProtocol.OpenAIResponses:
                VisitResponses(tree, visit);
                break;
            case ApiProtocol.Anthropic:
                VisitAnthropic(tree, visit);
                break;
            case ApiProtocol.Gemini:
                VisitGemini(tree, visit);
                break;
        }
    }

    private static void VisitChat(JsonObject tree, ImageVisitor visit)
    {
        if (tree["messages"] is not JsonArray messages) return;
        foreach (var msgNode in messages)
        {
            if (msgNode is not JsonObject msg || msg["content"] is not JsonArray content) continue;
            foreach (var partNode in content)
            {
                if (partNode is not JsonObject part || Str(part, "type") != "image_url") continue;
                if (part["image_url"] is JsonObject imgObj && Str(imgObj, "url") is { } url)
                    VisitDataUrl(url, visit, updated => imgObj["url"] = updated);
                else if (Str(part, "image_url") is { } directUrl)
                    VisitDataUrl(directUrl, visit, updated => part["image_url"] = updated);
            }
        }
    }

    private static void VisitResponses(JsonObject tree, ImageVisitor visit)
    {
        if (tree["input"] is not JsonArray input) return;
        foreach (var itemNode in input)
        {
            if (itemNode is not JsonObject item) continue;
            if (item["content"] is JsonArray content)
                VisitResponsesParts(content, visit);
            if (item["output"] is JsonArray output)
                VisitResponsesParts(output, visit);
        }
    }

    private static void VisitResponsesParts(JsonArray parts, ImageVisitor visit)
    {
        foreach (var partNode in parts)
        {
            if (partNode is not JsonObject part || Str(part, "type") != "input_image") continue;
            if (Str(part, "image_url") is { } url)
                VisitDataUrl(url, visit, updated => part["image_url"] = updated);
        }
    }

    private static void VisitAnthropic(JsonObject tree, ImageVisitor visit)
    {
        if (tree["messages"] is not JsonArray messages) return;
        foreach (var msgNode in messages)
        {
            if (msgNode is not JsonObject msg || msg["content"] is not JsonArray content) continue;
            VisitAnthropicBlocks(content, visit);
        }
    }

    private static void VisitAnthropicBlocks(JsonArray blocks, ImageVisitor visit)
    {
        foreach (var blockNode in blocks)
        {
            if (blockNode is not JsonObject block) continue;
            var type = Str(block, "type");
            if (type == "image" && block["source"] is JsonObject source && Str(source, "type") == "base64")
            {
                var mediaType = Str(source, "media_type");
                var data = Str(source, "data");
                if (data is { Length: > 0 } && (mediaType is null || mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
                {
                    if (visit(mediaType, data, (mt, b64) => { source["media_type"] = mt; source["data"] = b64; }) is { } replaced)
                    {
                        source["media_type"] = replaced.MediaType;
                        source["data"] = replaced.Base64;
                    }
                }
            }
            else if (type == "tool_result" && block["content"] is JsonArray nested)
            {
                VisitAnthropicBlocks(nested, visit);
            }
        }
    }

    private static void VisitGemini(JsonObject tree, ImageVisitor visit)
    {
        if (tree["contents"] is not JsonArray contents) return;
        foreach (var contentNode in contents)
        {
            if (contentNode is not JsonObject content || content["parts"] is not JsonArray parts) continue;
            foreach (var partNode in parts)
            {
                if (partNode is not JsonObject part) continue;
                var inline = part["inlineData"] as JsonObject ?? part["inline_data"] as JsonObject;
                if (inline is null) continue;
                var mimeKey = inline.ContainsKey("mimeType") ? "mimeType" : "mime_type";
                var mime = Str(inline, mimeKey);
                var data = Str(inline, "data");
                if (data is { Length: > 0 } && mime is not null && mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    if (visit(mime, data, (mt, b64) => { inline[mimeKey] = mt; inline["data"] = b64; }) is { } replaced)
                    {
                        inline[mimeKey] = replaced.MediaType;
                        inline["data"] = replaced.Base64;
                    }
                }
            }
        }
    }

    private static void VisitDataUrl(string url, ImageVisitor visit, Action<string> setUrl)
    {
        if (!TryParseImageDataUrl(url, out var mediaType, out var base64))
            return;
        if (visit(mediaType, base64, (mt, b64) => setUrl($"data:{mt};base64,{b64}")) is { } replaced)
            setUrl($"data:{replaced.MediaType};base64,{replaced.Base64}");
    }

    private static bool TryParseImageDataUrl(string url, out string mediaType, out string base64)
    {
        mediaType = "";
        base64 = "";
        if (!url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;
        var comma = url.IndexOf(',');
        if (comma <= 5 || comma >= url.Length - 1)
            return false;
        var meta = url[5..comma];
        if (!meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return false;
        mediaType = meta[..^7].Trim();
        if (!mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return false;
        base64 = url[(comma + 1)..];
        return base64.Length > 0;
    }

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
