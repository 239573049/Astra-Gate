using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Components.Plugins;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using static Astra.Desktop.PluginUi.UiJson;

namespace Astra.Desktop.PluginUi;

/// <summary>The nodes that only lay out or show something.</summary>
internal sealed partial class UiRender
{
    // ---- page and layout

    private Node Page(JsonObject node, JsonObject p)
    {
        var titles = p.S("title") is null && p.S("subtitle") is null ? null : Ui.Stack(2,
            p.S("title") is { } title ? Ui.Row(8, Back(p), p.S("icon") is { } icon ? Glyph(icon, 18, "accent") : null, Ui.Text(title, 18, weight: Weight.SemiBold, wrap: true)) : null,
            p.S("subtitle") is { } subtitle ? Muted(subtitle) : null);
        return new Div
        {
            Class = Ui.Join("flex w-full min-w-0 flex-col gap-5", p.S("width") switch { "narrow" => "max-w-[640px]", "wide" => "max-w-[1280px]", "full" => null, _ => "max-w-[960px]" }),
            Children = [titles is null && p["actions"] is not JsonArray ? null : Ui.Split(titles ?? new Fragment(), Line(p["actions"]), top: true), Column(node, 16)],
        };
    }

    // back: an action, or an address of the console.
    private Node? Back(JsonObject p) => p["back"] switch
    {
        null => null,
        JsonObject action when action.S("action") is not null => Ui.IconButton(LucideIconKind.ArrowLeft, Loc.T("common.back"), () => Send(action)),
        JsonValue v when v.TryGetValue<string>(out var to) => Ui.IconButton(LucideIconKind.ArrowLeft, Loc.T("common.back"), () => host.Link(to.StartsWith('/') ? to : $"/plugins/v2/{host.Target.Plugin}/{to}")),
        _ => null,
    };

    private Node Stack(JsonObject node, JsonObject p)
    {
        var row = PluginUiProtocol.Responsive(p["direction"], Width)?.ToString() == "row";
        var gap = PluginUiProtocol.Gap(PluginUiProtocol.Responsive(p["gap"], Width)?.ToString() ?? (row ? "2" : "3"));
        var pad = PluginUiProtocol.Gap(p.S("padding") ?? "0");
        return new Div
        {
            Class = Ui.Join("flex min-w-0", row ? "flex-row" : "flex-col", p.B("wrap") ? "flex-wrap" : null,
                p.S("align") switch { "start" => "items-start", "center" => "items-center", "end" => "items-end", "stretch" => "items-stretch", _ => row ? "items-center" : "items-stretch" },
                p.S("justify") switch { "center" => "justify-center", "end" => "justify-end", "between" => "justify-between", _ => null }),
            Style = $"gap:{KitStyle.Px(gap)};padding:{KitStyle.Px(pad)}",
            Children = [.. Children(node, row)],
        };
    }

    private Node Grid(JsonObject node, JsonObject p)
    {
        var columns = PluginUiProtocol.Responsive(p["columns"], Width);
        var fallback = Width switch { "compact" => 1, "wide" => 4, _ => 2 };
        var template = columns is JsonObject fit && Token(fit["min"]) is { } min
            ? $"repeat(auto-fill, minmax({KitStyle.Px(Math.Max(min, 40))}, 1fr))"
            : $"repeat({(Num(columns) is >= 1 and <= 24 and var n ? (int)n : fallback)}, minmax(0, 1fr))";
        var gap = PluginUiProtocol.Gap(PluginUiProtocol.Responsive(p["gap"], Width)?.ToString() ?? "3");
        var rowGap = p.S("rowGap") is { } own ? PluginUiProtocol.Gap(own) : gap;
        return new Div { Class = "grid min-w-0", Style = $"grid-template-columns:{template};column-gap:{KitStyle.Px(gap)};row-gap:{KitStyle.Px(rowGap)}", Children = [.. Children(node)] };
    }

    private Node Box(JsonObject node, JsonObject p) => new Div
    {
        Class = Ui.Join("flex min-w-0 flex-col gap-2",
            p.S("surface") switch { "card" => "bg-surface-raised", "sunken" => "bg-surface-muted", "accent" => "bg-accent-subtle", _ => null },
            p.S("radius") switch { "lg" => "rounded-[12px]", "none" => null, _ => "rounded-[8px]" }, p.B("border") ? "border border-border" : null),
        Style = $"padding:{KitStyle.Px(PluginUiProtocol.Gap(p.S("padding") ?? "3"))}",
        Children = [.. Children(node)],
    };

