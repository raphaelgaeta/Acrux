namespace Acrux;

/// <summary>
/// The checks of one column's filter list, without a screen (the dropdown
/// shows them). The list can stop at <see cref="FilterEngine.DistinctCap"/>
/// values; a search then reaches the values past it, and a value never shown
/// follows the last "Check all" or "Uncheck all" over the whole list: checked
/// at first. On OK the checks become a filter that also says what happens to
/// those values: on a cut list, "every value but the unchecked" or "only the
/// checked" (design approved 2026-12-05). Before, OK on a cut list kept only
/// the checked values, so unchecking one hid every value past the first
/// 10,000, and a value checked past them could not be found to keep.
/// </summary>
public sealed class FilterChoice
{
    private ColumnFilter? _base;   // what an untouched value gets; null: every value is kept
    private readonly Dictionary<string, bool> _changed = new(StringComparer.Ordinal);

    /// <param name="current">The column's filter as it is, or null.</param>
    /// <param name="complete">Whether the list holds every value (it wasn't cut at the cap).</param>
    /// <param name="hasBlanks">Whether the column has nulls, which the "(Blanks)" box stands for.</param>
    public FilterChoice(ColumnFilter? current, bool complete, bool hasBlanks)
    {
        _base = current;
        Complete = complete;
        HasBlanks = hasBlanks;
        Blanks = current?.IncludeBlanks ?? true;
    }

    /// <summary>Whether the list holds every value of the column.</summary>
    public bool Complete { get; }

    /// <summary>Whether the column has nulls.</summary>
    public bool HasBlanks { get; }

    /// <summary>The "(Blanks)" box.</summary>
    public bool Blanks { get; set; }

    public bool IsChecked(string value) =>
        _changed.TryGetValue(value, out var isChecked) ? isChecked : _base?.Keeps(value) ?? true;

    public void Set(string value, bool isChecked) => _changed[value] = isChecked;

    /// <summary>"Check all" or "Uncheck all" over the whole list: every value, shown or not.</summary>
    public void SetAll(bool isChecked)
    {
        _changed.Clear();
        _base = isChecked ? null : new ColumnFilter(new HashSet<string>(), IncludeBlanks: false);
    }

    /// <summary>
    /// Whether values that were never listed are kept: true when OK makes
    /// "every value but …" (or no filter), false when it makes "only …".
    /// </summary>
    public bool KeepsUnlisted => _base is null ? !Complete : _base.Exclude;

    /// <summary>Whether OK would keep anything at all.</summary>
    public bool KeepsAny(IReadOnlyCollection<string> listed)
    {
        var filter = ToFilter(listed);
        return filter is null || filter.Exclude || filter.Values.Count > 0 || filter.IncludeBlanks;
    }

    /// <summary>
    /// The filter OK applies: null when it would keep everything. A complete
    /// list with no filter before makes "only the checked", as always; a cut
    /// one, "every value but the unchecked"; a filter that was there keeps its
    /// kind, so the values it named and the list doesn't show stay as they were.
    /// </summary>
    /// <param name="listed">The list the dropdown opened with (not a search's results).</param>
    public ColumnFilter? ToFilter(IReadOnlyCollection<string> listed)
    {
        bool exclude = KeepsUnlisted;
        bool blanks = HasBlanks ? Blanks : _base?.IncludeBlanks ?? exclude;
        bool blanksKept = blanks || !HasBlanks;

        HashSet<string> values;
        if (_base is null && !exclude)   // a complete list, no filter before: the checked ones, as before
            values = listed.Where(IsChecked).ToHashSet();
        else
        {
            values = _base is null ? [] : new HashSet<string>(_base.Values);
            foreach (var (value, isChecked) in _changed)
            {
                if (isChecked != exclude) values.Add(value);   // checked in "only …", unchecked in "every value but …"
                else values.Remove(value);
            }
        }

        if (exclude && values.Count == 0 && blanksKept)
            return null;
        if (!exclude && Complete && blanksKept && listed.All(IsChecked))
            return null;
        return new ColumnFilter(values, blanks, exclude);
    }
}
