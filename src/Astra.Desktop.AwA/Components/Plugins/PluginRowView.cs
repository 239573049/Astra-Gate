using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>
/// One installed plugin (web <c>PluginRow</c>): its picture, name, version, kind badges and spec; move up/down for gateway middleware, the enable
/// switch and a menu (options, update, remove); error boxes; and the grey block of what it does (middleware counters, the client an agent adds, the
/// providers it signs in to).
/// </summary>
internal static class PluginRowView
{
    /// <summary>The row for <paramref name="row"/>; <paramref name="index"/> / <paramref name="count"/> decide which move buttons are enabled.</summary>
    public static Node Create(PluginRowModel row, PluginsPageModel model, int index, int count)
    {
        var p = row.Plugin;
        return new Div
        {
            Key = p.Spec,
            Class = Ui.Join("flex min-w-0 flex-row gap-3 px-4 py-3.5", p.Enabled ? null : "opacity-70"),
            Children =
            [
                new Div { Class = "mt-0.5 shrink-0", Children = [PluginIconView.Create(p.ShortName, p.Icon, row.Kind)] },
                new Div
                {
                    Class = "flex min-w-0 flex-1 flex-col gap-2",
                    Children =
                    [
                        Header(row, model, index, count),
                        .. row.Alerts.Select((a, i) =>
                        {
                            var alert = Ui.Alert(AlertTone.Danger, a.Title, a.Text);
                            alert.Key = i;
                            return alert;
                        }),
                        row.Details.Count > 0 ? Details(row, model) : null,
                    ],
                },
            ],
        };
    }

    private static Node Header(PluginRowModel row, PluginsPageModel model, int index, int count)
    {
        var p = row.Plugin;
        var name = new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                Ui.Wrap(6, 4,
                [
                    Ui.Text(p.ShortName, 14, weight: Weight.Medium, cls: "leading-5"),
                    row.VersionText is { } version ? Ui.Text(version, 11, Ink.Muted, mono: true) : null,
                    .. row.Badges.Select(b =>
                    {
                        var badge = Ui.Badge(b.Text, b.Tone switch
                        {
                            PluginTone.Accent => Tone.Accent,
                            PluginTone.Green => Tone.Green,
                            PluginTone.Orange => Tone.Orange,
                            _ => Tone.Neutral,
                        });
                        badge.Key = b.Text;
                        return badge;
                    }),
                ]),
                Ui.Tip(p.Spec, Ui.Text(p.Spec, 11, Ink.Muted, mono: true, cls: "leading-4")),
            ],
        };
        var actions = Ui.Row(4,
            row.HasMiddleware ? Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("plugins.moveUp"), () => _ = model.MoveAsync(index, -1), index > 0) : null,
            row.HasMiddleware ? Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("plugins.moveDown"), () => _ = model.MoveAsync(index, 1), index < count - 1) : null,
            Ui.Toggle(p.Enabled, on => _ = model.SetEnabledAsync(p, on), Loc.T("plugins.enabled")),
            Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis, MenuOf(row, model)));
        return Ui.Split(name, actions, 12, top: true);
    }

    private static List<MenuItem> MenuOf(PluginRowModel row, PluginsPageModel model)
    {
        var p = row.Plugin;
        var items = new List<MenuItem> { new(Loc.T("plugins.options"), LucideIconKind.Settings2, () => model.Editing = p) };
        if (row.CanUpdate) items.Add(new(Loc.T("plugins.update"), LucideIconKind.RefreshCw, () => _ = model.UpdateAsync(p)));
        items.Add(new(Loc.T("common.delete"), LucideIconKind.Trash2, () => _ = model.RemoveAsync(p), Destructive: true, SeparatorBefore: true));
        return items;
    }

    private static Node Details(PluginRowModel row, PluginsPageModel model) => new Div
    {
        Class = "flex min-w-0 flex-col gap-1.5 rounded-control bg-surface-muted px-3 py-2",
        Children =
        [
            .. row.Details.Select((detail, i) => new Div
            {
                Key = i,
                Class = "flex min-w-0 flex-row gap-3",
                Children = [Ui.Text(detail.Label, 12, Ink.Muted, cls: "w-14 shrink-0 leading-[17px]"), Ui.Grow(Content(detail, row.Plugin, model))],
            }),
        ],
    };

    private static Node Line(string text, Ink ink = Ink.Secondary) => Ui.Text(text, 12, ink, wrap: true, cls: "leading-[17px]");

    private static Node Content(PluginDetail detail, PluginDto plugin, PluginsPageModel model) => detail switch
    {
        MiddlewareDetail middleware => Ui.Stack(0, Line(middleware.Stats), middleware.LastError is { } error ? Line(error, Ink.Danger) : null),
        NoticeDetail notice => Line(notice.Text),
        AgentDetail agent => Ui.Link(agent.Text, () => model.OpenClient(agent.ClientKind)),
        ProvidesDetail provides => Ui.Stack(4,
        [
            Ui.Wrap(8, 2, Line(provides.Text), Ui.Link(provides.OpenProvidersText, model.OpenProviders)),
            .. provides.ServedBy.Select(served =>
            {
                var line = Ui.Wrap(8, 4, Line(served.Text, Ink.Warning), Ui.Button(served.ButtonText, () => _ = model.PreferAsync(plugin, served.Provider)));
                line.Key = served.Provider;
                return line;
            }),
            provides.PickedText is { } picked ? Line(picked, Ink.Muted) : null,
        ]),
    };
}
