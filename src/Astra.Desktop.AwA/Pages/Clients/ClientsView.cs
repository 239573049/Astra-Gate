using Astra.Api.Contracts;
using Astra.Desktop.Components.Clients;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.Connect;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Clients;

/// <summary>
/// The Clients page in the desktop's compact layout (it no longer mirrors the web <c>ClientsPage</c> markup): the page fills the shell's body
/// (<see cref="ClientsPageViewModel.HostScrolls"/> is false) — the client list on the left, scrolling on its own; the connect banner, the active profile,
/// the load state and the selected client's panel on the right, whose header and unapplied-changes bar stay put while its tab scrolls. The sheets the
/// view model asks for open here.
/// </summary>
public sealed partial class ClientsView : PageView<ClientsPageViewModel>
{
    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var page = Page;
        page.EnableRequested += OnEnable;
        page.BackupsRequested += OnBackups;
        page.InstallRequested += OnInstall;
        page.ConnectRequested += OnConnect;
        page.ProfilesRequested += OnProfiles;
        JoinLinkInbox.Arrived += OnInbox;
        OnDetach(() =>
        {
            page.EnableRequested -= OnEnable;
            page.BackupsRequested -= OnBackups;
            page.InstallRequested -= OnInstall;
            page.ConnectRequested -= OnConnect;
            page.ProfilesRequested -= OnProfiles;
            JoinLinkInbox.Arrived -= OnInbox;
        });
        OnInbox();
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Row(8,
        Ui.Button(Loc.T("profiles.title"), Page.RequestProfiles, icon: LucideIconKind.Layers, size: ControlSize.Medium),
        Ui.Button(Loc.T("connect.open"), () => Page.RequestConnect(null), icon: LucideIconKind.Link, size: ControlSize.Medium),
        Ui.Button(Loc.T("clients.checkUpdates"), () => _ = Page.CheckNowAsync(), icon: LucideIconKind.RefreshCw, loading: Page.Checking, size: ControlSize.Medium));

    /// <inheritdoc />
    protected override Node Body()
    {
        var clients = Use(Page.Clients);
        var loading = !clients.HasData && !clients.IsError;
        return new Div
        {
            Class = "flex min-h-0 w-full max-w-[1280px] flex-1 flex-row gap-3.5",
            Children =
            [
                new ClientListView { Clients = clients.Data, Loading = loading, Selected = Page.SelectedKind, OnSelect = Page.Select },
                new Div
                {
                    Class = "flex min-h-0 min-w-0 flex-1 flex-col",
                    Children =
                    [
                        ConnectBanner.Create(Use(Page.Connect.Status).Data, () => Page.RequestConnect(null), () => _ = Page.LeaveConnectAsync()),
                        ActiveProfile(Use(Page.Profiles).Data?.FirstOrDefault(p => p.Active)),
                        loading ? Ui.Loading(4) : clients.IsError && !clients.HasData ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), clients.Error?.Message) : null,
                        Page.Selected is null ? null : new ClientPanelView { Page = Page },
                    ],
                },
            ],
        };
    }

    // The active profile above the panel: a note while the clients still match it, a warning once they changed.
    private static Node? ActiveProfile(ProfileDto? active)
    {
        if (active is null) return null;
        var name = Loc.T("profiles.active") + ": " + active.Name;
        return new Div
        {
            Class = "mb-2.5 shrink-0",
            Children = [active.Drifted ? Ui.Alert(AlertTone.Warning, name + " · " + Loc.T("profiles.drifted"), Loc.T("profiles.driftedHint")) : Ui.Alert(AlertTone.Info, name)],
        };
    }

    private void Show(Func<Node> sheet) => _ = Overlays.ShowAsync(sheet);

    private void OnEnable(ClientInfoDto client, ClientDraft draft)
    {
        var request = draft.EnableRequest();
        Show(() => new EnableSheet { Page = Page, Client = client, Request = request });
    }

    private void OnBackups(ClientInfoDto client) => Show(() => new BackupsSheet { Page = Page, Client = client });

    private void OnInstall(ClientInfoDto client, InstallSheetMode mode)
    {
        Show(() => new InstallSheet { Page = Page, Client = client, Mode = mode });
        Page.JobStarted();
    }

    private void OnConnect(JoinLink? link) => Show(() => new ConnectSheet { Connect = Page.Connect, Clients = Page.Api, Feedback = Page.Context!.Feedback, Link = link });

    private void OnProfiles() => Show(() => new ProfilesSheet { Api = Page.ProfileApi, Feedback = Page.Context!.Feedback });

    // A join link the operating system handed to the app opens the connect sheet here (the app shows this page for it).
    private void OnInbox() => UiThread.Post(() =>
    {
        if (IsMounted && JoinLinkInbox.Take() is { } link) Page.RequestConnect(link);
    });
}
