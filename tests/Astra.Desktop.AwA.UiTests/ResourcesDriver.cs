using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>A page of the resources area in a mounted shell, driven as a user would: presses, typing, and the writes the server receives.</summary>
internal sealed class ResourcesDriver : IDisposable
{
    private readonly ShellViewModel _shell;

    public ResourcesDriver(AppRoute route, Action<WriteServer>? server = null, FixtureSet? fixtures = null)
    {
        Fixtures = fixtures ?? Scenes.Fixtures();
        Host = new TestHost();
        Server = new WriteServer(Fixtures);
        server?.Invoke(Server);
        (_shell, var attach) = Scenes.ResourceShell(route, Server, Fixtures.Now);
        attach(Host);
        Host.Mount(new ShellView { Shell = _shell });
        Host.Await(SettledAsync());
        Host.Advance(300);
    }

    public TestHost Host { get; }

    public WriteServer Server { get; }

    public FixtureSet Fixtures { get; }

    /// <summary>What was asked for and no fixture answers. The shell around the page asks for the v2 plugins' notices, which the fixture set leaves out.</summary>
    public List<string> Unmatched
    {
        get
        {
            lock (Fixtures.Unmatched) return [.. Fixtures.Unmatched.Where(r => !r.StartsWith("GET /api/plugins/v2", StringComparison.Ordinal))];
        }
    }

    /// <summary>The page shown.</summary>
    public PageViewModel Page => _shell.Navigator.Current;

    /// <summary>The writes received so far, without their bodies.</summary>
    public List<string> Writes
    {
        get
        {
            lock (Server.Log) return [.. Server.Log.Select(w => w.Request)];
        }
    }

    private async Task SettledAsync()
    {
        await _shell.Context.Queries.WhenIdleAsync();
        await Page.WhenSettledAsync();
    }

    /// <summary>The <paramref name="index"/>th entry of a fixture list, as the server would answer a write to it; <paramref name="list"/> is the property that holds the list.</summary>
    public static string Item(string path, int index, string? list = null)
    {
        var body = JsonNode.Parse(Scenes.Fixtures().Answer("GET", new Uri("http://fixture" + path))!.Value.Body)!;
        return (list is null ? body : body[list]!)[index]!.ToJsonString();
    }

    /// <summary>Whether an enabled control of this name is on screen.</summary>
    public bool Has(string name) => Find(name).Count > 0;

    private List<Element> Find(string name) => Host.All(e => e.IsFocusable && !e.IsDisabled && (e.GetAttribute("aria-label") == name || e.AriaLabel == name || TestHost.TextOf(e) == name));

    /// <summary>Presses the control named by an i18n key.</summary>
    public void Press(string key, params (string, object?)[] args) => PressNamed(Loc.T(key, args));

    /// <summary>Presses the last enabled control named <paramref name="name"/> (with a sheet open, the sheet's own), or the one at <paramref name="index"/>.</summary>
    public void PressNamed(string name, int? index = null)
    {
        var found = Find(name);
        if (found.Count == 0) throw new InvalidOperationException($"No enabled control \"{name}\". On screen: {Host.Text()}");
        var control = found[index ?? found.Count - 1];
        Scenes.ScrollTo(Host, control);
        Host.Click(control);
        Host.Advance(500);
    }

    /// <summary>Picks an item of the "⋯" menu named <paramref name="row"/>.</summary>
    public void Menu(string row, string key) => Scenes.OpenMenu(Host, row, Loc.T(key));

    /// <summary>Types into the box labelled by an i18n key.</summary>
    public void Type(string key, string text)
    {
        var box = Find(Loc.T(key))[^1];
        Scenes.ScrollTo(Host, box);
        Host.Type(box, text);
        Host.Advance(100);
    }

    /// <summary>Picks the option that starts with <paramref name="option"/> in the select named <paramref name="name"/>.</summary>
    public void Pick(string name, string option)
    {
        PressNamed(name);
        Host.Click(Host.All(e => e.Role == Role.Option && TestHost.TextOf(e).StartsWith(option, StringComparison.Ordinal))[0]);
        Host.Advance(300);
    }

    /// <summary>Waits until <paramref name="text"/> is on screen.</summary>
    public void See(string text) => Host.Until(() => Host.Text().Contains(text, StringComparison.Ordinal), what: text);

    /// <summary>Waits until the text of an i18n key is on screen.</summary>
    public void SeeKey(string key, params (string, object?)[] args) => See(Loc.T(key, args));

    /// <summary>Waits until <paramref name="text"/> is no longer on screen.</summary>
    public void Gone(string text) => Host.Until(() => !Host.Text().Contains(text, StringComparison.Ordinal), what: "gone: " + text);

    /// <summary>Waits for a write and returns the body of the last one like it.</summary>
    public JsonNode? Sent(string request)
    {
        Host.Until(() => Writes.Contains(request), what: $"{request}; so far {string.Join(", ", Writes)}");
        lock (Server.Log) return Server.Log.Last(w => w.Request == request).Body is { Length: > 0 } body ? JsonNode.Parse(body) : null;
    }

    /// <summary>A list of strings in a body.</summary>
    public static List<string> Strings(JsonNode? list) => [.. list!.AsArray().Select(n => n!.GetValue<string>())];

    /// <summary>Ends the test: AwAUI must have had nothing to complain about.</summary>
    public void Dispose()
    {
        var diagnostics = Host.Diagnostics.ToList();
        Page.Deactivate();
        _shell.Context.Queries.Dispose();
        Host.Dispose();
        Assert.Empty(diagnostics);
    }
}
