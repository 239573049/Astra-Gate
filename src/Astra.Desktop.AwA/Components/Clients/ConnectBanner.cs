using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The strip above the client panel while this machine is connected to a unified gateway: whose token it is, where the gateway is, how many
/// clients go through it, and the two things to do (connect more clients, disconnect). Nothing is shown while no gateway is connected;
/// the page's header button is the way in then.
/// </summary>
public static class ConnectBanner
{
    /// <summary>The banner for <paramref name="status"/>, or null when no gateway is connected (or the status has not loaded).</summary>
    public static Node? Create(ConnectStatusDto? status, Action more, Action leave) => status is not { Connected: true }
        ? null
        : new Div
        {
            Class = "mb-4 shrink-0",
            Children =
            [
                Ui.Card(Ui.Split(
                    Ui.Stack(4,
                        Ui.Row(8, Ui.Badge(Loc.T("connect.banner.title"), Tone.Green), Ui.Text(status.TokenName, 13, weight: Weight.Medium)),
                        Ui.Text(status.GatewayUrl, 12, Ink.Secondary, mono: true),
                        Ui.Text(status.Clients.Count == 0 ? Loc.T("connect.banner.none") : Loc.T("connect.banner.clients", ("n", status.Clients.Count)), 12, Ink.Secondary),
                        status.Error is { Length: > 0 } error ? Ui.Note(Loc.T("connect.banner.error", ("error", error)), size: 11) : null),
                    Ui.Row(8, Ui.Button(Loc.T("connect.banner.manage"), more, size: ControlSize.Medium), Ui.Button(Loc.T("connect.leave"), leave, size: ControlSize.Medium)),
                    gap: 12), padding: 16),
            ],
        };
}
