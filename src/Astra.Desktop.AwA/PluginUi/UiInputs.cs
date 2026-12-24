using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Platform;
using AwAUI.Platform;
using static Astra.Desktop.PluginUi.UiJson;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// An input of the tree (03 §6.1). A named one keeps its value in the view's local bag, which <see cref="PluginViewHost"/> reconciles with the host; one
/// without a name keeps it here until the plugin gives another.
/// </summary>
internal abstract partial class UiInput : UiNode
{
    private JsonNode? _own;
    private string? _given;
    private IDisposable? _timer;
    private JsonNode? _waiting;

    /// <summary>The name it is stored under.</summary>
    protected string? Name => P.S("name");

    /// <summary>The accessible name: its own, or the label of the field around it.</summary>
    protected string? Label => P.S("a11yLabel") ?? P.S("label") ?? (TryUse<UiFieldLabel>(out var label) ? label.Text : null) ?? P.S("placeholder") ?? Name;

    /// <summary>Whether it can be changed.</summary>
    protected bool Editable => !P.B("readOnly") && !PluginUiProtocol.Flag(P["disabled"], Host.Session.Local, false);

    /// <summary>Whether its value is marked as wrong, by the plugin or the last form check.</summary>
    protected bool Invalid => P.B("invalid") || (Name is { } name && (Host.Refused.Contains(name) || Host.Session.FieldErrors.ContainsKey(name)));

    /// <summary>The value shown.</summary>
    protected JsonNode? Value
    {
        get
        {
            if (Name is { } name) return Host.Session.Local.GetValueOrDefault(name);
            var server = P["value"] ?? P["checked"];
            var json = server?.ToJsonString() ?? "null";
            if (json != _given)
            {
                _given = json;
                _own = server?.DeepClone();
            }
            return _own;
        }
    }

    /// <summary>The user changed it: kept at once; <c>onChange</c> fires now, after the pause of its <c>debounce</c> (text: 300 ms), or on blur (<c>commit</c>).</summary>
    protected void Set(JsonNode? value, bool now)
    {
        if (Name is { } name) Host.SetLocal(name, value);
        else
        {
            _ = Value;
            _own = value?.DeepClone();
            Refresh();
        }
        if (!P.Has("onChange")) return;
        _timer?.Dispose();
        _waiting = new JsonObject { ["value"] = value?.DeepClone() };
        if (P.S("commit") == "blur" && !now) return;
        var pause = now ? 0 : P.Maybe("debounce") ?? (value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? 300 : 0);
        if (pause <= 0) Flush();
        else _timer = UiThread.After(TimeSpan.FromMilliseconds(Math.Min(pause, 60_000)), Flush);
    }

    /// <summary>Fires the change that is still waiting.</summary>
    protected void Flush()
    {
        _timer?.Dispose();
        if (_waiting is not JsonObject payload) return;
        _waiting = null;
        Fire("onChange", payload);
    }

    /// <summary>A text box around which blur commits.</summary>
    protected Node Committing(Node box, string? cls = "min-w-0") => new Div { Class = cls, OnFocusOut = _ => Flush(), Children = [box] };

    /// <summary>Submits the form around it (Enter in a text field).</summary>
    protected UiForm? Form => TryUse<UiForm>(out var form) ? form : null;

    /// <inheritdoc />
    protected override void Detached() => Flush();
}

/// <summary>TextField, PasswordField and SearchField.</summary>
internal sealed partial class UiTextField : UiInput
{
    private bool _revealed;
    private IDisposable? _search;

    protected override Node Draw()
    {
        var type = Json.S("type");
        var secret = type == "PasswordField";
        var search = type == "SearchField";
        var text = Value?.ToString() ?? "";
        var form = Form;
        var max = P.Maybe("maxLength") is >= 0 and <= 1_000_000 and var limit ? (int)limit : (int?)null;
        void Changed(string typed)
        {
            // Over the limit nothing more is taken, as an input's maxlength does.
            Set(JsonValue.Create(max is { } most && typed.Length > most ? typed[..most] : typed), false);
            if (!search || !P.Has("onSearch")) return;
            _search?.Dispose();
            _search = UiThread.After(TimeSpan.FromMilliseconds(300), Search);
        }
        void Search()
        {
            _search?.Dispose();
            Fire("onSearch", new JsonObject { ["query"] = Value?.ToString() ?? "" });
        }
        void Enter()
        {
            Flush();
            if (search) Search();
            else form?.Submit();
        }
        Node? trailing = P.B("clearable") && text.Length > 0 && Editable
            ? Ui.IconButton(LucideIconKind.X, Loc.T(search ? "common.clearSearch" : "common.delete"), () => { Set(JsonValue.Create(""), true); if (search) Search(); })
            : secret && P.B("reveal")
                ? Ui.IconButton(_revealed ? LucideIconKind.EyeOff : LucideIconKind.Eye, Loc.T("tokens.details"), () => { _revealed = !_revealed; Refresh(); })
                : null;
        var error = Name is { } name && Host.Session.FieldErrors.TryGetValue(name, out var why) ? why : null;
        var box = new TextInput
        {
            Value = text, Changed = Changed, Submit = Enter, Name = Label, Enabled = Editable || P.B("readOnly"), ReadOnly = P.B("readOnly"), Invalid = Invalid, Masked = secret && !_revealed,
            Placeholder = P.S("placeholder") ?? (secret && P.B("hasValue") ? Loc.T("pluginUi.secretSet") : search ? Loc.T("pluginUi.search") : null), LeadingIcon = search ? LucideIconKind.Search : null, Trailing = trailing,
        };
        Node line = P.S("prefix") is null && P.S("suffix") is null ? box
            : Ui.Row(6, P.S("prefix") is { } before ? UiRender.Muted(before) : null, Ui.Grow(box), P.S("suffix") is { } after ? UiRender.Muted(after) : null);
        return Ui.Tip(error, Committing(line, "min-w-[min(200px,100%)]"));
    }

