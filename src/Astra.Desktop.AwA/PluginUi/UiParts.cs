using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Platform;
using static Astra.Desktop.PluginUi.UiJson;

namespace Astra.Desktop.PluginUi;

/// <summary>Split: two parts side by side with a divider the user can drag, or one over the other when there is no room.</summary>
internal sealed partial class UiSplit : UiNode
{
    private readonly AwAUI.UI.Ref<Element> _box = new();
    private double? _ratio;
    private bool _dragging;
    private bool _collapsed;

    protected override Node Draw()
    {
        var kids = R.Children(Json).Take(2).ToList();
        if (kids.Count < 2 || Host.WidthClass == "compact" || (P.S("stackBelow") == "regular" && Host.WidthClass != "wide")) return new Div { Class = "flex min-w-0 flex-col gap-4", Children = [.. kids] };
        var ratio = _ratio ?? (P.N("ratio") is > 0 and < 1 and var given ? given : 0.35);
        var side = P.S("collapse") is ("start" or "end") and var s ? s : null;
        var hidden = _collapsed ? side : null;
        Node Part(Node child, double share, bool shown) => new Div
        {
            Key = child.Key, Class = shown ? "min-w-0" : "hidden", Style = hidden is null ? string.Create(CultureInfo.InvariantCulture, $"flex:{share:0.####} 1 0") : "flex:1 1 0", Children = [child],
        };
        var divider = new Div
        {
            Key = "divider",
            Class = Ui.Join("group flex w-4 shrink-0 flex-col items-center gap-1", P.B("resizable") ? "cursor-col-resize" : null),
            Children =
            [
                side is null ? null : Ui.IconButton((side == "start") != _collapsed ? LucideIconKind.ChevronLeft : LucideIconKind.ChevronRight, _collapsed ? "expand" : "collapse", () =>
                {
                    _collapsed = !_collapsed;
                    Refresh();
                }),
                P.B("resizable") ? new Div { Class = Ui.Join("w-px flex-1 group-hover:bg-accent", _dragging ? "bg-accent" : "bg-border") } : null,
            ],
        };
        if (P.B("resizable") && !_collapsed)
        {
            divider.OnPointerDown = e =>
            {
                if (e.Target is { } target && target.IsFocusable) return;
                _dragging = true;
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
                Refresh();
            };
            divider.OnPointerMove = e =>
            {
                if (!_dragging || _box.Current?.GetBoundingClientRect() is not { Width: > 40 } box) return;
                _ratio = Math.Clamp((e.Position.X - box.X) / box.Width, 0.1, 0.9);
                Refresh();
            };
            divider.OnPointerUp = _ => Stop();
            divider.OnPointerCancel = _ => Stop();
        }
        return new Div { Ref = _box, Class = "flex min-w-0 flex-row items-stretch", Children = [Part(kids[0], ratio, hidden != "start"), divider, Part(kids[1], 1 - ratio, hidden != "end")] };
    }

    private void Stop()
    {
        if (!_dragging) return;
        _dragging = false;
        Refresh();
    }
}

/// <summary>Tabs: the one chosen here stays until the plugin sets another value; only the open one is built.</summary>
internal sealed partial class UiTabs : UiNode
{
    private string? _current;
    private string? _given;

    protected override Node Draw()
    {
        var items = Objects(P["items"]).ToList();
        var given = P.S("value");
        if (given is not null && given != _given) _current = given;
        _given = given;
        var current = _current ?? (P.S("name") is { } name && Host.Session.Local.GetValueOrDefault(name)?.ToString() is { } kept ? kept : items.FirstOrDefault()?["value"]?.ToString() ?? "");
        var pill = P.S("variant") == "pill";
        var open = UiJson.Children(Json).FirstOrDefault(t => Props(t).S("value") == current);
        return Ui.Stack(12,
            new Div
            {
                Class = Ui.Join("flex min-w-0 flex-row gap-1 overflow-x-auto", pill ? null : "border-b border-border"),
                Role = Role.TabList,
                Children = [.. items.Select((item, i) => Tab(item, i, current, pill))],
            },
            open is null ? null : new Div { Key = "tab:" + current, Class = "min-w-0", Role = Role.TabPanel, Children = [.. R.Nodes([open])] });
    }

