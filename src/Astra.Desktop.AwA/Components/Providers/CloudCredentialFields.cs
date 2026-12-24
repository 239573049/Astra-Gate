using System.Text;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using AwAUI.Platform;

namespace Astra.Desktop.Components.Providers;

/// <summary>
/// The fields of the two cloud auth schemes (web <c>components/CloudCredentials.tsx</c>): an Amazon Bedrock IAM access key (id, secret, optional
/// session token) and a Google Vertex AI service account key file (pasted or chosen, with project and location). Each assembles the JSON document
/// the provider's one encrypted secret keeps (rules in <see cref="CloudCredentials"/>) and hands it to its caller. Used by the add-provider
/// wizard and the API-key tab.
/// </summary>
public static class CloudCredentialFields
{
    /// <summary>Access key id, secret and optional session token; <paramref name="document"/> gets the assembled JSON ("" until it is complete).</summary>
    public static Node Aws(Action<string> document, string seed = "") => new AwsKeyFields { Document = document, Seed = seed };

    /// <summary>The region the first endpoint names (the signature is scoped to it; another variant changes it).</summary>
    public static Node RegionHint(IEnumerable<string> baseUrls)
    {
        var region = CloudCredentials.AwsRegionOf(baseUrls.FirstOrDefault());
        return ProviderUi.Hint(region is null ? Loc.T("providers.cloud.aws.regionUnknown") : Loc.T("providers.cloud.aws.region", ("region", region)));
    }

    /// <summary>
    /// A service account key file: pasted into the box or chosen from disk (read here, sent only to Astra). <paramref name="document"/> gets the
    /// key ("" while the text is no service account key); <paramref name="facts"/> its account and project.
    /// </summary>
    public static Node ServiceAccount(Action<string> document, Action<ServiceAccountFacts?> facts, string seed = "")
        => new ServiceAccountFields { Document = document, Facts = facts, Seed = seed };

    /// <summary>Project and location, which Vertex puts in every request path (stored in settings.vertex).</summary>
    public static Node VertexTarget(string project, string location, string? projectPlaceholder, Action<string, string> changed)
    {
        var place = location.Length == 0 ? "global" : location;
        return Ui.Stack(12,
            ProviderUi.Labeled(Loc.T("providers.cloud.gcp.project"),
                Ui.TextBox(project, p => changed(p, place), name: Loc.T("providers.cloud.gcp.project"), placeholder: string.IsNullOrEmpty(projectPlaceholder) ? "my-project-123" : projectPlaceholder, mono: true),
                Loc.T("providers.cloud.gcp.projectHint")),
            ProviderUi.Labeled(Loc.T("providers.cloud.gcp.location"),
                Ui.Choice(CloudCredentials.LocationChoices(place).Select(l => (l, l)), place, l => changed(project, l), null, Loc.T("providers.cloud.gcp.location")),
                Loc.T("providers.cloud.gcp.locationHint")));
    }
}

/// <summary>The three boxes of an IAM access key (see <see cref="CloudCredentialFields.Aws"/>).</summary>
internal sealed partial class AwsKeyFields : View
{
    private (string Id, string Secret, string Token)? _parts;

    public Action<string>? Document { get; set; }

    /// <summary>The document the boxes start from.</summary>
    public string Seed { get; set; } = "";

    protected override Node Render()
    {
        var parts = _parts ??= CloudCredentials.ReadAwsParts(Seed);
        return Ui.Stack(12,
            ProviderUi.Labeled(Loc.T("providers.cloud.aws.accessKeyId"),
                Ui.TextBox(parts.Id, v => Report((v, _parts!.Value.Secret, _parts.Value.Token)), name: Loc.T("providers.cloud.aws.accessKeyId"), placeholder: "AKIA…", mono: true)),
            ProviderUi.Labeled(Loc.T("providers.cloud.aws.secretAccessKey"),
                Ui.Secret(parts.Secret, v => Report((_parts!.Value.Id, v, _parts.Value.Token)), name: Loc.T("providers.cloud.aws.secretAccessKey"), mono: true), Loc.T("providers.apiKeyHint")),
            ProviderUi.Labeled(Loc.T("providers.cloud.aws.sessionToken"),
                Ui.Secret(parts.Token, v => Report((_parts!.Value.Id, _parts.Value.Secret, v)), name: Loc.T("providers.cloud.aws.sessionToken"), mono: true), Loc.T("providers.cloud.aws.sessionTokenHint")));
    }

    private void Report((string Id, string Secret, string Token) parts)
    {
        _parts = parts;
        Document?.Invoke(CloudCredentials.AwsKeyDocument(parts.Id, parts.Secret, parts.Token));
    }
}

/// <summary>The key file box with what was recognised in it (see <see cref="CloudCredentialFields.ServiceAccount"/>).</summary>
internal sealed partial class ServiceAccountFields : View
{
    private string? _text;
    private ServiceAccountFacts? _found;

    public Action<string>? Document { get; set; }

    public Action<ServiceAccountFacts?>? Facts { get; set; }

    /// <summary>The key the box starts from.</summary>
    public string Seed { get; set; } = "";

    protected override Node Render()
    {
        _text ??= Seed;
        var note = _found is { } found ? Loc.T("providers.cloud.gcp.detected", ("email", found.Email))
            : _text.Trim().Length > 0 && _text != Seed ? Loc.T("providers.cloud.gcp.invalid") : Loc.T("providers.cloud.gcp.keyFileHint");
        return Ui.Stack(8,
            Ui.Area(_text, Changed, name: Loc.T("providers.cloud.gcp.keyFile"), placeholder: "{ \"type\": \"service_account\", … }", mono: true, height: 120),
            ProviderUi.Hint(note),
            Ui.Row(0, Ui.Button(Loc.T("providers.cloud.gcp.chooseFile"), () => _ = ChooseAsync(), icon: LucideIconKind.FileUp)));
    }

    private void Changed(string text)
    {
        _text = text;
        _found = text.Trim().Length == 0 ? null : CloudCredentials.ReadServiceAccount(text);
        Document?.Invoke(_found is null ? "" : text.Trim());
        Facts?.Invoke(_found);
        Refresh();
    }

    private async Task ChooseAsync()
    {
        var options = new FilePickerOptions();
        options.FileTypes.Add(JsonFiles.Type());
        if (await Platform.Files.OpenFileAsync(options) is not { } file) return;
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Changed(await reader.ReadToEndAsync());
    }
}

/// <summary>The file dialogs' "JSON" type.</summary>
internal static class JsonFiles
{
    public static FilePickerFileType Type()
    {
        var json = new FilePickerFileType("JSON");
        json.Patterns.Add("*.json");
        json.MimeTypes.Add("application/json");
        json.AppleUniformTypeIdentifiers.Add("public.json");
        return json;
    }
}
