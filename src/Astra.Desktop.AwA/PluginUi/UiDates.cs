using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using static Astra.Desktop.PluginUi.UiJson;

namespace Astra.Desktop.PluginUi;

/// <summary>A month of days to pick from: one day, or the two ends of a range.</summary>
internal sealed partial class UiMonth : View
{
    private DateOnly? _month;

    /// <summary>The first chosen day.</summary>
    public DateOnly? Start { get; set; }

    /// <summary>The last chosen day (the same for a single one).</summary>
    public DateOnly? End { get; set; }

    /// <summary>Earliest day that can be chosen.</summary>
    public DateOnly? Min { get; set; }

    /// <summary>Latest day that can be chosen.</summary>
    public DateOnly? Max { get; set; }

    /// <summary>A day was pressed.</summary>
    public Action<DateOnly>? Picked { get; set; }

    /// <summary>The culture of names and dates, the app's language rather than the machine's.</summary>
    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(PluginViewHost.Locale == "zh" ? "zh-CN" : "en-US");

    protected override Node Render()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var shown = _month ??= Start ?? today;
        var first = new DateOnly(shown.Year, shown.Month, 1);
        var start = PluginViewHost.Locale == "zh" ? DayOfWeek.Monday : DayOfWeek.Sunday;
        var lead = ((int)first.DayOfWeek - (int)start + 7) % 7;
        var names = Culture.DateTimeFormat.ShortestDayNames;
        return new Div
        {
            Class = "flex w-[232px] flex-col gap-1.5",
            Children =
            [
                Ui.Row(4,
                    Ui.IconButton(LucideIconKind.ChevronLeft, Loc.T("common.prev"), () => Turn(-1), first.Year > 1 || first.Month > 1),
                    new Div { Class = "flex-1 text-center text-[13px] font-medium", Children = [first.ToString(Culture.DateTimeFormat.YearMonthPattern, Culture)] },
                    Ui.IconButton(LucideIconKind.ChevronRight, Loc.T("common.next"), () => Turn(1), first.Year < 9999)),
                new Div
                {
                    Class = "grid grid-cols-7 gap-y-0.5 text-center",
                    Children =
                    [
                        .. Enumerable.Range(0, 7).Select(i => new Div { Key = $"h{i}", Class = "py-1 text-[11px] text-muted", Children = [names[((int)start + i) % 7]] }),
                        .. Enumerable.Range(0, 42).Select(i => Day(first, i - lead, today)),
                    ],
                },
            ],
        };
    }

    private Div Day(DateOnly month, int offset, DateOnly today)
    {
        var number = month.DayNumber + offset;
        if (number < DateOnly.MinValue.DayNumber || number > DateOnly.MaxValue.DayNumber) return new Div { Key = $"d{offset}" };
        var day = DateOnly.FromDayNumber(number);
        var off = day < Min || day > Max;
        var end = day == Start || day == End;
        var between = Start is { } a && End is { } b && day > a && day < b;
        return new Div
        {
            Key = $"d{offset}", Role = Role.Button, TabIndex = off ? -1 : 0, AriaLabel = PluginUiProtocol.Iso(day),
            Class = Ui.Join("flex h-7 items-center justify-center text-[12px] tabular-nums outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", between ? "bg-accent-subtle" : "rounded-[7px]",
                end ? "bg-brand text-on-brand" : off || day.Month != month.Month ? "text-muted" : day == today ? "font-semibold text-accent" : "text-foreground",
                off ? "opacity-40" : end ? "cursor-pointer" : "cursor-pointer hover:bg-surface-muted"),
            OnClick = _ => { if (!off) Picked?.Invoke(day); },
            OnKeyDown = e =>
            {
                if (off || e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Picked?.Invoke(day);
            },
            Children = [day.Day.ToString(CultureInfo.InvariantCulture)],
        };
    }

    private void Turn(int months)
    {
        _month = _month!.Value.AddMonths(months);
        Refresh();
    }

    /// <summary>The box that opens a calendar.</summary>
    internal static Node Trigger(string? text, string placeholder, string? name, bool invalid, LucideIconKind icon) => new Div
    {
        Class = Ui.Join("flex h-7 min-w-[140px] cursor-pointer flex-row items-center gap-2 rounded-control border bg-surface px-2.5 text-[13px] outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", invalid ? "border-danger" : "border-border"),
        Role = Role.Button, TabIndex = 0, AriaLabel = name,
        Children = [Ui.Icon(icon, 14, Ink.Muted), Ui.Text(text ?? placeholder, 13, text is null ? Ink.Muted : Ink.Foreground)],
    };
}

