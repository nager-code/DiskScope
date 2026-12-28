namespace DiskScope.Controls;

/// <summary>A column of a table.</summary>
/// <param name="Name">Its cells and the settings refer to the column by this name.</param>
/// <param name="Width">Null for the one column that takes the room the others leave.</param>
/// <param name="HiddenBelow">A table narrower than this leaves the column out.</param>
public sealed record TableColumn(string Name, double? Width, double HiddenBelow = 0);

/// <summary>Where a column is in a table of a certain width.</summary>
public readonly record struct ColumnSlot(string Name, double X, double Width)
{
    public double End => X + Width;
}
