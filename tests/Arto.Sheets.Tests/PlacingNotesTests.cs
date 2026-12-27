using Arto.Sheets;
using Xunit;

namespace Arto.Cad.Tests;

public class PlacingNotesTests
{
    private static Session Hatching() => new(Drawing.New()) { MaterialHatch = true };

    private static void Run(Session session, params string[] lines)
    {
        var (ok, output) = session.Script(lines);
        Assert.True(ok, string.Join('\n', output));
    }

    private static List<HatchEntity> Made(Drawing drawing) => drawing.Entities.OfType<HatchEntity>().Where(h => h.Key == Materials.Mark).ToList();

    private static Drawing Imported()
    {
        var other = Drawing.New();
        other.SetLayer(new("WALLS", 7));
        other.SetLayer(new("COLUMN", 1));
        other.SetLayer(new("XYZ", 2));
        other.Add(new LineEntity(new(10000, 10000), new(16000, 10000)) { Layer = "WALLS" });
        other.Add(new PolyEntity([new(new(10000, 10000)), new(new(10230, 10000)), new(new(10230, 10450)), new(new(10000, 10450))], true) { Layer = "COLUMN" });
        other.Add(new LineEntity(new(11000, 11000), new(12000, 11000)) { Layer = "XYZ" });
        return other;
    }

    [Fact]
    public void An_import_comes_in_as_a_concept_and_goes_to_a_level_on_the_standard_layers()
    {
        var session = Hatching();
        session.Change(d => { d.ImportAsConcept(Imported()); d.Tab = "Concept"; });
        Assert.All(session.Drawing.Entities, e => Assert.Equal(Disciplines.SketchLayer, e.Layer));
        Assert.Empty(Made(session.Drawing));

        Run(session, "TOLEVEL ALL  10000,10000 Ground 0 0,0 A-FURN");

        var drawing = session.Drawing;
        var placed = drawing.Entities.Where(e => e is not HatchEntity).ToList();
        Assert.All(placed, e => Assert.Equal("Ground", e.Level));
        Assert.Equal(["A-COLS", "A-FURN", "A-WALL"], placed.Select(e => e.Layer).Order(StringComparer.Ordinal));
        Assert.Equal(new Pt(0, 0), placed.OfType<LineEntity>().Single(l => l.Layer == "A-WALL").A);
        Assert.Equal("Working", drawing.Tab);
        var column = Assert.Single(Made(drawing));
        Assert.Equal(("CONCRETE", "Ground"), (column.Pattern, column.Level));
    }

    [Fact]
    public void Walls_are_hatched_by_material_and_the_hatch_follows_them()
    {
        var session = Hatching();
        Run(session, "WALL 0,0 6000,0 6000,4000 0,4000 C");
        Assert.Equal(4, Made(session.Drawing).Count);
        Assert.All(Made(session.Drawing), h => Assert.Equal(("ANSI31", 75d), (h.Pattern, h.Spacing)));
        // A door breaks the hatch of its wall in two.
        Run(session, "DOOR D1 3000,0 3400,500");
        Assert.Equal(5, Made(session.Drawing).Count);
        Assert.DoesNotContain(Made(session.Drawing), h => h.Outline.Min(p => p.X) < 3000 && h.Outline.Max(p => p.X) > 3000 && h.Outline.Max(p => p.Y) < 1000);
        Run(session, "MATHATCH Off");
        Assert.Empty(Made(session.Drawing));
        Run(session, "MATHATCH On");
        Assert.Equal(5, Made(session.Drawing).Count);
    }

    [Fact]
    public void A_hatch_drawn_by_hand_on_a_wall_is_not_doubled()
    {
        var session = new Session(Drawing.New());
        Run(session, "WALL 0,0 6000,0");
        session.Change(d => d.Add(new HatchEntity([new(0, -115), new(6000, -115), new(6000, 115), new(0, 115)], "ANSI31", 60, 0)));
        Materials.Sync(session.Drawing);
        Assert.Empty(Made(session.Drawing));
    }

