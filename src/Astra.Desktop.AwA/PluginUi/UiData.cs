using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Platform;
using static Astra.Desktop.PluginUi.UiJson;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// Table (04 §7): sorted here, or by the plugin when it says how many rows there are in all; one or several rows selected; actions per row and for the
/// selection. Its sort and selection stay until the plugin sets others.
/// </summary>
internal sealed partial class UiTable : UiNode
{
    private readonly HashSet<string> _open = [];
    private TableSort? _sort;
    private string? _sortGiven;
    private List<string> _selected = [];
    private string? _selectedGiven;
    private string? _openGiven;

    private sealed record Line(JsonObject Row, string Key, int Depth, bool Expandable);

    protected override Node Draw()
    {
        if (P["sort"]?.ToJsonString() is var sort && sort != _sortGiven) (_sortGiven, _sort) = (sort, TableSort.From(P["sort"]));
        if (P["selected"]?.ToJsonString() is var chosen && chosen != _selectedGiven) (_selectedGiven, _selected) = (chosen, Strings(P["selected"]));
        if (P["expanded"]?.ToJsonString() is var opened && opened != _openGiven)
        {
            _openGiven = opened;
            _open.Clear();
            _open.UnionWith(Strings(P["expanded"]));
        }
        var rows = R.Rows(P, "rows");
        if (rows.Count == 0) return P.B("loading") ? Ui.Spinner() : R.Empty(P);

        var meta = R.Collection(P)?.Meta;
        var total = P.Maybe("total") ?? meta?.Maybe("total");
        var page = (int)Math.Clamp(P.Maybe("page") ?? meta?.Maybe("page") ?? 1, 1, int.MaxValue);
        var columns = Objects(P["columns"]).Where(c => !(Host.WidthClass == "compact" && c.S("priority") == "low")).ToList();
        var lines = Lines(rows, total is not null);
        var keys = lines.Select(l => l.Key).ToList();
        var multiple = P.S("selection") == "multiple";
        var single = P.S("selection") == "single";
        var actions = Objects(P["rowActions"]).ToList();
        var dense = P.B("dense");
        var template = string.Join(' ', new[] { multiple ? "40px" : null }.Concat(columns.Select(c => Track(c["width"]))).Append(actions.Count > 0 ? "44px" : null).Where(t => t is not null));
        var grid = $"grid-template-columns:{template}";
        var least = $"min-width:{KitStyle.Px(columns.Sum(c => Fixed(c["width"]) ?? 72) + (multiple ? 40 : 0) + (actions.Count > 0 ? 44 : 0))}";

        var header = new Div
        {
            Class = Ui.Join("grid items-center border-b border-border", P.B("stickyHeader") ? "sticky top-0 z-10 bg-surface-raised" : null), Style = grid, Role = Role.Row,
            Children =
            [
                multiple ? new Div
                {
                    Key = "\0all", Class = "pl-3",
                    Children =
                    [
                        new Checkbox
                        {
                            Checked = keys.All(_selected.Contains), Rest = Ui.Named(Selected(keys.Count)),
                            CheckedChanged = _ => Select(TableLogic.ToggleAll(_selected, keys), null),
                        },
                    ],
                } : null,
                .. columns.Select((c, i) => Head(c, i, dense)),
            ],
        };
        return new Div
        {
            Class = "flex min-w-0 flex-col gap-2",
            Children =
            [
                Bulk(),
                new Div
                {
                    Key = "table", Class = "min-w-0 overflow-x-auto rounded-[12px] border border-border bg-surface-raised",
                    Children = [new Div { Style = least, Role = Role.Grid, Children = [header, .. lines.Select((l, i) => Body(l, i == lines.Count - 1, columns, actions, grid, multiple, single, dense))] }],
                },
                total is { } all ? new Div { Key = "pager", Children = [R.Pager(Json, page, TableLogic.Pages(all, P.N("pageSize") is > 0 and var size ? size : 20))] } : null,
            ],
        };
    }

