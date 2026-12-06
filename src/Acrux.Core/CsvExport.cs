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
public static class CsvExport
{
    // SinkCsv refuses these: "cannot be written to CSV", "does not support nested data" (probe)
    static readonly DataTypeKind[] Unwritable =
        [DataTypeKind.Binary, DataTypeKind.List, DataTypeKind.Array, DataTypeKind.Struct, DataTypeKind.Duration];

    /// <summary>The columns a CSV can't hold, as "name (type)".</summary>
    public static string[] UnwritableColumns(LazyFrame plan) =>
        [.. plan.Schema.ToList().Where(c => Unwritable.Contains(c.Item2.Kind)).Select(c => $"{c.Item1} ({c.Item2})")];

    /// <summary>
    /// Writes the plan to <paramref name="output"/> (any extension). Returns how
    /// many zoned columns went to <paramref name="localZone"/>'s wall time.
    /// </summary>
    public static int Write(LazyFrame plan, string output, CsvConvention convention, string localZone)
    {
        // SinkCsv writes a zoned time in the column's own zone: each one is moved to the local zone first
        var zoned = plan.Schema.ToList()
            .Where(c => c.Item2.Kind == DataTypeKind.Datetime && !string.IsNullOrEmpty(c.Item2.TimeZone))
            .Select(c => Col(c.Item1).Dt.ConvertTimeZone(localZone).Dt.ReplaceTimeZone(null!))
            .ToArray();
        using var local = zoned.Length > 0 ? plan.WithColumns(zoned) : null;

        (local ?? plan).SinkCsv(output, includeBom: true, separator: convention.Separator, decimalComma: convention.DecimalComma,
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
