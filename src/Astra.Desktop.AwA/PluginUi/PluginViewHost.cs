using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using AwAUI.Platform;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// One plugin view (design/plugin-v2 03): its <see cref="ViewSession"/>, the rendered tree, and the effects and questions it raises. Every change of
/// the session draws the tree again; nodes are keyed (their key, else position and type), so controls keep their own state across patches. Give it a
/// <c>Key</c> per target: a session belongs to the target it was opened with.
/// </summary>
public sealed partial class PluginViewHost : View
{
    private readonly Dictionary<string, string> _seen = [];
    private readonly List<(Chord Chord, JsonObject Node)> _shortcuts = [];
    private UiRender? _render;
    private string _width = "regular";
    private string? _failure;
    private bool _opened;
    private bool _dark;
    private string? _inspect;

    /// <summary>The plugin's view and its parameters.</summary>
    public ViewTarget Target { get; set; } = null!;

    /// <summary>Where it is shown: page, slot, tray, sheet.</summary>
    public string Surface { get; set; } = "page";

    /// <summary>A sheet / dialog view called ctx.close(result).</summary>
    public Action<JsonNode?>? Closed { get; set; }

    /// <summary>A tree shown with no session (the component gallery): drawn by the same code as a plugin's view.</summary>
    public JsonObject? Tree { get; set; }

    /// <summary>With <see cref="Tree"/>: the width class, instead of the measured one.</summary>
    public string? FixedWidth { get; set; }

    /// <summary>With <see cref="Tree"/>: whether it is drawn on the dark palette (null = the app's).</summary>
    public bool? DarkPreview { get; set; }

    /// <summary>With <see cref="Tree"/>: told the actions its controls fire.</summary>
    public Action<string, JsonNode?>? Sent { get; set; }

    internal ViewSession Session { get; private set; } = null!;

    internal PluginV2Api? Api { get; private set; }

    /// <summary>Counts the redraws: components of the tree take it as an input, so they draw again with it.</summary>
    internal int Version { get; private set; }

    internal string WidthClass => FixedWidth ?? _width;

    internal bool Dark => DarkPreview ?? _dark;

    internal static string Locale => Loc.Language.StartsWith("zh", StringComparison.Ordinal) ? "zh" : "en";

    /// <summary>Named inputs the last form check refused, until they are edited.</summary>
    internal HashSet<string> Refused { get; } = [];

    /// <inheritdoc />
    protected override void Attached()
    {
        Api = PluginShell.Api;
        _dark = ArcThemeManager.Peek().Appearance == ArcAppearance.Dark;
        ArcThemeManager.Changed += OnTheme;
        Loc.LanguageChanged += OnLanguage;
        OnDetach(() =>
        {
            ArcThemeManager.Changed -= OnTheme;
            Loc.LanguageChanged -= OnLanguage;
        });
        if (Api is not { } api) return;
        var session = Session = new ViewSession(api.Client, Target, ClientJson, UiThread.Post);
        _render = new UiRender(this);
        session.TreeChanged += _ => Redraw();
        session.StateChanged += Redraw;
        session.DataChanged += _ => Redraw();
        session.Effect += OnEffect;
        session.Ask += (id, effect) => _ = AskAsync(id, effect);
        session.Failed += why =>
        {
            _failure = why;
            Refresh();
        };
        session.Sent += (action, args) => Sent?.Invoke(action, args);
        OnDetach(() => _ = session.DisposeAsync().AsTask());
        // Opened once the width is known, so the plugin's first render is for the right width class.
        Root?.RequestAfterLayout(Open);
    }

    private void Open()
    {
        if (_opened || !IsMounted) return;
        _opened = true;
        if (Tree is { } tree) Session.ShowStatic(tree);
        else _ = Session.OpenAsync();
    }

    private void OnTheme(ArcThemeState state) => UiThread.Post(() =>
    {
        var dark = state.Appearance == ArcAppearance.Dark;
        if (dark == _dark) return;
        _dark = dark;
        Session?.ClientChanged();
        Redraw();
    });

    private void OnLanguage()
    {
        Session?.ClientChanged();
        Redraw();
    }

