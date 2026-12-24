using Astra.Core.Currency;
using Astra.Desktop.Core.Currency;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Tokens;

namespace Astra.Desktop.Components.Tokens;

/// <summary>
/// A token's usage caps (web <c>BudgetsEditor</c>): a row per budget (metric, period, limit) and "add limit". A cost limit is typed in the display currency;
/// what it comes to in USD (which is saved) stands under it.
/// </summary>
public sealed partial class BudgetsEditor : View
{
    /// <summary>The budgets as edited so far.</summary>
    public IReadOnlyList<DraftBudget> Budgets { get; set; } = [];

    /// <summary>Raised with the new list after each edit.</summary>
    public Action<IReadOnlyList<DraftBudget>>? Changed { get; set; }

    /// <inheritdoc />
    protected override Node Render() => new Div
    {
        Class = "flex min-w-0 flex-col items-start gap-2",
        Children =
        [
            Budgets.Count == 0 ? Ui.Note(Loc.T("tokens.unlimited")) : null,
            .. Budgets.Select((b, i) => Row(i, b)),
            BudgetRules.NextFree(Budgets) is { } free ? Ui.Button(Loc.T("tokens.addLimit"), () => Changed?.Invoke([.. Budgets, free]), icon: LucideIconKind.Plus) : null,
        ],
    };

    private void Edit(int index, DraftBudget budget) => Changed?.Invoke([.. Budgets.Select((b, i) => i == index ? budget : b)]);

    private Node Row(int index, DraftBudget budget)
    {
        var cost = budget.Metric == "cost";
        var money = DisplayMoney.Current;
        return new Div
        {
            // By position: the metric and the period of a row change under the user's hands.
            Key = "budget-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Class = "flex w-full min-w-0 flex-col gap-0.5",
            Children =
            [
                Ui.Row(8,
                    Ui.Choice(BudgetRules.Metrics.Select(m => (m, Loc.T(BudgetRules.MetricKey(m)))), budget.Metric, m => Edit(index, budget with { Metric = m }), 148, Loc.T("tokens.limitMetric")),
                    Ui.Choice(BudgetRules.Periods.Select(p => (p, Loc.T(BudgetRules.PeriodKey(p)))), budget.Period, p => Edit(index, budget with { Period = p }), 92, Loc.T("tokens.limitPeriod")),
                    Ui.Grow(Ui.Number(budget.Limit, v => Edit(index, budget with { Limit = v }), null, Loc.T("tokens.limitValue"), integer: !cost, min: 0,
                        placeholder: cost ? $"{Loc.T("tokens.limitValue")} ({money.Code})" : Loc.T("tokens.limitValue"))),
                    Ui.IconButton(LucideIconKind.Trash2, Loc.T("tokens.removeLimit"), () => Changed?.Invoke([.. Budgets.Where((_, i) => i != index)]))),
                cost && !money.IsUsd && budget.Limit is > 0 and var limit
                    ? Ui.Note(Loc.T("tokens.limitUsdEquivalent", ("usd", DisplayCurrencyContext.UsdContext.Format(money.ToUsd(limit)))))
                    : null,
            ],
        };
    }
}
