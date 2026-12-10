using System.Globalization;

namespace StatStudio.Core.Data;

/// <summary>The kind of data a worksheet column holds.</summary>
public enum ColumnType
{
    Numeric,
    Text,
    DateTime,
}

/// <summary>
/// One worksheet column: an ordered list of raw cell strings plus a declared
/// <see cref="ColumnType"/>. Missing values are null / empty / "*" (Minitab uses
/// "*"). Numeric access parses on demand with the invariant culture so results are
/// deterministic regardless of the machine locale.
/// </summary>
public sealed class DataColumn
{
    private readonly List<string?> _cells = new();

    public DataColumn(string name, ColumnType type = ColumnType.Numeric)
    {
        Name = name;
        Type = type;
    }

    public string Name { get; set; }
    public ColumnType Type { get; set; }

    public int Count => _cells.Count;
    public IReadOnlyList<string?> Cells => _cells;

    public string? this[int row]
    {
        get => row >= 0 && row < _cells.Count ? _cells[row] : null;
        set => Set(row, value);
    }

    public void Add(string? raw) => _cells.Add(Clean(raw));

    public void Set(int row, string? raw)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        var value = Clean(raw);
        while (_cells.Count <= row) _cells.Add(null);
        _cells[row] = value;
    }

    public void Clear() => _cells.Clear();

    /// <summary>True when a cell holds no value (null, blank, or the Minitab "*" marker).</summary>
    public bool IsMissing(int row)
    {
        var s = this[row];
        return string.IsNullOrWhiteSpace(s) || s?.Trim() == "*";
    }

    /// <summary>Parsed numeric values with missing cells skipped (order preserved).</summary>
    public double[] NumericValues()
    {
        var list = new List<double>(_cells.Count);
        for (int i = 0; i < _cells.Count; i++)
        {
            if (IsMissing(i)) continue;
            if (TryParse(_cells[i], out var v)) list.Add(v);
        }
        return list.ToArray();
    }

    /// <summary>Non-missing cell text (used for categorical / grouping columns).</summary>
    public string[] TextValues()
    {
        var list = new List<string>(_cells.Count);
        for (int i = 0; i < _cells.Count; i++)
            if (!IsMissing(i)) list.Add(_cells[i]!);
        return list.ToArray();
    }

    public int MissingCount()
    {
        int m = 0;
        for (int i = 0; i < _cells.Count; i++) if (IsMissing(i)) m++;
        return m;
    }

    /// <summary>True when there is at least one value and every non-missing cell parses as a number.</summary>
    public bool LooksNumeric()
    {
        bool any = false;
        for (int i = 0; i < _cells.Count; i++)
        {
            if (IsMissing(i)) continue;
            any = true;
            if (!TryParse(_cells[i], out _)) return false;
        }
        return any;
    }

    internal static bool TryParse(string? s, out double value) =>
        double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private string? Clean(string? raw)
    {
        if (Type == ColumnType.Text) return raw;
        var text = raw?.Trim();
        if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture, out var value) && !double.IsFinite(value))
            throw new FormatException($"Non-finite numeric cell '{text}'. Use * for missing data.");
        return raw;
    }

    /// <summary>Keep time positions intact; ignore only unused trailing cells.</summary>
    public double[] OrderedNumericValues()
    {
        int end = Count - 1;
        while (end >= 0 && IsMissing(end)) end--;
        var values = new double[end + 1];
        for (int r = 0; r <= end; r++)
            if (IsMissing(r) || !TryParse(this[r], out values[r]) || !double.IsFinite(values[r]))
                throw new ArgumentException($"Column '{Name}', row {r + 1}: ordered analyses require contiguous finite observations; fill the gap before running.");
        return values;
    }
}
