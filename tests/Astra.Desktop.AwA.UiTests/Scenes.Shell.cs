using System.Text.Json.Nodes;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.UiTests;

/// <summary>The shell's own states: the clients-outdated and server-down banners and the sidebar's remote-access line (card and rail).</summary>
public static partial class Scenes
{
    static partial void AddShell(Dictionary<string, Func<Scene>> d)
    {
        d["shell__clients-outdated"] = () => Page(AppRoute.Tokens, Fixtures().Override("/api/clients", ShellOutdatedClients()));
        d["shell__remote-on"] = () => Page(AppRoute.Tokens, Fixtures().Override("/api/tunnel", ShellTunnelOn()));
        d["shell__remote-on-rail"] = () => Page(AppRoute.Tokens, Fixtures().Override("/api/tunnel", ShellTunnelOn()), collapsed: true);
        d["shell__down"] = () => ShellDownScene(collapsed: false);
        d["shell__down-rail"] = () => ShellDownScene(collapsed: true);
    }

    /// <summary>Two enabled clients whose configs still point at an old address.</summary>
    private static string ShellOutdatedClients()
    {
        var list = JsonNode.Parse(File.ReadAllText(ShellFixture("clients.json")))!.AsArray();
        foreach (var c in list.Take(2)) c!["configOutdated"] = true;
        return list.ToJsonString();
    }

    private static string ShellTunnelOn()
    {
        var tunnel = JsonNode.Parse(File.ReadAllText(ShellFixture("tunnel.json")))!.AsObject();
        tunnel["enabled"] = true;
        tunnel["state"] = "running";
        tunnel["publicUrl"] = "https://quiet-river.trycloudflare.com";
        return tunnel.ToJsonString();
    }

    private static string ShellFixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", name);

    private static Scene ShellDownScene(bool collapsed)
    {
        var shell = BuildShell(Fixtures(), collapsed);
        shell.Connection.AssumeDown("无法连接到 127.0.0.1:17321（连接被拒绝）");
        shell.Navigator.Navigate(AppRoute.Tokens);
        return new Scene(new ShellView { Shell = shell }, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
        }, TearDown: () =>
        {
            shell.Navigator.Current.Deactivate();
            shell.Context.Queries.Dispose();
        });
    }
}