    // The rows in order; with tree: { childrenKey } the children of open rows follow them.
    private List<Line> Lines(List<JsonObject> rows, bool sorted)
    {
        var rowKey = P.S("rowKey") ?? "id";
        var kids = (P["tree"] as JsonObject)?.S("childrenKey");
        var lines = new List<Line>();
        void Add(IReadOnlyList<JsonObject> level, int depth)
        {
            var ordered = sorted ? [.. level] : TableLogic.Sort(level, _sort);
            foreach (var (row, i) in ordered.Select((row, i) => (row, i)))
            {
                var key = TableLogic.KeyOf(row, rowKey, depth == 0 ? i : lines.Count);
                var children = kids is null || depth >= 20 ? [] : Objects(row[kids]).ToList();
                lines.Add(new Line(row, key, depth, children.Count > 0));
                if (children.Count > 0 && _open.Contains(key)) Add(children, depth + 1);
            }
        }
        Add(rows, 0);
        return lines;
    }

    private static string Selected(int count) => Loc.T("pluginUi.selected", ("count", count.ToString(CultureInfo.InvariantCulture)));

    private Node? Bulk()
    {
        var bulk = Objects(P["bulkActions"]).ToList();
        if (bulk.Count == 0 || _selected.Count == 0) return null;
        return new Div
        {
            Key = "bulk", Class = "flex min-w-0 flex-row flex-wrap items-center gap-2",
            Children =
            [
                UiRender.Small(Selected(_selected.Count), Ink.Secondary),
                .. bulk.Select((b, i) => new Div
                {
                    Key = i,
                    Children =
                    [
                        Ui.Button(b.S("label") ?? b.S("action"), () =>
                        {
                            var keys = new JsonObject { ["keys"] = UiJson.List(_selected) };
                            if (b["action"] is not null) R.Send(b["action"], keys);
                            else Fire("onBulkAction", keys);
                        }, b.S("tone") == "danger" ? ButtonVariant.Danger : ButtonVariant.Secondary, b.S("icon") is { } icon ? PluginShell.IconKind(icon) : null),
                    ],
                }),
            ],
        };
    }

    private void Select(List<string> keys, JsonObject? row)
    {
        _selected = keys;
        Refresh();
        var payload = new JsonObject { ["keys"] = UiJson.List(keys) };
        if (row is not null) payload["row"] = row.DeepClone();
        Fire("onSelect", payload);
    }

    private Div Head(JsonObject column, int index, bool dense)
    {
        var key = column.S("key") ?? "";
        var arrow = _sort?.Key == key ? _sort.Dir == "asc" ? " ↑" : " ↓" : "";
        var cell = new Div { Key = index, Class = Ui.Join("flex min-w-0 px-3", dense ? "py-[5px]" : "py-2", Align(column)), Role = Role.Cell, Children = [Ui.Text((column.S("title") ?? key) + arrow, 11, Ink.Secondary, Weight.Medium)] };
        if (!column.B("sortable")) return cell;
        void SortBy()
        {
            _sort = TableLogic.NextSort(_sort, key);
            Refresh();
            Fire("onSort", new JsonObject { ["sort"] = _sort.ToJson() });
        }
        cell.Class = Ui.Join("flex min-w-0 cursor-pointer px-3 outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring", dense ? "py-[5px]" : "py-2", Align(column));
        cell.TabIndex = 0;
        cell.AriaLabel = column.S("title") ?? key;
        cell.OnClick = _ => SortBy();
        cell.OnKeyDown = e =>
        {
            if (e.Key is not ("Enter" or " ")) return;
            e.PreventDefault();
            SortBy();
        };
        return cell;
    }

