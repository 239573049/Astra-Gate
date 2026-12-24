using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Components.Plugins;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Settings;
using static Astra.Desktop.PluginUi.UiJson;
using Option = Astra.Desktop.Components.Kit.Option;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// Maps a plugin view's nodes onto the app's controls (design/plugin-v2 04): the same vocabulary the web renders (web/src/plugin-ui/render.tsx), props as
/// tokens only. What only shows something is built here; a node with state of its own is a <see cref="UiNode"/> component. Events go back as { action, args }.
/// </summary>
internal sealed partial class UiRender(PluginViewHost host)
{
    /// <summary>The inputs: nodes with a name whose value lives in the view's local bag.</summary>
    public static readonly HashSet<string> Inputs =
    [
        "TextField", "PasswordField", "TextArea", "NumberField", "MoneyField", "SearchField", "CodeField", "Switch", "Checkbox", "RadioGroup", "RadioCards", "Segmented", "Select",
        "Combobox", "MultiSelect", "ChipGroup", "TagInput", "Slider", "DatePicker", "DateRangePicker", "TimePicker", "KeyValueEditor", "ListEditor", "ModelPicker", "ProviderPicker",
        "AccountPicker", "ClientPicker", "TokenPicker", "ProtocolPicker",
    ];

    // Drawn at their own size; everything else takes the width it gets.
    private static readonly HashSet<string> Natural =
    [
        "Badge", "Button", "IconButton", "ButtonGroup", "SplitButton", "CopyButton", "ConfirmButton", "Menu", "Popover", "Switch", "Checkbox", "Icon", "Avatar", "Kbd", "StatusDot", "Link",
        "RequestLink", "TraceLink", "Segmented", "QRCode", "Gauge", "Spinner", "Sparkline", "NumberField", "MoneyField", "DatePicker", "DateRangePicker", "TimePicker", "Select", "Combobox",
        "ModelPicker", "ProviderPicker", "AccountPicker", "ClientPicker", "TokenPicker", "ProtocolPicker", "Breadcrumb", "Counter", "Money",
    ];

    /// <summary>The components this shell renders (reported when a view opens); PluginUiRenderTests checks them against components.json.</summary>
    public static IReadOnlyList<string> Components => PluginUiProtocol.Components;

    private ViewSession Session => host.Session;

    private string Width => host.WidthClass;

    // Fields as wide as their column: in a row, where nothing sets their width, they get one of their own.
    private static readonly HashSet<string> Typed = ["TextField", "PasswordField", "SearchField", "TextArea", "CodeField", "TagInput"];

    /// <summary>A node of the tree, with what every node can have (04 §1): visibility, size, tooltip, disabled, accessible name.</summary>
    public Node Build(JsonObject node, string key, bool inRow = false)
    {
        var p = Props(node);
        var type = node.S("type") ?? "";
        if (!PluginUiProtocol.Flag(p["visible"], Session.Local, true)) return new Fragment { Key = key };
        Node content;
        try
        {
            content = Content(type, node, p);
        }
        catch (Exception e) when (IsBadTree(e))
        {
            content = Small($"{type}: {e.Message}");
        }
        if (p.B("autoFocus")) content = new UiAutoFocus { Child = content };
        var disabled = PluginUiProtocol.Flag(p["disabled"], Session.Local, false);
        var wrapper = new Div { Key = key, Class = Ui.Join(Natural.Contains(type) ? "flex min-w-0 max-w-full flex-row items-center" : "min-w-0 max-w-full", disabled ? "opacity-50" : null), Style = Sizes(p) ?? (inRow && Typed.Contains(type) ? "width:200px" : null) };
        if (node["key"]?.ToString() is { } id) wrapper.Attributes["data-plugin-key"] = id;
        if (p.S("testId") is { } test) wrapper.Attributes["data-testid"] = test;
        if (p.S("name") is { } name && Inputs.Contains(type)) wrapper.Attributes["data-plugin-input"] = name;
        if (disabled) wrapper.Attributes["inert"] = "";
        if (p.S("a11yLabel") is { } label && type is not ("IconButton" or "Button") && !Inputs.Contains(type)) wrapper.AriaLabel = label;
        wrapper.Children.Add(p.S("tooltip") is { } tip ? Ui.Tip(tip, content) : content);
        return wrapper;
    }

