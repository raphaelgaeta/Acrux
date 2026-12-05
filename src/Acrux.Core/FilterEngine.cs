using System.Globalization;
using Apache.Arrow;
using Polars.CSharp;
using static Polars.CSharp.Polars;

namespace Acrux;

/// <summary>
/// One column's filter, Excel-style: the values kept, as text, and whether
/// blank (null) cells are kept too. With <paramref name="Exclude"/>, the
/// values are the ones left out and every other value is kept: a list cut at
/// <see cref="FilterEngine.DistinctCap"/> can't name the values past it
/// (<see cref="FilterChoice"/>).
/// </summary>
public sealed record ColumnFilter(IReadOnlySet<string> Values, bool IncludeBlanks, bool Exclude = false)
{
    /// <summary>Whether a value (not null) passes.</summary>
    public bool Keeps(string value) => Values.Contains(value) != Exclude;
}

/// <summary>
/// Filter queries over the parquet file via LazyFrame. Rescans use projection
/// pushdown (only the predicate's columns are read), keeping memory flat
/// regardless of file size. Every query takes the filter as a predicate
/// (<see cref="Expr"/>), whatever built it: <see cref="BuildPredicate"/>,
/// <see cref="TimeFilter.Between"/>, or both joined with <c>&amp;</c>.
/// </summary>
public static class FilterEngine
{
    /// <summary>How many distinct values the grid's filter dropdown lists.</summary>
    public const int DistinctCap = 10_000;

    /// <summary>
    /// The column's distinct values among the rows passing <paramref name="where"/>,
    /// as text (the same text <see cref="BuildPredicate"/> matches), sorted,
    /// at most <paramref name="limit"/> of them. Excel's "the column's own
    /// filter doesn't narrow its list" is the caller's choice: build
    /// <paramref name="where"/> with BuildPredicate(filters, except: column).
    /// With <paramref name="contains"/>, only the values holding that text,
    /// as is (no pattern) and ignoring case: the dropdown's search, which on a
    /// list cut at the limit must look past it. With it, the null is left out.
    /// </summary>
    public static async Task<(string[] Values, bool HasBlanks, bool Capped)> GetDistinctValuesAsync(
        string parquetPath,
        string column,
        Expr? where = null,
        int limit = DistinctCap,
        string? contains = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            if (!string.IsNullOrEmpty(contains))
            {
                // both sides in lower case: Polars' contains has no case option (probe, 1.0.1: accents and . ( ) as text)
                var search = Col(column).Cast(DataType.String).Str.ToLowercase().Str.Contains(contains.ToLowerInvariant(), literal: true);
                where = where is null ? search : where & search;
            }
            using var rows = Scan(parquetPath, where);

            // +2 past the limit: one slot for the null, which sorts first,
            // and one to tell a full list from a truncated one. Engine.Streaming:
            // ~2x faster than Auto/InMemory for this Unique+Sort+Limit shape
            // (benchmarked on a 700col x 5M file; every other query ties)
            using var distinct = rows
                .Select(Col(column).Cast(DataType.String).Alias("v"))
                .Unique()
                .Sort("v")
                .Limit((uint)limit + 2);
            using var df = distinct.Collect(Engine.Streaming);
            using var batch = df.ToArrow();
            var array = batch.Column(0);

            bool hasBlanks = false;
            var values = new List<string>(batch.Length);
            for (int i = 0; i < batch.Length; i++)
            {
                if (array.IsNull(i))
                    hasBlanks = true;
                else
                    values.Add((string)PolarsTableAdapter.GetCellValue(array, i));
            }

            bool capped = values.Count > limit;
            if (capped)
                values.RemoveRange(limit, values.Count - limit);

            return (values.ToArray(), hasBlanks, capped);
        }, cancellationToken);
    }

    /// <summary>
    /// Indices (0-based, file order) of the rows passing <paramref name="where"/>.
    /// Null when there is no filter (the grid shows everything).
    /// </summary>
    public static async Task<int[]?> GetVisibleRowsAsync(
        string parquetPath,
        Expr? where,
        CancellationToken cancellationToken = default)
    {
        if (where is null)
            return null;

        return await Task.Run(() =>
        {
            using var scan = LazyFrame.ScanParquet(parquetPath);
            using var masked = scan.Select(where.Alias("mask"));
            using var df = masked.Collect();
            using var batch = df.ToArrow();
            var mask = (BooleanArray)batch.Column(0);

            var indices = new List<int>();
            for (int i = 0; i < mask.Length; i++)
            {
                if ((i & 0xFFFF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                // null (blank row in a filtered column without "(Blanks)") counts as false
                if (mask.GetValue(i) == true)
                    indices.Add(i);
            }

            return indices.ToArray();
        }, cancellationToken);
    }

    /// <summary>
    /// How many rows pass <paramref name="where"/>. Without a filter, parquet
    /// answers from its metadata: no data is read.
    /// </summary>
    public static async Task<long> CountRowsAsync(
        string parquetPath,
        Expr? where = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            using var rows = Scan(parquetPath, where);
            using var counted = rows.Select(Len());
            using var df = counted.Collect();
            using var batch = df.ToArrow();
            return Convert.ToInt64(PolarsTableAdapter.GetCellValue(batch.Column(0), 0), CultureInfo.InvariantCulture);
        }, cancellationToken);
    }

    // The parquet's rows passing `where`, or all of them. The filtered plan
    // outlives its source's Dispose (the script chain relies on it too).
    private static LazyFrame Scan(string parquetPath, Expr? where)
    {
        var scan = LazyFrame.ScanParquet(parquetPath);
        if (where is null)
            return scan;
        using (scan)
            return scan.Filter(where);
    }

    /// <summary>
    /// AND across the filtered columns, skipping <paramref name="except"/>;
    /// within a column, its values (or every value but them, with
    /// <see cref="ColumnFilter.Exclude"/>) OR blank when "(Blanks)" is kept.
    /// Values are matched as text, the way <see cref="GetDistinctValuesAsync"/>
    /// lists them. Null when nothing is left to filter.
    /// </summary>
    public static Expr? BuildPredicate(IReadOnlyDictionary<string, ColumnFilter> filters, string? except = null)
    {
        Expr? all = null;
        foreach (var (column, filter) in filters)
        {
            if (column == except)
                continue;

            var text = Col(column).Cast(DataType.String);
            var cond = filter.Exclude
                // the IsNotNull is not redundant: !IsIn of an empty list is true for nulls too,
                // where a list with values gives null and drops them (probe, 1.0.1)
                ? Col(column).IsNotNull() & !text.IsIn(filter.Values)
                : text.IsIn(filter.Values);
            if (filter.IncludeBlanks)
                cond |= Col(column).IsNull();

            all = all is null ? cond : all & cond;
        }
        return all;
    }
}