    private Div Body(Line line, bool last, List<JsonObject> columns, List<JsonObject> actions, string grid, bool multiple, bool single, bool dense)
    {
        var (row, key, depth, expandable) = line;
        var selected = _selected.Contains(key);
        var pressable = single || P.Has("onRowPress");
        void Press()
        {
            if (single) Select(TableLogic.Toggle(_selected, key, multiple: false), row);
            Fire("onRowPress", new JsonObject { ["row"] = row.DeepClone(), ["key"] = key });
        }
        var body = new Div
        {
            Key = "r:" + key + "#" + depth, Style = grid, Role = Role.Row,
            Class = Ui.Join("grid items-center", last ? null : "border-b border-border-subtle", selected ? "bg-accent-subtle" : pressable ? "hover:bg-surface-muted" : null,
                pressable ? "cursor-pointer outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring" : null),
            Children =
            [
                multiple ? new Div
                {
                    Key = "\0box", Class = "pl-3",
                    Children = [new Checkbox { Checked = selected, Rest = Ui.Named(key), CheckedChanged = _ => Select(TableLogic.Toggle(_selected, key, multiple: true), null) }],
                } : null,
                .. columns.Select((c, i) => new Div
                {
                    Key = i, Class = Ui.Join("flex min-w-0 flex-row items-center px-3", dense ? "py-[5px]" : "py-2", Align(c)), Role = Role.Cell,
                    Style = i == 0 && depth > 0 ? $"padding-left:{KitStyle.Px(12 + (depth * 16))}" : null,
                    Children = [i == 0 && expandable ? Chevron(key) : null, Cell(c, row)],
                }),
                actions.Count == 0 ? null : new Div
                {
                    Key = "\0menu", Class = "flex justify-center",
                    Children = [Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis, Menu(actions, () => new JsonObject { ["row"] = row.DeepClone(), ["key"] = key }, "onRowAction"))],
                },
            ],
        };
        if (!pressable) return body;
        body.TabIndex = 0;
        body.OnClick = e => { if (!Ui.FromInnerControl(e.Target, e.CurrentTarget)) Press(); };
        body.OnKeyDown = e =>
        {
            if (e.Key is not ("Enter" or " ") || !ReferenceEquals(e.Target, e.CurrentTarget)) return;
            e.PreventDefault();
            Press();
        };
        return body;
    }

    private Node Chevron(string key) => Ui.IconButton(_open.Contains(key) ? LucideIconKind.ChevronDown : LucideIconKind.ChevronRight, _open.Contains(key) ? "collapse" : "expand", () =>
    {
        if (!_open.Remove(key)) _open.Add(key);
        Refresh();
    });

    private Node Cell(JsonObject column, JsonObject row)
    {
        var value = row[column.S("key") ?? ""];
        // labelBy / toneBy are keyed by the raw value (the web's String(v)), not the formatted text.
        var raw = value switch { null => "", JsonValue v => v.ToString(), _ => value.ToJsonString() };
        var text = column.S("format") is { } format ? R.Format(format, value) : raw;
        var cell = column["cell"] as JsonObject ?? [];
        string? By(string prop) => (cell[prop] as JsonObject)?[raw]?.ToString();
        switch (cell.S("type"))
        {
            case "badge": return Ui.Badge(By("labelBy") ?? text, UiRender.ToneOf(By("toneBy")));
            case "status": return Ui.Row(6, Ui.Dot(UiRender.ToneOf(By("toneBy"))), UiRender.Small(By("labelBy") ?? text));
            case "icon": return UiRender.Glyph(text);
            case "link": return Ui.Link(text, () => R.Send(cell["action"], new JsonObject { ["row"] = row.DeepClone() }), 13);
            case "progress": return Ui.Sized(96, UiRender.Track(Num(value) is var part && double.IsNaN(part) ? 0 : part, text, "accent"));
            case "copy": return Ui.Row(4, UiRender.Small(text, mono: true), Ui.CopyButton(text));
            case "avatar":
                return Ui.Row(6, new Div { Class = "flex size-5 shrink-0 items-center justify-center rounded-pill bg-accent-subtle text-[10px] text-accent", Children = [text.Length > 0 ? UiRender.Initial(text) : ""] }, UiRender.Small(text));
            case "tags": return new Div { Class = "flex min-w-0 flex-row flex-wrap gap-1", Children = [.. Strings(value).Select((t, i) => new Div { Key = i, Children = [Ui.Badge(t)] })] };
        }
        var numbers = column.S("align") == "end" ? "tabular-nums" : null;
        return column["truncate"] is null
            ? Ui.Text(text, 13, wrap: true, mono: column.B("mono"), cls: numbers)
            : Ui.Tip(text, new Div { Class = "min-w-0 max-w-[260px]", Children = [Ui.Text(text, 13, mono: column.B("mono"), cls: numbers)] });
    }

    private static string Align(JsonObject column) => column.S("align") switch { "end" => "justify-end text-right", "center" => "justify-center text-center", _ => "justify-start" };

    // A column width: a number or "120px" is pixels, "30%" a share, anything else an equal share.
    private static double? Fixed(JsonNode? width)
    {
        var text = (width as JsonValue)?.ToString().Trim() ?? "";
        if (text.EndsWith("px", StringComparison.Ordinal)) text = text[..^2];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) && px is > 0 and < 4000 ? px : null;
    }

    private static string Track(JsonNode? width)
    {
        if (Fixed(width) is { } px) return KitStyle.Px(px);
        return (width as JsonValue)?.ToString().Trim() is { } text && text.EndsWith('%') && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) && share is > 0 and <= 1000
            ? string.Create(CultureInfo.InvariantCulture, $"minmax(0, {share:0.##}fr)")
            : "minmax(0, 1fr)";
    }

    /// <summary>The menu of a row, item or tree node: each entry sends its own action, else the component's <paramref name="fallback"/> event with { action }.</summary>
    internal static IEnumerable<MenuItem> Entries(UiRender r, JsonObject node, List<JsonObject> actions, Func<JsonObject> payload, string fallback) => actions.Select(a => new MenuItem(
        a.S("label") ?? "", a.S("icon") is { Length: > 0 } icon ? PluginShell.IconKind(icon) : null, () =>
        {
            var args = payload();
            if (a["action"] is not null) r.Send(a["action"], args);
            else
            {
                args["action"] = a["id"]?.DeepClone();
                r.Fire(node, fallback, args);
            }
        }, a.S("tone") == "danger"));

    private IEnumerable<MenuItem> Menu(List<JsonObject> actions, Func<JsonObject> payload, string fallback) => Entries(R, Json, actions, payload, fallback);
}