    protected override void Detached()
    {
        _search?.Dispose();
        base.Detached();
    }
}

/// <summary>TextArea and CodeField (monospace; checks JSON as it is typed).</summary>
internal sealed partial class UiTextArea : UiInput
{
    protected override Node Draw()
    {
        var code = Json.S("type") == "CodeField";
        var text = Value?.ToString() ?? "";
        var rows = (int)Math.Clamp(P.Maybe("rows") ?? 4, 1, 60);
        if (P.B("autoGrow")) rows = Math.Clamp(text.Count(c => c == '\n') + 1, rows, 30);
        var broken = code && P.S("language") == "json" && P.B("validate") && text.Trim().Length > 0 && !IsJson(text);
        return Ui.Stack(4,
            Committing(new Textarea
            {
                Value = text, ValueChanged = t => Set(JsonValue.Create(t), false), Rows = rows, Placeholder = P.S("placeholder"), Disabled = !Editable && !P.B("readOnly"), ReadOnly = P.B("readOnly"),
                Invalid = Invalid || broken, MaxLength = P.Maybe("maxLength") is >= 0 and <= 10_000_000 and var max ? (int)max : null, Class = code || P.B("mono") ? "font-mono text-[12px]" : "text-[13px]", Rest = Ui.Named(Label) ?? [],
            }),
            broken ? Ui.Note(Loc.T("pluginUi.invalidJson"), Ink.Danger) : null);
    }

