namespace DiskScope.Controls;

/// <summary>The order and widths of the columns of a table. Its header and all its rows share them.</summary>
public sealed class TableColumns
{
    /// <summary>The gap between two columns.</summary>
    public const double Spacing = 12;

    public const double MinWidth = 40;

    /// <summary>The column that takes the rest keeps this much, however wide the others are made.</summary>
    public const double MinRest = 160;

    private readonly TableColumn[] _defaults;
    private readonly string _rest;
    private List<TableColumn> _columns;
    private double _arrangedFor = double.NaN;
    private ColumnSlot[] _slots = [];

    public TableColumns(params TableColumn[] columns)
    {
        _defaults = columns;
        _rest = columns.Single(c => c.Width is null).Name;
        _columns = [.. columns];
    }

    /// <summary>All columns in their order, including those a narrow table leaves out.</summary>
    public IReadOnlyList<TableColumn> Current => _columns;

    public bool IsDefault => _columns.SequenceEqual(_defaults);

    /// <summary>The columns look different now. While a border is dragged, this comes with every step.</summary>
    public event EventHandler? Changed;

    /// <summary>A change is complete, which is the time to save it.</summary>
    public event EventHandler? Edited;

    /// <summary>The columns that a table of this width shows, from left to right.</summary>
    public IReadOnlyList<ColumnSlot> Arrange(double tableWidth)
    {
        // Every row on the screen asks for the same width
        if (tableWidth.Equals(_arrangedFor)) return _slots;

        var visible = _columns.Where(c => c.Width is null || tableWidth >= c.HiddenBelow).ToArray();
        var room = tableWidth - Spacing * (visible.Length - 1);
        var shrink = GetShrink(visible, room - MinRest);
        var widths = Array.ConvertAll(visible, c => c.Width is { } width ? width - GetExtra(c) * shrink : 0);
        var rest = Math.Max(MinRest, room - widths.Sum());

        var x = 0d;
        _slots = new ColumnSlot[visible.Length];
        for (var i = 0; i < visible.Length; i++)
        {
            _slots[i] = new ColumnSlot(visible[i].Name, x, visible[i].Width is null ? rest : widths[i]);
            x = _slots[i].End + Spacing;
        }
        _arrangedFor = tableWidth;
        return _slots;
    }

    /// <summary>Puts a column in front of another one, or at the end.</summary>
    public void Move(string name, string? before)
    {
        if (name == before) return;
        var columns = _columns.Where(c => c.Name != name).ToList();
        var index = columns.FindIndex(c => c.Name == before);
        columns.Insert(index < 0 ? columns.Count : index, _columns.Single(c => c.Name == name));
        if (columns.SequenceEqual(_columns)) return;
        Set(columns);
        Commit();
    }

    /// <summary>
    /// Moves the border between two neighbours to a position. Only one of them changes, and the column that takes the rest
    /// makes up for it. That way the border stays where the mouse is. Ends with <see cref="Commit"/>.
    /// </summary>
    public void MoveBorder(string left, string right, double x, double tableWidth)
    {
        var slots = Arrange(tableWidth);
        var rest = slots.Single(s => s.Name == _rest);
        var before = slots.Single(s => s.Name == left);
        var after = slots.Single(s => s.Name == right);

        // What comes after the column with the rest is held by the right edge of the table
        var (slot, width) = rest.X <= before.X
            ? (after, after.End - x - Spacing / 2)
            : (before, x - Spacing / 2 - before.X);
        width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, slot.Width + rest.Width - MinRest));
        if (width.Equals(slot.Width)) return;

        // The others stay as they are shown, which is narrower than they were set if the table has become narrower since
        var shown = slots.ToDictionary(s => s.Name, s => s.Width);
        shown[slot.Name] = width;
        Set(_columns.ConvertAll(c => c.Width is not null && shown.TryGetValue(c.Name, out var w) ? c with { Width = w } : c));
    }

    public void Commit() => Edited?.Invoke(this, EventArgs.Empty);

    public void Reset()
    {
        if (IsDefault) return;
        Set([.. _defaults]);
        Commit();
    }

    /// <summary>Takes over saved columns. Unknown ones are ignored, and those that are missing get their usual place.</summary>
    public void Restore(IEnumerable<(string Name, double? Width)> saved)
    {
        var columns = new List<TableColumn>();
        foreach (var (name, width) in saved)
        {
            if (_defaults.FirstOrDefault(c => c.Name == name) is not { } column || columns.Any(c => c.Name == name)) continue;
            columns.Add(column.Width is null || width is null ? column : column with { Width = Math.Clamp(width.Value, MinWidth, 2000) });
        }
        for (var i = 0; i < _defaults.Length; i++)
        {
            if (columns.All(c => c.Name != _defaults[i].Name)) columns.Insert(Math.Min(i, columns.Count), _defaults[i]);
        }
        Set(columns);
    }

    /// <summary>In a table that is too narrow, the columns give back what they were widened by. The share of it, from 0 to 1.</summary>
    private double GetShrink(TableColumn[] visible, double room)
    {
        var extra = visible.Sum(GetExtra);
        return extra > 0 ? Math.Clamp((visible.Sum(c => c.Width ?? 0) - room) / extra, 0, 1) : 0;
    }

    private double GetExtra(TableColumn column) =>
        Math.Max(0, (column.Width - _defaults.Single(c => c.Name == column.Name).Width) ?? 0);

    private void Set(List<TableColumn> columns)
    {
        _columns = columns;
        _arrangedFor = double.NaN;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
