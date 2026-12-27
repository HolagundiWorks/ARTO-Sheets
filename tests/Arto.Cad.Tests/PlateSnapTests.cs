using Xunit;
using Arto.Sheets;

namespace Arto.Cad.Tests;

public sealed class PlateSnapTests
{
    private static readonly PlateRow Box = new("text") { X = 100, Y = 30, W = 40, H = 10 };

    [Fact]
    public void Either_edge_of_a_carried_box_snaps_to_a_reference_line()
    {
        // The left edge lands near the line at 80; then the right edge, 40 nearer the frame, does.
        Assert.Equal(80, PlateSnap.Move(Box, 81.2, 30, [80], [], 2).X);
        Assert.Equal(120, PlateSnap.Move(Box, 118.9, 30, [80], [], 2).X);
        Assert.Equal(19, PlateSnap.Move(Box, 100, 18.4, [], [9], 2).Y);
    }

    [Fact]
    public void With_no_line_near_a_box_keeps_to_whole_millimetres()
    {
        var made = PlateSnap.Move(Box, 63.4, 22.6, [10], [100], 2);
        Assert.Equal((63, 23), (made.X, made.Y));
    }

    [Fact]
    public void A_resized_box_puts_its_right_and_lower_edges_on_the_lines()
    {
        var made = PlateSnap.Resize(Box, 49, 19, [50], [10], 2);
        Assert.Equal((50, 20), (made.W, made.H));
    }

    [Fact]
    public void Reference_lines_are_kept_with_the_template()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var library = new PlateLibrary(file);
            library.Save(PlateTemplate.Standard("Guided") with { Guides = [new(true, 40), new(false, 75)] });
            Assert.Equal([new PlateGuide(true, 40), new PlateGuide(false, 75)], library.All().Single().Guides);
        }
        finally { File.Delete(file); }
    }

    private static PlateTemplate Three() => PlateTemplate.Standard("Arrange") with
    {
        Layout = PlateTemplate.Free,
        Rows = [new("text") { X = 100, Y = 30, W = 20, H = 10 }],
        Shapes = [new("Rectangle", 70, 50, 10, 10), new("Rectangle", 40, 20, 30, 10)]
    };
    private static readonly PlateItem[] All = [new(false, 0), new(true, 0), new(true, 1)];

    [Fact]
    public void Several_items_line_up_with_the_outermost()
    {
        var left = PlateArrange.Align(Three(), All, PlateAlign.Left, default);
        Assert.Equal((100.0, 100.0, 100.0), (left.Rows[0].X, left.Shapes[0].X, left.Shapes[1].X));
        var foot = PlateArrange.Align(Three(), All, PlateAlign.Bottom, default);
        Assert.Equal((20.0, 20.0, 20.0), (foot.Rows[0].Y, foot.Shapes[0].Y, foot.Shapes[1].Y));
    }

    [Fact]
    public void One_item_lines_up_with_the_block()
    {
        var made = PlateArrange.Align(Three(), [new(true, 0)], PlateAlign.Centre, (200, 100, 0, 0));
        Assert.Equal(105, made.Shapes[0].X);
    }

    [Fact]
    public void Items_line_up_with_the_first_chosen_or_the_block()
    {
        var first = PlateArrange.Align(Three(), [new(true, 0), new(false, 0), new(true, 1)], PlateAlign.Left, default, PlateAnchor.First);
        Assert.Equal((70.0, 70.0, 70.0), (first.Rows[0].X, first.Shapes[0].X, first.Shapes[1].X));
        var block = PlateArrange.Align(Three(), All, PlateAlign.Left, (200, 100, 0, 0), PlateAnchor.Block);
        Assert.Equal((200.0, 200.0, 200.0), (block.Rows[0].X, block.Shapes[0].X, block.Shapes[1].X));
    }

    [Fact]
    public void Distributing_leaves_equal_gaps()
    {
        // Right edges 80, 60 and 10; widths 20, 10 and 30: the gaps become 15.
        var made = PlateArrange.Distribute(Three(), All, true);
        Assert.Equal((100.0, 65.0, 40.0), (made.Rows[0].X, made.Shapes[0].X, made.Shapes[1].X));
    }

    [Fact]
    public void Bringing_to_front_and_sending_to_back_reorder()
    {
        var (made, items) = PlateArrange.Order(Three(), [new(true, 0)], true);
        Assert.True(made.Shapes[1].Front);
        Assert.Equal([new PlateItem(true, 1)], items);
        var (back, first) = PlateArrange.Order(made, items, false);
        Assert.False(back.Shapes[0].Front);
        Assert.Equal([new PlateItem(true, 0)], first);
    }
}
