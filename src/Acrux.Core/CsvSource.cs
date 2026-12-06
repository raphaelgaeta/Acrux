using Polars.CSharp;
namespace Acrux;

/// <summary>
/// How a CSV is read, apart from where it goes: the encoding, the header and
/// the separator, the decimal convention, and a type sample that is retried
/// larger when it guessed wrong. <see cref="DataFrameProvider.EnsureParquetAsync"/>
/// writes it to a temporary parquet; a conversion can write it anywhere
/// (design approved 2026-12-05: the block lived inside EnsureParquetAsync,
/// and a second destination had to repeat it).
///
/// What it hands out is a plan, never a DataFrame: a DataFrame would hold the
/// whole CSV in memory, and the plan streams (ScanCsv → Sink…). The plan is
/// only seen inside <see cref="Write"/>, because a type the sample got wrong
/// fails when the plan runs, in the sink: the retry has to wrap the write.
/// </summary>
public sealed class CsvSource : IDisposable
{
    // CSV type-inference samples. Polars' default (100 rows) misfires easily
    // (an int column turning float at row 200 → "could not parse"); 10k costs
    // ~hundreds of ms on a 100 MB CSV (measured). If it still misfires, retry
    // with 1M — expensive (~15 s/100 MB) but only paid when needed.
    // Do NOT use ulong.MaxValue: native "capacity overflow" (validated).
    private const ulong InferSchemaRows = 10_000;
    private const ulong InferSchemaRowsRetry = 1_000_000;

    private static readonly char[] CsvSeparators = [';', ',', '\t'];

    private readonly string _utf8Path;   // what Polars reads: the file, or a UTF-8 copy of it
    private readonly bool _isCopy;
    private readonly ulong _skipRows;

    private CsvSource(string utf8Path, bool isCopy, CsvLayout layout)
    {
        _utf8Path = utf8Path;
        _isCopy = isCopy;
        _skipRows = layout.SkipRows;
        Separator = layout.Separator;
        DecimalComma = DetectDecimalComma(layout.DataLines, layout.Separator);
    }

    /// <summary>What separates the fields.</summary>
    public char Separator { get; }

    /// <summary>Whether decimals are written with a comma; a retry can flip it.</summary>
    public bool DecimalComma { get; private set; }

    /// <summary>
    /// Reads how the CSV is laid out, from its first lines. A file that isn't
    /// UTF-8 is copied as UTF-8 into <paramref name="workDir"/> first, and the
    /// copy lives until <see cref="Dispose"/>.
    /// </summary>
    public static CsvSource Open(string path, string workDir)
    {
        // Polars' CSV reader requires strict UTF-8. Excel's plain "CSV"
        // save uses Windows-1252 (ç/ã → "invalid utf-8 sequence"), and
        // CsvEncoding.LossyUTF8 would read it but destroys accents
        // (probe-validated) — so transcode to a temporary UTF-8 CSV instead.
        var utf8Path = IsValidUtf8(path) ? path : TranscodeToUtf8(path, workDir);
        try
        {
            return new CsvSource(utf8Path, !ReferenceEquals(utf8Path, path), SniffCsv(utf8Path));
        }
        catch
        {
            if (!ReferenceEquals(utf8Path, path))
                File.Delete(utf8Path);
            throw;
        }
    }

