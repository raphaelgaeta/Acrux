using System.Globalization;
using Polars.CSharp;
using static Polars.CSharp.Polars;
namespace Acrux;

/// <summary>
/// The separator and the decimal a spreadsheet on this machine expects: the
/// list separator and decimal of the regional format, the ones Excel uses to
/// split a CSV opened with a double click (design approved 2026-12-06). Excel
/// in Portuguese wants ';' and a decimal comma; in English, ',' and a point.
/// No one separator opens in columns everywhere.
/// </summary>
public sealed record CsvConvention(char Separator, bool DecimalComma, string CultureName)
{
    public static CsvConvention ForThisMachine() => From(NumberCulture());

    public static CsvConvention From(CultureInfo culture)
    {
        var decimalSeparator = culture.NumberFormat.NumberDecimalSeparator;
        bool decimalComma = decimalSeparator == ",";
        var list = culture.TextInfo.ListSeparator;
        // a list separator that can't split this file falls back to the usual pair
        char separator = list.Length == 1 && list != decimalSeparator && list[0] is not ('"' or '\r' or '\n')
            ? list[0]
            : decimalComma ? ';' : ',';
        return new(separator, decimalComma, culture.Name.Length > 0 ? culture.Name : "invariant");
    }

    // Windows: the regional format, which .NET reads as the current culture
    // (the keyboard and the display language don't count). Linux: .NET takes
    // LC_ALL, then LC_MESSAGES, then LANG, so "English, with Brazilian
    // formats" (LANG=en_US with LC_NUMERIC=pt_BR, as GNOME writes it) would
    // come out American; numbers follow LC_NUMERIC, as POSIX has it (measured).
    static CultureInfo NumberCulture()
    {
        if (OperatingSystem.IsWindows())
            return CultureInfo.CurrentCulture;
        foreach (var variable in new[] { "LC_ALL", "LC_NUMERIC", "LANG" })
        {
            var value = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrEmpty(value))   // an empty LC_ALL counts as unset, as in POSIX
                return FromPosix(value);
        }
        return CultureInfo.CurrentCulture;
    }

    // "pt_BR.UTF-8@euro" → pt-BR; C, POSIX and unknown names → invariant
    static CultureInfo FromPosix(string locale)
    {
        var name = locale.Split('.', '@')[0].Replace('_', '-');
        if (name is "" or "C" or "POSIX")
            return CultureInfo.InvariantCulture;
        try { return CultureInfo.GetCultureInfo(name, predefinedOnly: true); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}

/// <summary>
/// A plan written as CSV for the spreadsheet of whoever is at this machine
/// (design approved 2026-12-06): the <see cref="CsvConvention"/>'s separator
/// and decimal; UTF-8 with BOM (without it, Excel reads the accents as
/// cp1252); dates as yyyy-MM-dd and yyyy-MM-dd HH:mm:ss, with the fraction of
/// a second only when there is one (Excel takes these as dates, not ISO's "T"
/// nor an offset; pandas, Polars and DuckDB read them too); zoned times in
/// local time, since Excel keeps no zone; quotes only where needed, nulls
/// empty. Streaming, from a plan: the app can export a filtered view with it.
/// </summary>
/// <summary>What a CSV export wrote: its rows, and how many zoned columns went to local time.</summary>
public sealed record CsvWritten(long Rows, int ZonedColumns);

public static class CsvExport
{
    // SinkCsv refuses these: "cannot be written to CSV", "does not support nested data" (probe)
    static readonly DataTypeKind[] Unwritable =
        [DataTypeKind.Binary, DataTypeKind.List, DataTypeKind.Array, DataTypeKind.Struct, DataTypeKind.Duration];

    /// <summary>The columns of a parquet a CSV can't hold, as "name (type)".</summary>
    public static string[] UnwritableColumns(string parquet)
    {
        using var plan = LazyFrame.ScanParquet(parquet);
        return UnwritableColumns(plan);
    }

    /// <summary>The columns a CSV can't hold, as "name (type)".</summary>
    public static string[] UnwritableColumns(LazyFrame plan) =>
        [.. plan.Schema.ToList().Where(c => Unwritable.Contains(c.Item2.Kind)).Select(c => $"{c.Item1} ({c.Item2})")];

    // Decoded data per slice of WriteInSlicesAsync, by the column cache's estimate
    const long SliceBytes = 512L << 20;

    /// <summary>
    /// Writes a parquet's rows (those passing <paramref name="filter"/>) to
    /// <paramref name="output"/>, with the memory bounded whatever the file's
    /// width: one slice of rows at a time, each written on the end of the
    /// file. In one plan, Polars decodes a block of rows per thread, every
    /// column at once: on a 700-column file, 32 threads passed 8 GB and died,
    /// while slices of 200,000 rows peaked at 1.6 GB, whatever the thread
    /// count (probe, 2026-12-06). When the rows that pass fit in one slice,
    /// one plan: a slice is cut before the filter, so every column of it is
    /// decoded (1,175 rows of that file: 1.5 GB in slices, 0.4 in one plan).
    /// </summary>
    public static async Task<CsvWritten> WriteInSlicesAsync(string parquet, Expr? filter, string output,
        CsvConvention convention, string localZone, IProgress<string>? progress = null, IProgress<double>? fraction = null,
        CancellationToken cancellationToken = default)
    {
        long rows = await FilterEngine.CountRowsAsync(parquet, cancellationToken: cancellationToken);   // metadata only
        // the filter's columns alone (0.3 s on that file)
        long kept = filter is null ? rows : await FilterEngine.CountRowsAsync(parquet, filter, cancellationToken);
        long rowBytes;
        using (var schema = LazyFrame.ScanParquet(parquet))
            rowBytes = Math.Max(1, schema.Schema.ToArrowSchema().FieldsList.Sum(f => ColumnCache.Estimate(f.DataType, 1024)) / 1024);
        // ACRUX_CSV_SLICE_ROWS is for the smoke test, whose files are too small to slice
        uint slice = uint.TryParse(Environment.GetEnvironmentVariable("ACRUX_CSV_SLICE_ROWS"), out var forced) && forced > 0
            ? forced
            : (uint)Math.Clamp(SliceBytes / rowBytes, 10_000, 10_000_000);

        if (kept <= slice)
        {
            int zone = await Task.Run(() =>
            {
                using var scan = LazyFrame.ScanParquet(parquet);
                using var filtered = filter is null ? null : scan.Filter(filter);
                return Write(filtered ?? scan, output, convention, localZone);
            }, cancellationToken);
            return new CsvWritten(kept, zone);
        }

        // Polars.NET 1.0.1 writes only to a path: each slice goes to a file of
        // its own, then on the end of the output
        var part = output + ".slice";
        int zoned = 0;
        await using (var file = File.Create(output))
        {
            // once even with no rows: the header
            for (long offset = 0; offset == 0 || offset < rows; offset += slice)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (rows > slice)
                {
                    progress?.Report(string.Create(CultureInfo.InvariantCulture,
                        $"Writing CSV: row {offset:N0} of {rows:N0}..."));
                    fraction?.Report((double)offset / rows);
                }
                bool start = offset == 0;
                zoned = await Task.Run(() =>
                {
                    using var scan = LazyFrame.ScanParquet(parquet);
                    using var sliced = scan.Slice(offset, slice);
                    using var filtered = filter is null ? null : sliced.Filter(filter);
                    return Write(filtered ?? sliced, part, convention, localZone, start);
                }, cancellationToken);
                await using (var written = File.OpenRead(part))
                    await written.CopyToAsync(file, cancellationToken);
                File.Delete(part);
            }
        }
        return new CsvWritten(kept, zoned);
    }

    /// <summary>
    /// Writes the plan to <paramref name="output"/> (any extension). Returns how
    /// many zoned columns went to <paramref name="localZone"/>'s wall time.
    /// Without <paramref name="start"/>, no BOM and no header: a slice that
    /// goes on the end of another.
    /// </summary>
    public static int Write(LazyFrame plan, string output, CsvConvention convention, string localZone, bool start = true)
    {
        // SinkCsv writes a zoned time in the column's own zone: each one is moved to the local zone first
        var zoned = plan.Schema.ToList()
            .Where(c => c.Item2.Kind == DataTypeKind.Datetime && !string.IsNullOrEmpty(c.Item2.TimeZone))
            .Select(c => Col(c.Item1).Dt.ConvertTimeZone(localZone).Dt.ReplaceTimeZone(null!))
            .ToArray();
        using var local = zoned.Length > 0 ? plan.WithColumns(zoned) : null;

        (local ?? plan).SinkCsv(output, includeHeader: start, includeBom: start, separator: convention.Separator, decimalComma: convention.DecimalComma,
            // = quotes only where needed: Polars.NET 1.0.1 swaps Necessary and Always
            // (Necessary quotes every field, and a null comes out as "", an empty
            // text). Fixed in 1.1.0: switch to Necessary when upgrading.
            quoteStyle: QuoteStyle.Always,
            dateFormat: "%Y-%m-%d", datetimeFormat: "%Y-%m-%d %H:%M:%S%.f", timeFormat: "%H:%M:%S%.f",
            checkExtension: false);
        return zoned.Length;
    }

    /// <summary>
    /// This machine's zone as Polars names it (IANA): Windows names its zones
    /// its own way. A zone with no IANA name falls back to UTC.
    /// </summary>
    public static string LocalZone()
    {
        var local = TimeZoneInfo.Local;
        if (local.HasIanaId)
            return local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : "UTC";
    }
}