/// <summary>DatePicker: a day ("2026-11-10"), or with <c>withTime</c> an instant in UTC.</summary>
internal sealed partial class UiDate : UiInput
{
    private static readonly TimeOnly Morning = new(9, 0);
    private bool _open;

    protected override Node Draw()
    {
        var timed = P.B("withTime");
        var value = PluginUiProtocol.DateOf(Value);
        DateOnly? day = value is { } at ? DateOnly.FromDateTime(at) : null;
        var time = timed && value is { } t ? new TimeOnly(t.Hour, t.Minute) : Morning;
        void Emit(DateOnly d, TimeOnly clock) => Set(JsonValue.Create(timed
            ? d.ToDateTime(clock, DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
            : PluginUiProtocol.Iso(d)), true);
        var text = day?.ToString(PluginViewHost.Locale == "zh" ? "yyyy年M月d日" : "MMM d, yyyy", UiMonth.Culture);
        var box = UiMonth.Trigger(text, P.S("placeholder") ?? Loc.T("common.select"), Label, Invalid, LucideIconKind.Calendar);
        return new Div
        {
            Class = "flex min-w-0 flex-row flex-wrap items-center gap-2",
            Children =
            [
                !Editable ? box : new Popover
                {
                    Open = _open, OpenChanged = SetOpen,
                    Children =
                    [
                        new PopoverTrigger { AsChild = true, Children = [box] },
                        new PopoverContent
                        {
                            Align = PopperAlign.Start, Class = "w-auto p-3",
                            Children =
                            [
                                new UiMonth
                                {
                                    Start = day, End = day, Min = PluginUiProtocol.ResolveDate(P.S("min")), Max = PluginUiProtocol.ResolveDate(P.S("max")),
                                    Picked = d =>
                                    {
                                        SetOpen(false);
                                        Emit(d, time);
                                    },
                                },
                            ],
                        },
                    ],
                },
                timed ? UiTime.Box(time, P, Label, Editable && day is not null, clock => Emit(day!.Value, clock)) : null,
                P.B("clearable") && day is not null && Editable ? Ui.IconButton(LucideIconKind.X, Loc.T("common.delete"), () => Set(null, true)) : null,
            ],
        };
    }

    private void SetOpen(bool open)
    {
        _open = open;
        Refresh();
    }
}

/// <summary>DateRangePicker: { from, to }, with the plugin's presets and at most <c>maxSpanDays</c> days.</summary>
internal sealed partial class UiDateRange : UiInput
{
    private bool _open;
    private DateOnly? _start;

