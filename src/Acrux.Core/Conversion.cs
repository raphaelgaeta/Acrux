using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Polars.CSharp;

namespace Acrux;

/// <summary>What a conversion wrote, for the lines that tell the person.</summary>
/// <param name="Csv">The CSV's convention; null for a parquet.</param>
/// <param name="LocalZone">Where the zoned columns' times went; null for a parquet.</param>
public sealed record Converted(long Rows, CsvConvention? Csv, int ZonedColumns, string? LocalZone);

/// <summary>A column a --where names that the file doesn't have.</summary>
public sealed class MissingColumnException(string column, IReadOnlyCollection<string> columns)
    : Exception($"No column named {column}")
{
    public string Column { get; } = column;
    public IReadOnlyCollection<string> Columns { get; } = columns;
}

/// <summary>
/// A file written as parquet or as a CSV for Excel, as the other commands read
/// it (types, dates, encoding): the CLI's convert, and the app's --convert, the
/// Explorer's "Convert to..." (design approved 2026-12-15). The CLI runs it
/// here; the app, in this program started again (<see cref="WorkerFlag"/>), so
/// "Stop" stops it at any moment, where a native read or write can't be
/// stopped, and running out of memory takes the worker down, not the window.
/// </summary>
public static class Conversion
{
    /// <summary>The argument that makes the app run a conversion job instead.</summary>
    public const string WorkerFlag = "--convert-job";

    /// <summary>The rows Excel opens: 1,048,576, the header included.</summary>
    public const long ExcelRows = 1_048_575;

    /// <summary>
    /// Writes <paramref name="file"/> (its sheet or table
    /// <paramref name="tableIndex"/>) into <paramref name="export"/>'s work
    /// folder and moves it onto the output. <paramref name="to"/> is "parquet"
    /// or "csv"; <paramref name="where"/>, the rows that pass, compared as text
    /// (rows and values). Refusals throw <see cref="ExportRefusedException"/>
    /// and <see cref="MissingColumnException"/>, before the output is written.
    /// </summary>
    public static async Task<Converted> RunAsync(ExportTarget export, string file, int tableIndex, string to,
        IReadOnlyDictionary<string, ColumnFilter> where, IProgress<string>? progress = null,
        IProgress<double>? fraction = null, CancellationToken cancellationToken = default)
    {
        // The app's own route. An xlsx column that mixes text and numbers
        // still fails in ReadExcel, here as in the app (the header and the
        // types of an xlsx wait for their own design).
        var (parquet, converted) = await DataFrameProvider.EnsureParquetAsync(file, progress, tableIndex, export.WorkFolder, cancellationToken);
        // checked against the schema first: Polars' own error dumps the whole query plan
        if (where.Count > 0 && await DataFrameProvider.GetColumnNamesAsync(parquet, cancellationToken) is var columns
            && where.Keys.FirstOrDefault(c => !columns.Contains(c)) is { } missing)
            throw new MissingColumnException(missing, columns);
        var written = Path.Combine(export.WorkFolder, Path.GetFileName(export.Path));
        if (to == "parquet")
        {
            // without --where, the conversion's own parquet, moved; never the
            // input itself (the CLI refuses it first, with its own words)
            if (where.Count == 0 && !converted)
                throw new ExportRefusedException("the file is parquet already: nothing to convert");
            if (where.Count > 0)
            {
                progress?.Report("Writing parquet...");
                await ParquetExport.WriteAsync(parquet, where, written, export.WorkFolder, cancellationToken);
            }
            var result = where.Count > 0 ? written : parquet;
            long rows = await FilterEngine.CountRowsAsync(result, cancellationToken: cancellationToken);   // metadata only
            export.Commit(result);
            return new Converted(rows, null, 0, null);
        }

        // the parquet is the input itself when it came as parquet: read, never moved
        using (var plan = LazyFrame.ScanParquet(parquet))
            if (CsvExport.UnwritableColumns(plan) is { Length: > 0 } cannot)
                throw new ExportRefusedException($"a CSV can't hold {string.Join(", ", cannot)}; parquet keeps them");
        var convention = CsvConvention.ForThisMachine();
        var zone = CsvExport.LocalZone();
        progress?.Report("Writing CSV...");
        var csv = await CsvExport.WriteInSlicesAsync(parquet, FilterEngine.BuildPredicate(where), written,
            convention, zone, progress, fraction, cancellationToken);
        export.Commit(written);
        return new Converted(csv.Rows, convention, csv.ZonedColumns, zone);
    }

    /// <summary>
    /// The lines that say what a CSV is, for whoever reads it with something
    /// other than Excel or Acrux: the CLI writes them to stderr, the app's
    /// window under the result. None for a parquet.
    /// </summary>
    public static IEnumerable<string> Describe(Converted converted)
    {
        if (converted.Csv is not { } csv)
            yield break;
        yield return $"separated by '{csv.Separator}' with decimal "
            + (csv.DecimalComma ? "comma" : "point") + $", the {csv.CultureName} regional format"
            + (converted.ZonedColumns > 0 ? $"; zoned times in local time ({converted.LocalZone})" : "");
        if (converted.Rows > ExcelRows)
            yield return string.Create(CultureInfo.InvariantCulture,
                $"{converted.Rows:N0} rows: Excel opens only the first {ExcelRows:N0}");
    }