    [Fact]
    public void A_section_hatches_brick_concrete_columns_and_beams()
    {
        var session = Hatching();
        Run(session, "WALL 0,0 6000,0 6000,4000 0,4000 C", "COLUMN 2000,2000", "BEAM 4000,500 4000,3500");
        var made = Elevator.Make(session.Drawing, new(-1000, 2000), new(7000, 2000), new(0, 3000), new(20000, 0), true, "A-SECT", "A-ELEV");
        var hatches = made.OfType<HatchEntity>().ToList();
        Assert.Equal(2, hatches.Count(h => h.Pattern == "ANSI31"));
        // The floor, the roof, the column and the beam.
        Assert.Equal(4, hatches.Count(h => h.Pattern == "CONCRETE"));
    }

    [Fact]
    public void Notes_are_kept_in_the_drawing_and_saved_with_it()
    {
        var session = new Session(Drawing.New());
        session.Change(d => Notes.Keep(d, new("General notes", "All sizes in mm.\nLevels in metres | verify \"on site\" – 12×.")));
        var read = Dxf.Read(System.Text.Encoding.UTF8.GetBytes(Dxf.Write(session.Drawing))).Drawing;
        Assert.Equal(Notes.All(session.Drawing), Notes.All(read));
        Assert.Throws<ArgumentException>(() => Notes.Keep(read, new(" ", "x")));
        session.Change(d => Notes.Delete(d, "General notes"));
        Assert.Empty(Notes.All(session.Drawing));
    }

    [Fact]
    public void A_script_writes_a_note_and_a_legend()
    {
        var session = new Session(Drawing.New());
        session.Change(d =>
        {
            d.Blocks["ELEC_CEILING_LIGHT"] = new(default, [new CircleEntity(default, 100)]);
            d.Add(new InsertEntity("ELEC_CEILING_LIGHT", default) { Layer = "E-LITE" });
        });
        Run(session, "NOTE \"General notes\" All sizes in mm.\\nDo not scale.", "LEGEND Electrical");
        Assert.Equal("All sizes in mm.\nDo not scale.", Notes.Find(session.Drawing, "General notes")!.Body);
        Assert.Equal("[ELEC_CEILING_LIGHT] Ceiling light", Notes.Find(session.Drawing, "Electrical legend")!.Body);
        Assert.Equal("Close coupled WC", Legend("PLMB-WC~Close Coupled Wc"));
        Assert.Equal("Ceiling fan", Legend("ELEC-CeilingFan"));

        static string Legend(string block)
        {
            var drawing = Drawing.New();
            drawing.Blocks[block] = new(default, [new CircleEntity(default, 100)]);
            drawing.Add(new InsertEntity(block, default));
            return Notes.Row(Notes.Legend(drawing, "")).Words;
        }
    }

    [Fact]
    public void Writing_beside_the_plan_moves_into_a_note()
    {
        var session = new Session(Drawing.New());
        session.Change(d =>
        {
            d.Blocks["ELEC_SWITCH"] = new(default, [new CircleEntity(default, 100)]);
            d.Add(new InsertEntity("ELEC_SWITCH", new(0, 0)));
            d.Add(new TextEntity(new(300, 0), 100, 0, "Switch"));
            d.Add(new TextEntity(new(0, 500), 150, 0, "LEGEND"));
        });
        Run(session, "TONOTE ALL  Legend");
        Assert.Empty(session.Drawing.Entities);
        Assert.Equal("LEGEND\n[ELEC_SWITCH] Switch", Notes.Find(session.Drawing, "Legend")!.Body);
    }

    [Fact]
    public void A_note_is_drawn_on_a_sheet()
    {
        var folder = Directory.CreateTempSubdirectory("artonotes");
        try
        {
            var drawing = Drawing.New();
            drawing.Blocks["ELEC_SWITCH"] = new(default, [new CircleEntity(default, 100)]);
            Notes.Keep(drawing, new("Legend", "[ELEC_SWITCH] Switch\nAll sizes in mm."));
            File.WriteAllText(Path.Combine(folder.FullName, "plan.dxf"), Dxf.Write(drawing));
            var project = ProjectFolder.Open(folder.FullName);
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1200, 900));
            var composer = new Composer(project, null);
            Sheet With(string title, double height) => new("A-1", "x", "A3") { Items = [new(SheetItem.Note, "plan.dxf", 10, 10, 90, height) { Table = title }] };
            Assert.Empty(composer.Draw(surface.Canvas, With("Legend", 40)));
            Assert.Contains(composer.Draw(surface.Canvas, With("Legend", 8)), w => w.Contains("do not fit"));
            Assert.Contains(composer.Draw(surface.Canvas, With("Gone", 40)), w => w.Contains("no note"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
