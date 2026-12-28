using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace DiskScope.ViewModels;

/// <summary>A list for the window that can add and remove many rows at once, with one notification instead of thousands.</summary>
public sealed class RowCollection<T> : ObservableCollection<T>
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");

    public void InsertRange(int index, IReadOnlyList<T> rows)
    {
        if (rows.Count == 0) return;
        ((List<T>)Items).InsertRange(index, rows);
        Notify(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, rows.ToList(), index));
    }

    public void RemoveRange(int index, int count)
    {
        if (count == 0) return;
        var items = (List<T>)Items;
        var removed = items.GetRange(index, count);
        items.RemoveRange(index, count);
        Notify(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    public void ReplaceAll(IEnumerable<T> rows)
    {
        var items = (List<T>)Items;
        items.Clear();
        items.AddRange(rows);
        Notify(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void Notify(NotifyCollectionChangedEventArgs change)
    {
        OnPropertyChanged(CountChanged);
        OnPropertyChanged(IndexerChanged);
        OnCollectionChanged(change);
    }
}
