using System.Text.Json.Nodes;

namespace Astra.Core.Models;

/// <summary>
/// Per-provider image compression settings for GitHub Copilot (<c>settings.image_compression</c>).
/// GitHub Copilot enforces a 5 MB per-image limit on vision requests; when enabled (default on for Copilot providers),
/// inline base64 images larger than <see cref="ThresholdKb"/> are resized and re-encoded to stay compact and safely
/// under <see cref="TargetMaxKb"/>. Non-Copilot providers ignore this setting completely.
/// </summary>
public sealed record CopilotImageCompressionOptions(
    bool Enabled = CopilotImageCompression.DefaultEnabled,
    int ThresholdKb = CopilotImageCompression.DefaultThresholdKb,
    int TargetMaxKb = CopilotImageCompression.DefaultTargetMaxKb,
    int MaxDimension = CopilotImageCompression.DefaultMaxDimension,
    int Quality = CopilotImageCompression.DefaultQuality,
    string Format = CopilotImageCompression.DefaultFormat)
{
    /// <summary>Minimum decoded image size in bytes before compression triggers.</summary>
    public long ThresholdBytes => (long)ThresholdKb * 1024;

    /// <summary>Target upper bound for compressed decoded bytes.</summary>
    public long TargetMaxBytes => (long)TargetMaxKb * 1024;
}

/// <summary>Defaults, bounds, parsing and validation for <see cref="CopilotImageCompressionOptions"/>.</summary>
public static class CopilotImageCompression
{
    /// <summary>Key inside <see cref="Provider.Settings"/>.</summary>
    public const string ProviderField = "image_compression";

    public const string FormatJpeg = "jpeg";
    public const string FormatWebp = "webp";
    public static readonly IReadOnlyList<string> Formats = [FormatJpeg, FormatWebp];

    public const bool DefaultEnabled = true;

    /// <summary>Default trigger threshold: 512 KB. Smaller images are forwarded untouched.</summary>
    public const int DefaultThresholdKb = 512;

    /// <summary>
    /// Default target upper bound: 3500 KB (~3.42 MB raw ≈ 4.56 MB base64), leaving safe headroom below
    /// GitHub Copilot's 5 MB limit whether measured on decoded bytes or base64 payload length.
    /// </summary>
    public const int DefaultTargetMaxKb = 3500;

    /// <summary>Default longest-edge cap in pixels; 0 disables proactive downscaling unless needed for target size.</summary>
    public const int DefaultMaxDimension = 2048;

    /// <summary>Default initial lossy quality (20..95).</summary>
    public const int DefaultQuality = 75;

    /// <summary>Default output format: JPEG for universal Copilot model compatibility and fast SIMD encoding.</summary>
    public const string DefaultFormat = FormatJpeg;

    public const int MinThresholdKb = 1;
    public const int MaxThresholdKb = 5120;
    public const int MinTargetMaxKb = 128;
    public const int MaxTargetMaxKb = 5120;
    public const int MinMaxDimension = 256;
    public const int MaxMaxDimension = 8192;
    public const int MinQuality = 20;
    public const int MaxQuality = 95;

    /// <summary>Hard base64 character ceiling matching Copilot's 5 MiB limit (5,242,880 bytes).</summary>
    public const long HardBase64LimitBytes = 5L * 1024 * 1024;

    /// <summary>Default configuration applied to GitHub Copilot providers when <c>settings.image_compression</c> is absent.</summary>
    public static CopilotImageCompressionOptions Default { get; } = new();

    /// <summary>
    /// Returns the effective compression options for <paramref name="provider"/>, or <c>null</c> for non-Copilot providers.
    /// Missing fields inherit defaults so existing Copilot providers get compression on by default without a migration.
    /// </summary>
    public static CopilotImageCompressionOptions? For(Provider provider) =>
        CopilotModelIds.IsCopilot(provider) ? FromSettings(provider.Settings) : null;

