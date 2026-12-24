using Astra.Desktop.Core.I18n;
using UiRole = AwAUI.UI.Role;

namespace Astra.Desktop.UiTests;

/// <summary>The provider card's name row stays inside the card (it clips), and the tooltips over it have a bubble.</summary>
public class ProviderCardLayoutTests
{
    [Theory]
    [InlineData(1440)]
    [InlineData(1100)] // cards near their 300 px minimum
    public void Actions_stay_inside_the_card_and_the_name_keeps_some_room(int width)
    {
        var scene = Scenes.All["providers__states"](); // long names, a template-update badge, every health state
        using var host = new TestHost(width);
        host.Mount(scene.View);
        host.Await(scene.Settled!());
        host.Advance(600);
        try
        {
            var cards = host.All(e => e.Role == UiRole.Button && e.Tag == "div" && e.All(c => c.AriaLabel == Loc.T("providers.test")).Count == 1);
            Assert.Equal(6, cards.Count);
            foreach (var card in cards)
            {
                var box = card.GetBoundingClientRect();
                foreach (var button in card.All(e => e.IsFocusable && !ReferenceEquals(e, card)))
                    Assert.True(button.GetBoundingClientRect().Right <= box.Right, $"{card.AriaLabel}: {button.AriaLabel} ends at {button.GetBoundingClientRect().Right} of {box.Right}");
                // A short name may be narrower than the room it was given; only a trimmed one has to have kept enough to read.
                var name = card.All(e => TestHost.TextOf(e) == card.AriaLabel)[^1];
                var shown = name.GetBoundingClientRect().Width;
                Assert.True(shown >= Math.Min(7 * card.AriaLabel!.Length, 60), $"{card.AriaLabel}: the name has only {shown} px");
            }
        }
        finally
        {
            scene.TearDown?.Invoke();
        }
    }

    [Fact]
    public void A_tooltip_draws_a_bubble()
    {
        using var s = ProviderStage.OpenList();
        s.Host.Hover(s.Host.Control(Loc.T("providers.test")));
        s.Host.Advance(1500);
        var bubble = s.Host.All(e => e.Role == UiRole.Tooltip);
        Assert.NotEmpty(bubble);
        Assert.Contains(Loc.T("providers.test"), TestHost.TextOf(bubble[0]));
        Assert.True(bubble[0].GetBoundingClientRect().Width > 20);
    }
}

internal static class ElementSearch
{
    /// <summary>Every element under <paramref name="root"/> (itself included) that satisfies <paramref name="match"/>, in tree order.</summary>
    public static List<AwAUI.UI.Element> All(this AwAUI.UI.Element root, Func<AwAUI.UI.Element, bool> match)
        => [.. (match(root) ? [root] : Array.Empty<AwAUI.UI.Element>()), .. root.Children.SelectMany(c => c.All(match))];
}
