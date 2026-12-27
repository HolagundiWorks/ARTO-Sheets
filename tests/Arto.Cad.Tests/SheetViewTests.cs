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
    public void A_title_block_is_kept_in_the_library_and_the_project_and_drawn()
    {
        var folder = Directory.CreateTempSubdirectory("artoplates");
        try
        {
            var library = new PlateLibrary(Path.Combine(folder.FullName, "titleblocks.json"));
            var template = PlateTemplate.Standard("Office") with { Width = 90 };
            library.Save(template);
            library.Save(template);
            Assert.Equal(90, Assert.Single(library.All()).Width);
            Assert.Throws<InvalidOperationException>(() => library.Save(template with { Width = 10 }));

            var project = ProjectFolder.Open(folder.FullName);
            project.Save(template);
            var sheet = new Sheet("A-101", "Plan", "A3") { Plate = "Office", Revisions = [new("R00", "27 Dec 2026", "For approval")] };
            var composer = new Composer(project, null);
            Assert.Equal((90, 0), composer.PlateRoom(sheet));
            // Along the foot it takes height instead, and free boxes take nothing.
            project.Save(template with { Layout = PlateTemplate.Bottom, Height = 45 });
            Assert.Equal((0, 45), composer.PlateRoom(sheet));
            using (var other = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1200, 900))) Assert.Empty(composer.Draw(other.Canvas, sheet));
            var free = template.Freed().Checked();
            project.Save(free);
            Assert.Equal((0, 0), composer.PlateRoom(sheet));
            Assert.All(free.Rows, r => Assert.True(r.X >= r.W && r.Y >= r.H));
            Assert.Throws<InvalidOperationException>(() => (free with { Rows = [free.Rows[0] with { W = 0 }] }).Checked());
            project.Save(template);
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1200, 900));
            Assert.Empty(composer.Draw(surface.Canvas, sheet));
            Assert.Empty(composer.Draw(surface.Canvas, sheet, template with { Rows = [new("revisions"), new("text", "Note", "Do not scale")] }));
            project.DeletePlate("Office");
            Assert.Contains(composer.Draw(surface.Canvas, sheet), w => w.Contains("no title block"));
            library.Delete("office");
            Assert.Empty(library.All());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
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
