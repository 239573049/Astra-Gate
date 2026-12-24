using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Components.Tokens;

/// <summary>The usage trend charts (web <c>arc/bar-chart</c>): Arc's bar chart with its headline, without a frame, in the chosen accent.</summary>
public static class ChartHeadline
{
    /// <summary>
    /// The bars of one range: <paramref name="label"/> names the measure, <paramref name="period"/> the range over the headline, <paramref name="hourly"/>
    /// whether a bar is an hour (else a day).
    /// </summary>
    public static Node Trend(IReadOnlyList<TrendBar> bars, string label, string period, bool hourly, float plotHeight, Func<double, string> format)
    {
        // Arc lightens its accent on dark surfaces; the web's bars are the accent itself.
        var theme = ArcThemeManager.Current;
        AwAUI.Color? accent = theme.CssOverrides.TryGetValue("--kit-accent", out var hex) && AwAUI.Color.TryParse(hex, out var chosen) ? chosen : null;
        return new BarChart
        {
            Data = [.. bars.Select(b => new ChartDatum(b.Label, b.Value, accent))],
            Keys = [.. bars.Select(b => b.Key)],
            Labels = [.. bars.Select(b => b.AxisLabel)],
            Label = label,
            Period = period,
            // Arc counts the axis labels into the plot.
            PlotHeight = plotHeight + 24,
            ShowFrame = false,
            AverageLabel = Loc.T(hourly ? "overview.hourlyAverage" : "overview.dailyAverage"),
            ValueLabel = Loc.T("overview.total"),
            CategoryLabel = Loc.T(hourly ? "overview.hour" : "overview.day"),
            EmptyLabel = Loc.T("common.noData"),
            FormatValue = format,
            TickFormatter = format,
        };
    }
}