    /// <summary>
    /// Runs <paramref name="write"/> over the CSV's plan, which writes it to
    /// <paramref name="output"/> (the second argument). When the type sample
    /// got a column wrong, <paramref name="output"/> is deleted and the write
    /// runs once more over a larger sample. A write that still fails deletes
    /// <paramref name="output"/> and throws an <see cref="InvalidDataException"/>
    /// that names the separator, with the Polars error in one line.
    /// </summary>
    public void Write(string output, Action<LazyFrame, string> write, IProgress<string>? progress = null)
    {
        try
        {
            try
            {
                Run(output, write, InferSchemaRows);
            }
            catch (Exception ex) when (
                (ex.Message.Contains("could not parse") || ex.Message.Contains("invalid primitive value"))
                && !ex.Message.Contains("invalid csv file"))   // a broken row: a bigger sample won't mend it
            {
                // The sample got a type wrong (e.g. an int column that turns
                // float later) — retry with a much larger sample. The failed
                // value comes in the message: if it contradicts the chosen
                // decimal convention (e.g. `8.1` with decimalComma on), flip
                // it — otherwise the column would silently become a string.
                var offender = System.Text.RegularExpressions.Regex
                    .Match(ex.Message, "could not parse `\"?([^`\"]+)\"?`").Groups[1].Value;
                if (DecimalComma && System.Text.RegularExpressions.Regex.IsMatch(offender, @"^-?\d+\.\d+$"))
                    DecimalComma = false;
                else if (!DecimalComma && System.Text.RegularExpressions.Regex.IsMatch(offender, @"^-?\d+,\d+$"))
                    DecimalComma = true;

                progress?.Report("Refining CSV types (larger sample)...");
                Run(output, write, InferSchemaRowsRetry);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // which separator was used says most about a CSV that won't read
            throw new InvalidDataException(
                $"Reading as CSV separated by {SeparatorName(Separator)}: {PolarsErrors.Brief(ex)}", ex);
        }
    }

    /// <summary>Deletes the UTF-8 copy, if one was made.</summary>
    public void Dispose()
    {
        if (_isCopy)
            File.Delete(_utf8Path);
    }

    private void Run(string output, Action<LazyFrame, string> write, ulong inferRows)
    {
        try
        {
            // tryParseDates off: Polars' inference always reads 01/02/2026 as day/month,
            // so a US file turned January 2 into February 1 silently (tested).
            // TextDates converts dates afterwards, only when unambiguous.
            using var lf = LazyFrame.ScanCsv(
                _utf8Path, separator: Separator, skipRows: _skipRows, decimalComma: DecimalComma,
                tryParseDates: false, inferSchemaLength: inferRows);
            write(lf, output);
        }
        catch
        {
            // a failed sink can leave a partial/empty file behind (the
            // native layer attempts an eager-write fallback before throwing).
            // A cleanup that fails must not hide why the write failed: with a
            // folder for output, File.Delete throws UnauthorizedAccessException,
            // and its "Access to the path is denied" took the sink's place.
            try { File.Delete(output); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>How a CSV is laid out, from its first lines.</summary>
    /// <param name="Separator">What separates the fields.</param>
    /// <param name="SkipRows">The lines before the header that Polars must be told to skip.</param>
    /// <param name="DataLines">The first lines after the header, blank ones left out.</param>
    private readonly record struct CsvLayout(char Separator, ulong SkipRows, string[] DataLines);

    /// <summary>
    /// Finds the header and the separator. Lines are split on \n, as Polars
    /// splits them.
    /// - Empty lines at the top: Polars skips them itself (probe, 1.0.1), so
    ///   they are not in <see cref="CsvLayout.SkipRows"/>. Until 2026-12 the
    ///   separator was counted on the first line: empty there, it fell to ',',
    ///   and a file separated by ';' was read as one column ("Field … is not
    ///   properly escaped", from a user's file).
    /// - Excel's "sep=;" line names the separator; it and any line of spaces
    ///   are skipped (Polars takes a line of spaces for the header).
    /// - Otherwise, the candidate that splits the header and the lines after
    ///   it, outside quotes, into the same number of fields, more than one:
    ///   commas inside header names don't sway it.
    /// </summary>
    private static CsvLayout SniffCsv(string path)
    {
        var lines = FirstLines(path);
        int i = 0;
        while (i < lines.Count && lines[i].Length == 0)
            i++;
        int polarsSkips = i;
        char? named = null;
        for (; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 5 && named is null && line.StartsWith("sep=", StringComparison.OrdinalIgnoreCase))
                named = line[4];
            else if (line.Length > 0)
                break;
        }
        string header = i < lines.Count ? lines[i] : "";
        var data = lines.Skip(i + 1).Where(l => l.Trim().Length > 0).Take(200).ToArray();
        return new(named ?? PickSeparator(header, data), (ulong)(i - polarsSkips), data);
    }

    /// <summary>The separator whose field count on the header the most of the next 20 lines repeat; ties go to more fields.</summary>
    private static char PickSeparator(string header, string[] data)
    {
        char best = ',';
        int bestScore = -1, bestFields = 1;
        foreach (var separator in CsvSeparators)
        {
            int fields = CountFields(header, separator);
            if (fields < 2)
                continue;
            int score = data.Take(20).Count(line => CountFields(line, separator) == fields);
            if (score > bestScore || (score == bestScore && fields > bestFields))
                (best, bestScore, bestFields) = (separator, score, fields);
        }
        return best;
    }

    /// <summary>Fields on one line, separators inside quotes left out (a doubled quote toggles twice).</summary>
    private static int CountFields(string line, char separator)
    {
        int fields = 1;
        bool quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
                quoted = !quoted;
            else if (c == separator && !quoted)
                fields++;
        }
        return fields;
    }

    /// <summary>The first lines of the file, up to 1 MB of text, split on \n with the \r of \r\n dropped.</summary>
    private static List<string> FirstLines(string path)
    {
        using var reader = new StreamReader(path, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[1 << 20];
        int read = reader.ReadBlock(buffer, 0, buffer.Length);
        var lines = new string(buffer, 0, read).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (read == buffer.Length && lines.Count > 1)
            lines.RemoveAt(lines.Count - 1);   // cut by the buffer
        return lines;
    }

    private static string SeparatorName(char separator) => separator == '\t' ? "tabs" : $"'{separator}'";

    /// <summary>
    /// Sniffs the decimal convention from the data (don't infer it from the
    /// separator: `;` files with dot decimals exist — and with the wrong
    /// decimalComma the column becomes a string SILENTLY). Counts "12,34" vs
    /// "12.34" fields over the sampled lines; majority wins, ties fall back to the
    /// separator convention (`;` → comma). A `,` separator can't carry unquoted
    /// decimal commas → always false.
    /// </summary>
    private static bool DetectDecimalComma(string[] dataLines, char separator)
    {
        if (separator == ',')
            return false;

        int comma = 0, dot = 0;
        foreach (var line in dataLines)
        {
            foreach (var field in line.Split(separator))
            {
                var f = field.Trim().Trim('"');
                if (System.Text.RegularExpressions.Regex.IsMatch(f, @"^-?\d+,\d+$"))
                    comma++;
                else if (System.Text.RegularExpressions.Regex.IsMatch(f, @"^-?\d+\.\d+$"))
                    dot++;
            }
        }

        if (comma != dot)
            return comma > dot;
        return separator == ';';
    }

    /// <summary>
    /// Validates a sample of the file as UTF-8 (4 MB is plenty: the first
    /// cp1252 accent already fails). Backs off up to 3 bytes at the end of the
    /// sample so a multi-byte char cut at the boundary isn't misjudged.
    /// </summary>
    private static bool IsValidUtf8(string path)
    {
        using var fs = File.OpenRead(path);
        var buffer = new byte[Math.Min(4 * 1024 * 1024, fs.Length)];
        int len = fs.Read(buffer, 0, buffer.Length);

        if (len == buffer.Length && len > 3)
        {
            int end = len;
            while (end > 0 && (buffer[end - 1] & 0b1100_0000) == 0b1000_0000)
                end--;                        // continuation bytes of a cut char
            if (end > 0 && buffer[end - 1] >= 0b1100_0000)
                end--;                        // the cut char's lead byte
            len = end;
        }

        return System.Text.Unicode.Utf8.IsValid(buffer.AsSpan(0, len));
    }

    /// <summary>
    /// Rewrites the CSV as UTF-8, streaming. UTF-16 BOMs are honored by the
    /// StreamReader; without a BOM, assumes Windows-1252 (Excel's "ANSI").
    /// </summary>
    private static string TranscodeToUtf8(string path, string tempDir)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var fallback = System.Text.Encoding.GetEncoding(1252);

        var temp = Path.Combine(tempDir, $"{Path.GetFileNameWithoutExtension(path)}_pid{Environment.ProcessId}_{Guid.NewGuid():N}_utf8.csv");
        using var reader = new StreamReader(path, fallback, detectEncodingFromByteOrderMarks: true);
        using var writer = new StreamWriter(temp, append: false, new System.Text.UTF8Encoding(false));

        var buffer = new char[64 * 1024];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            writer.Write(buffer, 0, read);
        return temp;
    }
}
