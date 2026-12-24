using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The models a client should see (web <c>ClientShortlistGroup</c>, magpie's "visible" list): only the ticked ones reach its model list;
/// none ticked = no limit. It is saved on its own (it rewrites an enabled client's model list), not through the pending-changes bar.
/// </summary>
public static class ClientShortlistGroup
{
    /// <summary>
    /// The group over <paramref name="all"/> (every model the client can reach) with <paramref name="picked"/> ticked; ids picked earlier that
    /// the providers no longer serve stay listed so they can be unticked. <paramref name="onChange"/> gets each new pick list;
    /// <paramref name="apply"/> saves it (shown only when <paramref name="changed"/>).
    /// </summary>
    public static Node Create(IReadOnlyList<string> all, IReadOnlyList<string> picked, bool changed, bool busy, bool enabled, Action<List<string>> onChange, Action apply)
    {
        var rows = all.Concat(picked.Where(m => !all.Contains(m, StringComparer.Ordinal))).ToList();
        return new SettingsGroup
        {
            Title = Loc.T("clients.shortlist.title"),
            Hint = Loc.T(enabled ? "clients.shortlist.footerEnabled" : "clients.shortlist.footer"),
            Rows =
            [
                RowBuilder.Row(
                    picked.Count == 0 ? Loc.T("clients.shortlist.empty") : Loc.T("clients.shortlist.summary", ("count", picked.Count), ("total", rows.Count)), null,
                    picked.Count > 0 ? Ui.Button(Loc.T("clients.shortlist.clear"), () => onChange([])) : null,
                    changed ? Ui.Button(Loc.T("common.apply"), apply, ButtonVariant.Primary, loading: busy) : null),
                .. rows.Select(id => new SettingsRow
                {
                    Key = id, Label = id, Detail = all.Contains(id, StringComparer.Ordinal) ? null : Loc.T("clients.shortlist.missing"),
                    Trailing = [Ui.Toggle(picked.Contains(id, StringComparer.Ordinal), on => onChange([.. picked.Where(m => m != id), .. on ? [id] : Array.Empty<string>()]), id)],
                }),
            ],
        };
    }
}
