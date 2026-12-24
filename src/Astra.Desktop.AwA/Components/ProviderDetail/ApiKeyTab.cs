using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Accounts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The API-key tab of a provider without accounts (web <c>ApiKeyTab</c>): the masked stored key with a replace field (or the cloud scheme's fields), the key
/// list, the key's usage (today / total, polled) and the balance query. What is typed survives a refetch; only the masked key follows it.
/// </summary>
internal sealed partial class ApiKeyTabView : View
{
    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Whether the tab is the one shown.</summary>
    public bool Active { get; set; }

    private string _key = "";

    protected override Node Render()
    {
        var cloud = CloudCredentials.IsCloud(Provider.AuthScheme);
        return Ui.Stack(0,
            // A provider with a key list (settings.key_pool) edits its keys there; its own key is only a mirror of the first.
            ProviderKeyLogic.IsPool(Provider) ? null : cloud ? CloudGroup() : KeyGroup(),
            cloud ? new CloudKeyFields { Context = Context, Api = Api, Provider = Provider } : new ProviderKeyListView { Context = Context, Api = Api, Provider = Provider, Active = Active },
            new Div { Class = "mb-4", Children = [new ProviderUsageCard { Api = Api, Active = Active }] },
            new ProviderQuotaSection { Context = Context, Api = Api, Provider = Provider, Active = Active });
    }

    private string Stored => Provider.HasApiKey ? Provider.ApiKeyMasked ?? "••••" : Loc.T("providers.noKey");

    private Node CloudGroup() => RowBuilder.Group(Loc.T("providers.section.auth"), Loc.T("providers.apiKeyStored"),
        DetailUi.Row(Loc.T(Provider.AuthScheme == CloudCredentials.AwsSigV4 ? "providers.cloud.aws.key" : "providers.cloud.gcp.keyFile"), Stored));

    private Node KeyGroup() => RowBuilder.Group(Loc.T("providers.section.auth"), Loc.T("providers.apiKeyStored"),
        DetailUi.Row(Loc.T("providers.apiKey"), Stored,
            DetailUi.Secret(_key, v => { _key = v; Refresh(); }, Loc.T("providers.apiKey"), 256, Loc.T("providers.replaceKey")),
            DetailUi.Run(Loc.T("common.save"), SaveAsync, enabled: _key.Trim().Length > 0)));

    private async Task SaveAsync()
    {
        if (!await PdRun.TryAsync(Context, () => Api.UpdateAsync(new JsonObject { ["apiKey"] = _key }))) return;
        _key = "";
        Refresh();
        Context.Feedback.Success(Loc.T("common.saved"));
    }
}

/// <summary>
/// The fields of a cloud scheme (Bedrock IAM key, Vertex service account), which has more to enter than one string: the document goes to <c>apiKey</c>,
/// Vertex's project and location to <c>settings.vertex</c>. Blank again after a save.
/// </summary>
internal sealed partial class CloudKeyFields : View
{
    private string _document = "";
    private (string Project, string Location)? _target;
    private int _round;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    protected override Node Render()
    {
        var vertex = Provider.AuthScheme == CloudCredentials.GcpServiceAccount;
        var stored = CloudCredentials.VertexTarget(Provider.Settings);
        var (project, location) = _target ??= stored;
        var moved = vertex && (project.Trim() != stored.Project || location != stored.Location);
        void Document(string document)
        {
            _document = document;
            Refresh();
        }
        return new Div
        {
            Class = "-mt-2 mb-4",
            Children =
            [
                Ui.Card(Ui.Stack(12,
                    // a new key empties the boxes
                    new Fragment { Key = _round, Children = [vertex ? CloudCredentialFields.ServiceAccount(Document, _ => { }) : CloudCredentialFields.Aws(Document)] },
                    vertex
                        ? CloudCredentialFields.VertexTarget(project, location, null, (p, l) => { _target = (p, l); Refresh(); })
                        : CloudCredentialFields.RegionHint(Provider.Endpoints.Select(e => e.BaseUrl)),
                    Ui.Row(0, DetailUi.Run(Loc.T("common.save"), () => SaveAsync(vertex), enabled: _document.Trim().Length > 0 || moved))), 16),
            ],
        };
    }

    private async Task SaveAsync(bool vertex)
    {
        var patch = new JsonObject();
        if (_document.Trim().Length > 0) patch["apiKey"] = _document;
        if (vertex && _target is { } target)
        {
            var settings = (JsonObject)Provider.Settings.DeepClone();
            settings["vertex"] = new JsonObject { ["project"] = target.Project.Trim(), ["location"] = target.Location };
            patch["settings"] = settings;
        }
        if (!await PdRun.TryAsync(Context, () => Api.UpdateAsync(patch))) return;
        _document = "";
        _target = null;
        _round++;
        Refresh();
        Context.Feedback.Success(Loc.T("common.saved"));
    }
}

/// <summary>What the provider's one key was used for, today and in total; polls while shown.</summary>
internal sealed partial class ProviderUsageCard : View
{
    public ProviderDetailApi Api { get; set; } = null!;

    /// <summary>Whether the card is on screen.</summary>
    public bool Active { get; set; }

    protected override Node Render()
    {
        var q = Active ? Use(Api.Usage) : Api.Usage;
        return Ui.Card(Ui.Stack(8,
            Ui.Text(Loc.T("providers.usage.title"), 13, weight: Weight.Medium),
            q.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("providers.usage.error"), q.Error?.Message) : null,
            new AccountUsageStatsView { Usage = q.Data?.Accounts.FirstOrDefault(u => u.AccountId is null), ValueColor = AccountsUi.Inline },
            ProviderUi.Hint(ProviderDetailLogic.UsageHint(q.Data?.TimeZone))), 16);
    }
}