/// <summary>List: rows of a settings group, selectable and reorderable when the plugin asks.</summary>
internal sealed partial class UiList : UiNode
{
    private List<string> _selected = [];
    private string? _selectedGiven;
    private List<string>? _order;
    private string? _orderGiven;

    protected override Node Draw()
    {
        if (P["selected"]?.ToJsonString() is var chosen && chosen != _selectedGiven) (_selectedGiven, _selected) = (chosen, Strings(P["selected"]));
        var items = R.Rows(P, "items").Select((item, i) => (Item: item, Key: item["key"]?.ToString() ?? item["id"]?.ToString() ?? i.ToString(CultureInfo.InvariantCulture))).DistinctBy(x => x.Key).ToList();
        // The order chosen here holds until the plugin sends the items in another one.
        var given = string.Join('\n', items.Select(x => x.Key));
        if (given != _orderGiven) (_orderGiven, _order) = (given, null);
        if (_order is { } order) items = [.. items.OrderBy(x => order.IndexOf(x.Key))];
        if (items.Count == 0) return R.Empty(P);
        var keys = items.Select(x => x.Key).ToList();
        var rows = items.Select((x, i) => (Node?)Row(x.Item, x.Key, i, keys)).ToList();
        if (P.Has("onVisible")) rows.Add(new Div { Key = "\0more", Class = "px-3 py-1.5", Children = [Ui.Button(Loc.T("pluginUi.more"), () => Fire("onVisible"), ButtonVariant.Ghost)] });
        return Provide(new Density(P.B("dense")), new SettingsGroup { Rows = rows });
    }

