using Arto.Sheets;
using Xunit;

namespace Arto.Cad.Tests;

public sealed class SheetsTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("artosheets");
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        folder.Delete(true);
    }

    private ProjectFolder Project()
    {
        var session = new Session(Drawing.New());
        var (ok, output) = session.Script(["PROJECT project.system metric", "PROJECT project.name Demo house",
            "WALL 0,0 6000,0 6000,4000 0,4000 C", "DOOR D1 3000,0 3400,500", "ROOM 3000,2000 Hall"]);
        Assert.True(ok, string.Join('\n', output));
        File.WriteAllText(Path.Combine(folder.FullName, "plan.dxf"), Dxf.Write(session.Drawing));
        return ProjectFolder.Open(folder.FullName);
    }

    private static Sheet Plan(string number) => new(number, "Ground floor", "A3")
    {
        Items =
        [
            new(SheetItem.Plan, "plan.dxf", 15, 15, 250, 200) { Scale = 50 },
            new(SheetItem.Schedule, "plan.dxf", 15, 220, 250, 60) { Table = "Openings" }
        ]
    };

    [Fact]
    public void Issuing_writes_each_sheet_and_the_set_under_the_revision_and_marks_the_sheets()
    {
        var project = Project();
        project.Save(Plan("A-101"));
        project.Save(Plan("A-102"));
        var composer = new Composer(project, null);
        Assert.Equal("R00", Publisher.Next(project.Sheets()));

        var (issue, warnings) = Publisher.Issue(project, composer, project.Sheets(), "R00", "For approval", new DateTime(2026, 12, 26));
        Assert.Empty(warnings);
        Assert.Equal(Path.Combine("Issues", "R00 2026-12-26"), issue.Folder);
        Assert.Equal(["A-101 Ground floor R00.pdf", "A-102 Ground floor R00.pdf", "Demo house set R00.pdf"], issue.Files);
        Assert.All(issue.Files, f => Assert.True(new FileInfo(Path.Combine(folder.FullName, issue.Folder, f)).Length > 1000));
        Assert.All(project.Sheets(), s => Assert.Equal("R00", s.Current));
        Assert.Equal("R01", Publisher.Next(project.Sheets()));
        Assert.Single(project.Issues());
        Assert.Throws<InvalidOperationException>(() => Publisher.Issue(project, composer, project.Sheets(), "r00", "", DateTime.Now));
        Assert.Single(Directory.GetDirectories(Path.Combine(folder.FullName, "Issues")));
    }

    [Fact]
    public void Sheets_keep_their_numbers_apart_and_a_drawing_stays_inside_the_folder()
    {
        var project = Project();
        project.Save(Plan("A-101"));
        Assert.Throws<InvalidOperationException>(() => project.Save(Plan("A-101")));
        project.Save(Plan("A-201"), "A-101");
        Assert.Equal("A-201", Assert.Single(project.Sheets()).Number);
        Assert.Throws<InvalidOperationException>(() => project.Drawing("..\\plan.dxf"));
    }

    [Fact]
    public void A_box_too_small_and_a_missing_drawing_are_reported()
    {
        var project = Project();
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1200, 900));
        var warnings = new Composer(project, null).Draw(surface.Canvas, new Sheet("A-1", "x", "A4")
        {
            Items = [new(SheetItem.Plan, "plan.dxf", 10, 10, 40, 40) { Scale = 10 }, new(SheetItem.Plan, "gone.dxf", 60, 10, 40, 40)]
        });
        Assert.Contains(warnings, w => w.Contains("cut off"));
        Assert.Contains(warnings, w => w.Contains("gone.dxf"));
    }

    [Fact]
    public void ARTO_Draft_sync_leaves_the_sheets_alone_and_does_not_rewrite_the_drawing_for_them()
    {
        var project = Project();
        project.Save(Plan("A-101"));
        var sync = new SharedSync(project.Database);
        var session = new Session(project.Drawing("plan.dxf"));
        sync.Sync(session.Drawing, "plan.dxf", session.Change);
        Assert.False(sync.Sync(session.Drawing, "plan.dxf", session.Change));
        Assert.Single(project.Sheets());
        Assert.Equal("Demo house", project.Details()["project.name"]);
    }
}