    private static Node Divider(JsonObject p)
    {
        if (p.S("direction") == "vertical") return new Div { Class = "mx-1 h-full min-h-4 w-px self-stretch bg-border" };
        return p.S("label") is { } label
            ? new Div { Class = "my-1 flex flex-row items-center gap-3", Children = [new Div { Class = "h-px flex-1 bg-border" }, Ui.Text(label, 11, Ink.Muted), new Div { Class = "h-px flex-1 bg-border" }] }
            : Ui.Divider("my-1");
    }

    private Node Card(JsonObject node, JsonObject p)
    {
        var card = new Div
        {
            Class = Ui.Join("flex min-w-0 flex-col gap-3 rounded-[12px] border bg-surface-raised p-4",
                p.S("tone") switch { "accent" => "border-accent", "success" => "border-success", "warning" => "border-warning", "danger" => "border-danger", _ => "border-border" }),
            Children =
            [
                p.S("title") is not { } title ? null : Ui.Split(Ui.Stack(2,
                    Ui.Row(8, p.S("icon") is { } icon ? Glyph(icon, 16, "accent") : null, Ui.Text(title, 14, weight: Weight.Medium, wrap: true)),
                    p.S("subtitle") is { } subtitle ? Muted(subtitle) : null), Line(p["actions"]), top: true),
                Column(node, 12),
                Line(p["footer"]) is { } footer ? new Div { Class = "flex flex-row justify-end", Children = [footer] } : null,
            ],
        };
        return p.Has("onPress") ? Ui.Pressable(card, () => Fire(node, "onPress"), "rounded-[12px]", p.S("title")) : card;
    }

    private Node Section(JsonObject node, JsonObject p) => Ui.Stack(12,
        Ui.Split(Ui.Text(p.S("title"), 14, weight: Weight.SemiBold, wrap: true), Line(p["actions"])),
        p.S("description") is { } about ? Muted(about) : null,
        p.B("collapsible") ? new UiDisclosure { Host = host, R = this, Json = node, Version = host.Version, Title = Loc.T("pluginUi.details"), OpenAtFirst = p.NotFalse("defaultOpen") } : Column(node, 12));

    private Node FieldGroup(JsonObject node, JsonObject p)
    {
        var columns = Width == "compact" ? 1 : (int)Math.Clamp(p.Maybe("columns") ?? 1, 1, 6);
        return Ui.Stack(10, p.S("title") is { } title ? Ui.Text(title, 13, weight: Weight.SemiBold) : null,
            new Div { Class = "grid min-w-0 gap-3", Style = $"grid-template-columns:repeat({columns}, minmax(0, 1fr))", Children = [.. Children(node)] });
    }

    // ---- structure

    private static Node Stepper(JsonObject p)
    {
        var current = p.Maybe("current") ?? 0;
        return new Div
        {
            Class = p.S("direction") == "vertical" ? "flex min-w-0 flex-col gap-4" : "flex min-w-0 flex-row flex-wrap items-center gap-4",
            Children =
            [
                .. Objects(p["steps"]).Select((step, i) =>
                {
                    var done = i < current || step.S("status") == "done";
                    return new Div
                    {
                        Key = i,
                        Class = "flex min-w-0 flex-row items-center gap-2",
                        Children =
                        [
                            new Div
                            {
                                Class = Ui.Join("flex size-[22px] shrink-0 items-center justify-center rounded-pill text-[11px]", i == (int)current ? "border-2" : "border", i <= current ? "border-accent" : "border-border", done ? "bg-accent-subtle" : null),
                                Children = [done ? "✓" : (i + 1).ToString(CultureInfo.InvariantCulture)],
                            },
                            Ui.Stack(1, Small(step["title"]?.ToString() ?? ""), step["description"]?.ToString() is { } about ? Muted(about) : null),
                        ],
                    };
                }),
            ],
        };
    }