    /// <summary>The errors a malformed tree causes: the node shows them, the rest of the view stays.</summary>
    public static bool IsBadTree(Exception e) => e is InvalidOperationException or FormatException or JsonException or ArgumentException or OverflowException;

    private string? Sizes(JsonObject p)
    {
        var css = "";
        var width = PluginUiProtocol.Responsive(p["width"], Width) as JsonValue;
        if (width?.ToString() == "fill") css += "width:100%;";
        else if (Token(width) is { } w) css += $"width:{KitStyle.Px(w)};";
        if (Token(p["maxWidth"]) is { } max) css += $"max-width:{KitStyle.Px(max)};";
        if (Token(p["minWidth"]) is { } min) css += $"min-width:{KitStyle.Px(min)};";
        if (p.Maybe("grow") is { } grow) css += grow > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"flex:{grow:0.###} 1 0;") : "";
        if (p.Maybe("span") is >= 1 and <= 24 and var span) css += $"grid-column:span {(int)span};";
        css += p.S("alignSelf") switch { "start" => "align-self:flex-start;", "center" => "align-self:center;", "end" => "align-self:flex-end;", "stretch" => "align-self:stretch;", _ => "" };
        return css.Length > 0 ? css : null;
    }

    private static double? Token(JsonNode? v)
        => v is not JsonValue value ? null : value.TryGetValue<double>(out var px) ? double.IsFinite(px) && px >= 0 ? px : null : PluginUiProtocol.Width(value.ToString()) is var w && !double.IsNaN(w) ? w : null;

    /// <summary>The nodes of a list, each with a key of its own: its key, else its position and type (a plugin can repeat a key).</summary>
    public IEnumerable<Node> Nodes(IEnumerable<JsonObject> list, bool inRow = false)
    {
        var used = new HashSet<string>();
        var index = 0;
        foreach (var node in list)
        {
            var key = node["key"]?.ToString() is { } own ? "k:" + own : $"{index}:{node.S("type")}";
            if (!used.Add(key)) used.Add(key = $"{index}:{key}");
            index++;
            yield return Build(node, key, inRow);
        }
    }

    /// <summary>A node's children.</summary>
    public IEnumerable<Node> Children(JsonObject node, bool inRow = false) => Nodes(UiJson.Children(node), inRow);

    /// <summary>A prop that is one node.</summary>
    public Node? One(JsonNode? node) => node is JsonObject o ? Build(o, "one") : null;

    private Div Column(JsonObject node, double gap) => new() { Class = "flex min-w-0 flex-col", Style = $"gap:{KitStyle.Px(gap)}", Children = [.. Children(node)] };

    /// <summary>A prop that is a list of nodes, in a row; null when it is not there.</summary>
    public Node? Line(JsonNode? list, double gap = 8)
        => list is JsonArray ? new Div { Class = "flex min-w-0 flex-row flex-wrap items-center", Style = $"gap:{KitStyle.Px(gap)}", Children = [.. Nodes(Objects(list), true)] } : null;

    private T Make<T>(JsonObject node) where T : UiNode, new() => new() { Host = host, R = this, Json = node, Version = host.Version };

    /// <summary>A prop shown when a list has nothing in it.</summary>
    public Node Empty(JsonObject p) => One(p["empty"]) ?? Muted(Loc.T("pluginUi.empty"));

    private Node Content(string type, JsonObject node, JsonObject p) => type switch
    {
        "Page" => Page(node, p),
        "Stack" => Stack(node, p),
        "Grid" => Grid(node, p),
        "Split" => Make<UiSplit>(node),
        "Scroll" => new Div
        {
            Class = p.S("direction") switch { "horizontal" => "min-w-0 overflow-x-auto", "both" => "min-w-0 overflow-auto", _ => "min-w-0 overflow-y-auto" },
            Style = p.S("direction") == "horizontal" ? null : $"max-height:{KitStyle.Px(Size(p["maxHeight"], 480))}",
            Children = [.. Children(node)],
        },
        "Box" => Box(node, p),
        "Divider" => Divider(p),
        "Spacer" => new Div { Class = "shrink-0", Style = $"width:{KitStyle.Px(PluginUiProtocol.Gap(p.S("size") ?? "4"))};height:{KitStyle.Px(PluginUiProtocol.Gap(p.S("size") ?? "4"))}" },
        "Sticky" => new Div { Class = p.S("edge") == "bottom" ? "sticky bottom-0 z-10 bg-background" : "sticky top-0 z-10 bg-background", Children = [.. Children(node)] },
        "Group" => new SettingsGroup { Title = p.S("title"), Footer = p.S("footer") ?? p.S("description"), Action = Line(p["actions"]), Rows = p.B("dense") ? [.. Children(node).Select(Dense)] : [.. Children(node)] },
        "Row" => new SettingsRow
        {
            Label = p.S("label"), Detail = p.S("detail"), Hint = p.S("hint"), Selected = p.B("selected"), Icon = p.S("icon") is { } icon ? Glyph(icon) : null,
            Trailing = [.. Children(node)], OnPress = p.Has("onPress") ? () => Fire(node, "onPress") : null,
        },
        "Card" => Card(node, p),
        "Section" => Section(node, p),
        "Tabs" => Make<UiTabs>(node),
        "Tab" => Column(node, 12),
        "Boundary" => p.B("busy") ? One(p["loading"]) ?? Ui.Spinner() : Session.Error is not null && One(p["error"]) is { } failed ? failed : Column(node, 12),
        "Accordion" => Make<UiAccordion>(node),
        "AccordionItem" or "Disclosure" => Make<UiDisclosure>(node),
        "Stepper" => Stepper(p),
        "Timeline" => Timeline(p),
        "Breadcrumb" => Breadcrumb(p),
        "Toolbar" => Ui.Split(Line(p["start"]) ?? new Fragment(), Line(p["end"])),
        "Text" => TextOf(node, p),
        "Heading" => Heading(node, p),
        "RichText" => RichText(p),
        "Markdown" => Small(p.S("value") ?? ""),
        "Code" => Code(p),
        "JsonView" => CodePanel.Create(p["value"] is { } json ? JsonText.Indented(json) : "null", "json", 24),
        "DiffView" => CodePanel.Create(Diff(p), p.S("language") is { } lang ? lang + " diff" : "diff", 30, diff: true),
        "Link" => Ui.Link(p.S("label") ?? p.S("href") ?? "", () => { if (!Fire(node, "onPress") && p.S("href") is { } href) host.Link(href); }, 13),
        "Icon" => IconOf(p),
        "Image" => new UiImage { Host = host, Source = Themed(p["src"]), Alt = p.S("alt"), Fit = p.S("fit"), Radius = p.S("radius"), Ratio = p.Maybe("ratio") },
        "Avatar" => Avatar(p),
        "Badge" => Badge(p.S("label") ?? "", ToneOf(p.S("tone")), p.S("icon")),
        "StatusDot" => Ui.Row(6, new StatusDot { Tone = ToneOf(p.S("tone")), IsPulsing = p.B("pulse") }, p.S("label") is { } dot ? Small(dot) : null),
        "Kbd" => Ui.Row(2, [.. Strings(p["keys"]).Select(k => (Node)new Kbd { Text = k })]),
        "KV" => KeyValues(p),
        "Alert" or "Banner" => Make<UiAlert>(node),
        "EmptyState" => EmptyState(p),
        "Skeleton" => new Skeleton
        {
            Shape = p.S("shape") switch { "block" => SkeletonShape.Rectangle, "circle" => SkeletonShape.Circle, _ => SkeletonShape.Text }, Lines = (int)Math.Clamp(p.Maybe("lines") ?? 3, 1, 20),
            Width = p.S("shape") == "circle" ? "40px" : null, Height = p.S("shape") switch { "circle" => "40px", "block" => "96px", _ => null },
        },
        "Spinner" => Ui.Row(8, Ui.Spinner(p.S("size") switch { "lg" => 22, "sm" => 13, _ => 16 }), p.S("label") is { } wait ? Muted(wait) : null),
        "Progress" => p.S("variant") == "ring" ? UiDrawn.Ring(host, p.N("value"), p.S("label"), p.S("tone")) : Bar(p.N("value"), p.S("label"), p.S("tone")),
        "Meter" => Meter(p),
        "Counter" => Ui.Text(Format(p.S("format") ?? "number", p["value"]), 22, weight: Weight.SemiBold, cls: "tabular-nums"),
        "QRCode" => UiDrawn.Qr(p.S("value") ?? "", p.S("size") switch { "lg" => 220, "sm" => 120, _ => 160 }),
        "Button" => Make<UiButton>(node),
        "IconButton" => Ui.IconButton(Lucide.Named(p.S("icon"), LucideIconKind.Circle), p.S("a11yLabel") ?? p.S("icon") ?? "", () => Fire(node, "onPress"),
            variant: Variant(p.S("variant"), ButtonVariant.Ghost), loading: Busy(node, p), size: Control(p)),
        "ButtonGroup" => new Div { Class = "flex min-w-0 flex-row flex-wrap items-center gap-2", Children = [.. Children(node)] },
        "SplitButton" => Ui.Row(4, Ui.Button(p.S("label"), () => Fire(node, "onPress"), Variant(p.S("variant")), loading: Busy(node, p)),
            Ui.Menu(Ui.IconButton(LucideIconKind.ChevronDown, p.S("label") ?? Loc.T("common.more"), null, variant: Variant(p.S("variant"))), MenuItems(p["items"], a => Send(a)))),
        "CopyButton" => Ui.CopyButton(p.S("value") ?? "", p.S("label")),
        "ConfirmButton" => Make<UiConfirmButton>(node),
        "Menu" => Ui.Menu(One(p["trigger"]) ?? (p.S("label") is { } menu && p.S("icon") is not null
            ? Ui.Button(menu, null, icon: Lucide.Named(p.S("icon"), LucideIconKind.Ellipsis))
            : Ui.IconButton(Lucide.Named(p.S("icon"), LucideIconKind.Ellipsis), p.S("label") ?? Loc.T("common.more"), null)), MenuItems(p["items"], a => Send(a)), PopperAlign.Start),
        "ContextMenu" => new ContextMenu { Items = ContextItems(p), Children = [new Div { Class = "min-w-0", Children = [.. Children(node)] }] },
        "TextField" or "SearchField" or "PasswordField" => Make<UiTextField>(node),
        "TextArea" or "CodeField" => Make<UiTextArea>(node),
        "NumberField" or "MoneyField" => Make<UiNumber>(node),
        "Switch" or "Checkbox" => Make<UiFlag>(node),
        "RadioGroup" or "Segmented" or "RadioCards" => Make<UiPick>(node),
        "Select" or "Combobox" => Make<UiSelect>(node),
        "MultiSelect" or "ChipGroup" => Make<UiChips>(node),
        "TagInput" => Make<UiTags>(node),
        "Slider" => Make<UiSlider>(node),
        "DatePicker" => Make<UiDate>(node),
        "DateRangePicker" => Make<UiDateRange>(node),
        "TimePicker" => Make<UiTime>(node),
        "KeyValueEditor" => Make<UiKeyValues>(node),
        "ListEditor" => Make<UiListEditor>(node),
        "FileDrop" => Make<UiFileDrop>(node),
        "Form" => Make<UiForm>(node),
        "Field" => Make<UiField>(node),
        "FieldGroup" => FieldGroup(node, p),
        "Table" => Make<UiTable>(node),
        "List" => Make<UiList>(node),
        "Tree" => Make<UiTree>(node),
        "Pagination" => Pager(node, (int)(p.Maybe("page") ?? 1), TableLogic.Pages(p.Maybe("total") ?? 0, p.N("pageSize") is > 0 and var size ? size : 20)),
        "LogView" => Make<UiLog>(node),
        "MetricCard" => Metric(p),
        "Sparkline" => UiDrawn.Sparkline(host, [.. (p["data"] as JsonArray ?? []).Select(Num)], p.S("tone"), p.B("area")),
        "Chart" => Make<UiChart>(node),
        "Heatmap" => Heatmap(p),
        "Gauge" => UiDrawn.Gauge(host, p.N("value"), p.N("max") is > 0 and var top ? top : 100, p.S("label"), GaugeTone(p)),
        "Canvas" => Make<UiCanvas>(node),
        "Sheet" or "Dialog" => p.B("open") ? Make<UiModal>(node) : new Fragment(),
        "Popover" => new Popover
        {
            Children =
            [
                new PopoverTrigger { AsChild = true, Children = [new Div { Class = "cursor-pointer", Children = [One(p["trigger"]) ?? Ui.IconButton(LucideIconKind.Ellipsis, Loc.T("common.more"), null)] }] },
                new PopoverContent { Align = PopperAlign.Start, Class = "w-auto p-3 text-[13px]", Children = [Column(node, 8)] },
            ],
        },
        "ModelPicker" or "ProviderPicker" or "AccountPicker" or "ClientPicker" or "TokenPicker" or "ProtocolPicker" => Make<UiDomainPicker>(node),
        "ModelLabel" or "ProviderLabel" or "ClientLabel" => Make<UiDomainLabel>(node),
        "Money" => Small(Format("money", p["value"])),
        "RequestLink" => Ui.Link(p.S("label") ?? p.S("id") ?? "", () => host.Link("/requests?id=" + Uri.EscapeDataString(p.S("id") ?? "")), 13),
        "TraceLink" => Ui.Link(p.S("label") ?? p.S("id") ?? "", () => host.Link("/traces/requests/" + Uri.EscapeDataString(p.S("id") ?? "")), 13),
        "UsageBar" => Bar(p.N("limit") > 0 ? p.N("used") / p.N("limit") : double.NaN,
            $"{p.S("label")} {Format(p.S("format") ?? "number", p["used"])}{(p.N("limit") > 0 ? " / " + Format(p.S("format") ?? "number", p["limit"]) : "")}".Trim(), null),
        _ => One(p["fallback"]) ?? Small(Loc.T("pluginUi.unsupported", ("type", type))),
    };

    // Rows of a dense group: a row's own padding is the kit's, so the density goes through its context.
    private static Node Dense(Node row) => new UiDense { Key = row.Key, Child = row };

    // ---- helpers

    /// <summary>A value as its format token says.</summary>
    public string Format(string? kind, JsonNode? value) => PluginUiProtocol.Format(kind, value, PluginViewHost.Locale);

    /// <summary>Body text.</summary>
    public static Node Small(string text, Ink ink = Ink.Foreground, bool mono = false) => Ui.Text(text, 13, ink, wrap: true, mono: mono);

    /// <summary>Secondary body text.</summary>
    public static Node Muted(string text) => Small(text, Ink.Muted);

    /// <summary>A tone token as the kit's.</summary>
    public static Tone ToneOf(string? tone) => tone switch { "accent" => Tone.Accent, "success" => Tone.Green, "warning" => Tone.Orange, "danger" => Tone.Red, _ => Tone.Neutral };

    /// <summary>A tone token as a text color.</summary>
    public static Ink InkOf(string? tone) => tone switch { "accent" => Ink.Accent, "success" => Ink.Success, "warning" => Ink.Warning, "danger" => Ink.Danger, _ => Ink.Secondary };

    /// <summary>A Lucide icon by its token name.</summary>
    public static Node Glyph(string? name, double size = 16, string? tone = null)
        => string.IsNullOrEmpty(name) ? new Fragment() : Ui.Icon(PluginShell.IconKind(name), size, InkOf(tone));

    private string? Themed(JsonNode? src) => src is JsonObject o ? (host.Dark ? o.S("dark") : null) ?? o.S("light") : (src as JsonValue)?.ToString();

    private static ButtonVariant Variant(string? name, ButtonVariant fallback = ButtonVariant.Secondary) => name switch
    {
        "primary" => ButtonVariant.Primary,
        "secondary" => ButtonVariant.Secondary,
        "danger" => ButtonVariant.Danger,
        "ghost" or "link" => ButtonVariant.Ghost,
        _ => fallback,
    };

    private static ControlSize Control(JsonObject p) => p.S("size") == "lg" ? ControlSize.Medium : ControlSize.Small;

    private bool Busy(JsonObject node, JsonObject p) => p.B("loading") || (Session.BusyKey is { } key && key == node["key"]?.ToString());

    /// <summary>A Button node; <paramref name="press"/> is what it does.</summary>
    public Node ButtonOf(JsonObject node, JsonObject p, Action press)
        => Ui.Button(p.S("label"), press, Variant(p.S("variant")), p.S("icon") is { } icon ? PluginShell.IconKind(icon) : null, Busy(node, p), size: Control(p), tip: p.S("label") is null ? p.S("a11yLabel") : null,
            cls: p.S("variant") == "link" ? "text-accent" : null);

    private static Node Badge(string label, Tone tone, string? icon)
        => icon is null ? Ui.Badge(label, tone) : Ui.Row(4, Glyph(icon, 13, tone switch { Tone.Accent => "accent", Tone.Green => "success", Tone.Orange => "warning", Tone.Red => "danger", _ => null }), Ui.Badge(label, tone));

    /// <summary>Menu entries of a plugin; a separator item starts a group.</summary>
    public static List<MenuItem> MenuItems(JsonNode? items, Action<JsonNode?> send)
    {
        var list = new List<MenuItem>();
        var separate = false;
        foreach (var item in Objects(items))
        {
            if (item["separator"] is not null)
            {
                separate = true;
                continue;
            }
            list.Add(new MenuItem(item["label"]?.ToString() ?? "", item.S("icon") is { Length: > 0 } icon ? PluginShell.IconKind(icon) : null, () => send(item["action"]), item.S("tone") == "danger", separate, !item.B("disabled")));
            separate = false;
        }
        return list;
    }

    private List<ArcMenuItem> ContextItems(JsonObject p)
    {
        var list = new List<ArcMenuItem>();
        foreach (var item in MenuItems(p["items"], a => Send(a)))
        {
            if (item.SeparatorBefore && list.Count > 0) list.Add(ArcMenuItem.Separator());
            list.Add(new ArcMenuItem(Label: item.Label, Icon: item.Icon is { } kind ? Lucide.Document(kind) : null, Danger: item.Destructive, IsEnabled: item.Enabled, OnClick: item.OnSelect));
        }
        return list;
    }

    // ---- events

    /// <summary>Fires an event prop: its action with its args under the event's payload. False when the node does not listen.</summary>
    public bool Fire(JsonObject node, string prop, JsonObject? payload = null)
    {
        if (Props(node)[prop] is not JsonObject a || a.S("action") is not { } action) return false;
        Session.Send(action, Merge(a["args"], payload), node["key"]?.ToString());
        return true;
    }

    /// <summary>Sends an action given as a name or { action, args } (menu items, rows, spans), with <paramref name="payload"/> over its args.</summary>
    public void Send(JsonNode? action, JsonObject? payload = null)
    {
        if (action is JsonValue v && v.TryGetValue<string>(out var name)) Session.Send(name, payload ?? []);
        else if (action is JsonObject o && o.S("action") is { } own) Session.Send(own, Merge(o["args"], payload));
    }

    private static JsonNode Merge(JsonNode? args, JsonObject? payload)
    {
        if (payload is null) return args?.DeepClone() ?? new JsonObject();
        if (args is not JsonObject own) return payload;
        var merged = (JsonObject)own.DeepClone();
        foreach (var (key, value) in payload) merged[key] = value?.DeepClone();
        return merged;
    }

    /// <summary>The rows of a data component: a data channel (<c>source</c>) or the prop <paramref name="inline"/>.</summary>
    public List<JsonObject> Rows(JsonObject p, string inline)
        => p["source"] is JsonObject source && source.S("collection") is { } name ? Session.Collections.TryGetValue(name, out var found) ? found.Items : [] : [.. Objects(p[inline])];

    /// <summary>The data channel of a component, when it has one.</summary>
    public UiCollection? Collection(JsonObject p)
        => p["source"] is JsonObject source && source.S("collection") is { } name && Session.Collections.TryGetValue(name, out var found) ? found : null;

    /// <summary>The choices of a select-like input.</summary>
    public List<Option> Options(JsonObject p)
    {
        IEnumerable<JsonNode?> raw = Collection(p) is { } data ? data.Items : p["options"] as JsonArray ?? [];
        var list = new List<Option>();
        foreach (var item in raw)
        {
            if (item is JsonValue v) list.Add(new Option(v.ToString(), v.ToString()));
            else if (item is JsonObject o)
                list.Add(new Option(o["value"]?.ToString() ?? "", o["label"]?.ToString() ?? o["title"]?.ToString() ?? o["value"]?.ToString() ?? "", o["description"]?.ToString(),
                    o.S("icon") is { } icon ? PluginShell.IconKind(icon) : null, !o.B("disabled")));
        }
        return [.. list.Where(o => o.Value.Length > 0).DistinctBy(o => o.Value)];
    }

    /// <summary>"page / pages" between previous and next; fires onPage.</summary>
    public Node Pager(JsonObject node, int page, int pages)
    {
        var size = Props(node).Maybe("pageSize") ?? 20;
        void Go(int to) => Fire(node, "onPage", new JsonObject { ["page"] = to, ["pageSize"] = size });
        return new Div
        {
            Class = "flex flex-row items-center justify-end gap-1.5",
            Children =
            [
                Ui.IconButton(LucideIconKind.ChevronLeft, Loc.T("common.prev"), () => Go(page - 1), page > 1),
                Muted($"{page} / {pages}"),
                Ui.IconButton(LucideIconKind.ChevronRight, Loc.T("common.next"), () => Go(page + 1), page < pages),
            ],
        };
    }

    /// <summary>Focuses the first control under <paramref name="element"/>.</summary>
    public static bool FocusFirst(Element element)
    {
        if (element.IsFocusable) return element.Focus();
        foreach (var child in element.ElementChildren)
            if (FocusFirst(child)) return true;
        return false;
    }
}