    private static bool IsJson(string text)
    {
        try
        {
            return JsonNode.Parse(text) is var _;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>NumberField, and MoneyField whose value is nanodollars.</summary>
internal sealed partial class UiNumber : UiInput
{
    private const double Nano = 1e9;

    protected override Node Draw()
    {
        var money = Json.S("type") == "MoneyField";
        var raw = Num(Value);
        var whole = P.B("integer") && !money;
        var unit = P.S("unit") ?? (money ? P.S("currency") ?? "USD" : null);
        var step = P.N("step") is > 0 and var s ? s : 1;
        return Ui.Row(6,
            Ui.Sized(160, Committing(new NumberField
            {
                Value = double.IsNaN(raw) ? 0 : money ? raw / Nano : raw, Min = P.Maybe("min"), Max = P.Maybe("max"), Step = step, Precision = whole ? 0 : money ? 6 : Decimals(step, raw), Format = money ? "#,##0.######" : null,
                Size = ControlSize.Small, Disabled = !Editable, AllowNegative = P.Maybe("min") is null or < 0, Rest = Ui.Named(Label),
                Class = Invalid ? "border-danger" : null,
                ValueChanged = v => Set(money ? JsonValue.Create((long)Math.Round(v * Nano)) : whole ? JsonValue.Create((long)Math.Round(v)) : JsonValue.Create(v), false),
            })),
            unit is null ? null : UiRender.Muted(unit));
    }

    // Shown with as many decimals as the step or the value has, at most six.
    private static int Decimals(double step, double value)
    {
        for (var digits = 0; digits < 6; digits++)
            if (Math.Abs(Math.Round(step, digits) - step) < 1e-9 && (double.IsNaN(value) || Math.Abs(Math.Round(value, digits) - value) < 1e-9)) return digits;
        return 6;
    }
}

/// <summary>Switch and Checkbox.</summary>
internal sealed partial class UiFlag : UiInput
{
    protected override Node Draw()
    {
        var on = Value is JsonValue v && v.GetValueKind() == JsonValueKind.True;
        var label = P.S("label");
        void Asked(bool want) => Set(JsonValue.Create(want), true);
        if (Json.S("type") == "Checkbox")
            return new Checkbox { Checked = on, Indeterminate = P.B("indeterminate") && !on, CheckedChanged = Asked, Label = label, Disabled = !Editable, Rest = label is null ? Ui.Named(Label) : null };
        return label is null ? Ui.Toggle(on, Asked, Label, Editable) : Ui.LabeledToggle(on, Asked, label, enabled: Editable);
    }
}

/// <summary>Segmented, RadioGroup and RadioCards: one of a few.</summary>
internal sealed partial class UiPick : UiInput
{
    protected override Node Draw()
    {
        var options = R.Options(P);
        var value = Value?.ToString();
        void Chosen(string v) => Set(JsonValue.Create(v), true);
        switch (Json.S("type"))
        {
            case "RadioGroup":
                return new RadioGroup
                {
                    Value = value ?? "", ValueChanged = Chosen, Disabled = !Editable, Class = P.S("direction") == "row" ? "flex flex-row flex-wrap gap-4" : "flex flex-col items-start gap-2",
                    Orientation = P.S("direction") == "row" ? AwAUI.Controls.Primitives.Orientation.Horizontal : AwAUI.Controls.Primitives.Orientation.Vertical, Rest = Ui.Named(Label),
                    Children = [.. options.Select(o => new RadioGroupItem { Key = o.Value, Value = o.Value, Label = o.Label, Description = o.Detail, Disabled = !o.Enabled })],
                };
            case "RadioCards":
                var columns = Host.WidthClass == "compact" ? 1 : (int)Math.Clamp(P.Maybe("columns") ?? Math.Min(options.Count, 3), 1, 6);
                return new Div
                {
                    Class = "grid min-w-0 gap-2", Role = Role.Group, AriaLabel = Label, Style = $"grid-template-columns:repeat({columns}, minmax(0, 1fr))",
                    Children = [.. options.Select(o => Card(o, o.Value == value, Chosen))],
                };
            default:
                return Ui.Segmented(options.Select(o => (o.Value, o.Label)), value, v => { if (Editable) Chosen(v); }, Label);
        }
    }

    private Div Card(Option option, bool on, Action<string> chosen)
    {
        var enabled = Editable && option.Enabled;
        var card = new Div
        {
            Key = option.Value,
            Class = Ui.Join("flex min-w-0 flex-row items-start gap-2 rounded-[10px] border p-3 outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", on ? "border-accent bg-accent-subtle" : "border-border", enabled ? "cursor-pointer" : "opacity-50"),
            Role = Role.Radio,
            TabIndex = enabled ? 0 : -1,
            AriaLabel = option.Label,
            OnClick = _ => { if (enabled) chosen(option.Value); },
            OnKeyDown = e =>
            {
                if (!enabled || e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                chosen(option.Value);
            },
            Children = [option.Icon is { } icon ? Ui.Icon(icon, 16, Ink.Secondary) : null, Ui.Stack(2, Ui.Text(option.Label, 13, weight: Weight.Medium, wrap: true), option.Detail is { } about ? Ui.Note(about) : null)],
        };
        card.Attributes["aria-checked"] = on ? "true" : "false";
        return card;
    }
}

/// <summary>Select, and Combobox: with a search, text of one's own (<c>allowCustom</c>), or options the plugin finds (<c>onSearch</c>).</summary>
internal sealed partial class UiSelect : UiInput
{
    protected override Node Draw()
    {
        var options = R.Options(P);
        var value = Value?.ToString() ?? "";
        void Chosen(string v) => Set(JsonValue.Create(v), true);
        // A value that is not (or no longer) an option is still shown.
        if (value.Length > 0 && options.All(o => o.Value != value)) options.Insert(0, new Option(value, value));
        Node box = Json.S("type") == "Combobox"
            ? new UiCombo { Options = options, Value = value, Changed = Chosen, Name = Label, Placeholder = P.S("placeholder"), Enabled = Editable, Custom = P.B("allowCustom"), Search = P.Has("onSearch") ? q => Fire("onSearch", new JsonObject { ["query"] = q }) : null }
            : Ui.Choice(options, value, Chosen, 220, Label, P.S("placeholder"), Editable);
        return P.B("clearable") && value.Length > 0 && Editable ? Ui.Row(4, box, Ui.IconButton(LucideIconKind.X, Loc.T("common.delete"), () => Set(null, true))) : box;
    }
}

/// <summary>A box that filters its options as one types.</summary>
internal sealed partial class UiCombo : View
{
    private bool _open;
    private string _query = "";
    private int _active;
    private IDisposable? _timer;

    public List<Option> Options { get; set; } = [];

    public string Value { get; set; } = "";

    public Action<string>? Changed { get; set; }

    public string? Name { get; set; }

    public string? Placeholder { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Whether a text that is no option can be chosen.</summary>
    public bool Custom { get; set; }

    /// <summary>Asks for the options of a query; they are then shown as they come, unfiltered.</summary>
    public Action<string>? Search { get; set; }

    protected override void Detached() => _timer?.Dispose();

    protected override Node Render()
    {
        var label = Options.FirstOrDefault(o => o.Value == Value)?.Label;
        var query = _query.Trim();
        var shown = Search is not null || query.Length == 0 ? [.. Options] : Options.Where(o => o.Label.Contains(query, StringComparison.OrdinalIgnoreCase) || o.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (Custom && query.Length > 0 && Options.All(o => o.Value != query)) shown.Add(new Option(query, query));
        var active = Math.Clamp(_active, 0, Math.Max(0, shown.Count - 1));
        var trigger = new Div
        {
            Class = Ui.Join("flex h-7 w-[220px] max-w-full cursor-pointer flex-row items-center gap-2 rounded-control border border-border bg-surface px-2.5 text-[13px] outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", Enabled ? null : "pointer-events-none opacity-50"),
            Role = Role.ComboBox, TabIndex = Enabled ? 0 : -1, AriaLabel = Name,
            Children = [Ui.Grow(Ui.Text(label ?? Placeholder ?? Loc.T("common.select"), 13, label is null ? Ink.Muted : Ink.Foreground)), Ui.Icon(LucideIconKind.ChevronsUpDown, 13, Ink.Muted)],
        };
        return new Popover
        {
            Open = _open,
            OpenChanged = open =>
            {
                (_open, _query, _active) = (open && Enabled, "", 0);
                Refresh();
            },
            Children =
            [
                new PopoverTrigger { AsChild = true, Children = [trigger] },
                new PopoverContent
                {
                    Align = PopperAlign.Start, Class = "w-[260px] p-1.5 text-[13px]",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex flex-col gap-1",
                            OnKeyDownCapture = e =>
                            {
                                if (e.Key is "ArrowDown" or "ArrowUp")
                                {
                                    e.PreventDefault();
                                    _active = Math.Clamp(active + (e.Key == "ArrowDown" ? 1 : -1), 0, Math.Max(0, shown.Count - 1));
                                    Refresh();
                                }
                                else if (e.Key == "Enter" && shown.Count > 0)
                                {
                                    e.PreventDefault();
                                    Pick(shown[active]);
                                }
                            },
                            Children =
                            [
                                Ui.TextBox(_query, Typed, name: Loc.T("common.search"), placeholder: Loc.T("common.search"), icon: LucideIconKind.Search, autoFocus: true),
                                new Div
                                {
                                    Class = "flex max-h-64 flex-col overflow-y-auto", Role = Role.ListBox,
                                    Children =
                                    [
                                        shown.Count == 0 ? new Div { Key = "\0empty", Class = "px-2 py-1.5", Children = [Ui.Note(Loc.T("pluginUi.empty"))] } : null,
                                        .. shown.Select((o, i) => new Div
                                        {
                                            Key = o.Value, Role = Role.Option, AriaLabel = o.Label,
                                            Class = Ui.Join("flex cursor-pointer flex-row items-center gap-2 rounded-[6px] px-2 py-1.5 hover:bg-menu-hover", i == active ? "bg-menu-hover" : null),
                                            OnClick = _ => Pick(o),
                                            Children = [Ui.Grow(Ui.Stack(0, Ui.Text(o.Label), o.Detail is { } about ? Ui.Text(about, 11, Ink.Muted) : null)), o.Value == Value ? Ui.Icon(LucideIconKind.Check, 13, Ink.Accent) : null],
                                        }),
                                    ],
                                },
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private void Typed(string text)
    {
        (_query, _active) = (text, 0);
        Refresh();
        if (Search is not { } search) return;
        _timer?.Dispose();
        _timer = UiThread.After(TimeSpan.FromMilliseconds(300), () => search(text));
    }

    private void Pick(Option option)
    {
        if (!option.Enabled) return;
        _open = false;
        Refresh();
        Changed?.Invoke(option.Value);
    }
}

/// <summary>MultiSelect and ChipGroup: chips to press.</summary>
internal sealed partial class UiChips : UiInput
{
    protected override Node Draw()
        => Chips(R.Options(P), Json.S("type") == "MultiSelect" || P.NotFalse("multiple"));

    private Node Chips(List<Option> options, bool multiple) => UiChipRow.Create(options, Value, multiple, P.Maybe("max"), Editable, Label, v => Set(v, true));
}

/// <summary>A wrapping row of chips over a value (a text, or a list of them).</summary>
internal static class UiChipRow
{
    public static Node Create(List<Option> options, JsonNode? value, bool multiple, double? max, bool enabled, string? name, Action<JsonNode?> set)
    {
        var chosen = value is JsonArray list ? Strings(list) : value?.ToString() is { Length: > 0 } one ? [one] : [];
        return new Div
        {
            Class = "flex min-w-0 flex-row flex-wrap gap-1.5", Role = Role.Group, AriaLabel = name,
            Children =
            [
                .. options.Select(o =>
                {
                    var on = chosen.Contains(o.Value);
                    var chip = Ui.Button(o.Label, () =>
                    {
                        if (!multiple) set(JsonValue.Create(o.Value));
                        else if (on) set(UiJson.List(chosen.Where(v => v != o.Value)));
                        else if (max is not { } most || chosen.Count < most) set(UiJson.List([.. chosen, o.Value]));
                    }, on ? ButtonVariant.Primary : ButtonVariant.Secondary, o.Icon, enabled: enabled && o.Enabled);
                    chip.Key = o.Value;
                    return chip;
                }),
            ],
        };
    }
}

/// <summary>TagInput: a list of texts, each checked against <c>validate</c>; suggestions are added with a press.</summary>
internal sealed partial class UiTags : UiInput
{
    // The pattern is the plugin's: a slow one gives up.
    private static readonly TimeSpan PatternTime = TimeSpan.FromMilliseconds(100);

    protected override Node Draw()
    {
        var tags = Strings(Value);
        var max = P.Maybe("max") is >= 0 and <= 10_000 and var most ? (int)most : (int?)null;
        void Take(IEnumerable<string> wanted) => Set(UiJson.List(wanted.Where(t => tags.Contains(t) || Matches(P.S("validate"), t)).Distinct()), true);
        var more = Strings(P["suggestions"]).Where(s => s.Length > 0 && !tags.Contains(s)).Distinct().Take(20).ToList();
        return Ui.Stack(6,
            new Div { Class = "min-w-0", Role = Role.Group, AriaLabel = Label, Children = [new TagInput { Tags = tags, TagsChanged = Take, Placeholder = P.S("placeholder") ?? "", MaxTags = max, Disabled = !Editable, Class = Invalid ? "border-danger" : null }] },
            more.Count == 0 || (max is { } full && tags.Count >= full) ? null : new Div
            {
                Class = "flex flex-row flex-wrap gap-1",
                Children = [.. more.Select(s => new Div { Key = s, Children = [Ui.Button(s, () => Take([.. tags, s]), ButtonVariant.Ghost, LucideIconKind.Plus, enabled: Editable)] })],
            });
    }

    /// <summary>Whether <paramref name="text"/> matches a plugin's pattern, whole; a pattern that is wrong or too slow lets it through.</summary>
    public static bool Matches(string? pattern, string text)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        try
        {
            return Regex.IsMatch(text, $"^(?:{pattern})$", RegexOptions.CultureInvariant, PatternTime);
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return true;
        }
    }
}

/// <summary>Slider, or two of them for a <c>range</c>; the plugin hears the value when it is let go.</summary>
internal sealed partial class UiSlider : UiInput
{
    private (double Low, double High)? _moving;

    protected override Node Draw()
    {
        var min = P.Maybe("min") ?? 0;
        var max = P.Maybe("max") is { } top && top > min ? top : min + 100;
        var range = P.B("range");
        var low = range ? Num((Value as JsonArray)?.ElementAtOrDefault(0)) : Num(Value);
        var high = range ? Num((Value as JsonArray)?.ElementAtOrDefault(1)) : 0;
        var now = _moving ?? (double.IsNaN(low) ? min : Math.Clamp(low, min, max), !range ? 0 : double.IsNaN(high) ? max : Math.Clamp(high, min, max));
        Node One(string key, double value, Func<double, (double, double)> move) => new Slider
        {
            Key = key, Value = value, Min = min, Max = max, Step = P.N("step") is > 0 and var step ? step : 1, Disabled = !Editable, Rest = Ui.Named(Label),
            ValueChanged = v =>
            {
                _moving = move(v);
                Refresh();
            },
        };
        var marks = (P["marks"] as JsonArray ?? []).Select(m => m is JsonObject o ? (At: o.Maybe("value") ?? o.Maybe("at") ?? min, Text: o["label"]?.ToString()) : (At: Num(m), Text: null)).Where(m => m.At >= min && m.At <= max).Take(30).ToList();
        return new Div
        {
            Class = "flex w-[300px] max-w-full flex-row items-start gap-3",
            OnPointerUp = _ => UiThread.Post(() => Commit(range)),
            OnKeyUp = _ => Commit(range),
            Children =
            [
                new Div
                {
                    Class = "flex w-[240px] min-w-0 flex-col gap-1",
                    Children =
                    [
                        One("low", now.Item1, v => (range ? Math.Min(v, now.Item2) : v, now.Item2)),
                        range ? One("high", now.Item2, v => (now.Item1, Math.Max(v, now.Item1))) : null,
                        marks.Count == 0 ? null : new Div
                        {
                            Key = "marks", Class = "relative mx-2 h-4",
                            Children =
                            [
                                .. marks.Select((m, i) => new Div
                                {
                                    Key = i, Class = "absolute top-0 -translate-x-1/2 whitespace-nowrap text-[11px] text-muted", Style = string.Create(CultureInfo.InvariantCulture, $"left:{(m.At - min) / (max - min) * 100:0.##}%"),
                                    Children = [m.Text ?? m.At.ToString("0.######", CultureInfo.InvariantCulture)],
                                }),
                            ],
                        },
                    ],
                },
                Ui.Text(range ? $"{Show(now.Item1)} – {Show(now.Item2)}" : Show(now.Item1), 11, Ink.Secondary, cls: "shrink-0 tabular-nums"),
            ],
        };
    }

    private static string Show(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private void Commit(bool range)
    {
        if (_moving is not { } to) return;
        _moving = null;
        Set(range ? new JsonArray(JsonValue.Create(to.Low), JsonValue.Create(to.High)) : JsonValue.Create(to.Low), true);
        Refresh();
    }
}

/// <summary>KeyValueEditor: pairs such as headers or environment variables.</summary>
internal sealed partial class UiKeyValues : UiInput
{
    protected override Node Draw()
    {
        var rows = Objects(Value).Select(r => (Key: r["key"]?.ToString() ?? "", Value: r["value"]?.ToString() ?? "")).ToList();
        void Emit(bool now) => Set(new JsonArray([.. rows.Select(r => (JsonNode?)new JsonObject { ["key"] = r.Key, ["value"] = r.Value })]), now);
        void Change(int i, string key, string value)
        {
            rows[i] = (key, value);
            Emit(false);
        }
        return new Div
        {
            Class = "flex min-w-0 flex-col items-start gap-1.5",
            OnFocusOut = _ => Flush(),
            Children =
            [
                .. rows.Select((row, i) => new Div
                {
                    Key = i, Class = "flex min-w-0 max-w-full flex-row items-center gap-1.5",
                    Children =
                    [
                        Ui.TextBox(row.Key, t => Change(i, t, rows[i].Value), 160, $"{Label} {i + 1}", P.S("keyPlaceholder"), mono: true, enabled: Editable, invalid: Invalid),
                        P.B("secretValues")
                            ? Ui.Secret(row.Value, t => Change(i, rows[i].Key, t), 220, $"{Label} {i + 1} value", P.S("valuePlaceholder"), enabled: Editable)
                            : Ui.TextBox(row.Value, t => Change(i, rows[i].Key, t), 220, $"{Label} {i + 1} value", P.S("valuePlaceholder"), enabled: Editable),
                        Ui.IconButton(LucideIconKind.X, Loc.T("common.delete"), () =>
                        {
                            rows.RemoveAt(i);
                            Emit(true);
                        }, Editable),
                    ],
                }),
                Ui.Button(Loc.T("pluginUi.add"), () =>
                {
                    rows.Add(("", ""));
                    Emit(true);
                }, ButtonVariant.Ghost, LucideIconKind.Plus, enabled: Editable),
            ],
        };
    }
}

/// <summary>ListEditor: rows of the fields the plugin describes in <c>item</c>.</summary>
internal sealed partial class UiListEditor : UiInput
{
    private sealed record Column(string Name, string? Label, string? Placeholder, bool Number);

    protected override Node Draw()
    {
        var columns = Objects(P["item"]).Select(f => new Column(f.S("name") ?? "value", f.S("label"), f.S("placeholder") ?? f.S("label"), f.S("type") == "number")).ToList();
        if (columns.Count == 0) columns.Add(new Column("value", null, null, false));
        var rows = Objects(Value).Select(r => (JsonObject)r.DeepClone()).ToList();
        void Emit(bool now) => Set(new JsonArray([.. rows.Select(r => (JsonNode?)r.DeepClone())]), now);
        void Move(int from, int to)
        {
            (rows[from], rows[to]) = (rows[to], rows[from]);
            Emit(true);
        }
        return new Div
        {
            Class = "flex min-w-0 flex-col items-start gap-1.5",
            OnFocusOut = _ => Flush(),
            Children =
            [
                .. rows.Select((row, i) => new Div
                {
                    Key = i, Class = "flex min-w-0 max-w-full flex-row items-center gap-1.5",
                    Children =
                    [
                        .. columns.Select(c => new Div
                        {
                            Key = c.Name, Class = "min-w-0",
                            Children =
                            [
                                Ui.TextBox(row[c.Name]?.ToString(), t =>
                                {
                                    rows[i][c.Name] = c.Number && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? JsonValue.Create(n) : JsonValue.Create(t);
                                    Emit(false);
                                }, 180, $"{c.Label ?? c.Name} {i + 1}", c.Placeholder, enabled: Editable, invalid: Invalid),
                            ],
                        }),
                        P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("plugins.moveUp"), () => Move(i, i - 1), Editable && i > 0) : null,
                        P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("plugins.moveDown"), () => Move(i, i + 1), Editable && i < rows.Count - 1) : null,
                        Ui.IconButton(LucideIconKind.X, Loc.T("common.delete"), () =>
                        {
                            rows.RemoveAt(i);
                            Emit(true);
                        }, Editable),
                    ],
                }),
                P.Maybe("max") is { } max && rows.Count >= max ? null : Ui.Button(P.S("addLabel") ?? Loc.T("pluginUi.add"), () =>
                {
                    var row = new JsonObject();
                    foreach (var c in columns) row[c.Name] = c.Number ? JsonValue.Create(0) : JsonValue.Create("");
                    rows.Add(row);
                    Emit(true);
                }, ButtonVariant.Ghost, LucideIconKind.Plus, enabled: Editable),
            ],
        };
    }
}

/// <summary>FileDrop: files dropped on it or chosen in a dialog go to the plugin as refs.</summary>
internal sealed partial class UiFileDrop : UiNode
{
    private const int MaxFiles = 20;
    private bool _over;
    private bool _busy;

    protected override Node Draw() => new Div
    {
        Class = Ui.Join("flex cursor-pointer flex-col items-center gap-1.5 rounded-[12px] border-2 border-dashed px-4 py-6 text-center outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", _over ? "border-accent bg-accent-subtle" : "border-border"),
        Role = Role.Button, TabIndex = 0, AriaLabel = P.S("label") ?? Loc.T("pluginUi.dropFiles"),
        OnClick = _ => Pick(),
        OnKeyDown = e =>
        {
            if (e.Key is not ("Enter" or " ")) return;
            e.PreventDefault();
            Pick();
        },
        OnDragOver = e =>
        {
            e.Effect = DragDropEffects.Copy;
            e.PreventDefault();
            Over(true);
        },
        OnDragLeave = _ => Over(false),
        OnDrop = e =>
        {
            e.PreventDefault();
            Over(false);
            _ = TakeAsync(e.Data.Files);
        },
        Children = [_busy ? Ui.Spinner() : null, UiRender.Muted(P.S("label") ?? Loc.T("pluginUi.dropFiles"))],
    };

    private void Over(bool over)
    {
        if (_over == over) return;
        _over = over;
        Refresh();
    }

    private async void Pick() => await TakeAsync(await Host.PickAsync(P.B("multiple"), P.S("accept")));

    private async Task TakeAsync(IReadOnlyList<StorageFile> files)
    {
        if (files.Count == 0 || _busy) return;
        _busy = true;
        Refresh();
        try
        {
            var refs = new JsonArray();
            foreach (var file in files.Where(f => Accepted(f.Name)).Take(P.B("multiple") ? MaxFiles : 1))
            {
                if (P.Maybe("maxSize") is { } max && await file.GetSizeAsync() > max) continue;
                if (await Host.UploadAsync(file) is { } uploaded) refs.Add(uploaded);
            }
            Fire("onDrop", new JsonObject { ["files"] = refs });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ApiException or HttpRequestException or TaskCanceledException)
        {
            if (IsMounted) Overlays.Error(Loc.T("common.error"), e.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    // accept lists extensions; media types in it are the web's file dialog's business.
    private bool Accepted(string name)
    {
        var endings = (P.S("accept") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return endings.Length == 0 || endings.Any(a => !a.StartsWith('.') || name.EndsWith(a, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Form: checks its inputs, then sends the values; shows a save button of its own when the plugin has none.</summary>
internal sealed partial class UiForm : UiNode
{
    protected override Node Draw()
    {
        var bar = P.B("dirtyBar");
        var dirty = bar && Fields(Json).Any(f => !JsonNode.DeepEquals(Host.Session.Local.GetValueOrDefault(f.Name), f.Props["value"] ?? f.Props["checked"]));
        var ownButton = P.Has("onSubmit") && !bar && !HasSubmit(Json);
        var body = new Div
        {
            Class = "flex min-w-0 flex-col gap-3.5",
            Children =
            [
                .. R.Children(Json),
                ownButton ? new Div { Key = "\0save", Class = "flex flex-row justify-end", Children = [Save()] } : null,
                dirty ? new Div
                {
                    Key = "\0dirty", Class = "sticky bottom-2 z-10 flex flex-row items-center gap-2 rounded-[12px] border border-border bg-surface-raised px-4 py-2 shadow-raised",
                    Children = [Ui.Grow(UiRender.Small(Loc.T("pluginUi.unsaved"), Ink.Secondary)), Ui.Button(Loc.T("clients.pending.discard"), Discard), Save()],
                } : null,
            ],
        };
        return Provide(this, Provide(new UiFormLayout(P.S("layout") == "horizontal" && Host.WidthClass != "compact"), body));
    }

    private Node Save() => Ui.Button(Loc.T("pluginUi.save"), () => Submit(), ButtonVariant.Primary);

    private void Discard()
    {
        foreach (var field in Fields(Json)) Host.SetLocal(field.Name, field.Props["value"] ?? field.Props["checked"]);
    }

    /// <summary>Sends the form unless an input is wrong; then marks those and focuses the first. True when it was sent.</summary>
    public bool Submit()
    {
        var wrong = Fields(Json).Where(f => !Valid(f.Type, f.Props, Host.Session.Local.GetValueOrDefault(f.Name))).Select(f => f.Name).ToList();
        Host.Refused.Clear();
        Host.Refused.UnionWith(wrong);
        Host.Touch();
        if (wrong.Count > 0)
        {
            if (Host.FindInput(wrong[0]) is { } input) UiRender.FocusFirst(input);
            return false;
        }
        var values = new JsonObject();
        foreach (var (name, value) in Host.Session.Local) values[name] = value?.DeepClone();
        Fire("onSubmit", new JsonObject { ["values"] = values });
        return true;
    }

    private static bool Valid(string type, JsonObject p, JsonNode? value)
    {
        var text = value is JsonArray list ? list.Count == 0 ? "" : "x" : value?.ToString() ?? "";
        if (text.Length == 0 || (type == "Checkbox" && text == "false")) return !p.B("required");
        if (type is "NumberField" or "MoneyField" or "Slider")
            return double.IsNaN(Num(value)) || ((p.Maybe("min") is not { } min || Num(value) >= min) && (p.Maybe("max") is not { } max || Num(value) <= max));
        if (type != "TextField") return true;
        return UiTags.Matches(p.S("pattern"), text) && p.S("type") switch
        {
            "url" => Uri.TryCreate(text, UriKind.Absolute, out _),
            "email" => text.IndexOf('@') is > 0 and var at && at < text.Length - 1 && !text.Contains(' '),
            _ => true,
        };
    }

    private IEnumerable<(string Type, string Name, JsonObject Props)> Fields(JsonObject node)
    {
        foreach (var child in UiJson.Children(node))
        {
            var p = Props(child);
            if (!PluginUiProtocol.Flag(p["visible"], Host.Session.Local, true)) continue;
            if (child.S("type") is { } type && p.S("name") is { } name && UiRender.Inputs.Contains(type)) yield return (type, name, p);
            foreach (var inner in Fields(child)) yield return inner;
        }
    }

    private static bool HasSubmit(JsonObject node)
        => UiJson.Children(node).Any(c => (c.S("type") == "Button" && Props(c).B("submit")) || HasSubmit(c)) || Props(node).Any(kv => kv.Value is JsonArray list && list.OfType<JsonObject>().Any(c => c.S("type") == "Button" && Props(c).B("submit")));
}

/// <summary>Whether the fields of a form have their label at the left.</summary>
internal sealed record UiFormLayout(bool Horizontal);

/// <summary>The label of the field around an input, as its accessible name.</summary>
internal sealed record UiFieldLabel(string? Text);

/// <summary>Field: an input's label, hint and error.</summary>
internal sealed partial class UiField : UiNode
{
    protected override Node Draw()
    {
        var name = UiJson.Children(Json).Select(c => Props(c).S("name")).FirstOrDefault();
        var error = P.S("error") ?? (name is not null && Host.Session.FieldErrors.TryGetValue(name, out var why) ? why : null);
        var side = TryUse<UiFormLayout>(out var layout) && layout.Horizontal;
        var label = Ui.Row(4, Ui.Text((P.S("label") ?? "") + (P.B("required") ? " *" : ""), 11, Ink.Secondary, Weight.Medium, wrap: true), P.S("info") is { } info ? Ui.Tip(info, Ui.Icon(LucideIconKind.Info, 13, Ink.Muted)) : null);
        var editor = Provide(new UiFieldLabel(P.S("label")), new Div { Class = "flex min-w-0 flex-col", Children = [.. R.Children(Json)] });
        var note = error is not null ? UiRender.Small(error, Ink.Danger) : P.S("hint") is { } hint ? UiRender.Muted(hint) : null;
        return side
            ? new Div { Class = "flex min-w-0 flex-row items-start gap-4", Children = [new Div { Class = "w-40 shrink-0 pt-1.5", Children = [label] }, Ui.Grow(Ui.Stack(6, editor, note))] }
            : Ui.Stack(6, label, editor, note);
    }
}

/// <summary>What the pickers and labels of the app's own things read: models, providers, clients, tokens.</summary>
internal static class UiDomain
{
    /// <summary>The things of <paramref name="type"/> ("ModelPicker", "ProviderLabel" …), none when they cannot be read.</summary>
    public static async Task<List<Option>> LoadAsync(ApiClient api, string type, string? provider)
    {
        async Task<List<Option>> Get(string path, string id, string label, string? about = null)
            => [.. Objects(await api.GetAsync<JsonArray>(path)).Select(o => new Option(o.S(id) ?? "", o.S(label) ?? o.S(id) ?? "", about is null ? null : o.S(about))).Where(o => o.Value.Length > 0).DistinctBy(o => o.Value)];
        try
        {
            return type switch
            {
                "ProtocolPicker" => [new("anthropic", "Anthropic"), new("chat", "OpenAI Chat"), new("responses", "OpenAI Responses"), new("gemini", "Gemini")],
                "ModelPicker" or "ModelLabel" => await Get("/api/models", "id", "displayName", "vendor"),
                "ProviderPicker" or "ProviderLabel" => await Get("/api/providers", "id", "name"),
                "AccountPicker" when provider is not null => await Get($"/api/providers/{ApiClient.Enc(provider)}/accounts", "id", "displayName", "accountEmail"),
                "ClientPicker" or "ClientLabel" => await Get("/api/clients", "kind", "name"),
                "TokenPicker" => await Get("/api/tokens", "id", "name", "keyMasked"),
                _ => [],
            };
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException or JsonException)
        {
            return [];
        }
    }
}

/// <summary>ModelPicker, ProviderPicker, AccountPicker, ClientPicker, TokenPicker and ProtocolPicker.</summary>
internal sealed partial class UiDomainPicker : UiInput
{
    private List<Option>? _options;
    private string? _loaded;

    protected override void Attached() => Load();

    private async void Load()
    {
        if (Host.Api is not { } api) return;
        var provider = P.S("providerId");
        _loaded = provider ?? "";
        var options = await UiDomain.LoadAsync(api.Client, Json.S("type") ?? "", provider);
        if (!IsMounted || _loaded != (provider ?? "")) return;
        _options = options;
        Refresh();
    }

    protected override Node Draw()
    {
        // Another provider has other accounts and models.
        if (IsMounted && _loaded is not null && _loaded != (P.S("providerId") ?? "")) Load();
        if (_options is not { } options) return Ui.Spinner();
        if (P.B("multiple")) return UiChipRow.Create(options, Value, true, null, Editable, Label, v => Set(v, true));
        var value = Value?.ToString() ?? "";
        var all = value.Length > 0 && options.All(o => o.Value != value) ? [new Option(value, value), .. options] : options;
        return all.Count > 12
            ? new UiCombo { Options = all, Value = value, Changed = v => Set(JsonValue.Create(v), true), Name = Label, Placeholder = P.S("placeholder"), Enabled = Editable }
            : Ui.Choice(all, value, v => Set(JsonValue.Create(v), true), 220, Label, P.S("placeholder"), Editable);
    }
}

/// <summary>ModelLabel, ProviderLabel and ClientLabel: the name behind an id (the id until it is known).</summary>
internal sealed partial class UiDomainLabel : UiNode
{
    private List<Option> _options = [];

    protected override async void Attached()
    {
        if (Host.Api is not { } api) return;
        var options = await UiDomain.LoadAsync(api.Client, Json.S("type") ?? "", null);
        if (!IsMounted || options.Count == 0) return;
        _options = options;
        Refresh();
    }

    protected override Node Draw()
    {
        var id = P.S("id") ?? "";
        return _options.FirstOrDefault(o => o.Value == id) is { } known ? Ui.Tip(id, UiRender.Small(known.Label)) : UiRender.Small(id, mono: Json.S("type") == "ModelLabel");
    }
}