    private Node Timeline(JsonObject p) => new Div
    {
        Class = "flex min-w-0 flex-col gap-3",
        Children =
        [
            .. Objects(p["items"]).Select((item, i) => new Div
            {
                Key = i,
                Class = "flex min-w-0 flex-row items-start gap-2.5",
                Children =
                [
                    new Div { Class = Ui.Join("mt-1 size-[9px] shrink-0 rounded-pill", Fill(item.S("tone") ?? "accent")) },
                    Ui.Stack(1,
                        item["time"] is { } time ? Muted(Format("datetime", time)) : null,
                        Ui.Text(item["title"]?.ToString(), 13, weight: Weight.Medium, wrap: true),
                        item["detail"]?.ToString() is { } detail ? Small(detail, Ink.Secondary) : null),
                ],
            }),
        ],
    };

    private Node Breadcrumb(JsonObject p)
    {
        var row = new Div { Class = "flex min-w-0 flex-row flex-wrap items-center gap-1" };
        foreach (var (item, i) in Objects(p["items"]).Select((item, i) => (item, i)))
        {
            var label = item["label"]?.ToString() ?? "";
            var action = item["action"];
            row.Children.Add(new Div
            {
                Key = i,
                Class = "flex min-w-0 flex-row items-center gap-1",
                Children = [i > 0 ? Muted("/") : null, action is null ? item.S("href") is { } href ? Ui.Link(label, () => host.Link(href), 13) : Small(label) : Ui.Link(label, () => Send(action), 13)],
            });
        }
        return row;
    }

    // ---- text

    private Node TextOf(JsonObject node, JsonObject p)
    {
        var text = p.S("format") is { } format ? Format(format, p["value"]) : p["value"]?.ToString() ?? string.Concat((node["children"] as JsonArray ?? []).OfType<JsonValue>());
        var variant = p.S("variant");
        var ink = p.S("tone") is { } tone ? InkOf(tone) : variant switch { "caption" => Ink.Muted, "label" => Ink.Secondary, _ => Ink.Foreground };
        var weight = p.S("weight") switch { "bold" => Weight.Bold, "semibold" => Weight.SemiBold, "medium" => Weight.Medium, _ => variant == "label" ? Weight.Medium : Weight.Normal };
        var size = variant is "caption" or "label" ? 11 : 13;
        if (p.B("selectable")) return Ui.Selectable(text, size, ink, mono: variant == "mono", cls: weight.Class());
        var lines = p.Maybe("truncate") is >= 1 and <= 100 and var n ? (int)n : 0;
        if (lines <= 1) return Ui.Text(text, size, ink, weight, wrap: lines == 0, mono: variant == "mono");
        return new Div
        {
            Class = Ui.Join("min-w-0 overflow-hidden whitespace-pre-wrap [display:-webkit-box] [-webkit-box-orient:vertical]", ink.Class(), weight.Class(), KitStyle.SizeClass(size), variant == "mono" ? "font-mono" : null),
            Style = $"-webkit-line-clamp:{lines}",
            Children = [text],
        };
    }

    private static Node Heading(JsonObject node, JsonObject p)
        => Ui.Text(p["value"]?.ToString() ?? string.Concat((node["children"] as JsonArray ?? []).OfType<JsonValue>()),
            (int)Math.Clamp(p.Maybe("level") ?? 2, 1, 4) switch { 1 => 22, 2 => 18, 3 => 15, _ => 14 }, weight: Weight.SemiBold, wrap: true);

    /// <summary>RichText (and parsed Markdown): one paragraph of bold / italic / strike / code / link spans.</summary>
    private Node RichText(JsonObject p) => new Div
    {
        Class = Ui.Join("min-w-0 select-text whitespace-pre-wrap", p.S("variant") == "caption" ? "text-[12px] text-secondary" : "text-[13px] text-foreground"),
        Children =
        [
            .. Objects(p["spans"]).Select((span, i) =>
            {
                var link = span["link"]?.ToString();
                var run = new Span(span["text"]?.ToString() ?? "")
                {
                    Key = i,
                    Class = Ui.Join(span["bold"] is null ? null : "font-semibold", span["italic"] is null ? null : "italic", span["strike"] is null ? null : "line-through",
                        span["code"] is null ? null : "rounded-[4px] bg-surface-muted font-mono text-[12px]", link is null ? null : "cursor-pointer text-accent underline"),
                };
                if (link is not null)
                {
                    run.Role = Role.Link;
                    run.OnClick = _ =>
                    {
                        if (span.S("action") is { } action) Session.Send(action, new JsonObject { ["href"] = link });
                        else host.Link(link);
                    };
                }
                return run;
            }),
        ],
    };

