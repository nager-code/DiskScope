using DiskScope.Controls;
using DiskScope.Services;
using DiskScope.ViewModels;

namespace DiskScope.Tests;

public sealed class TableColumnsTests
{
    private const double Wide = 1000;

    private readonly TableColumns _columns = new(
        new TableColumn("Name", null), new TableColumn("Files", 80), new TableColumn("Size", 100), new TableColumn("Modified", 120, HiddenBelow: 600));

    private string Order => string.Join(" ", _columns.Current.Select(c => c.Name));

    private string Show(double width) => string.Join(" ", _columns.Arrange(width).Select(s => $"{s.Name}:{s.X:0}+{s.Width:0}"));

    private double WidthOf(string name, double tableWidth = Wide) => _columns.Arrange(tableWidth).Single(s => s.Name == name).Width;

    [Fact]
    public void One_column_takes_the_room_that_is_left()
    {
        Assert.Equal("Name:0+664 Files:676+80 Size:768+100 Modified:880+120", Show(Wide));
        Assert.Equal("Name:0+296 Files:308+80 Size:400+100", Show(500)); // Too narrow for all
    }

    [Fact]
    public void Columns_can_be_moved()
    {
        var edits = 0;
        _columns.Edited += (_, _) => edits++;

        _columns.Move("Size", "Name");
        Assert.Equal("Size Name Files Modified", Order);
        Assert.Equal("Size:0+100 Name:112+664 Files:788+80 Modified:880+120", Show(Wide));
        _columns.Move("Name", null);
        Assert.Equal("Size Files Modified Name", Order);
        Assert.Equal(2, edits);

        // To where it already is
        _columns.Move("Files", "Files");
        _columns.Move("Files", "Modified");
        _columns.Move("Name", null);
        Assert.Equal(2, edits);

        _columns.Reset();
        Assert.Equal("Name Files Size Modified", Order);
        Assert.True(_columns.IsDefault);
    }

    [Theory]
    [InlineData(null)] // The column with the rest on the left, then in the middle, then on the right
    [InlineData("Modified")]
    [InlineData("")]
    public void A_border_follows_the_mouse(string? nameBefore)
    {
        if (nameBefore is not null) _columns.Move("Name", nameBefore.Length > 0 ? nameBefore : null);
        for (var i = 0; i < 3; i++)
        {
            foreach (var step in new[] { 15, -25 })
            {
                var slots = _columns.Arrange(Wide);
                var (left, right, x) = (slots[i].Name, slots[i + 1].Name, slots[i].End + TableColumns.Spacing / 2 + step);
                _columns.MoveBorder(left, right, x, Wide);
                Assert.Equal(x, _columns.Arrange(Wide)[i].End + TableColumns.Spacing / 2, 6);
                Assert.Equal(Wide, _columns.Arrange(Wide)[^1].End, 6);
            }
        }
    }

    [Fact]
    public void Widths_have_limits()
    {
        _columns.MoveBorder("Files", "Size", 990, Wide);
        Assert.Equal(TableColumns.MinWidth, WidthOf("Size"));

        _columns.MoveBorder("Files", "Size", -500, Wide);
        Assert.Equal(TableColumns.MinRest, WidthOf("Name"));
        Assert.Equal(Wide, _columns.Arrange(Wide)[^1].End);
    }

    [Fact]
    public void Widened_columns_give_way_in_a_narrower_table()
    {
        _columns.MoveBorder("Files", "Size", 368, Wide); // Size from 100 to 494
        Assert.Equal(494, WidthOf("Size"));
        Assert.Equal((304, 160), (WidthOf("Size", 700), WidthOf("Name", 700)));
        Assert.Equal(494, WidthOf("Size")); // Comes back when there is room

        // What is dragged in the narrow table starts from what is shown there
        _columns.MoveBorder("Files", "Size", _columns.Arrange(700)[2].X + 4, 700);
        Assert.Equal(294, WidthOf("Size", 700));
    }

    [Fact]
    public void Folder_columns_are_kept_in_the_settings()
    {
        var settings = new FakeSettings();
        var columns = FolderColumns.Load(settings);
        columns.Move("Size", "Files");
        columns.MoveBorder("Folder", "Size", columns.Arrange(Wide)[0].End - 14, Wide);
        Assert.Equal(1, settings.Saves); // A border is saved when it is let go
        columns.Commit();
        Assert.Equal(2, settings.Saves);

        var loaded = FolderColumns.Load(settings);
        Assert.Equal(columns.Current, loaded.Current);
        Assert.Equal("Folder Size Files DirectFiles Subfolders Share Modified", string.Join(" ", loaded.Current.Select(c => c.Name)));
        Assert.Equal(104, loaded.Current[1].Width);

        loaded.Reset();
        Assert.Empty(settings.Current.FolderColumns);
    }

    [Fact]
    public void Settings_that_do_not_fit_are_no_problem()
    {
        _columns.Restore([("Size", 5), ("Gone", 50), ("Size", 70), ("Files", null), ("Name", 300)]);
        Assert.Equal("Size Files Name Modified", Order);
        Assert.Equal([TableColumns.MinWidth, 80, null, 120], _columns.Current.Select(c => c.Width));
    }

    [Fact]
    public void The_settings_file_keeps_columns_and_survives_damage()
    {
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var store = new JsonSettingsStore(file);
            store.Current.FolderColumns = [new ColumnSetting("Size", 90.5), new ColumnSetting("Folder", null)];
            store.Save();
            Assert.Equal(store.Current.FolderColumns, new JsonSettingsStore(file).Current.FolderColumns);

            File.WriteAllText(file, """{ "FolderColumns": [ null, { }, { "Name": "Size", "Width": 90 } ] }""");
            Assert.Equal(90, FolderColumns.Load(new JsonSettingsStore(file)).Current.Single(c => c.Name == "Size").Width);
            File.WriteAllText(file, """{ "FolderColumns": null }""");
            Assert.True(FolderColumns.Load(new JsonSettingsStore(file)).IsDefault);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