    private JsonObject ClientJson() => new()
    {
        ["shell"] = "desktop",
        ["ui"] = PluginUiProtocol.UiVersion,
        ["components"] = new JsonArray([.. UiRender.Components.Select(c => (JsonNode?)JsonValue.Create(c))]),
        ["locale"] = Locale,
        ["theme"] = Dark ? "dark" : "light",
        ["width"] = WidthClass,
        ["surface"] = Surface,
        ["platform"] = OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : "linux",
        ["timeZone"] = TimeZoneInfo.Local.Id,
        ["utcOffset"] = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes,
        ["weekStart"] = Locale == "zh" ? 1 : 0,
    };

    private void Measured(double px)
    {
        var width = PluginUiProtocol.WidthClass(px);
        if (px <= 0 || width == _width) return;
        _width = width;
        if (FixedWidth is not null || Session is null) return;
        if (_opened) Session.ClientChanged();
        Redraw();
    }

    /// <summary>Draws the tree again: the session, a data channel or a local value changed.</summary>
    internal void Redraw()
    {
        if (Session?.Tree is { } tree)
        {
            _shortcuts.Clear();
            Reconcile(tree);
        }
        if (Session?.Id is { } id && Tree is null) OfferInspector(id);
        Version++;
        Refresh();
    }

    /// <summary>
    /// Brings the local bag in line with what the host says the named inputs hold (03 §6.1), before anything is drawn (conditions read the bag). A new
    /// value from the host wins unless the user edited after what it has acknowledged; text stays as typed while the host repeats itself; a control
    /// with its own action goes back to the host's value once that action was answered without changing it (the plugin refused).
    /// </summary>
    private void Reconcile(JsonObject node)
    {
        var p = UiJson.Props(node);
        if (p.S("shortcut") is { } keys && CommandPalette.Parse(keys) is { } chord) _shortcuts.Add((chord, node));
        if (p.S("name") is { } name && UiRender.Inputs.Contains(node.S("type") ?? ""))
        {
            var server = p["value"] ?? p["checked"];
            var json = server?.ToJsonString() ?? "null";
            var local = Session.Local;
            if (!_seen.TryGetValue(name, out var before))
            {
                if (!local.ContainsKey(name)) local[name] = server?.DeepClone();
            }
            else if (Session.ServerWins(name)
                && (before != json || (server is not null && p.Has("onChange") && server.GetValueKind() != JsonValueKind.String && !JsonNode.DeepEquals(local.GetValueOrDefault(name), server))))
            {
                local[name] = server?.DeepClone();
            }
            _seen[name] = json;
        }
        foreach (var child in node["children"] as JsonArray ?? [])
            if (child is JsonObject o) Reconcile(o);
        foreach (var (_, value) in p)
        {
            if (value is JsonObject o && o["type"] is JsonValue && o.ContainsKey("props")) Reconcile(o);
            else if (value is JsonArray list)
                foreach (var item in list)
                    if (item is JsonObject n && n["type"] is JsonValue && n.ContainsKey("props")) Reconcile(n);
        }
    }

    /// <summary>The user changed the named input.</summary>
    internal void SetLocal(string name, JsonNode? value)
    {
        Session.SetLocal(name, value);
        Refused.Remove(name);
        Version++;
        Refresh();
    }

    /// <summary>Drawn again without a change of the session (a form check).</summary>
    internal void Touch()
    {
        Version++;
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        Node content = _failure is { } why ? Ui.Alert(AlertTone.Danger, Loc.T("pluginUi.failed"), why)
            : _render is { } render && Session.Tree is { } tree ? render.Build(tree, "root")
            : Ui.Spinner();
        return new Div
        {
            Class = "relative min-w-0 w-full text-[13px] text-foreground",
            OnKeyDown = OnShortcut,
            Children =
            [
                new DrawingSurface { Key = "width", Class = "h-0 w-full", OnContentBoxChanged = (box, _) => UiThread.Post(() => Measured(box.Width)) },
                new Div { Key = "body", Class = "min-w-0", Children = [content] },
                _inspect is { } id && Api is { } api
                    ? new Div { Key = "inspect", Class = "absolute right-0 top-0 z-10", Children = [Ui.Button(Loc.T("pluginUi.inspector.title"), () => _ = Overlays.ShowAsync(() => new PluginInspectorSheet { Api = api.Client, SessionId = id }), ButtonVariant.Ghost, LucideIconKind.Bug)] }
                    : null,
            ],
        };
    }

