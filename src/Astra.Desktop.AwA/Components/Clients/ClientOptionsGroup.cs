using System.Globalization;
using Astra.Core.Clients;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// Client-specific options (<c>extras.options</c>), drawn from the descriptors the server reports for the client (web <c>ClientOptionsGroup</c>; AGENTS.md
/// linked update 6): the descriptor's <c>type</c> picks the control — "bool" a switch, "int" a digits-only box or a preset select when choices exist, "enum" a
/// select — with the label / hint / choice texts from <c>clients.option.&lt;key&gt;[.hint]</c> and <c>clients.optionChoice.&lt;choice&gt;</c>. Edits are reported
/// as a whole new map (<see cref="ClientExtras.SetOption"/>); the page decides when they are saved.
/// </summary>
public static class ClientOptionsGroup
{
    /// <summary>The group for <paramref name="descriptors"/> showing <paramref name="values"/>.</summary>
    public static Node Create(IReadOnlyList<ClientOptionDescriptor> descriptors, IReadOnlyDictionary<string, OptionValue> values, Action<Dictionary<string, OptionValue>> changed, bool enabled)
    {
        // Edits build on the latest map, not on the one drawn: several may happen before the next frame.
        var current = values;
        void Set(string key, OptionValue? value)
        {
            var next = ClientExtras.SetOption(current, key, value);
            current = next;
            changed(next);
        }
        return new SettingsGroup
        {
            Title = Loc.T("clients.options.title"),
            Footer = Loc.T(enabled ? "clients.options.footerEnabled" : "clients.options.footer"),
            Rows =
            [
                .. descriptors.Select(d =>
                {
                    var label = Loc.T("clients.option." + d.Key);
                    return new SettingsRow
                    {
                        Key = d.Key, Label = label, Detail = Loc.T("clients.option." + d.Key + ".hint"),
                        Trailing = [Control(d, label, values.GetValueOrDefault(d.Key), Set)],
                    };
                }),
            ],
        };
    }

    /// <summary>The editor of one descriptor (null for a type this client does not know: the row still names the option).</summary>
    public static Node? Control(ClientOptionDescriptor d, string label, OptionValue? value, Action<string, OptionValue?> set)
    {
        switch (d.Type)
        {
            case "bool":
                return Ui.Toggle(value is OptionValue.Bool { Value: true }, on => set(d.Key, new OptionValue.Bool(on)), label);
            case "int" when d.Choices is { Length: > 0 }:
            {
                var current = value is OptionValue.Int i ? i.Value : (long?)null;
                return Ui.Choice(ClientExtras.IntOptionChoices(d, current, Loc.T("clients.options.unset")), current?.ToString(CultureInfo.InvariantCulture) ?? "",
                    v => set(d.Key, ClientExtras.ParseIntOption(v) is > 0 and { } n ? new OptionValue.Int(n) : null), 176, label);
            }
            case "int":
                return new IntOptionBox { Value = (value as OptionValue.Int)?.Value, Name = label, Changed = n => set(d.Key, n is { } v ? new OptionValue.Int(v) : null) };
            case "enum":
                return Ui.Choice((d.Choices ?? []).Select(c => (c, Loc.T("clients.optionChoice." + c))), value is OptionValue.Choice choice ? choice.Value : "default",
                    v => set(d.Key, new OptionValue.Choice(v)), 176, label);
            default:
                return null;
        }
    }
}

/// <summary>A box for a whole number that keeps what is typed (also what is not a number yet, which counts as unset).</summary>
internal sealed partial class IntOptionBox : View
{
    private string _text = "";

    public long? Value { get; set; }

    public string? Name { get; set; }

    public Action<long?>? Changed { get; set; }

    protected override Node Render()
    {
        // A value that is not what the text says comes from outside (discarded, saved elsewhere).
        if ((ClientExtras.ParseIntOption(_text) is > 0 and { } typed ? typed : null) != Value) _text = Value?.ToString(CultureInfo.InvariantCulture) ?? "";
        return Ui.TextBox(_text, text =>
        {
            _text = text;
            Changed?.Invoke(ClientExtras.ParseIntOption(text));
        }, 176, Name, Loc.T("clients.options.unset"), mono: true);
    }
}

/// <summary>
/// The protocol of each model a client lists (web <c>ClientProtocolsGroup</c>): "automatic" — its native protocol when the client speaks it, else the client's
/// default, translated by the gateway — or the user's choice (<c>extras.protocolOverrides</c>). Shown for clients that can use more than one protocol
/// (<c>ClientInfoDto.Protocols</c>, which drives <c>ClientProtocols.For</c> on the server).
/// </summary>
public static class ClientProtocolsGroup
{
    /// <summary>The group for <paramref name="models"/>; <paramref name="supported"/> lists the client's protocols, its default first.</summary>
    public static Node Create(IReadOnlyList<ProtocolModel> models, IReadOnlyList<string> supported, IReadOnlyDictionary<string, string> values, Action<Dictionary<string, string>> changed, bool enabled)
    {
        var current = values;
        void Set(string model, string value)
        {
            var next = ClientExtras.SetOverride(current, model, value);
            current = next;
            changed(next);
        }
        return new SettingsGroup
        {
            Title = Loc.T("clients.protocols.title"),
            Footer = Loc.T(enabled ? "clients.protocols.footerEnabled" : "clients.protocols.footer"),
            Rows =
            [
                .. models.Select(m =>
                {
                    var (auto, translated) = ClientExtras.AutoProtocol(m, supported);
                    var native = m.Native.Where(supported.Contains).ToList();
                    return new SettingsRow
                    {
                        Key = m.Id, Label = m.Name,
                        Detail = native.Count > 0 ? Loc.T("clients.protocols.native", ("protocols", string.Join(" · ", native.Select(ProviderProtocols.Name)))) : Loc.T("clients.protocols.noNative"),
                        Trailing =
                        [
                            Ui.Choice(
                                [
                                    (ClientExtras.AutoValue, Loc.T(translated ? "clients.protocols.autoTranslated" : "clients.protocols.auto", ("protocol", ProviderProtocols.Name(auto)))),
                                    .. supported.Select(p => (p, ProviderProtocols.Name(p))),
                                ],
                                values.TryGetValue(m.Id, out var v) && supported.Contains(v) ? v : ClientExtras.AutoValue, value => Set(m.Id, value), 240, m.Name),
                        ],
                    };
                }),
            ],
        };
    }
}
