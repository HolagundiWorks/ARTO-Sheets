using Arto.Sheets;
using Xunit;

namespace Arto.Cad.Tests;

public class SheetViewTests
{
    private static Drawing House()
    {
        var session = new Session(Drawing.New());
        var (ok, output) = session.Script(["WALL 0,0 6000,0 6000,4000 0,4000 C",
            "SECTION -1000,2000 7000,2000 0,3000 20000,0", "ELEVATION -1000,-2000 7000,-2000 0,3000 20000,8000"]);
        Assert.True(ok, string.Join('\n', output));
        return session.Drawing;
    }

    [Fact]
    public void Views_drawn_beside_the_plan_are_offered_apart_from_it()
    {
        var drawing = House();
        var views = SheetViews.Of("plan.dxf", drawing);
        Assert.Equal(["Floor plan", "Section 1", "Elevation 1"], views.Select(v => v.Label));

        var plan = SheetViews.Shown(drawing, views[0].Item);
        Assert.Single(plan.Entities);
        Assert.IsType<WallEntity>(plan.Entities[0]);
        var section = SheetViews.Shown(drawing, views[1].Item);
        Assert.DoesNotContain(section.Entities, e => e is WallEntity);
        Assert.Contains(section.Entities, e => e is HatchEntity);
        // The drawing itself is left as it was.
        Assert.Contains(drawing.Entities, e => e is HatchEntity);

        // With the section out of it, the plan fits a larger scale.
        Assert.Equal(25, SheetViews.Sized(drawing, views[0].Item, "A3").Scale);
        Assert.All(views, v => Assert.True(SheetViews.Sized(drawing, v.Item, "A3") is { Width: > 0, Height: > 0 }));
        Assert.Throws<InvalidOperationException>(() => SheetViews.Shown(drawing, views[1].Item with { Group = "gone" }));
    }

    [Fact]
    public void A_sheet_can_stand_upright()
    {
        var (width, height) = Composer.Page("A3", true);
        Assert.True(height > width);
        var drawing = House();
        var item = SheetViews.Sized(drawing, SheetViews.Of("plan.dxf", drawing)[0].Item, "A3", true);
        Assert.True(item.Width <= 297 - 75 && item.Height <= 420);
    }
}
