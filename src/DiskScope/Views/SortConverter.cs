using Avalonia.Data.Converters;

namespace DiskScope.Views;

internal static class SortConverter
{
    /// <summary>Whether the table is sorted by the column given as the parameter.</summary>
    public static readonly IValueConverter IsSorted = new FuncValueConverter<object?, object?, bool>((sort, column) => Equals(sort, column));
}