    private sealed record Job(string File, int TableIndex, string To, string Output, string WorkFolder);

    // The worker's stdout, a line per message: the window shows progress and
    // reads the result. Stderr: the error, in one line.
    private const string ProgressLine = "progress\t", FractionLine = "fraction\t", DoneLine = "done\t";

    /// <summary>
    /// <see cref="RunAsync"/> without a filter, in this program started again:
    /// the window's way. Canceling kills the worker and waits for it, so the
    /// caller can delete the work folder once this returns.
    /// </summary>
    public static async Task<Converted> RunInWorkerAsync(ExportTarget export, string file, int tableIndex, string to,
        IProgress<string>? progress = null, IProgress<double>? fraction = null, CancellationToken cancellationToken = default)
    {
        var job = Path.Combine(export.WorkFolder, "convert-job.json");
        await File.WriteAllTextAsync(job, JsonSerializer.Serialize(new Job(file, tableIndex, to, export.Path, export.WorkFolder)),
            cancellationToken);

        var start = ThisProgram(standardOutput: true);
        // UTF-8 both ways (Run): a file name with accents, in an error
        start.StandardOutputEncoding = start.StandardErrorEncoding = Utf8;
        start.ArgumentList.Add(WorkerFlag);
        start.ArgumentList.Add(job);
        using var worker = Process.Start(start) ?? throw new InvalidOperationException("The conversion process didn't start.");
        var said = worker.StandardError.ReadToEndAsync(CancellationToken.None);
        Converted? done = null;
        var reading = Task.Run(async () =>
        {
            while (await worker.StandardOutput.ReadLineAsync() is { } line)
            {
                if (line.StartsWith(ProgressLine, StringComparison.Ordinal))
                    progress?.Report(line[ProgressLine.Length..]);
                else if (line.StartsWith(FractionLine, StringComparison.Ordinal)
                         && double.TryParse(line[FractionLine.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                    fraction?.Report(f);
                else if (line.StartsWith(DoneLine, StringComparison.Ordinal))
                    done = JsonSerializer.Deserialize<Converted>(line[DoneLine.Length..]);
            }
        }, CancellationToken.None);
        try
        {
            await worker.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { worker.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }   // it had just ended
            await worker.WaitForExitAsync(CancellationToken.None);
            await reading;   // its pipe ends with it: nothing reads a disposed process
            throw;
        }
        await reading;

        var message = (await said).Trim();
        if (worker.ExitCode == 2 && message.Length > 0)
            throw new ExportRefusedException(message);
        if (worker.ExitCode == 1 && message.Length > 0)
            throw new IOException(message);   // the worker's own error, already in one line
        if (worker.ExitCode != 0 || done is null)
            throw new IOException($"The conversion process stopped (exit code {worker.ExitCode}); running out of memory is the usual cause."
                + (message.Length > 0 ? $" It said: {message.Split('\n')[^1].Trim()}" : ""));
        return done;
    }

    /// <summary>The worker's side: runs a job file; 0, 1 (an error) or 2 (refused), with the reason on stderr.</summary>
    public static int Run(string jobFile)
    {
        // the pipes themselves, in UTF-8: the app has no console whose code page to set
        using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8);
        using var errors = new StreamWriter(Console.OpenStandardError(), Utf8) { AutoFlush = true };
        try
        {
            var job = JsonSerializer.Deserialize<Job>(File.ReadAllText(jobFile))
                ?? throw new InvalidDataException($"Empty conversion job: {jobFile}");
            var progress = new SyncProgress<string>(m => { output.WriteLine(ProgressLine + m.ReplaceLineEndings(" ")); output.Flush(); });
            var fraction = new SyncProgress<double>(f =>
            {
                output.WriteLine(FractionLine + f.ToString("R", CultureInfo.InvariantCulture));
                output.Flush();
            });
            var converted = RunAsync(ExportTarget.Attach(job.Output, job.WorkFolder), job.File, job.TableIndex, job.To,
                new Dictionary<string, ColumnFilter>(), progress, fraction).GetAwaiter().GetResult();
            output.WriteLine(DoneLine + JsonSerializer.Serialize(converted));
            output.Flush();
            return 0;
        }
        catch (ExportRefusedException refused)
        {
            errors.WriteLine(refused.Message);
            return 2;
        }
        catch (Exception ex)
        {
            errors.WriteLine(Environment.GetEnvironmentVariable("ACRUX_DEBUG") == "1" ? ex.ToString() : PolarsErrors.Brief(ex));
            return 1;
        }
    }

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// This program again, with no window: its own executable, or the dotnet
    /// host and its DLL (`dotnet Acrux.Cli.dll`). Stderr always redirected.
    /// </summary>
    internal static ProcessStartInfo ThisProgram(bool standardOutput = false)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("This program's path is unknown.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = standardOutput,
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && Assembly.GetEntryAssembly()?.Location is { Length: > 0 } dll)
            start.ArgumentList.Add(dll);
        return start;
    }

    // Progress<T> posts to a thread pool with no order between reports; the
    // worker writes each line where it is reported
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