    /// <summary>Reads <see cref="ProviderField"/> from a provider settings JSON object, falling back to defaults per field.</summary>
    public static CopilotImageCompressionOptions FromSettings(JsonObject? settings)
    {
        if (settings?[ProviderField] is not JsonObject o) return Default;
        var enabled = ReadBool(o, "enabled", DefaultEnabled);
        var thresholdKb = Math.Clamp(ReadInt(o, "threshold_kb", DefaultThresholdKb), MinThresholdKb, MaxThresholdKb);
        var targetMaxKb = Math.Clamp(ReadInt(o, "target_max_kb", DefaultTargetMaxKb), MinTargetMaxKb, MaxTargetMaxKb);
        var rawDim = ReadInt(o, "max_dimension", DefaultMaxDimension);
        var maxDimension = rawDim == 0 ? 0 : Math.Clamp(rawDim, MinMaxDimension, MaxMaxDimension);
        var quality = Math.Clamp(ReadInt(o, "quality", DefaultQuality), MinQuality, MaxQuality);
        var rawFormat = o["format"] is JsonValue fv && fv.TryGetValue<string>(out var fmt) ? fmt.Trim().ToLowerInvariant() : DefaultFormat;
        var format = Formats.Contains(rawFormat) ? rawFormat : DefaultFormat;
        return new CopilotImageCompressionOptions(enabled, thresholdKb, targetMaxKb, maxDimension, quality, format);
    }

    /// <summary>Serializes <paramref name="options"/> into the <c>settings.image_compression</c> JSON shape.</summary>
    public static JsonObject ToJson(CopilotImageCompressionOptions options) => new()
    {
        ["enabled"] = options.Enabled,
        ["threshold_kb"] = options.ThresholdKb,
        ["target_max_kb"] = options.TargetMaxKb,
        ["max_dimension"] = options.MaxDimension,
        ["quality"] = options.Quality,
        ["format"] = options.Format,
    };

    /// <summary>
    /// Validates <c>settings.image_compression</c> when present on a provider; returns an error message or <c>null</c> when valid.
    /// </summary>
    public static string? Validate(JsonObject? settings)
    {
        if (settings is null || !settings.TryGetPropertyValue(ProviderField, out var node) || node is null)
            return null;
        if (node is not JsonObject o)
            return "image_compression must be an object";
        if (o.TryGetPropertyValue("enabled", out var en) && en is not null && (en is not JsonValue ev || !ev.TryGetValue<bool>(out _)))
            return "image_compression.enabled must be a boolean";
        if (o.TryGetPropertyValue("threshold_kb", out var th) && th is not null)
        {
            if (th is not JsonValue tv || !tv.TryGetValue<int>(out var val) || val < MinThresholdKb || val > MaxThresholdKb)
                return $"image_compression.threshold_kb must be an integer between {MinThresholdKb} and {MaxThresholdKb}";
        }
        if (o.TryGetPropertyValue("target_max_kb", out var tg) && tg is not null)
        {
            if (tg is not JsonValue tgv || !tgv.TryGetValue<int>(out var val) || val < MinTargetMaxKb || val > MaxTargetMaxKb)
                return $"image_compression.target_max_kb must be an integer between {MinTargetMaxKb} and {MaxTargetMaxKb}";
        }
        if (o.TryGetPropertyValue("max_dimension", out var dm) && dm is not null)
        {
            if (dm is not JsonValue dmv || !dmv.TryGetValue<int>(out var val) || (val != 0 && (val < MinMaxDimension || val > MaxMaxDimension)))
                return $"image_compression.max_dimension must be 0 or an integer between {MinMaxDimension} and {MaxMaxDimension}";
        }
        if (o.TryGetPropertyValue("quality", out var q) && q is not null)
        {
            if (q is not JsonValue qv || !qv.TryGetValue<int>(out var val) || val < MinQuality || val > MaxQuality)
                return $"image_compression.quality must be an integer between {MinQuality} and {MaxQuality}";
        }
        if (o.TryGetPropertyValue("format", out var fm) && fm is not null)
        {
            if (fm is not JsonValue fmv || !fmv.TryGetValue<string>(out var s) || !Formats.Contains(s.Trim().ToLowerInvariant()))
                return $"image_compression.format must be one of: {string.Join(", ", Formats)}";
        }
        return null;
    }

    private static bool ReadBool(JsonObject o, string key, bool fallback) =>
        o.TryGetPropertyValue(key, out var node) && node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    private static int ReadInt(JsonObject o, string key, int fallback) =>
        o.TryGetPropertyValue(key, out var node) && node is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
}
