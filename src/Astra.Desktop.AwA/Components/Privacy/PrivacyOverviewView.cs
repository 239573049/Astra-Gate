using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Privacy;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Components.Privacy;

/// <summary>The privacy overview (web <c>PrivacyOverview</c>): guard statistics for a range, hits by category, and the policy switches below.</summary>
public sealed partial class PrivacyOverviewView : View
{
    private string _range = PrivacyStatsLogic.DefaultRange;

    /// <summary>The queries and writes of the page.</summary>
    public PrivacyApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var stats = Use(Api.Stats(_range));
        var failed = stats.Error is { } error ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), error.Message) : null;
        var ranges = Ui.Segmented(PrivacyStatsLogic.Ranges.Select(r => (r, Loc.T("range." + r))), _range, r => { _range = r; Refresh(); }, Loc.T("overview.range"));
        return Ui.Stack(16,
            new Div
            {
                Children =
                [
                    Ui.SectionTitle(Loc.T("privacy.stats"), ranges),
                    // A failed refetch shows its error above the last stats.
                    stats.Data is { } s ? Ui.Stack(12, failed, Metrics(s)) : failed ?? Ui.Loading(3),
                ],
            },
            new Div
            {
                Children =
                [
                    Ui.SectionTitle(Loc.T("privacy.stats.byCategory")),
                    stats.Data is not { } data ? null : data.Categories.Count == 0 ? Nothing() : Categories(data.Categories),
                ],
            },
            new Div { Class = "mx-auto w-full max-w-[720px]", Children = [new PrivacyPolicyGroupView { Api = Api }] });
    }

    private Node Metrics(PrivacyEventStatsDto s)
    {
        Node Card(string key, long value) => new MetricCard { Label = Loc.T(key), Value = SettingsFormat.Count(value), Subtext = Loc.T("range." + _range), Class = "gap-6 p-6" };
        return new Div
        {
            Class = "grid grid-cols-4 gap-3",
            Children = [Card("privacy.stats.events", s.Events), Card("privacy.stats.blocked", s.Blocked), Card("privacy.stats.redactions", s.Redactions), Card("privacy.stats.dryRun", s.DryRun)],
        };
    }

    private static Node Nothing() => Ui.Card(new Div
    {
        Class = "flex flex-col items-center gap-2 px-4 py-8 text-center",
        Children = [Ui.Icon(LucideIconKind.ShieldCheck, 24, Ink.Muted), Ui.Text(Loc.T("privacy.logs.empty")), Ui.Note(Loc.T("privacy.logs.empty.detail"), Ink.Secondary)],
    });

    private static Node Categories(IReadOnlyList<PrivacyCategoryStatDto> rows)
    {
        static Column<PrivacyCategoryStatDto> Number(string key, string id, string width, Func<PrivacyCategoryStatDto, long> value)
            => new(Loc.T("privacy.stats.col." + key), id, r => value(r), r => SettingsFormat.Count(value(r)), Width: width, Numeric: true);
        return Ui.Table(Loc.T("privacy.stats.byCategory"), PrivacyStatsLogic.ByHits(rows), r => r.Category,
        [
            new(Loc.T("privacy.stats.col.category"), "category", r => r.Category, r => PrivacyMeta.CategoryLabel(r.Category)),
            Number("requests", "requests", "110px", r => r.Requests),
            Number("hits", "hits", "96px", r => r.Hits),
            Number("warn", "warnHits", "84px", r => r.WarnHits),
            Number("block", "blockHits", "84px", r => r.BlockHits),
            Number("redact", "redactHits", "84px", r => r.RedactHits),
        ], sortKey: "hits", descending: true);
    }
}