    protected override Node Draw()
    {
        var value = Value as JsonObject;
        var from = PluginUiProtocol.ResolveDate(value?.S("from"));
        var to = PluginUiProtocol.ResolveDate(value?.S("to"));
        var box = UiMonth.Trigger(from is { } a && to is { } b ? Text(a, b) : null, P.S("placeholder") ?? Loc.T("common.select"), Label, Invalid, LucideIconKind.Calendar);
        if (!Editable) return box;
        return new Popover
        {
            Open = _open, OpenChanged = SetOpen,
            Children =
            [
                new PopoverTrigger { AsChild = true, Children = [box] },
                new PopoverContent
                {
                    Align = PopperAlign.Start, Class = "w-auto p-3",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex flex-row gap-3",
                            Children =
                            [
                                Presets() is { Count: > 0 } presets ? new Div
                                {
                                    Class = "flex flex-col items-stretch gap-0.5 border-r border-border pr-3",
                                    Children = [.. presets.Select((preset, i) => new Div { Key = i, Children = [Ui.Button(preset.Label, () => Take(preset.From, preset.To), ButtonVariant.Ghost, cls: "w-full justify-start")] })],
                                } : null,
                                new UiMonth
                                {
                                    Start = _start ?? from, End = _start ?? to, Min = PluginUiProtocol.ResolveDate(P.S("min")), Max = PluginUiProtocol.ResolveDate(P.S("max")),
                                    Picked = day =>
                                    {
                                        if (_start is { } first) Take(first < day ? first : day, first < day ? day : first);
                                        else
                                        {
                                            _start = day;
                                            Refresh();
                                        }
                                    },
                                },
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private List<(string Label, DateOnly From, DateOnly To)> Presets()
    {
        var list = new List<(string, DateOnly, DateOnly)>();
        foreach (var preset in P["presets"] as JsonArray ?? [])
        {
            if (preset is JsonValue v && v.TryGetValue<string>(out var name) && PluginUiProtocol.Preset(name) is { } range) list.Add((Loc.T("pluginUi.preset." + name), range.From, range.To));
            else if (preset is JsonObject o && PluginUiProtocol.ResolveDate(o.S("from")) is { } from && PluginUiProtocol.ResolveDate(o.S("to")) is { } to) list.Add((o.S("label") ?? "", from, to));
        }
        return list;
    }

    private void Take(DateOnly from, DateOnly to)
    {
        // Too long a range keeps its end.
        if (P.Maybe("maxSpanDays") is >= 1 and < 100_000 and var most && to.DayNumber - from.DayNumber + 1 > most) from = to.AddDays(1 - (int)most);
        SetOpen(false);
        Set(new JsonObject { ["from"] = PluginUiProtocol.Iso(from), ["to"] = PluginUiProtocol.Iso(to) }, true);
    }

    private void SetOpen(bool open)
    {
        (_open, _start) = (open, null);
        Refresh();
    }

    // "2026年11月1 – 11日", "Nov 1 – 11, 2026".
    private static string Text(DateOnly a, DateOnly b)
    {
        var c = UiMonth.Culture;
        if (PluginViewHost.Locale == "zh")
            return a == b ? a.ToString("yyyy年M月d日", c) : a.Year != b.Year ? $"{a.ToString("yyyy年M月d日", c)} – {b.ToString("yyyy年M月d日", c)}"
                : a.Month != b.Month ? $"{a.ToString("yyyy年M月d日", c)} – {b.ToString("M月d日", c)}" : $"{a.ToString("yyyy年M月", c)}{a.Day} – {b.Day}日";
        return a == b ? a.ToString("MMM d, yyyy", c) : a.Year != b.Year ? $"{a.ToString("MMM d, yyyy", c)} – {b.ToString("MMM d, yyyy", c)}"
            : a.Month != b.Month ? $"{a.ToString("MMM d", c)} – {b.ToString("MMM d, yyyy", c)}" : $"{a.ToString("MMM d", c)} – {b.Day}, {b.Year}";
    }
}

/// <summary>TimePicker: "HH:mm".</summary>
internal sealed partial class UiTime : UiInput
{
    protected override Node Draw()
        => Box(TimeOnly.TryParseExact(Value?.ToString(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null, P, Label, Editable,
            t => Set(JsonValue.Create(t.ToString("HH:mm", CultureInfo.InvariantCulture)), true));

    /// <summary>A 24-hour time box.</summary>
    internal static Node Box(TimeOnly? time, JsonObject p, string? name, bool enabled, Action<TimeOnly> changed) => new TimePicker
    {
        SelectedTime = time, DefaultTime = null, MinuteStep = (int)Math.Clamp(p.Maybe("minuteStep") ?? 5, 1, 30), ClockFormat = TimePickerClockFormat.TwentyFourHour, Size = ControlSize.Small, Disabled = !enabled,
        Placeholder = p.S("placeholder") ?? "--:--", SelectedTimeChanged = changed, Class = "w-[120px]", Rest = Ui.Named(name),
    };
}
