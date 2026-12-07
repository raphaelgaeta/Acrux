using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Polars.CSharp;

namespace Acrux;

/// <summary>
/// A parquet's rows that pass the filters, written as parquet in a process of
/// its own with 2 Polars threads (design approved 2026-12-06). In one plan,
/// Polars decodes a block of rows per thread, every column at once: on a
/// 700-column file, 32 threads passed 8 GB and died, 4 threads peaked at
/// 3.5 GB and 2 at 2.1 GB (probe, 2026-12-06). The thread count is fixed for
/// a whole process when Polars starts, and the app's grid wants every thread,
/// so the write runs in this same program started again (<see cref="WorkerFlag"/>).
/// Written in slices instead, the pieces fit, but joining them into one file
/// died the same way. A process also stops for real when canceled, where a
/// native write can't be stopped, and if it runs out of memory the program
/// that started it stays up.
/// </summary>
public static class ParquetExport
{
    /// <summary>The argument that makes the app or the CLI run a job file instead.</summary>
    public const string WorkerFlag = "--export-job";

    private const string Threads = "2";

    private sealed record Job(string Parquet, string Output, JobFilter[] Filters);
    private sealed record JobFilter(string Column, string[] Values, bool IncludeBlanks, bool Exclude);

    /// <summary>
    /// Writes to <paramref name="output"/> the rows of <paramref name="parquet"/>
    /// that pass <paramref name="filters"/>; with no filter, a copy. The job
    /// file goes in <paramref name="workFolder"/> (the export's).
    /// </summary>
    public static async Task WriteAsync(string parquet, IReadOnlyDictionary<string, ColumnFilter> filters, string output,
        string workFolder, CancellationToken cancellationToken = default)
    {
        if (filters.Count == 0)
        {
            await using var from = File.OpenRead(parquet);
            await using var to = File.Create(output);
            await from.CopyToAsync(to, cancellationToken);
            return;
        }

        // a file, not the command line: an "all but these" filter can hold 10,000 values
        var job = Path.Combine(workFolder, "export-job.json");
        await File.WriteAllTextAsync(job, JsonSerializer.Serialize(new Job(parquet, output,
            [.. filters.Select(f => new JobFilter(f.Key, [.. f.Value.Values], f.Value.IncludeBlanks, f.Value.Exclude))])),
            cancellationToken);

        var start = ThisProgram();
        start.ArgumentList.Add(WorkerFlag);
        start.ArgumentList.Add(job);
        start.Environment["POLARS_MAX_THREADS"] = Threads;
        using var worker = Process.Start(start) ?? throw new InvalidOperationException("The export process didn't start.");
        var said = worker.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await worker.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { worker.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }   // it had just ended
            await worker.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        var message = (await said).Trim();
        if (worker.ExitCode == 1 && message.Length > 0)
            throw new IOException(message);   // the worker's own error, already in one line
        if (worker.ExitCode != 0)
            throw new IOException($"The export process stopped (exit code {worker.ExitCode}); running out of memory is the usual cause."
                + (message.Length > 0 ? $" It said: {message.Split('\n')[^1].Trim()}" : ""));
    }

    /// <summary>The worker's side: runs a job file and returns the exit code (1 with the error on stderr).</summary>
    public static int Run(string jobFile)
    {
        try
        {
            var job = JsonSerializer.Deserialize<Job>(File.ReadAllText(jobFile))
                ?? throw new InvalidDataException($"Empty export job: {jobFile}");
            var filters = job.Filters.ToDictionary(f => f.Column,
                f => new ColumnFilter(f.Values.ToHashSet(), f.IncludeBlanks, f.Exclude));
            using var scan = LazyFrame.ScanParquet(job.Parquet);
            using var plan = scan.Filter(FilterEngine.BuildPredicate(filters)!);
            plan.SinkParquet(job.Output);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(Environment.GetEnvironmentVariable("ACRUX_DEBUG") == "1" ? ex.ToString() : PolarsErrors.Brief(ex));
            return 1;
        }
    }

    // This program again: its own executable, or the dotnet host and its DLL
    // (`dotnet Acrux.Cli.dll`)
    private static ProcessStartInfo ThisProgram()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("This program's path is unknown.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && Assembly.GetEntryAssembly()?.Location is { Length: > 0 } dll)
            start.ArgumentList.Add(dll);
        return start;
    }
}
