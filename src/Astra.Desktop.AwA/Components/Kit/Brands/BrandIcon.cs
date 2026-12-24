using System.Text.RegularExpressions;

namespace Astra.Desktop.Components.Kit;

/// <summary>What a <see cref="BrandIcon"/> stands for.</summary>
public enum BrandKind
{
    /// <summary>A provider: <c>Id</c> is the template's <c>icon</c> (or a plugin's own picture), <c>Label</c> the provider name (initials, region badge).</summary>
    Provider,

    /// <summary>A client: <c>Id</c> is the client kind (<c>claude-code</c>, <c>plugin-foo</c>, ...), <c>Label</c> an optional label for unknown kinds.</summary>
    Client,

    /// <summary>A model family: <c>Id</c> is the model id; the brand is guessed from its name.</summary>
    Model,

    /// <summary>A wire protocol: <c>Id</c> is <c>openai-chat</c> / <c>openai-responses</c> / <c>anthropic</c> / <c>gemini</c>.</summary>
    Protocol,
}

/// <summary>
/// The web's provider / client / model / protocol icons (web/src/components/icons.tsx). The marks are the same path data @lobehub/icons ships, generated
/// into <c>BrandMarkData.g.cs</c> by <c>scripts/gen-desktop-brand-icons.mjs</c>; vendors without a lobehub mark use the logo PNGs the web bundles. Not
/// supported: a plugin provider's <c>https:</c> icon (it needs a download; shows initials) — data URLs of raster images are.
/// <code>
/// BrandIcon.Provider("Anthropic", "anthropic", 28)   BrandIcon.Client("claude-code", 28)   BrandIcon.Model("gpt-5")   BrandIcon.Protocol("anthropic")
/// </code>
/// </summary>
public sealed partial class BrandIcon : Component
{
    private static readonly Dictionary<string, BrandMark?> Marks = [];
    private static readonly Dictionary<string, ImageSource?> Logos = [];
    private static readonly string[] PaletteColors = ["#0a84ff", "#30b0c7", "#5e5ce6", "#ff9f0a", "#34c759", "#ff375f", "#af52de", "#8e8e93"];

    /// <summary>What the icon stands for.</summary>
    public BrandKind Kind { get; set; }

    /// <summary>Template icon id, client kind, model id or protocol (see <see cref="BrandKind"/>).</summary>
    public string? Id { get; set; }

    /// <summary>Provider name (for initials and the CN / international badge) or a client's display name.</summary>
    public string? Label { get; set; }

    /// <summary>Edge length in px.</summary>
    public double Size { get; set; } = 28;

    /// <summary>On its tile (web <c>ProviderIcon</c> / <c>ClientIcon</c>) rather than as the bare mark (<c>ClientGlyph</c>).</summary>
    public bool Tile { get; set; }

    /// <summary>CSS color of mono marks; null uses the foreground (secondary for protocols).</summary>
    public string? Color { get; set; }

    /// <summary>A provider tile (web <c>ProviderIcon</c>).</summary>
    public static BrandIcon Provider(string name, string? icon, double size = 28) => new() { Kind = BrandKind.Provider, Label = name, Id = icon, Size = size, Tile = true };

    /// <summary>A client tile (web <c>ClientIcon</c>) or, with <paramref name="glyph"/>, its bare mark (<c>ClientGlyph</c>). Size 0 = 28 tile, 18 glyph.</summary>
    public static BrandIcon Client(string kind, double size = 0, bool glyph = false, string? fallbackName = null)
        => new() { Kind = BrandKind.Client, Id = kind, Label = fallbackName, Size = size > 0 ? size : glyph ? 18 : 28, Tile = !glyph };

    /// <summary>A model family's mark (web <c>ModelGlyph</c>).</summary>
    public static BrandIcon Model(string? model, double size = 16, string? color = null) => new() { Kind = BrandKind.Model, Id = model, Size = size, Color = color };

    /// <summary>A wire protocol's vendor mark (web <c>ProtocolGlyph</c>).</summary>
    public static BrandIcon Protocol(string protocol, double size = 11, string? color = null) => new() { Kind = BrandKind.Protocol, Id = protocol, Size = size, Color = color };

