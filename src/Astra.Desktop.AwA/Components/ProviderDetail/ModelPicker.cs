using Astra.Desktop.Core.I18n;
using AwAUI.UI;
using PopoverPrimitive = AwAUI.Controls.Primitives.Popover;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The test-model picker (web <c>ModelPicker</c>): a searchable list of the provider's models that also accepts any model id typed by hand (Arc's Combobox
/// only selects). A press or the Tab key into the box opens it with every model; typing filters. Down / Up move, Enter picks, Escape closes.
/// </summary>
public sealed partial class ModelPicker : View
{
    private readonly Ref<Element> _box = new();
    private readonly Ref<Element> _current = new();
    private bool _open;
    private string? _query;
    private int _index;

    /// <summary>The ids offered.</summary>
    public IReadOnlyList<string> Models { get; set; } = [];

    /// <summary>The model id shown.</summary>
    public string Value { get; set; } = "";

    /// <summary>The model id was typed or picked.</summary>
    public Action<string>? Changed { get; set; }

    private List<string> Matches => _query is null ? [.. Models] : [.. Models.Where(id => id.Contains(_query.Trim(), StringComparison.OrdinalIgnoreCase))];

    /// <inheritdoc />
    protected override Node Render()
    {
        var matches = Matches;
        return new Popover
        {
            Open = _open,
            OpenChanged = open => { if (!open) Close(); },
            Children =
            [
                new PopoverPrimitive.Anchor
                {
                    Children =
                    [
                        new Div
                        {
                            Ref = _box,
                            OnPointerDown = e => { if (!Ui.FromInnerControl(e.Target, e.CurrentTarget) || e.Target?.Tag == "input") Open(); },
                            // the dialog's own first focus does not open the list
                            OnFocusIn = e => { if (e.Origin == FocusOrigin.Keyboard && e.Target?.Tag == "input") Open(); },
                            OnKeyDown = OnKey,
                            Children =
                            [
                                Ui.TextBox(Value, Typed, name: Loc.T("providers.testDialog.model"), placeholder: Loc.T("providers.testDialog.modelPlaceholder"), mono: true, size: ControlSize.Medium,
                                    trailing: Ui.IconButton(LucideIconKind.ChevronDown, Loc.T("providers.testDialog.showModels"), Toggle, cls: "-mr-2")),
                            ],
                        },
                    ],
                },
                new PopoverContent
                {
                    Align = PopperAlign.Start,
                    SideOffset = 4,
                    Class = "max-h-64 w-auto min-w-[var(--aw-popper-anchor-width,0px)] max-w-[480px] overflow-y-auto rounded-control p-0 py-1",
                    OnOpenAutoFocus = e => e.PreventDefault(),
                    OnCloseAutoFocus = e => e.PreventDefault(),
                    OnInteractOutside = e => { if (_box.Current?.IsInclusiveAncestorOf(e.Target) == true) e.PreventDefault(); },
                    Children = [matches.Count == 0 ? Ui.Text(Loc.T("providers.testDialog.noModels"), 12, Ink.Muted, cls: "px-3 py-2") : List(matches)],
                },
            ],
        };
    }

    private Node List(List<string> matches) => new Div
    {
        Role = AwAUI.UI.Role.ListBox,
        Children =
        [
            .. matches.Select((id, i) => new Div
            {
                Key = id,
                Role = AwAUI.UI.Role.Option,
                AriaLabel = id,
                Ref = i == _index ? _current : null,
                Class = i == _index ? "cursor-pointer bg-surface-muted px-3 py-1.5" : "cursor-pointer px-3 py-1.5",
                OnPointerEnter = _ => { _index = i; Refresh(); },
                // on the press, before the box loses the focus
                OnPointerDown = e => { e.PreventDefault(); Pick(id); },
                Children = [Ui.Text(id, 12, mono: true)],
            }),
        ],
    };

    private void Open()
    {
        if (_open) return;
        _query = null;
        _index = Math.Max(0, Models.ToList().IndexOf(Value));
        _open = true;
        Refresh();
    }

    private void Close()
    {
        _open = false;
        Refresh();
    }

    private void Toggle()
    {
        if (_open) Close();
        else Open();
    }

    private void Typed(string text)
    {
        _query = text;
        _index = 0;
        _open = true;
        Refresh();
        Changed?.Invoke(text);
    }

    private void Pick(string id)
    {
        _query = null;
        Close();
        Changed?.Invoke(id);
    }

    private void OnKey(KeyEvent e)
    {
        var matches = Matches;
        switch (e.Key)
        {
            case "ArrowDown" or "ArrowUp":
                e.PreventDefault();
                if (!_open)
                {
                    Open();
                    return;
                }
                if (matches.Count == 0) return;
                _index = (_index + (e.Key == "ArrowDown" ? 1 : -1) + matches.Count) % matches.Count;
                Refresh();
                Root?.RequestAfterLayout(() =>
                {
                    if (_current.Current is { } row) row.GetScrollContainer()?.ScrollIntoView(row, ScrollAlignment.Nearest);
                });
                break;
            case "Enter" when _open:
                e.PreventDefault();
                if (_index < matches.Count) Pick(matches[_index]);
                break;
            case "Escape" when _open:
                // closes the list, not the dialog around it
                e.PreventDefault();
                e.StopPropagation();
                Close();
                break;
        }
    }
}