    private SettingsRow Row(JsonObject item, string key, int index, List<string> keys)
    {
        var select = P.S("selectable");
        var selected = _selected.Contains(key);
        var actions = Objects(item["actions"]).ToList();
        void Move(int to)
        {
            (keys[index], keys[to]) = (keys[to], keys[index]);
            _order = keys;
            Refresh();
            Fire("onReorder", new JsonObject { ["keys"] = UiJson.List(keys) });
        }
        void Choose()
        {
            _selected = TableLogic.Toggle(_selected, key, select == "multiple");
            Refresh();
            Fire("onSelect", new JsonObject { ["keys"] = UiJson.List(_selected) });
        }
        return new SettingsRow
        {
            Key = key, Label = item["title"]?.ToString() ?? item["label"]?.ToString(), Detail = item["detail"]?.ToString(), Selected = selected && (select is "single" or "multiple"),
            Icon = select == "multiple" ? Ui.Row(8, new Checkbox { Checked = selected, Rest = Ui.Named(key), CheckedChanged = _ => Choose() }, item.S("icon") is { } name ? UiRender.Glyph(name) : null)
                : item.S("icon") is { } icon ? UiRender.Glyph(icon) : null,
            Trailing =
            [
                R.One(item["trailing"]),
                P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("plugins.moveUp"), () => Move(index - 1), index > 0) : null,
                P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("plugins.moveDown"), () => Move(index + 1), index < keys.Count - 1) : null,
                actions.Count > 0 ? Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis, UiTable.Entries(R, Json, actions, () => new JsonObject { ["key"] = key, ["item"] = item.DeepClone() }, "onItemAction")) : null,
            ],
            OnPress = P.Has("onItemPress") || select is "single" or "multiple"
                ? () =>
                {
                    if (select is "single" or "multiple") Choose();
                    Fire("onItemPress", new JsonObject { ["key"] = key, ["item"] = item.DeepClone() });
                }
                : null,
        };
    }
}

/// <summary>Tree (04 §7): opened and closed here, children fetched by <c>onExpand</c>, selection, checkboxes, search and a menu per node.</summary>
internal sealed partial class UiTree : UiNode
{
    private const int MaxDepth = 64;
    private readonly HashSet<string> _open = [];
    private string? _openGiven;
    private HashSet<string> _selected = [];
    private string? _selectedGiven;
    private string _query = "";

    private JsonArray? Lazy(string key) => R.Collection(P)?.Children.GetValueOrDefault(key);

    private List<JsonObject> Kids(JsonObject node) => [.. Objects(Lazy(node.S("key") ?? "") ?? node["children"])];

    private bool Matches(JsonObject node, int depth = 0)
        => _query.Length == 0 || (node.S("label") ?? "").Contains(_query, StringComparison.OrdinalIgnoreCase) || (depth < MaxDepth && Kids(node).Any(k => Matches(k, depth + 1)));

    private IEnumerable<string> Under(JsonObject node, int depth = 0) => depth >= MaxDepth ? [] : Kids(node).SelectMany(k => Under(k, depth + 1).Prepend(k.S("key") ?? ""));

