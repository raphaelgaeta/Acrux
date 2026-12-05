using System.Text.RegularExpressions;

namespace Acrux;

/// <summary>
/// Polars errors for people. When a query fails to resolve (a missing column,
/// a type that doesn't fit), Polars appends the plan it had resolved so far,
/// starting with "Resolved plan until failure:". The one line that says what
/// went wrong ends up above a plan that can list every selected column (seen
/// in the C# terminal, 2026-11-10). Format checked on Polars.NET 1.0.1 for
/// select, filter and group_by on a missing column, and str + int.
/// </summary>
public static class PolarsErrors
{
    private const string PlanMarker = "\n\nResolved plan until failure";
    private const string CsvHints = "\n\nYou might want to try:";
    private const string CsvOriginal = "Original error: ```";

    /// <summary>
    /// The message without the plan Polars appends, and a CSV parse error in
    /// one line (<see cref="CsvBrief"/>); any other message as is.
    /// </summary>
    public static string Brief(Exception ex)
    {
        var message = ex.Message;
        int plan = message.IndexOf(PlanMarker, StringComparison.Ordinal);
        if (plan >= 0)
            return message[..plan];
        return message.StartsWith("could not parse `", StringComparison.Ordinal) && message.Contains(CsvHints, StringComparison.Ordinal)
            ? CsvBrief(message)
            : message;
    }

    /// <summary>
    /// A CSV that Polars' parser stopped on comes as its first line (the value,
    /// the type, the column), the offset in bytes, hints for Python's
    /// read_csv (infer_schema_length, schema_overrides, null_values: none of
    /// them an Acrux setting) and the parser's own error between ```. Kept:
    /// the first line and the parser's error, in one line, with long quotes
    /// cut. A row read as one field came three times, ~300 characters each
    /// (seen on a user's file, 2026-12; format checked on 1.0.1).
    /// </summary>
    private static string CsvBrief(string message)
    {
        // the value can hold line breaks: a stray quote makes the parser read on into the next rows
        int offset = message.IndexOf("\n\nThe current offset", StringComparison.Ordinal);
        string brief = message[..(offset >= 0 ? offset : message.IndexOf(CsvHints, StringComparison.Ordinal))];
        int start = message.IndexOf(CsvOriginal, StringComparison.Ordinal);
        if (start >= 0)
        {
            start += CsvOriginal.Length;
            int end = message.IndexOf("```", start, StringComparison.Ordinal);
            brief += "\n\n" + message[start..(end < 0 ? message.Length : end)].Trim();
        }
        // every `…` in turn, short ones too, so each closing ` pairs with its own opening one
        brief = Regex.Replace(brief, "`([^`]*)`", m => $"`{Cut(m.Groups[1].Value)}`");
        brief = Regex.Replace(brief, @"column '([^\n]*)' \(column number", m => $"column '{Cut(m.Groups[1].Value)}' (column number");
        return Regex.Replace(brief, @"\s*\n\s*", ": ");
    }

    private static string Cut(string text)
    {
        text = text.Replace("\r\n", "↵").Replace('\n', '↵');
        return text.Length <= 60 ? text : text[..60] + "…";
    }

    /// <summary>What a window shows: <see cref="Brief"/>, or with ACRUX_DEBUG=1 the whole exception.</summary>
    public static string Describe(Exception ex) =>
        Environment.GetEnvironmentVariable("ACRUX_DEBUG") == "1" ? ex.ToString() : Brief(ex);
}