    private Div Tab(JsonObject item, int index, string current, bool pill)
    {
        var value = item["value"]?.ToString() ?? "";
        var on = value == current;
        var label = item["label"]?.ToString() ?? value;
        var tab = new Div
        {
            Key = index,
            Class = Ui.Join("flex shrink-0 cursor-pointer flex-row items-center gap-1.5 px-3 py-1.5 text-[13px] outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
                pill ? on ? "rounded-pill bg-brand text-on-brand" : "rounded-pill text-secondary hover:text-foreground" : on ? "border-b-2 border-accent text-foreground" : "border-b-2 border-transparent text-secondary hover:text-foreground"),
            Role = Role.Tab,
            TabIndex = 0,
            AriaLabel = label,
            OnClick = _ => Choose(value),
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Choose(value);
            },
            Children =
            [
                item.S("icon") is { Length: > 0 } icon ? Ui.Icon(PluginShell.IconKind(icon), 14) : null,
                label,
                item["badge"]?.ToString() is { Length: > 0 } badge ? new Div { Class = "rounded-pill bg-surface-muted px-1.5 text-[11px] text-secondary", Children = [badge] } : null,
            ],
        };
        tab.Attributes["aria-selected"] = on ? "true" : "false";
        return tab;

        void Choose(string wanted)
        {
            if (wanted == current) return;
            _current = wanted;
            if (P.S("name") is { } name) Host.SetLocal(name, JsonValue.Create(wanted));
            Refresh();
            Fire("onChange", new JsonObject { ["value"] = wanted });
        }
    }
}

/// <summary>Which item of a single-mode accordion is open.</summary>
internal sealed class UiAccordionScope
{
    public UiDisclosure? Open { get; set; }
}

/// <summary>Accordion: its items under one another; in single mode opening one closes the last.</summary>
internal sealed partial class UiAccordion : UiNode
{
    private readonly UiAccordionScope _scope = new();

    protected override Node Draw()
    {
        var column = new Div { Class = "flex min-w-0 flex-col divide-y divide-border", Children = [.. R.Children(Json)] };
        return P.S("mode") == "single" ? Provide(_scope, column) : column;
    }
}

/// <summary>AccordionItem, Disclosure and a collapsible section: a header that shows and hides what is under it.</summary>
internal sealed partial class UiDisclosure : UiNode
{
    private bool? _open;

    /// <summary>The header, instead of the node's title.</summary>
    public string? Title { get; set; }

    /// <summary>Whether it starts open, instead of the node's <c>defaultOpen</c>.</summary>
    public bool? OpenAtFirst { get; set; }

    protected override Node Draw()
    {
        var scope = TryUse<UiAccordionScope>(out var found) && Title is null ? found : null;
        var open = _open ??= OpenAtFirst ?? P.B("defaultOpen");
        if (open && scope is not null) scope.Open ??= this;
        var header = new Div
        {
            Class = "flex min-h-9 min-w-0 cursor-pointer flex-row items-center gap-2 py-1.5 outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
            Role = Role.Button,
            TabIndex = 0,
            OnClick = _ => Toggle(scope),
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Toggle(scope);
            },
            Children = [Ui.Grow(Ui.Text(Title ?? P.S("title"), 13, weight: Weight.Medium, wrap: true)), Ui.Icon(LucideIconKind.ChevronDown, 14, Ink.Muted, open ? "rotate-180 transition-transform" : "transition-transform")],
        };
        header.Attributes["aria-expanded"] = open ? "true" : "false";
        return new Div { Class = "flex min-w-0 flex-col", Children = [header, open ? new Div { Key = "body", Class = "flex min-w-0 flex-col gap-2 pb-3 pt-1", Children = [.. R.Children(Json)] } : null] };
    }

    private void Toggle(UiAccordionScope? scope)
    {
        _open = _open != true;
        if (scope is not null)
        {
            if (_open == true && scope.Open is { } last && last != this)
            {
                last._open = false;
                last.Refresh();
            }
            scope.Open = _open == true ? this : null;
        }
        Refresh();
    }
}