    protected override Node Draw()
    {
        if (P["expanded"]?.ToJsonString() is var opened && opened != _openGiven)
        {
            _openGiven = opened;
            _open.Clear();
            _open.UnionWith(Strings(P["expanded"]));
        }
        var given = P["selected"] ?? (P.S("name") is { } name ? Host.Session.Local.GetValueOrDefault(name) : null);
        if (given?.ToJsonString() is var chosen && chosen != _selectedGiven) (_selectedGiven, _selected) = (chosen, [.. Strings(given)]);
        var rows = new List<Node?>();
        Add(rows, R.Collection(P) is { } data ? data.Items : [.. Objects(P["nodes"])], null, 0);
        return new Div
        {
            Class = "flex min-w-0 flex-col", Role = Role.Tree,
            Children =
            [
                P.B("search") ? new Div
                {
                    Key = "\0search", Class = "mb-2",
                    Children = [Ui.Search(_query, q =>
                    {
                        _query = q.Trim();
                        Refresh();
                        Fire("onSearch", new JsonObject { ["query"] = q });
                    }, null, Loc.T("pluginUi.search"))],
                } : null,
                .. rows,
                rows.Count == 0 ? new Div { Key = "\0empty", Children = [R.Empty(P)] } : null,
            ],
        };
    }

    private void Add(List<Node?> rows, List<JsonObject> level, string? parent, int depth)
    {
        for (var i = 0; i < level.Count; i++)
        {
            var node = level[i];
            if (!Matches(node)) continue;
            var key = node.S("key") ?? "";
            var lazy = node.B("lazy") && Lazy(key) is null && Kids(node).Count == 0;
            var kids = Kids(node);
            var open = _open.Contains(key) || _query.Length > 0;
            rows.Add(Row(node, key, parent, i, level.Count, depth, open, lazy || kids.Count > 0));
            if (!open || depth >= MaxDepth) continue;
            if (lazy) rows.Add(new Div { Key = $"\0lazy:{rows.Count}", Style = $"padding:2px 0 2px {KitStyle.Px(((depth + 1) * Indent) + 24)}", Children = [Ui.Spinner(12)] });
            Add(rows, kids, key, depth + 1);
        }
    }

    private double Indent => P.S("indent") switch { "sm" => 12, "lg" => 24, _ => 16 };

    private Div Row(JsonObject node, string key, string? parent, int index, int count, int depth, bool open, bool expandable)
    {
        var selection = P.S("selection");
        var marks = selection is "single" or "multiple";
        var selected = _selected.Contains(key);
        var actions = Objects(P["nodeActions"]).ToList();
        void Toggle()
        {
            if (!_open.Remove(key)) _open.Add(key);
            Refresh();
            Fire("onExpand", new JsonObject { ["key"] = key, ["expanded"] = _open.Contains(key) });
        }
        void Press()
        {
            if (marks)
            {
                if (selection == "single") _selected = [key];
                else if (!_selected.Remove(key)) _selected.Add(key);
                Chosen(key);
            }
            Fire("onNodePress", new JsonObject { ["key"] = key });
        }
        void Move(int to) => Fire("onReorder", new JsonObject { ["key"] = key, ["parent"] = parent, ["index"] = to });
        var row = new Div
        {
            Key = $"n:{parent}/{key}#{index}",
            Class = Ui.Join("flex min-w-0 cursor-pointer flex-row items-center gap-1 rounded-[6px] pr-1 outline-none hover:bg-surface-muted focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
                P.B("dense") ? "h-7" : "h-8", marks && selected ? "bg-accent-subtle" : null),
            Style = $"padding-left:{KitStyle.Px(depth * Indent)}",
            Role = Role.TreeItem, TabIndex = 0, AriaLabel = node.S("label") ?? key,
            OnClick = e => { if (!Ui.FromInnerControl(e.Target, e.CurrentTarget)) Press(); },
            OnKeyDown = e =>
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                if (e.Key is "Enter" or " ") Press();
                else if (expandable && ((e.Key == "ArrowRight" && !open) || (e.Key == "ArrowLeft" && open))) Toggle();
                else if (e.Key is "ArrowDown") Step(e.CurrentTarget, down: true);
                else if (e.Key is "ArrowUp") Step(e.CurrentTarget, down: false);
                else return;
                e.PreventDefault();
            },
            Children =
            [
                expandable ? Ui.IconButton(open ? LucideIconKind.ChevronDown : LucideIconKind.ChevronRight, open ? "collapse" : "expand", Toggle) : new Div { Class = "w-7 shrink-0" },
                selection == "checkbox" ? new Checkbox { Checked = selected, Indeterminate = !selected && Under(node).Any(_selected.Contains), Rest = Ui.Named(key), CheckedChanged = _ =>
                {
                    var all = Under(node).Prepend(key).ToList();
                    if (selected) _selected.ExceptWith(all);
                    else _selected.UnionWith(all);
                    Chosen(null);
                } } : null,
                node.S("icon") is { } icon ? UiRender.Glyph(icon, 14) : null,
                Ui.Grow(Ui.Text(node.S("label") ?? key)),
                node.S("detail") is { } detail ? Ui.Text(detail, 13, Ink.Muted, cls: "shrink-0 px-2") : null,
                node.S("badge") is { } badge ? Ui.Badge(badge) : null,
                P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("plugins.moveUp"), () => Move(index - 1), index > 0) : null,
                P.B("reorderable") ? Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("plugins.moveDown"), () => Move(index + 1), index < count - 1) : null,
                actions.Count > 0 ? Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis, UiTable.Entries(R, Json, actions, () => new JsonObject { ["key"] = key }, "onNodeAction")) : null,
            ],
        };
        if (expandable) row.Attributes["aria-expanded"] = open ? "true" : "false";
        return row;
    }

    private static void Step(Element? from, bool down)
    {
        for (var next = down ? from?.NextElementSibling : from?.PreviousElementSibling; next is not null; next = down ? next.NextElementSibling : next.PreviousElementSibling)
            if (next.IsFocusable && next.Focus()) return;
    }

    private void Chosen(string? key)
    {
        var keys = UiJson.List(_selected);
        if (P.S("name") is { } name) Host.SetLocal(name, keys);
        Refresh();
        var payload = new JsonObject { ["keys"] = keys.DeepClone() };
        if (key is not null) payload["value"] = key;
        Fire("onSelect", payload);
    }
}

