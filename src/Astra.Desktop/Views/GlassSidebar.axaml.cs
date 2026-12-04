using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using TKCode.Arc.Icons.Lucide;

namespace Astra.Desktop.Views;

/// <summary>
/// The shell's frameless Calm Flat navigation sidebar (mirrors <c>Sidebar</c> in web/src/components/layout/AppShell.tsx):
/// 224 px when expanded and completely hidden (0 px) when collapsed.
/// </summary>
public partial class GlassSidebar : UserControl
{
    private sealed record Row(NavEntry Entry, Border Item, Border Selection, TextBlock Label);

    private readonly List<Row> _rows = new();
    private readonly List<(TextBlock Title, string TitleKey)> _groupTitles = new();
    private ServiceStatusView? _footer;
    private bool _collapsed;
    private string? _selectedKey;

    public GlassSidebar()
    {
        InitializeComponent();
        var spec = WindowChrome.Spec;
        Width = ChromeSpec.SidebarExpanded;
        Transitions =
        [
            new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) },
        ];
        Logo.Source = ShellView.LoadLogo();
        BuildRows();
        ApplyTrafficLights(spec.NativeTrafficLights);
        ActualThemeVariantChanged += (_, _) => ApplyAppearance();
        ApplyAppearance();
        if (spec.HasAppDragRegion) WindowChrome.AttachDragRegion(HeaderRow);
    }

    private readonly StackPanel _pluginGroup = new();
    private string _pluginStamp = "";

    /// <summary>
    /// The v2 plugins' pages (ui.pages), as a group of their own under the built-in entries (design/plugin-v2 05 §3); replaced
    /// whenever the list changes. Their keys are "plugin:&lt;plugin&gt;/&lt;page&gt;".
    /// </summary>
    public void SetPluginEntries(IReadOnlyList<NavEntry> entries)
    {
        var stamp = string.Join("|", entries.Select(e => e.Key + "=" + e.Label + "=" + e.Icon));
        if (stamp == _pluginStamp) return;
        _pluginStamp = stamp;
        _rows.RemoveAll(r => r.Entry.Route == AppRoute.PluginPage);
        _pluginGroup.Children.Clear();
        if (!Groups.Children.Contains(_pluginGroup)) Groups.Children.Add(_pluginGroup);
        if (entries.Count == 0) return;
        var title = new TextBlock { Text = Loc.T("nav.group.pluginPages"), Margin = new Thickness(10, 12, 0, 4) };
        title.Classes.Add("groupTitle");
        _pluginGroup.Children.Add(title);
        foreach (var entry in entries) _pluginGroup.Children.Add(BuildRow(entry));
        SelectedKey = _selectedKey;
        ApplyAppearance();
    }

    /// <summary>Raised when a row is pressed.</summary>
    public event EventHandler<NavEntry>? ItemInvoked;

    public bool IsCollapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value) return;
            _collapsed = value;
            ApplyCollapsedState(animate: IsLoaded);
        }
    }

    public string? SelectedKey
    {
        get => _selectedKey;
        set
        {
            _selectedKey = value;
            foreach (var row in _rows) row.Item.Classes.Set("selected", row.Entry.Key == value);
        }
    }

    public ServiceStatusView? Footer
    {
        get => _footer;
        set
        {
            _footer = value;
            FooterHost.Content = value;
            ApplyAppearance();
        }
    }

    /// <summary>Re-reads every translated label (nav rows, group titles).</summary>
    public void RefreshTexts()
    {
        foreach (var row in _rows) row.Label.Text = row.Entry.Label ?? Loc.T(row.Entry.LabelKey);
        foreach (var (title, key) in _groupTitles) title.Text = Loc.T(key);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var lights = WindowChrome.Spec.NativeTrafficLights && TopLevel.GetTopLevel(this) is MainWindow;
        ApplyTrafficLights(lights);
        ApplyAppearance();
    }

    private void ApplyTrafficLights(bool lights)
    {
        Brand.IsVisible = !lights;
    }

    private void ApplyCollapsedState(bool animate)
    {
        var width = _collapsed ? 0d : ChromeSpec.SidebarExpanded;
        var opacity = _collapsed ? 0d : 1d;
        IsHitTestVisible = !_collapsed;
        if (animate)
        {
            Width = width;
            Opacity = opacity;
        }
        else
        {
            var transitions = Transitions;
            Transitions = null;
            Width = width;
            Opacity = opacity;
            Transitions = transitions;
        }
        if (_footer is not null) _footer.IsRail = false;
    }

    private void BuildRows()
    {
        var firstGroup = true;
        foreach (var group in NavTable.Groups)
        {
            if (group.TitleKey is { } titleKey)
            {
                var title = new TextBlock
                {
                    Text = Loc.T(titleKey),
                    Margin = new Thickness(10, firstGroup ? 4 : 12, 0, 4),
                };
                title.Classes.Add("groupTitle");
                Groups.Children.Add(title);
                _groupTitles.Add((title, titleKey));
            }
            firstGroup = false;
            foreach (var entry in group.Items) Groups.Children.Add(BuildRow(entry));
        }
    }

    private Border BuildRow(NavEntry entry)
    {
        var label = new TextBlock { Text = entry.Label ?? Loc.T(entry.LabelKey) };
        label.Classes.Add("label");
        var icon = new LucideIcon { Kind = entry.Icon, Size = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var content = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(18, GridUnitType.Pixel), new ColumnDefinition(GridLength.Star)],
            Margin = new Thickness(10, 0, 10, 0),
            Children = { icon },
        };
        label.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(label, 1);
        content.Children.Add(label);

        var selection = new Border { Classes = { "selection" } };
        var item = new Border
        {
            Child = new Grid { Children = { new Border { Classes = { "hover" } }, selection, content } },
        };
        item.Classes.Add("navItem");
        item.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) ItemInvoked?.Invoke(this, entry);
        };
        _rows.Add(new Row(entry, item, selection, label));
        return item;
    }

    /// <summary>Updates the Calm Flat × Pure Slate active row pill and status card surface for light / dark.</summary>
    private void ApplyAppearance()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var activeBg = new SolidColorBrush(Color.FromUInt32(WallpaperPalette.NavActiveFill(dark)));
        var activeBorder = new SolidColorBrush(Color.FromUInt32(WallpaperPalette.NavActiveBorder(dark)));
        var activeShadow = new BoxShadows(new BoxShadow
        {
            OffsetX = 0,
            OffsetY = 1,
            Blur = 3,
            Spread = 0,
            Color = Color.FromUInt32(WallpaperPalette.NavActiveShadow(dark)),
        });
        foreach (var row in _rows)
        {
            row.Selection.Background = activeBg;
            row.Selection.BorderBrush = activeBorder;
            row.Selection.BoxShadow = activeShadow;
        }
        _footer?.SetCardFill(
            new SolidColorBrush(Color.FromUInt32(WallpaperPalette.StatusCardFill(dark))),
            new SolidColorBrush(Color.FromUInt32(WallpaperPalette.CardBorder(dark))),
            new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 1,
                Blur = 4,
                Spread = 0,
                Color = Color.FromUInt32(WallpaperPalette.CardShadow(dark)),
            }));
    }
}
