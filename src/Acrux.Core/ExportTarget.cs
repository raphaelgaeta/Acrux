namespace Acrux;

/// <summary>
/// Refused before anything is written, with the reason for the person: the
/// CLI answers it as a usage error (exit 2), the window app in a dialog.
/// </summary>
public sealed class ExportRefusedException(string message) : Exception(message);

/// <summary>
/// A file written whole or not at all (the CLI's convert, the filter window's
/// export): into a work folder next to it (<c>&lt;output&gt;.partial</c>), moved
/// onto it only when complete. A write that fails or is stopped leaves the
/// file that was there, and never one that looks finished. The folder also
/// holds the conversion's own temporaries on the output's disk: on Fedora,
/// /tmp is tmpfs, i.e. memory. Dispose deletes it.
/// </summary>
public sealed class ExportTarget : IDisposable
{
    /// <summary>The output, as a full path.</summary>
    public string Path { get; }

    /// <summary>The work folder: what is written goes here first.</summary>
    public string WorkFolder { get; }

    private ExportTarget(string path, string work)
    {
        Path = path;
        WorkFolder = work;
    }

    /// <summary>
    /// Checks the output against the input and creates the work folder.
    /// <paramref name="extension"/> only names the file a refusal suggests.
    /// </summary>
    public static ExportTarget Create(string input, string output, string extension)
    {
        var target = System.IO.Path.GetFullPath(output);
        var sameName = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(target, System.IO.Path.GetFullPath(input), sameName))
            throw new ExportRefusedException("the output is the input file: the conversion would write over the file it reads");
        if (Directory.Exists(target))
            throw new ExportRefusedException("the output is a folder; name the file, e.g. "
                + System.IO.Path.Combine(output, System.IO.Path.GetFileNameWithoutExtension(input) + "." + extension));
        var folder = System.IO.Path.GetDirectoryName(target)!;
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"The output's folder doesn't exist: {folder}");

        var work = target + ".partial";
        if (System.IO.Path.Exists(work))
            throw new IOException($"{work} is in the way: another conversion to this file is running, or one was stopped. Delete it and try again.");
        Directory.CreateDirectory(work);
        return new ExportTarget(target, work);
    }

    /// <summary>
    /// The target another process created (<see cref="Conversion.RunInWorkerAsync"/>):
    /// the worker writes into its folder and commits; the creator deletes it.
    /// </summary>
    internal static ExportTarget Attach(string path, string work) => new(path, work);

    /// <summary>Moves a finished file from the work folder onto the output.</summary>
    public void Commit(string written) => File.Move(written, Path, overwrite: true);

    /// <summary>Best effort: a file the native writer still holds stays (Windows).</summary>
    public void Dispose()
    {
        try { Directory.Delete(WorkFolder, recursive: true); }
        catch (IOException) { }                  // gone already, or a file still open (Windows)
        catch (UnauthorizedAccessException) { }
    }
}