    private static Node Code(JsonObject p)
    {
        var name = p.S("filename") ?? p.S("language") ?? "text";
        double? height = p["maxHeight"] is { } max ? Size(max, 384) : null;
        return p.B("wrap") ? Ui.CodeBox(p.S("value") ?? "", maxHeight: height) : CodePanel.Create(p.S("value") ?? "", name, 18, height);
    }

    private static string Diff(JsonObject p)
    {
        var before = (p.S("before") ?? "").Split('\n');
        var after = (p.S("after") ?? "").Split('\n');
        var old = before.ToHashSet();
        var now = after.ToHashSet();
        return string.Join('\n', before.Where(l => !now.Contains(l)).Select(l => "- " + l).Concat(after.Select(l => (old.Contains(l) ? "  " : "+ ") + l)));
    }

    // ---- display

    private Node IconOf(JsonObject p)
    {
        var size = p.S("size") switch { "lg" => 22, "sm" => 13, _ => 16 };
        if (p.S("src") is { } src) return new UiImage { Host = host, Source = src, Box = size };
        return p.S("name") is null && p.S("brand") is { } brand ? BrandIcon.Provider(brand, brand, size) : Glyph(p.S("name") ?? p.S("brand"), size, p.S("tone"));
    }

    private Node Avatar(JsonObject p)
    {
        var size = p.S("size") switch { "lg" => 40, "sm" => 20, _ => 28 };
        var name = p.S("name") ?? "";
        return new Div
        {
            Class = "relative shrink-0",
            Style = $"width:{KitStyle.Px(size)};height:{KitStyle.Px(size)}",
            Role = Role.Image,
            AriaLabel = name,
            Children =
            [
                new Div
                {
                    Class = "flex size-full items-center justify-center overflow-hidden rounded-pill bg-accent-subtle",
                    Style = $"font-size:{KitStyle.Px(size * 0.4)}",
                    Children = [p.S("src") is { } src ? new UiImage { Host = host, Source = src, Box = size, Fit = "cover" } : p.S("icon") is { } icon ? Glyph(icon, size / 2, "accent") : name.Length > 0 ? Initial(name) : ""],
                },
                p.S("status") is { } status ? new Div { Class = Ui.Join("absolute bottom-0 right-0 size-2 rounded-pill ring-2 ring-background", Fill(status)) } : null,
            ],
        };
    }

    /// <summary>The first letter of a name, as an avatar shows it.</summary>
    public static string Initial(string name) => StringInfo.GetNextTextElement(name).ToUpperInvariant();

    private static Node KeyValues(JsonObject p)
    {
        var columns = (int)Math.Clamp(p.Maybe("columns") ?? 1, 1, 6);
        var grid = new Div { Class = "grid min-w-0 items-center gap-x-4 gap-y-1.5", Style = $"grid-template-columns:repeat({columns}, auto minmax(0, 1fr))" };
        foreach (var (item, i) in Objects(p["items"]).Select((item, i) => (item, i)))
        {
            var value = item["value"]?.ToString() ?? "—";
            var text = Small(value, mono: item.B("mono"));
            grid.Children.Add(new Div { Key = $"l{i}", Children = [Muted(item["label"]?.ToString() ?? "")] });
            grid.Children.Add(new Div { Key = $"v{i}", Class = "min-w-0", Children = [item.B("copy") ? Ui.Row(4, text, Ui.CopyButton(value)) : text] });
        }
        return grid;
    }

    private Node EmptyState(JsonObject p) => new Div
    {
        Class = "flex min-w-0 flex-col items-center gap-1.5 py-6 text-center",
        Children = [Glyph(p.S("icon") ?? "inbox", 24), Ui.Text(p.S("title"), 13, weight: Weight.Medium, wrap: true), p.S("detail") is { } detail ? Muted(detail) : null, One(p["action"])],
    };

    private static string Fill(string? tone) => tone switch { "accent" => "bg-accent", "success" => "bg-success", "warning" => "bg-warning", "danger" => "bg-danger", _ => "bg-secondary" };

    /// <summary>A bar filled to <paramref name="value"/> (0 to 1; NaN = still going). Without a tone it warns as it fills.</summary>
    public static Node Bar(double value, string? label, string? tone) => Ui.Stack(4, string.IsNullOrEmpty(label) ? null : Small(label, Ink.Secondary), Track(value, label, tone));