    /// <inheritdoc />
    protected override Node Build() => Kind switch
    {
        BrandKind.Provider => BuildProvider(),
        BrandKind.Client => BuildClient(),
        BrandKind.Model => BrandCatalog.ModelMark(Id) is { } key && Mark(key, "text-foreground") is { } mark
            ? Box(Size, mark)
            : Box(Size, new Div { Class = "opacity-60", Children = [Ui.Icon(LucideIconKind.Box, Size * 0.85, Ink.Secondary)] }),
        _ => Box(Size, BrandCatalog.ProtocolMark(Id) is { } key ? Mark(key, "text-secondary") : null),
    };

    // ---- providers and clients

    private Node BuildProvider()
    {
        var name = Label ?? "";
        var key = string.IsNullOrEmpty(Id) ? null : BrandCatalog.ProviderAlias(Id);
        Node? tile = null;
        if (Id is not null && Id.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && DataUrlPicture(Id) is { } picture) tile = PictureTile(picture, Size);
        else if (key is not null && BrandCatalog.ProviderAvatar(key) is { } avatar) tile = Avatar(avatar);
        else if (key is not null && BrandCatalog.ProviderLogo(key) is { } logo && Logo(logo) is { } bitmap) tile = PictureTile(bitmap, Size);
        return Box(Size, tile ?? InitialsTile(name, Size), ProviderRegion(name, key) switch
        {
            null => null,
            "cn" => Badge(Math.Max(9, Math.Round(Size * 0.45)), box => new Span { Class = "font-semibold leading-none text-foreground", Style = $"font-size:{KitStyle.Px(Math.Max(6, Math.Round(box * 0.6)))}", Children = ["CN"] }),
            _ => Badge(Math.Max(9, Math.Round(Size * 0.45)), box => Ui.Icon(LucideIconKind.Globe, box * 0.78)),
        });
    }

    private Node BuildClient()
    {
        var kind = Id ?? "";
        // An agent plugin's client: a puzzle piece (on a tile colored by its id as an avatar).
        if (BrandCatalog.Client(kind) is not { } brand)
            return Tile
                ? Box(Size, new Div { Class = "flex h-full w-full items-center justify-center text-white", Style = $"border-radius:{Radius(Size)};background:{HashColor(kind)}", Children = [new Icon(Lucide.Document(LucideIconKind.Puzzle)) { Size = KitStyle.Px(Size * 0.55) }] })
                : Box(Size, new Div { Class = "text-foreground", Style = Color is null ? null : "color:" + Color, Children = [new Icon(Lucide.Document(LucideIconKind.Puzzle)) { Size = KitStyle.Px(Size) }] });
        Node? body = null;
        if (brand.Logo is { } logo && Logo(logo) is { } bitmap)
            body = Tile ? PictureTile(bitmap, Size) : new Image { Source = bitmap, Class = "h-full w-full object-contain", Style = $"border-radius:{KitStyle.Px(Math.Round(Size * 0.22))}" };
        else if (Tile && brand.Avatar is { } avatar) body = Avatar(avatar);
        else if (!Tile && brand.Mark is { } mark) body = Mark(mark, "text-foreground");
        return Box(Size, body ?? InitialsTile(Label ?? kind, Size),
            brand.Badge is { } badge ? Badge(Math.Max(9, Math.Round((Tile ? Math.Round(Size * 0.8) : Size) * 0.5)), box => Ui.Icon(badge, box * 0.78)) : null);
    }

    // ---- shared pieces

    private static Node Box(double size, Node? body, Node? badge = null) => new Div
    {
        Class = "pointer-events-none relative flex shrink-0 items-center justify-center",
        Style = $"width:{KitStyle.Px(size)};height:{KitStyle.Px(size)}",
        Children = [body, badge],
    };

    private static string Radius(double size) => KitStyle.Px(Math.Round(size * 0.28));

    private static Node Badge(double box, Func<double, Node> content) => new Div
    {
        Class = "absolute -right-0.5 -bottom-0.5 flex items-center justify-center rounded-[3px] border border-border bg-surface-raised px-px",
        Style = $"min-width:{KitStyle.Px(box)};height:{KitStyle.Px(box)}",
        Children = [content(box)],
    };

    private static Node InitialsTile(string name, double size) => new Div
    {
        Class = "flex h-full w-full items-center justify-center border border-border bg-surface-muted font-medium leading-none text-secondary",
        Style = $"border-radius:{Radius(size)};font-size:{KitStyle.Px(Math.Round(size * 0.38))}",
        Children = [Initials(name)],
    };