/// <summary>Alert and Banner: a message with a tone, its actions, and a ✕ that hides it.</summary>
internal sealed partial class UiAlert : UiNode
{
    private string? _dismissed;

    protected override Node Draw()
    {
        var what = P.S("title") + "\n" + P.S("message");
        if (_dismissed == what) return new Fragment();
        var tone = P.S("tone") switch { "danger" => AlertTone.Danger, "warning" => AlertTone.Warning, "success" => AlertTone.Success, _ => AlertTone.Info };
        Action? dismiss = P.Has("onDismiss") || P.B("dismissible")
            ? () =>
            {
                _dismissed = what;
                Refresh();
                Fire("onDismiss");
            }
            : null;
        return Ui.Alert(tone, P.S("title"), dismissed: dismiss, content: Ui.Stack(8, P.S("message") is { } message ? UiRender.Small(message) : null, R.Line(P["actions"])));
    }
}

/// <summary>Button; with <c>submit</c> it submits the form around it.</summary>
internal sealed partial class UiButton : UiNode
{
    protected override Node Draw()
    {
        var form = P.B("submit") && TryUse<UiForm>(out var found) ? found : null;
        return R.ButtonOf(Json, P, () =>
        {
            if (form is not null && !form.Submit()) return;
            Fire("onPress");
        });
    }
}

/// <summary>ConfirmButton: the first press asks for the second (for 4 s); in <c>hold</c> mode it must be held for a second.</summary>
internal sealed partial class UiConfirmButton : UiNode
{
    private static readonly TimeSpan ArmedFor = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan HoldFor = TimeSpan.FromSeconds(1);
    private bool _armed;
    private IDisposable? _timer;

    protected override void Detached() => _timer?.Dispose();

    protected override Node Draw()
    {
        var hold = P.S("mode") == "hold";
        var danger = P.S("tone") is null or "danger";
        var button = Ui.Button(_armed ? P.S("confirmLabel") ?? P.S("label") : P.S("label"), hold ? null : Press, _armed ? danger ? ButtonVariant.Danger : ButtonVariant.Primary : ButtonVariant.Secondary);
        if (!hold) return button;
        // Held with the pointer, or with Enter / Space.
        return new Div
        {
            Class = "flex",
            OnPointerDown = _ => Arm(HoldFor, Done),
            OnPointerUp = _ => Release(),
            OnPointerLeave = _ => Release(),
            OnPointerCancel = _ => Release(),
            OnKeyDown = e => { if (e.Key is "Enter" or " " && !e.IsRepeat) Arm(HoldFor, Done); },
            OnKeyUp = e => { if (e.Key is "Enter" or " ") Release(); },
            Children = [button],
        };
    }

    private void Press()
    {
        if (_armed) Done();
        else Arm(ArmedFor, Release);
    }

    private void Arm(TimeSpan time, Action then)
    {
        _timer?.Dispose();
        _armed = true;
        _timer = UiThread.After(time, then);
        Refresh();
    }

    private void Release()
    {
        if (!_armed) return;
        _timer?.Dispose();
        _armed = false;
        Refresh();
    }

    private void Done()
    {
        Release();
        Fire("onPress");
    }
}

/// <summary>Sheet and Dialog declared open in the tree: a modal over the page. Closing it tells the plugin, which then takes it out of the tree.</summary>
internal sealed partial class UiModal : UiNode
{
    private SheetEntry? _entry;

    protected override Node Draw()
    {
        if (_entry is null)
        {
            _entry = new SheetEntry(0, () => new Fragment());
            _entry.Closed = _ => Fire("onOpenChange", new JsonObject { ["open"] = false });
        }
        return Provide(_entry, new Sheet
        {
            Title = P.S("title") ?? "",
            Width = Json.S("type") == "Dialog" ? 460 : P.S("size") switch { "lg" => 720, "sm" => 380, _ => 520 },
            Body = new Div { Class = "flex min-w-0 flex-col gap-3", Children = [.. R.Children(Json)] },
            Footer = P["footer"] is JsonArray ? [R.Line(P["footer"])] : [],
        });
    }
}
