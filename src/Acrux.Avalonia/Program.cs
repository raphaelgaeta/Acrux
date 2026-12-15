using Avalonia;

namespace Acrux;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // first of all: glibc makes an arena when a thread first allocates
        NativeHeap.LimitArenas();
        // the filter window's export to parquet runs in this program started
        // again, with no window (ParquetExport)
        if (args is [ParquetExport.WorkerFlag, var job])
            Environment.Exit(ParquetExport.Run(job));
        // and the conversion window's conversion (Conversion.RunInWorkerAsync)
        if (args is [Conversion.WorkerFlag, var conversion])
            Environment.Exit(Conversion.Run(conversion));

        // leftovers from previous runs killed before their cleanup
        DataFrameProvider.CleanStaleTempFiles();
        // --filter <file>: the filter window alone, without the grid (the
        // Explorer's "Filter...", the CLI's open gui --filter). Otherwise a
        // file opened from the file manager arrives as the first argument. A
        // path that doesn't exist still goes through: the load shows the error.
        if (args is ["--filter", var file])
        {
            App.Mode = AppMode.Filter;
            App.FileToOpen = file;
        }
        // --convert csv|parquet <file>: the conversion window (the Explorer's
        // "Convert to..."), which writes next to the file
        else if (args is ["--convert", var to, var source] && to is "csv" or "parquet")
        {
            App.Mode = AppMode.Convert;
            App.ConvertTo = to;
            App.FileToOpen = source;
        }
        else
            App.FileToOpen = args.FirstOrDefault();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // Guaranteed exit, as in the WinForms app: Polars' threads (rayon) and
        // Roslyn's may hold the process after the last window closes.
        Environment.Exit(0);
    }

    // Avalonia's designer looks for this method by name
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect()
#if DEBUG
        .WithDeveloperTools()   // F12; the package is referenced in Debug only (csproj)
#endif
        ;
}
