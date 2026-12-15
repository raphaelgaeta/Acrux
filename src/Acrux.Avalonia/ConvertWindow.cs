using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace Acrux;

/// <summary>
/// The conversion window (design approved 2026-12-15): the app with
/// --convert csv|parquet &lt;file&gt;, the Explorer's "Convert to...". It writes
/// next to the file, with the same name and the new extension, or
/// name_Sheet.csv for a file of two or more sheets or tables, chosen in
/// <see cref="TableChoice"/>; asks before replacing a file that is there; shows
/// the progress, with "Stop"; and ends with what came out, "Show in folder",
/// "Open in Acrux" and "Close". The conversion runs in this program started
/// again (<see cref="Conversion.RunInWorkerAsync"/>): "Stop", or closing the
/// window, ends it at any moment, and the file that was there stays.
/// </summary>
internal sealed class ConvertWindow : Window
{
    private readonly string _file;
    private readonly string _to;                // "parquet" or "csv"
    private string? _output;
    private bool _replacing;                    // a file was there: "Stopped" says it stays
    private CancellationTokenSource? _running;
    private bool _closeWhenStopped;

    private readonly TextBlock _names = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _folder = new() { Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 14, 0, 6) };
    private readonly SelectableTextBlock _status = new() { Text = "Opening...", TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _buttons = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Right,
        Margin = new Thickness(0, 14, 0, 0),
    };
    // the start, the end, a stop or an error, said to a screen reader; not each line of progress
    private readonly Announcer _announcer = new(interrupt: false);

    public ConvertWindow(string file, string to)
    {
        _file = file;
        _to = to;
        Title = $"Convert to {Format(to)} — Acrux";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        // no owner, no other window: on the taskbar, or it can be lost behind the file manager
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Acrux/Assets/acrux.ico")));

        _names.Text = Path.GetFileName(file);
        _folder.Text = Path.GetDirectoryName(Path.GetFullPath(file));
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { _names, _folder, _bar, _status, _buttons, _announcer },
        };

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            e.Handled = true;
            if (_running is { } running) running.Cancel();
            else Close();
        };
        Opened += async (_, _) => await RunAsync();
        Closing += (_, e) =>
        {
            // a conversion in progress stops first: its work folder goes with it
            if (_running is { } running)
            {
                e.Cancel = true;
                _closeWhenStopped = true;
                running.Cancel();
            }
        };
    }

    private static string Format(string to) => to == "csv" ? "CSV" : "Parquet";

    private async Task RunAsync()
    {
        try
        {
            if (await ChooseOutputAsync() is not var (output, tableIndex))
            {
                Close();
                return;
            }
            _output = output;
            await ConvertAsync(tableIndex);
        }
        catch (Exception ex)
        {
            Fail(PolarsErrors.Describe(ex));
        }
    }

    /// <summary>
    /// The sheet or table, and where it goes; asks before replacing. Null when
    /// the person canceled.
    /// </summary>
    private async Task<(string Output, int TableIndex)?> ChooseOutputAsync()
    {
        if (!File.Exists(_file))
            throw new FileNotFoundException($"File not found: {_file}", _file);
        // the menu hides the item here; a command line can still ask
        if (Path.GetExtension(_file).Equals("." + _to, StringComparison.OrdinalIgnoreCase))
            throw new ExportRefusedException($"the file is {Format(_to)} already");
        var format = await Task.Run(() => DataFrameProvider.DetectFormat(_file));
        int index = 0;
        string? table = null;
        if (format is SourceFormat.Excel or SourceFormat.Sqlite)
        {
            var names = await Task.Run(() => DataFrameProvider.GetTableNames(_file));
            if (names.Length > 1)
            {
                _status.Text = format == SourceFormat.Excel ? "Choose a sheet." : "Choose a table.";
                index = await new TableChoice(names, format == SourceFormat.Excel ? "Select sheet" : "Select table").ChooseAsync(this);
                if (index < 0)
                    return null;
                table = names[index];
            }
        }

        string folder = Path.GetDirectoryName(Path.GetFullPath(_file))!;
        string name = Path.GetFileNameWithoutExtension(_file) + (table is null ? "" : "_" + SafeName(table)) + "." + _to;
        string output = Path.Combine(folder, name);
        if (File.Exists(output))
        {
            switch (await AskReplaceAsync(name, folder))
            {
                case "replace":
                    _replacing = true;
                    break;
                case "saveas":
                    var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = $"Convert to {Format(_to)}",
                        SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder),
                        SuggestedFileName = Path.GetFileNameWithoutExtension(name),
                        DefaultExtension = _to,
                        FileTypeChoices = [_to == "csv"
                            ? new FilePickerFileType("CSV for Excel") { Patterns = ["*.csv"] }
                            : new FilePickerFileType("Parquet") { Patterns = ["*.parquet"] }],
                        ShowOverwritePrompt = true,
                    });
                    if (picked?.TryGetLocalPath() is not { } path)
                        return null;
                    if (Path.GetExtension(path).Length == 0)
                        path += "." + _to;
                    else if (!Path.GetExtension(path).Equals("." + _to, StringComparison.OrdinalIgnoreCase))
                        throw new ExportRefusedException($"name the file .{_to}: {Path.GetFileName(path)}");
                    _replacing = File.Exists(path);   // the picker asked already
                    output = path;
                    break;
                default:
                    return null;
            }
        }
        return (output, index);
    }

    // A sheet's name in a file name: what Windows doesn't allow in one becomes
    // _, and it can't end in a dot or a space
    private static string SafeName(string table)
    {
        var chars = table.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c).ToArray();
        string safe = new string(chars).TrimEnd('.', ' ');
        return safe.Length > 0 ? safe : "_";
    }

    private async Task<string?> AskReplaceAsync(string name, string folder)
    {
        var dialog = new Window
        {
            Title = "Acrux",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = Icon,
        };
        Button Choice(string text, string? answer, bool isDefault = false, bool isCancel = false)
        {
            var button = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel };
            button.Click += (_, _) => dialog.Close(answer);
            return button;
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            Children =
            {
                // the name in a TextBlock: a string content loses its first underscore (access key)
                new TextBlock { Text = $"{name} already exists in {folder}.", TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Choice("Replace", "replace"), Choice("Save as...", "saveas", isDefault: true), Choice("Cancel", null, isCancel: true) },
                },
            },
        };
        return await dialog.ShowDialog<string?>(this);
    }

    private async Task ConvertAsync(int tableIndex)
    {
        string output = _output!;
        _names.Text = $"{Path.GetFileName(_file)}  →  {Path.GetFileName(output)}";
        _folder.Text = Path.GetDirectoryName(output);
        _status.Text = "Starting...";
        _announcer.Say($"Converting {Path.GetFileName(_file)} to {Format(_to)}");
        var stop = new Button { Content = "Stop" };
        stop.Click += (_, _) => _running?.Cancel();
        SetButtons(stop);

        // the work folder goes before the window closes: closing ends the app
        using (var export = ExportTarget.Create(_file, output, _to))
        using (var running = _running = new CancellationTokenSource())
        {
            var clock = Stopwatch.StartNew();
            try
            {
                var converted = await Conversion.RunInWorkerAsync(export, _file, tableIndex, _to,
                    new Progress<string>(message => _status.Text = message),
                    new Progress<double>(fraction =>
                    {
                        _bar.IsIndeterminate = false;
                        _bar.Value = fraction;
                    }),
                    running.Token);
                clock.Stop();
                Done(converted, output, clock.Elapsed);
            }
            catch (OperationCanceledException)
            {
                _bar.IsVisible = false;
                _status.Text = "Stopped: nothing was written" + (_replacing ? $"; {Path.GetFileName(output)} is as it was." : ".");
                _announcer.Say(_status.Text);
                SetButtons(CloseButton());
            }
            finally
            {
                _running = null;
            }
        }
        if (_closeWhenStopped)
            Close();
    }

    private void Done(Converted converted, string output, TimeSpan took)
    {
        _bar.IsIndeterminate = false;
        _bar.Value = 1;
        long bytes = new FileInfo(output).Length;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture,
                $"✓ Converted {converted.Rows:N0} {(converted.Rows == 1 ? "row" : "rows")} to {Path.GetFileName(output)} ({Size(bytes)}) in {Duration(took)}."),
        };
        // what came out, for whoever reads it with something other than Excel or Acrux
        lines.AddRange(Conversion.Describe(converted).Select(line => char.ToUpperInvariant(line[0]) + line[1..] + "."));
        _status.Text = string.Join("\n", lines);
        _announcer.Say(lines[0].TrimStart('✓', ' '));

        var show = new Button { Content = "Show in folder" };
        show.Click += (_, _) => ShowInFolder(output);
        var open = new Button { Content = "Open in Acrux" };
        open.Click += (_, _) =>
        {
            // the app again, as a double click opens it
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(output);
            using var _ = Process.Start(start);
            Close();
        };
        var close = CloseButton();
        SetButtons(show, open, close);
        close.Focus();
    }

    private void Fail(string message)
    {
        _bar.IsVisible = false;
        _status.Text = $"✗ Could not convert {Path.GetFileName(_file)}: {message}" + (message.EndsWith('.') ? "" : ".");
        _status.Foreground = Palette.Chrome(ActualThemeVariant).Error;
        _announcer.Say(_status.Text.TrimStart('✗', ' '));
        SetButtons(CloseButton());
    }

    private Button CloseButton()
    {
        var close = new Button { Content = "Close", IsCancel = true };
        close.Click += (_, _) => Close();
        return close;
    }

    private void SetButtons(params Button[] buttons)
    {
        _buttons.Children.Clear();
        foreach (var button in buttons)
            _buttons.Children.Add(button);
    }

    // The Explorer with the file selected; on Linux, the folder (the file
    // manager's own "show items" call varies)
    private static void ShowInFolder(string path)
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"" }
            : new ProcessStartInfo("xdg-open") { ArgumentList = { Path.GetDirectoryName(path)! } };
        start.UseShellExecute = false;
        using var _ = Process.Start(start);
    }

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024:0.#} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024 / 1024:0.##} GB"),
    };

    private static string Duration(TimeSpan took) => took.TotalSeconds switch
    {
        < 10 => string.Create(CultureInfo.InvariantCulture, $"{took.TotalSeconds:0.#} s"),
        < 60 => $"{(int)took.TotalSeconds} s",
        _ => $"{(int)took.TotalMinutes} min {took.Seconds} s",
    };
}