/// <summary>
/// A node of a plugin's tree with state of its own. It is drawn again whenever the view is (<see cref="Version"/>), and keeps its state while its key
/// stays in the tree.
/// </summary>
internal abstract partial class UiNode : View
{
    /// <summary>The view it is in.</summary>
    public PluginViewHost Host { get; set; } = null!;

    /// <summary>The view's renderer.</summary>
    public UiRender R { get; set; } = null!;

    /// <summary>The node.</summary>
    public JsonObject Json { get; set; } = null!;

    /// <summary>The view's redraw count.</summary>
    public int Version { get; set; }

    /// <summary>The node's props.</summary>
    protected JsonObject P => Props(Json);

    /// <summary>What the node shows.</summary>
    protected abstract Node Draw();

    /// <inheritdoc />
    protected sealed override Node Render()
    {
        try
        {
            return Draw();
        }
        catch (Exception e) when (UiRender.IsBadTree(e))
        {
            return UiRender.Small($"{Json.S("type")}: {e.Message}");
        }
    }

    /// <summary>Fires an event prop of the node.</summary>
    protected bool Fire(string prop, JsonObject? payload = null) => R.Fire(Json, prop, payload);
}

/// <summary>Focuses the first control in it when it appears.</summary>
internal sealed partial class UiAutoFocus : Component
{
    private readonly AwAUI.UI.Ref<Element> _element = new();

    public Node? Child { get; set; }

    protected override void OnMount() => Root?.RequestAfterLayout(() => { if (_element.Current is { } e) UiRender.FocusFirst(e); });

    protected override Node Build() => new Div { Ref = _element, Class = "min-w-0", Children = [Child] };
}

/// <summary>Draws a settings row at the dense height.</summary>
internal sealed partial class UiDense : Component
{
    public Node? Child { get; set; }

    protected override Node Build() => Provide(new Density(true), Child ?? new Fragment());
}
