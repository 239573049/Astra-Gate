using AwAUI;
using AwAUI.Graphics;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// The daily bill's painted pieces, which the web's bill.css draws with gradients and borders: torn receipt edges, dashed / dotted rules, the barcode,
/// the halftone screen and the speech bubble's tail. Colors are fixed: a bill is a picture.
/// </summary>
internal static class BillShapes
{
    public static readonly Color ReceiptInk = Color.Parse("#1d1d1b");
    public static readonly Color Paper = Color.Parse("#fdfcf8");
    public static readonly Color Filler = Color.Parse("#8a857b");
    public static readonly Color MangaInk = Color.Parse("#111111");

    // [start, end) of each bar within one 53 px period: the stops of the web's repeating-linear-gradient.
    private static readonly (float From, float To)[] Bars =
    [
        (0, 2), (4, 5), (7, 10), (11, 12), (15, 17), (18, 19), (22, 25), (26, 27), (29, 31), (34, 35), (36, 39), (41, 42), (45, 47), (48, 49),
    ];

    /// <summary>The receipt's torn edge: 16 × 8 px paper teeth, pointing up above the paper or down below it.</summary>
    public static Node Zigzag(bool up) => new DrawingSurface(ctx =>
    {
        var box = ctx.ContentBox;
        var (flat, tip) = up ? (box.Bottom, box.Top) : (box.Top, box.Bottom);
        var path = new PathBuilder();
        for (var x = box.Left; x < box.Right; x += 16) path.MoveTo(x, flat).LineTo(x + 8, tip).LineTo(x + 16, flat).Close();
        ctx.DrawingContext.FillPath(path.ToPath(), Paper);
    }) { Style = "display:block;width:100%;height:8px" };

    /// <summary>A horizontal rule of <paramref name="on"/> px marks with <paramref name="off"/> px between them.</summary>
    public static Node Rule(Color ink, float thickness, float on, float off, string? cls = null) => new DrawingSurface(ctx =>
    {
        var box = ctx.ContentBox;
        var marks = new List<Rect>();
        for (var x = box.Left; x < box.Right; x += on + off) marks.Add(new Rect(x, box.Top, Math.Min(on, box.Right - x), box.Height));
        ctx.DrawingContext.FillRects([.. marks], ink);
    }) { Class = cls, Style = $"display:block;height:{KitStyle.Px(thickness)}" };

    /// <summary>The receipt's barcode, 286 × 48 px.</summary>
    public static Node Barcode() => new DrawingSurface(ctx =>
    {
        var box = ctx.ContentBox;
        var bars = new List<Rect>();
        for (var x0 = box.Left; x0 < box.Right; x0 += 53)
            foreach (var (from, to) in Bars)
                if (x0 + from < box.Right) bars.Add(new Rect(x0 + from, box.Top, Math.Min(to - from, box.Right - x0 - from), box.Height));
        ctx.DrawingContext.FillRects([.. bars], ReceiptInk);
    }) { Class = "barcode", Style = "display:block;width:286px;height:48px" };

    /// <summary>The comic page's screen tone: #111 dots of about 1.2 px radius, one per 7 px tile, over the whole positioned parent.</summary>
    public static Node Halftone() => new DrawingSurface(ctx =>
    {
        var box = ctx.ContentBox;
        var dots = new List<Point>();
        for (var y = box.Top + 3.5f; y < box.Bottom; y += 7)
            for (var x = box.Left + 3.5f; x < box.Right; x += 7)
                dots.Add(new Point(x, y));
        ctx.DrawingContext.FillCircles([.. dots], 1.15f, MangaInk);
    }) { Class = "tone" };

    /// <summary>
    /// The speech bubble's tail: a #111 wedge 26 × 24 pointing left and, inside it, a white one that covers the bubble's border where the tail joins it.
    /// </summary>
    public static Node Tail() => new DrawingSurface(ctx =>
    {
        void Wedge(float x, float y, float w, float h, Color color)
        {
            var at = ctx.ContentBox.TopLeft;
            ctx.DrawingContext.FillPath(
                new PathBuilder().MoveTo(at.X + x, at.Y + y + h / 2).LineTo(at.X + x + w, at.Y + y).LineTo(at.X + x + w, at.Y + y + h).Close().ToPath(), color);
        }
        Wedge(0, 0, 26, 24, MangaInk);
        Wedge(7, 4, 20, 16, Color.White);
    }) { Class = "tail", Style = "width:27px;height:24px" };
}