    private static Node PictureTile(ImageSource picture, double size) => new Div
    {
        Class = "hairline flex h-full w-full items-center justify-center overflow-hidden border-[0.5px] border-black/[0.08] bg-white",
        Style = $"border-radius:{Radius(size)}",
        Children = [new Image { Source = picture, Class = "h-full w-full object-contain" }],
    };

    /// <summary>A brand's avatar tile: its background (color or gradient), radius 0.28 and the mark at lobehub's scale.</summary>
    private Node? Avatar(string brand)
    {
        if (BrandMarkData.Avatar(brand) is not { } spec || Find($"{brand}.{spec.Variant}") is not { } mark) return null;
        return new Div
        {
            Class = "hairline flex h-full w-full items-center justify-center border-[0.5px] border-black/[0.08]",
            Style = $"border-radius:{Radius(Size)};background:{(spec.BackgroundGradient is { } g ? BrandMark.CssGradient(g) : BrandMark.Css(spec.Background))};color:{BrandMark.Css(spec.Foreground)}",
            Children = [new Icon(mark.Document) { Size = KitStyle.Px(Size * spec.Multiple) }],
        };
    }

    private Node? Mark(string key, string ink) => Find(key) is { } mark
        ? new Div { Class = Ui.Join("flex", Color is null ? ink : null), Style = Color is null ? null : "color:" + Color, Children = [new Icon(mark.Document) { Size = KitStyle.Px(Size) }] }
        : null;

    private static BrandMark? Find(string key)
    {
        if (Marks.TryGetValue(key, out var cached)) return cached;
        return Marks[key] = BrandMarkData.Create(key);
    }

    private static ImageSource? Logo(string key)
    {
        if (Logos.TryGetValue(key, out var cached)) return cached;
        return Logos[key] = BrandLogoData.Png(key) is { } bytes ? ImageSource.FromBytes(bytes, "logo:" + key) : null;
    }

    // data:image/png;base64,... (an SVG is not decoded, like in the previous client)
    private static ImageSource? DataUrlPicture(string url)
    {
        if (Logos.TryGetValue(url, out var cached)) return cached;
        var comma = url.IndexOf(',', StringComparison.Ordinal);
        ImageSource? picture = null;
        if (comma > 0 && url.AsSpan(0, comma).Contains(";base64", StringComparison.OrdinalIgnoreCase) && !url.AsSpan(0, comma).Contains("svg", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                picture = ImageSource.FromBytes(Convert.FromBase64String(url[(comma + 1)..]));
            }
            catch (FormatException)
            {
                // Not a picture: the initials stand in.
            }
        }
        return Logos[url] = picture;
    }

    // ---- ported helpers (icons.tsx)

    /// <summary>Deterministic color from a key (web <c>hashColor</c>).</summary>
    public static string HashColor(string key)
    {
        uint h = 0;
        Span<char> units = stackalloc char[2];
        foreach (var rune in key.EnumerateRunes())
        {
            rune.EncodeToUtf16(units);
            h = unchecked(h * 31 + units[0]);
        }
        return PaletteColors[(int)(h % (uint)PaletteColors.Length)];
    }

    /// <summary>One or two letters standing for a name (web <c>initials</c>): the first Han character, else the first letters of two words.</summary>
    public static string Initials(string name)
    {
        var cleaned = new string(name.Select(c => char.IsLetterOrDigit(c) || c == ' ' ? c : ' ').ToArray());
        var words = cleaned.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "?";
        var first = words[0];
        if (first[0] is >= '一' and <= '鿿' or >= '㐀' and <= '䶿') return first[..1];
        return (words.Length > 1 ? $"{words[0][0]}{words[1][0]}" : first[..Math.Min(2, first.Length)]).ToUpperInvariant();
    }

    private static readonly Regex CnVariant = new(@"(?:[\s-]|^)(?:cn|china)$|(?:国内|中国)版?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex IntlVariant = new(@"(?:[\s-]|^)(?:intl|international|global)$|国际版?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex WorkBuddyAi = new(@"workbuddy[\s-]?ai$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"cn" / "intl" when the provider is a regional build of a vendor (web <c>providerRegion</c>), else null.</summary>
    public static string? ProviderRegion(string name, string? key)
    {
        var n = name.Trim();
        if (CnVariant.IsMatch(n)) return "cn";
        if (IntlVariant.IsMatch(n) || (key == "workbuddy" && WorkBuddyAi.IsMatch(n))) return "intl";
        return null;
    }
}
