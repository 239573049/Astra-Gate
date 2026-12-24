using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// The overview's client filter (web <c>ClientFilter</c>): "All" plus one official logo per installed client, as Arc's segmented control draws its options
/// (its own takes no colored logos); a dropdown where the logo strip has no room.
/// </summary>
public sealed partial class ClientFilter : View
{
    private readonly AwAUI.UI.Ref<Element> _track = new();

    /// <summary>The clients; the installed ones are offered.</summary>
    public IReadOnlyList<ClientInfoDto>? Clients { get; set; }

    /// <summary>The selected kind, null = all. It stays in the list even when it is not installed.</summary>
    public string? Selected { get; set; }

    /// <summary>Whether the strip has no room.</summary>
    public bool Compact { get; set; }

    /// <summary>A kind was picked ("all" = every client).</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>What the logo strip, the 176px token select and the range switch need side by side.</summary>
    public static double RoomNeeded(IReadOnlyList<ClientInfoDto>? clients, string? selected) => (ClientCatalog.Filterable(clients, selected).Count + 1) * 42 + 16 + 176 + 340 + 32;

    /// <inheritdoc />
    protected override Node Render()
    {
        var kinds = ClientCatalog.Filterable(Clients, Selected);
        var value = Selected ?? "all";
        void Pick(string kind)
        {
            if (kind != value) Changed?.Invoke(kind);
        }
        if (Compact)
            return Ui.Choice([("all", Loc.T("overview.allClients")), .. kinds.Select(k => (k, ClientCatalog.Name(k)))], value, Pick, 160, Loc.T("overview.clientFilter"));
        List<string> all = ["all", .. kinds];
        var track = new Div
        {
            Ref = _track,
            AriaLabel = Loc.T("overview.clientFilter"),
            Class = "inline-flex w-fit items-center gap-0.5 rounded-control border border-border bg-surface-muted p-[3px]",
            OnKeyDown = e =>
            {
                var step = e.Key switch { "ArrowRight" or "ArrowDown" => 1, "ArrowLeft" or "ArrowUp" => -1, _ => 0 };
                if (step == 0) return;
                e.PreventDefault();
                var next = (all.IndexOf(value) + step + all.Count) % all.Count;
                Pick(all[next]);
                _track.Current?.Children.ElementAtOrDefault(next)?.Focus();
            },
            Children = [.. all.Select(kind => Segment(kind, kind == value, () => Pick(kind)))],
        };
        track.Attributes["role"] = "radiogroup";
        return track;
    }

    private static Node Segment(string kind, bool active, Action pick)
    {
        var name = kind == "all" ? Loc.T("overview.allClients") : ClientCatalog.Name(kind);
        var button = new Button
        {
            Role = Role.Radio,
            AriaLabel = name,
            TabIndex = active ? 0 : -1,
            Class = Ui.Join(
                "inline-flex min-h-[28px] cursor-pointer items-center justify-center rounded-[calc(var(--arc-radius-control)-3px)] border px-3 text-[12px] font-medium outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
                active ? "border-border bg-surface text-foreground shadow-resting" : "border-transparent bg-transparent text-muted hover:text-foreground"),
            OnClick = _ => pick(),
            Children = [kind == "all" ? name : BrandIcon.Client(kind, 18, glyph: true)],
        };
        button.Attributes["type"] = "button";
        button.Attributes["aria-checked"] = active ? "true" : "false";
        var segment = kind == "all" ? button : Ui.Tip(name, button);
        segment.Key = kind;
        return segment;
    }
}
