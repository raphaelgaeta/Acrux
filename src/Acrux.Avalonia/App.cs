using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Acrux;

/// <summary>Which window the app opens with.</summary>
internal enum AppMode
{
    /// <summary>The grid: a double click, "Open with", the CLI's open gui.</summary>
    Grid,
    /// <summary>The filter window alone (--filter): the grid only on "Open in Acrux".</summary>
    Filter,
    /// <summary>The conversion window (--convert csv|parquet): the Explorer's "Convert to...".</summary>
    Convert,
}

internal sealed class App : Application
{
    /// <summary>The file given on the command line, opened once the window is up.</summary>
    public static string? FileToOpen { get; set; }

    public static AppMode Mode { get; set; }

    /// <summary>The format --convert writes: "csv" or "parquet".</summary>
    public static string ConvertTo { get; set; } = "";

    public override void Initialize()
    {
        // light or dark as the system is set: Windows' setting, or the
        // desktop portal's on Linux; the grid's colors follow (Palette)
        RequestedThemeVariant = ThemeVariant.Default;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        HighContrast.Start(this);   // before the window: its first frame already in the system's colors
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = (Mode, FileToOpen) switch
            {
                (AppMode.Filter, { } file) => new FilterWindow(file),
                (AppMode.Convert, { } file) => new ConvertWindow(file, ConvertTo),
                _ => new MainWindow(FileToOpen),
            };
        base.OnFrameworkInitializationCompleted();
    }
}
