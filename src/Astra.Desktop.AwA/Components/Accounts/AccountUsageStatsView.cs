using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The usage breakdown shown on account cards, account details and a provider's API-key tab (web AccountUsageStats.tsx): requests, tokens and cost,
/// today and in total, as a small right-aligned table (first column 34 %). A missing usage shows dashes.
/// </summary>
public sealed partial class AccountUsageStatsView : View
{
    /// <summary>The numbers; null = none known.</summary>
    public ProviderAccountUsageDto? Usage { get; set; }

    /// <summary>The card's 11 px variant whose numbers are abbreviated ("12.3K", "$1.2K"); the full value is the tooltip.</summary>
    public bool Compact { get; set; }

    /// <summary>The numbers' color: they carry none of their own in the web, so inline in the provider page's tab panel it is <see cref="Ink.Secondary"/>.</summary>
    public Ink ValueColor { get; set; } = Ink.Foreground;

    /// <summary>The note under a usage table (web <c>ProviderUsageHint</c>): what is counted, and which time zone "today" follows when the server says.</summary>
    public static Node Hint(string? timeZone)
        => AccountsUi.Note(Loc.T("providers.usage.hint") + (string.IsNullOrEmpty(timeZone) ? "" : " " + Loc.T("providers.usage.dayHint", ("zone", timeZone))), relaxed: true);

    /// <inheritdoc />
    protected override Node Render()
    {
        var size = Compact ? 11 : 12;
        var grid = new Div { Class = "grid min-w-0 grid-cols-[34fr_33fr_33fr] items-center", AriaLabel = Loc.T("providers.usage.title") };
        Node Head(string key) => Ui.Text(Loc.T(key), size, Ink.Muted, cls: "pb-1 text-right");
        grid.Children.Add(new Div());
        grid.Children.Add(Head("providers.usage.today"));
        grid.Children.Add(Head("providers.usage.total"));
        void Line(string key, long? today, long? total, Func<long, bool, string> format)
        {
            grid.Children.Add(Ui.Text(Loc.T(key), size, Ink.Secondary, cls: "py-0.5"));
            grid.Children.Add(Value(today, format, size));
            grid.Children.Add(Value(total, format, size));
        }
        Line("providers.usage.requests", Usage?.Today.Requests, Usage?.Total.Requests, AccountRules.Count);
        Line("providers.usage.tokens", Usage?.Today.Tokens, Usage?.Total.Tokens, AccountRules.Count);
        Line("providers.usage.cost", Usage?.Today.CostNanoUsd, Usage?.Total.CostNanoUsd, AccountRules.Nanos);
        return grid;
    }

    private Node Value(long? value, Func<long, bool, string> format, double size)
        => AccountsUi.WideTip(value is { } full ? format(full, false) : null,
            Ui.Text(value is { } v ? format(v, Compact) : "—", size, ValueColor, mono: true, cls: "py-0.5 pl-1 text-right"));
}
