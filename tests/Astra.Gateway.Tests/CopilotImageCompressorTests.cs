using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Models;
using Astra.Gateway.Pipeline;
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Jpeg;
using Sdcb.SimdCodecs.Png;
using Sdcb.SimdCodecs.Webp;
using Xunit;

namespace Astra.Gateway.Tests;

public class CopilotImageCompressorTests
{
    private static Provider Copilot(JsonObject? settings = null) => new()
    {
        Id = "copilot-1",
        Name = "GitHub Copilot",
        TemplateId = CopilotModelIds.ProviderKey,
        Settings = settings ?? new JsonObject(),
    };

    private static Provider OpenAi(JsonObject? settings = null) => new()
    {
        Id = "openai-1",
        Name = "OpenAI",
        TemplateId = "openai",
        Settings = settings ?? new JsonObject(),
    };

    /// <summary>Creates a deterministic noisy RGBA PNG that will be large on disk (hard for lossless PNG to compress).</summary>
    private static byte[] MakeNoisyPng(int width, int height, bool transparentCorners = false)
    {
        var rgba = new byte[width * height * 4];
        uint state = 0x1234_5678;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                var idx = (y * width + x) * 4;
                if (transparentCorners && x < 64 && y < 64)
                {
                    // Transparent black RGB(0,0,0,0) — tests alpha flattening onto white for JPEG!
                    rgba[idx] = 0;
                    rgba[idx + 1] = 0;
                    rgba[idx + 2] = 0;
                    rgba[idx + 3] = 0;
                }
                else
                {
                    rgba[idx] = (byte)(state & 0xFF);
                    rgba[idx + 1] = (byte)((state >> 8) & 0xFF);
                    rgba[idx + 2] = (byte)((state >> 16) & 0xFF);
                    rgba[idx + 3] = 255;
                }
            }
        }
        return PngWriter.Encode(rgba, width, height);
    }

    /// <summary>Creates a tiny solid-colour PNG (~150 bytes).</summary>
    private static byte[] MakeSmallPng(int width = 32, int height = 32)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 220;
            rgba[i + 1] = 40;
            rgba[i + 2] = 40;
            rgba[i + 3] = 255;
        }
        return PngWriter.Encode(rgba, width, height);
    }

    [Fact]
    public void Defaults_enabled_for_copilot_and_null_for_other_providers()
    {
        var copilotOpts = CopilotImageCompression.For(Copilot());
        Assert.NotNull(copilotOpts);
        Assert.True(copilotOpts.Enabled);
        Assert.Equal(512, copilotOpts.ThresholdKb);
        Assert.Equal(3500, copilotOpts.TargetMaxKb);
        Assert.Equal(2048, copilotOpts.MaxDimension);
        Assert.Equal(75, copilotOpts.Quality);
        Assert.Equal("jpeg", copilotOpts.Format);

        Assert.Null(CopilotImageCompression.For(OpenAi()));
    }

    [Fact]
    public void Non_copilot_provider_never_compresses_even_when_settings_present()
    {
        var largePng = MakeNoisyPng(600, 600);
        Assert.True(largePng.Length > 600_000);
        var b64 = Convert.ToBase64String(largePng);
        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image_url",
                            ["image_url"] = new JsonObject { ["url"] = $"data:image/png;base64,{b64}" },
                        },
                    },
                },
            },
        };
        var provider = OpenAi(new JsonObject
        {
            [CopilotImageCompression.ProviderField] = CopilotImageCompression.ToJson(CopilotImageCompression.Default),
        });

        Assert.False(CopilotImageCompressor.MayRewrite(provider, ApiProtocol.OpenAIChat, body));
        var summary = CopilotImageCompressor.Apply(provider, ApiProtocol.OpenAIChat, body);
        Assert.Equal(0, summary.CompressedCount);
        Assert.Equal($"data:image/png;base64,{b64}", body["messages"]![0]!["content"]![0]!["image_url"]!["url"]!.GetValue<string>());
    }

    [Fact]
    public void Disabled_on_copilot_leaves_large_images_untouched()
    {
        var largePng = MakeNoisyPng(600, 600);
        var b64 = Convert.ToBase64String(largePng);
        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = b64 },
                        },
                    },
                },
            },
        };
        var provider = Copilot(new JsonObject
        {
            [CopilotImageCompression.ProviderField] = new JsonObject { ["enabled"] = false },
        });

        Assert.False(CopilotImageCompressor.MayRewrite(provider, ApiProtocol.Anthropic, body));
        var summary = CopilotImageCompressor.Apply(provider, ApiProtocol.Anthropic, body);
        Assert.Equal(0, summary.CompressedCount);
        Assert.Equal(b64, body["messages"]![0]!["content"]![0]!["source"]!["data"]!.GetValue<string>());
    }

    [Fact]
    public void Small_images_below_threshold_are_skipped_while_large_images_compress()
    {
        var smallPng = MakeSmallPng();
        var largePng = MakeNoisyPng(600, 600);
        Assert.True(smallPng.Length < 10_000);
        Assert.True(largePng.Length > 600_000);
        var smallB64 = Convert.ToBase64String(smallPng);
        var largeB64 = Convert.ToBase64String(largePng);

        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = smallB64 },
                        },
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = largeB64 },
                        },
                    },
                },
            },
        };

        var provider = Copilot();
        Assert.True(CopilotImageCompressor.MayRewrite(provider, ApiProtocol.Anthropic, body));
        var summary = CopilotImageCompressor.Apply(provider, ApiProtocol.Anthropic, body);

        Assert.Equal(1, summary.CompressedCount);
        Assert.Equal(largePng.Length, summary.BytesBefore);
        Assert.True(summary.BytesAfter < largePng.Length / 2);

        // Small image untouched.
        var first = body["messages"]![0]!["content"]![0]!["source"]!.AsObject();
        Assert.Equal("image/png", first["media_type"]!.GetValue<string>());
        Assert.Equal(smallB64, first["data"]!.GetValue<string>());

        // Large image compressed to JPEG and decodable.
        var second = body["messages"]![0]!["content"]![1]!["source"]!.AsObject();
        Assert.Equal("image/jpeg", second["media_type"]!.GetValue<string>());
        var compressedBytes = Convert.FromBase64String(second["data"]!.GetValue<string>());
        Assert.True(JpegImageDecoder.TryReadInfo(compressedBytes, out var info));
        Assert.Equal(600, info.Width);
        Assert.Equal(600, info.Height);
    }

    [Fact]
    public void Resizes_to_max_dimension_and_flattens_transparency_onto_white_for_jpeg()
    {
        var largePng = MakeNoisyPng(800, 400, transparentCorners: true);
        var opts = new CopilotImageCompressionOptions(
            Enabled: true, ThresholdKb: 10, TargetMaxKb: 3500, MaxDimension: 400, Quality: 75, Format: "jpeg");

        var result = CopilotImageCompressor.CompressBytes(largePng, opts);
        Assert.NotNull(result);
        Assert.Equal("image/jpeg", result.Value.MediaType);
        Assert.True(result.Value.Bytes.Length < largePng.Length);

        Assert.True(JpegImageDecoder.TryReadInfo(result.Value.Bytes, out var info));
        Assert.Equal(400, info.Width);
        Assert.Equal(200, info.Height);

        var decoded = new byte[info.Width * info.Height * 4];
        Assert.True(JpegImageDecoder.TryDecodeInto(result.Value.Bytes, decoded, info.Width * 4, PixelFormat.Rgba32, null, CancellationToken.None));
        // Top-left transparent corner should be composited onto white, not black.
        Assert.True(decoded[0] > 230 && decoded[1] > 230 && decoded[2] > 230,
            $"Expected near-white corner pixel, got ({decoded[0]}, {decoded[1]}, {decoded[2]})");
    }

    [Fact]
    public void Webp_format_produces_valid_webp_and_keeps_transparency()
    {
        var largePng = MakeNoisyPng(500, 500, transparentCorners: true);
        var opts = new CopilotImageCompressionOptions(
            Enabled: true, ThresholdKb: 10, TargetMaxKb: 3500, MaxDimension: 500, Quality: 75, Format: "webp");

        var result = CopilotImageCompressor.CompressBytes(largePng, opts);
        Assert.NotNull(result);
        Assert.Equal("image/webp", result.Value.MediaType);
        Assert.True(result.Value.Bytes.Length < largePng.Length);
        Assert.True(WebpImageDecoder.TryReadInfo(result.Value.Bytes, out var info));
        Assert.Equal(500, info.Width);
        Assert.Equal(500, info.Height);
    }

    [Fact]
    public void Enforces_strict_target_size_by_stepping_down_quality_and_dimensions()
    {
        // High-entropy noise is worst-case for JPEG; force a tight 128 KB ceiling and verify it is honored.
        var hugeNoisyPng = MakeNoisyPng(1200, 900);
        Assert.True(hugeNoisyPng.Length > 2_000_000);
        var opts = new CopilotImageCompressionOptions(
            Enabled: true, ThresholdKb: 100, TargetMaxKb: 128, MaxDimension: 1200, Quality: 90, Format: "jpeg");

        var result = CopilotImageCompressor.CompressBytes(hugeNoisyPng, opts);
        Assert.NotNull(result);
        Assert.True(result.Value.Bytes.Length <= 128 * 1024,
            $"Expected compressed image <= 131072 bytes, got {result.Value.Bytes.Length}");
        Assert.True(JpegImageDecoder.TryReadInfo(result.Value.Bytes, out var info));
        Assert.True(info.Width > 0 && info.Height > 0);
    }

    [Fact]
    public void Handles_responses_input_and_function_call_output_and_anthropic_tool_result()
    {
        var largePng = MakeNoisyPng(600, 600);
        var b64 = Convert.ToBase64String(largePng);
        var provider = Copilot();

        var responsesBody = new JsonObject
        {
            ["input"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "message",
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "input_image", ["image_url"] = $"data:image/png;base64,{b64}" },
                    },
                },
                new JsonObject
                {
                    ["type"] = "function_call_output",
                    ["call_id"] = "call_1",
                    ["output"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "input_image", ["image_url"] = $"data:image/png;base64,{b64}" },
                    },
                },
            },
        };
        var respSummary = CopilotImageCompressor.Apply(provider, ApiProtocol.OpenAIResponses, responsesBody);
        Assert.Equal(2, respSummary.CompressedCount);
        Assert.StartsWith("data:image/jpeg;base64,", responsesBody["input"]![0]!["content"]![0]!["image_url"]!.GetValue<string>());
        Assert.StartsWith("data:image/jpeg;base64,", responsesBody["input"]![1]!["output"]![0]!["image_url"]!.GetValue<string>());

        var anthropicBody = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "tool_result",
                            ["tool_use_id"] = "toolu_1",
                            ["content"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "image",
                                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = b64 },
                                },
                            },
                        },
                    },
                },
            },
        };
        var anthSummary = CopilotImageCompressor.Apply(provider, ApiProtocol.Anthropic, anthropicBody);
        Assert.Equal(1, anthSummary.CompressedCount);
        Assert.Equal("image/jpeg", anthropicBody["messages"]![0]!["content"]![0]!["content"]![0]!["source"]!["media_type"]!.GetValue<string>());
    }

    [Fact]
    public void Corrupt_or_unsupported_images_are_skipped_without_throwing()
    {
        var garbage = Convert.ToBase64String(new byte[700_000]);
        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = garbage },
                        },
                    },
                },
            },
        };

        var summary = CopilotImageCompressor.Apply(Copilot(), ApiProtocol.Anthropic, body);
        Assert.Equal(0, summary.CompressedCount);
        Assert.Equal(garbage, body["messages"]![0]!["content"]![0]!["source"]!["data"]!.GetValue<string>());
    }

    [Fact]
    public void Validation_accepts_valid_options_and_rejects_out_of_range_values()
    {
        Assert.Null(CopilotImageCompression.Validate(null));
        Assert.Null(CopilotImageCompression.Validate(new JsonObject()));
        Assert.Null(CopilotImageCompression.Validate(new JsonObject
        {
            [CopilotImageCompression.ProviderField] = CopilotImageCompression.ToJson(CopilotImageCompression.Default),
        }));
        Assert.Null(CopilotImageCompression.Validate(new JsonObject
        {
            [CopilotImageCompression.ProviderField] = new JsonObject
            {
                ["enabled"] = true,
                ["threshold_kb"] = 1024,
                ["target_max_kb"] = 3000,
                ["max_dimension"] = 0,
                ["quality"] = 80,
                ["format"] = "webp",
            },
        }));

        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = "bad" }));
        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = new JsonObject { ["threshold_kb"] = 0 } }));
        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = new JsonObject { ["target_max_kb"] = 64 } }));
        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = new JsonObject { ["max_dimension"] = 100 } }));
        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = new JsonObject { ["quality"] = 10 } }));
        Assert.NotNull(CopilotImageCompression.Validate(new JsonObject { [CopilotImageCompression.ProviderField] = new JsonObject { ["format"] = "bmp" } }));
    }
}