/// <summary>LogView: the last lines of a log, following its end until the user scrolls up.</summary>
internal sealed partial class UiLog : UiNode
{
    private const int MaxLines = 2000;
    private readonly AwAUI.UI.Ref<Element> _box = new();
    private string? _shown;
    private bool _away;

    protected override Node Draw()
    {
        var levels = P["levels"] is JsonArray ? Strings(P["levels"]).ToHashSet() : null;
        var lines = R.Rows(P, "lines").Where(l => levels is null || l.S("level") is not { } level || levels.Contains(level)).TakeLast(MaxLines);
        var text = string.Join('\n', lines.Select(l => (l.S("at") is { Length: >= 19 } at ? at[11..19] + " " : "") + (l["text"]?.ToString() ?? l.ToJsonString())));
        if (text != _shown)
        {
            _shown = text;
            if (P.NotFalse("follow")) Root?.RequestAfterLayout(ToEnd);
        }
        return new Div
        {
            Ref = _box, Class = "min-w-0 overflow-auto rounded-[8px] bg-surface-muted p-2", Style = $"max-height:{KitStyle.Px(Size(P["height"], 320))}",
            OnScroll = _ => _away = _box.Current?.ScrollController is { } scroll && scroll.MaxOffset.Y - scroll.OffsetY > 24,
            Children = [new SelectableTextBlock(text) { Class = P.B("wrap") ? "select-text whitespace-pre-wrap break-words font-mono text-[12px]" : "select-text whitespace-pre font-mono text-[12px]" }],
        };
    }

    protected override void Attached()
    {
        if (P.NotFalse("follow")) Root?.RequestAfterLayout(ToEnd);
    }

    private void ToEnd()
    {
        if (!_away && _box.Current?.ScrollController is { } scroll) scroll.JumpTo(0, scroll.MaxOffset.Y);
    }
}