    // A node's shortcut presses it while the view has the focus; the app's own chords win (05 §8).
    private void OnShortcut(KeyEvent e)
    {
        if (e.DefaultPrevented || _shortcuts.Count == 0 || CommandPaletteView.ChordOf(e) is not { } key || key.IsAppShortcut) return;
        foreach (var (chord, node) in _shortcuts)
        {
            if (!key.Matches(chord) || PluginUiProtocol.Flag(UiJson.Props(node)["disabled"], Session.Local, false)) continue;
            e.PreventDefault();
            _render?.Fire(node, "onPress");
            return;
        }
    }

    // A dev plugin's view gets the inspector button once its session is open (06 §2).
    private async void OfferInspector(string id)
    {
        if (_inspectAsked || Api is not { } api) return;
        _inspectAsked = true;
        if (!await PluginInspectorSheet.AvailableAsync(api.Client, id) || !IsMounted) return;
        _inspect = id;
        Refresh();
    }

    private bool _inspectAsked;

    // ---- effects (03 §3.4)

    /// <summary>Follows an address of the tree: https after asking, a console path or a plugin page in the app; anything else is ignored.</summary>
    internal void Link(string href)
    {
        if (href.StartsWith("https://", StringComparison.Ordinal)) _ = OpenExternalAsync(href);
        else if (href.StartsWith('/')) PluginShell.Navigate(href);
        else if (href.StartsWith("astra://plugin/", StringComparison.Ordinal)) PluginShell.Navigate("/plugins/v2/" + href["astra://plugin/".Length..]);
    }