    /// <summary>The bar alone.</summary>
    public static Node Track(double value, string? label, string? tone) => new Progress
    {
        Value = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1), Max = 1, Indeterminate = double.IsNaN(value), Size = ControlSize.Medium, Rest = Ui.Named(label),
        Tone = (tone ?? (value > 0.9 ? "danger" : value > 0.75 ? "warning" : "accent")) switch { "danger" => ProgressTone.Danger, "warning" => ProgressTone.Warning, "success" => ProgressTone.Success, _ => ProgressTone.Accent },
    };

    private Node Meter(JsonObject p)
    {
        var max = p.N("max") is > 0 and var top ? top : 100;
        var segments = Objects(p["segments"]).ToList();
        var label = p.S("label") ?? $"{Format("number", p["value"])} / {Format("number", JsonValue.Create(max))}";
        if (segments.Count == 0) return Bar(p.N("value") / max, label, null);
        return Ui.Stack(4, Small(label, Ink.Secondary),
            new Div
            {
                Class = "flex h-1.5 w-full flex-row overflow-hidden rounded-pill bg-surface-muted",
                Children = [.. segments.Select((s, i) => new Div { Key = i, Class = Ui.Join("h-full", Fill(s.S("tone") ?? "accent")), Style = string.Create(CultureInfo.InvariantCulture, $"width:{Math.Clamp((s.Maybe("value") ?? 0) / max, 0, 1) * 100:0.##}%") })],
            },
            segments.Any(s => s.S("label") is not null)
                ? new Div
                {
                    Class = "flex flex-row flex-wrap items-center gap-x-3 gap-y-1",
                    Children = [.. segments.Select((s, i) => new Div { Key = i, Class = "flex flex-row items-center gap-1.5", Children = [new Div { Class = Ui.Join("size-2 rounded-pill", Fill(s.S("tone") ?? "accent")) }, Ui.Text($"{s.S("label")} {Format("number", s["value"])}", 11, Ink.Secondary)] })],
                }
                : null);
    }

    // The tone of the highest threshold reached.
    private static string? GaugeTone(JsonObject p)
        => p.S("tone") ?? Objects(p["thresholds"]).Where(t => p.N("value") >= t.N("at")).OrderBy(t => t.N("at")).LastOrDefault()?.S("tone");

    private Node Metric(JsonObject p) => new Div
    {
        Class = "flex h-full min-w-0 flex-col gap-1 rounded-[12px] border border-border bg-surface-raised p-4",
        Children =
        [
            Ui.Row(6, p.S("icon") is { } icon ? Glyph(icon, 13) : null, Ui.Text(p.S("label"), 11, Ink.Secondary)),
            Ui.Split(Ui.Text(Format(p.S("format"), p["value"]), 18, p.S("tone") is { } tone ? InkOf(tone) : Ink.Foreground, Weight.SemiBold, cls: "tabular-nums"),
                p["trend"] is JsonArray trend ? UiDrawn.Sparkline(host, [.. trend.Select(Num)], p.S("tone"), true) : null),
            p.Maybe("delta") is { } delta ? Small((delta >= 0 ? "▲ " : "▼ ") + Format("percent", JsonValue.Create(Math.Abs(delta))), delta >= 0 ? Ink.Success : Ink.Danger) : null,
        ],
    };

    // Weeks as columns of seven days.
    private static Node Heatmap(JsonObject p)
    {
        var days = Objects(p["days"]).Take(3700).ToList();
        var max = Math.Max(1, days.Select(d => d.Maybe("value") ?? 0).DefaultIfEmpty(1).Max());
        Node Day(JsonObject day, int index)
        {
            var value = day.Maybe("value") ?? 0;
            var tint = value == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"opacity:{Math.Clamp(0.25 + (0.75 * value / max), 0, 1):0.###}");
            return new Div { Key = index, Class = "flex size-[10px]", Children = [Ui.Tip($"{day["date"]}: {day["value"]}", new Div { Class = Ui.Join("size-[10px] rounded-[2px]", value == 0 ? "bg-surface-muted" : Fill(p.S("tone") ?? "accent")), Style = tint })] };
        }
        return new Div
        {
            Class = "flex min-w-0 flex-row gap-0.5 overflow-x-auto",
            Children = [.. days.Chunk(7).Select((week, i) => new Div { Key = i, Class = "flex shrink-0 flex-col gap-0.5", Children = [.. week.Select(Day)] })],
        };
    }
}