    private async Task OpenExternalAsync(string url)
    {
        if (await Overlays.ConfirmAsync(Loc.T("pluginUi.openExternal"), url, Loc.T("pluginUi.open"))) OpenUrl(url);
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard.</summary>
    internal void Copy(string text) => _ = Platform.Clipboard.SetTextAsync(text);

    private void OnEffect(JsonObject e)
    {
        if (!IsMounted) return;
        switch (e.S("type"))
        {
            case "toast":
                var message = e["message"]?.ToString() ?? "";
                var tone = e.S("tone");
                if (tone == "danger" || e["error"] is not null) Overlays.Error(message);
                else Overlays.Toast(tone == "success" ? ToastTone.Success : ToastTone.Info, message);
                break;
            case "navigate":
                if (e["to"] is JsonObject to)
                {
                    var query = to["query"] is JsonObject q ? "?" + string.Join("&", q.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value?.ToString() ?? ""))) : "";
                    if (to.S("host") is { } host) PluginShell.Navigate("/" + host + query);
                    else if (to.S("page") is { } page) PluginShell.Navigate($"/plugins/v2/{Target.Plugin}/{page}{(to.S("path") is { } rest ? "/" + rest : "")}{query}");
                }
                else if (e.S("to") is { } path) PluginShell.Navigate(path.StartsWith('/') ? path : $"/plugins/v2/{Target.Plugin}/{path}");
                break;
            case "openExternal":
                Link(e.S("url") ?? "");
                break;
            case "copy":
                Copy(e["text"]?.ToString() ?? "");
                Overlays.Toast(ToastTone.Success, Loc.T("pluginUi.copied"));
                break;
            case "download":
                _ = SaveAsync(e);
                break;
            case "focus":
                if (Find(e["key"]?.ToString()) is { } focus) UiRender.FocusFirst(focus);
                break;
            case "scrollTo":
                if (Find(e["key"]?.ToString()) is { } target) target.GetScrollContainer()?.ScrollIntoView(target);
                break;
            case "close":
                Closed?.Invoke(e["result"]?.DeepClone());
                break;
        }
    }

    private Element? Find(string? key) => key is null ? null : Find("data-plugin-key", key);

    private Element? Find(string attribute, string value)
    {
        var stack = new Stack<Element>(GetRootElements());
        while (stack.TryPop(out var element))
        {
            if (element.GetAttribute(attribute) == value) return element;
            for (var i = element.ChildCount - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
        return null;
    }

    /// <summary>The wrapper of the named input.</summary>
    internal Element? FindInput(string name) => Find("data-plugin-input", name);

    private async Task SaveAsync(JsonObject e)
    {
        byte[] bytes;
        try
        {
            bytes = e.S("base64") is { } b ? Convert.FromBase64String(b) : Encoding.UTF8.GetBytes(e["text"]?.ToString() ?? "");
        }
        catch (FormatException)
        {
            return;
        }
        if (Platform.Files is not { } files) return;
        try
        {
            var picked = await files.PickSaveFileAsync(new FilePickerOptions { SuggestedFileName = e["name"]?.ToString() ?? "download" });
            if (picked.Value is not { } file) return;
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (IsMounted) Overlays.Error(Loc.T("common.error"), ex.Message);
        }
    }

    // ---- questions: answered with the shell's own dialogs

    private async Task AskAsync(string id, JsonObject e)
    {
        if (!IsMounted) return;
        switch (e.S("type"))
        {
            case "confirm":
                Session.Answer(id, JsonValue.Create(await Overlays.ConfirmAsync(e["title"]?.ToString() ?? "", e["message"]?.ToString(), e["confirmLabel"]?.ToString(), destructive: e.S("tone") == "danger")));
                break;
            case "prompt":
                var answer = await Overlays.ShowAsync<string>(() => new PluginPromptSheet
                {
                    Title = e["title"]?.ToString() ?? "", Label = e["label"]?.ToString(), Value = e["value"]?.ToString() ?? "", Secret = e["secret"] is not null,
                });
                Session.Answer(id, answer is null ? null : JsonValue.Create(answer));
                break;
            case "pickFile":
                var multiple = e.B("multiple");
                var refs = new JsonArray();
                foreach (var file in await PickAsync(multiple))
                    if (await UploadAsync(file) is { } r) refs.Add(r);
                Session.Answer(id, multiple ? refs : refs.Count > 0 ? refs[0]!.DeepClone() : null);
                break;
            case "openSheet" or "openDialog":
                var result = await Overlays.ShowAsync(() => new PluginViewSheet
                {
                    Title = e["title"]?.ToString() ?? "",
                    Width = e.S("size") switch { "lg" => 720, "sm" => 380, _ => 520 },
                    Surface = e.S("type") == "openDialog" ? "dialog" : "sheet",
                    Target = new ViewTarget(Target.Plugin, e["view"]?.ToString() ?? "", e["params"] as JsonObject, null, null, Session.Id),
                });
                Session.Answer(id, result as JsonNode);
                break;
        }
    }

    /// <summary>Asks for files; none when the user cancelled or there is no file dialog.</summary>
    internal async Task<IReadOnlyList<StorageFile>> PickAsync(bool multiple, string? accept = null)
    {
        if (Platform.Files is not { } files) return [];
        try
        {
            var options = new FilePickerOptions { AllowMultiple = multiple };
            var type = new FilePickerFileType(accept ?? "");
            foreach (var part in (accept ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.StartsWith('.')) type.Patterns.Add("*" + part);
                else type.MimeTypes.Add(part);
            }
            if (type.Patterns.Count + type.MimeTypes.Count > 0) options.FileTypes.Add(type);
            var picked = await files.PickFilesAsync(options);
            return picked is { IsOk: true, Value: { } chosen } ? [.. chosen] : [];
        }
        catch (Exception e) when (e is IOException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Hands a file to the plugin; the ref object it reads it by.</summary>
    internal async Task<JsonNode?> UploadAsync(StorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return await Session.UploadAsync(file.Name, "application/octet-stream", memory.ToArray());
    }
}

/// <summary>ctx.prompt: a line of text (or a secret), null when cancelled.</summary>
internal sealed partial class PluginPromptSheet : View
{
    private string? _text;

    public string Title { get; set; } = "";

    public string? Label { get; set; }

    public string Value { get; set; } = "";

    public bool Secret { get; set; }

    protected override Node Render()
    {
        void Done() => CloseSheet(_text ?? Value);
        return new Sheet
        {
            Title = Title,
            Body = Secret
                ? Ui.Secret(Value, t => _text = t, name: Label ?? Title, placeholder: Label, submit: Done)
                : Ui.TextBox(Value, t => _text = t, name: Label ?? Title, placeholder: Label, submit: Done, autoFocus: true),
            Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.confirm"), Done, ButtonVariant.Primary, size: ControlSize.Medium)],
        };
    }
}

/// <summary>ctx.openSheet / ctx.openDialog: another view of the plugin over this one; its close(result) answers the question.</summary>
internal sealed partial class PluginViewSheet : View
{
    public string Title { get; set; } = "";

    public double Width { get; set; } = 520;

    public string Surface { get; set; } = "sheet";

    public ViewTarget Target { get; set; } = null!;

    protected override Node Render() => new Sheet
    {
        Title = Title,
        Width = Width,
        Body = new Div { Class = "max-h-[640px] min-w-0 overflow-y-auto", Children = [new PluginViewHost { Target = Target, Surface = Surface, Closed = result => CloseSheet(result) }] },
    };
}
