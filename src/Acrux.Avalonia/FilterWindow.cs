using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace Acrux;

/// <summary>
/// The filter window (design approved 2026-12-06): a file's columns on the
/// left, the chosen column's values on the right (the header's dropdown), the
/// rows that pass below, and then "Open in Acrux" (the grid, filters and all)
/// or "Export to..." (the rows that pass, as parquet or as a CSV for Excel).
/// It opens alone, without the grid: the app with --filter, from the
/// Explorer's menu or the CLI's open gui --filter.
/// </summary>
internal sealed class FilterWindow : Window
{
    private const long ExcelRows = 1_048_575;   // 1,048,576 rows, the header included

    private readonly string _file;
    private readonly MemoryBudget _memory = new();
    private Session? _session;
    private bool _handedOff;                    // the session went to the grid: not this window's to dispose
    private Column[] _all = [];
    private int _shown;                         // bumped when another column's values take the right side
    private FilterDropdown? _dropdown;          // the one on the right side
    private bool _filling;                      // the list is being refilled: its selection changes aren't the person's
    private CancellationTokenSource? _exporting;
    private bool _closeWhenStopped;

    private readonly TextBox _search = new() { PlaceholderText = "Search columns...", IsEnabled = false };
    private readonly ListBox _columns = new() { IsEnabled = false };
    private readonly ContentControl _values = new()
    {
        Content = new TextBlock { Text = "Choose a column to filter its values.", Opacity = 0.7, Margin = new Thickness(10) },
    };
    private readonly TextBlock _status = new() { Text = "Opening...", TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _open = new() { Content = "Open in Acrux", IsEnabled = false };
    private readonly Button _export = new() { Content = "Export to...", IsEnabled = false };
    private readonly Button _cancel = new() { Content = "Cancel" };

    // The grid header's funnel (TableGrid.DrawHeader), from its corner
    private static readonly Avalonia.Media.Geometry Funnel = Avalonia.Media.Geometry.Parse("M0,0 L10,0 L6,5 L6,9 L4,8 L4,5 Z");

    /// <summary>A column in the list: its name, its type as acrux schema prints it, and whether it filters.</summary>
    private sealed record Column(string Name, string Type, bool Filtered);

    public FilterWindow(string file)
    {
        _file = file;
        Title = $"Filter: {Path.GetFileName(file)} — Acrux";
        Width = 820;
        Height = 600;
        MinWidth = 560;
        MinHeight = 420;
        // no owner, no other window: on the taskbar, or it can be lost behind the file manager
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Acrux/Assets/acrux.ico")));

        _columns.ItemTemplate = new FuncDataTemplate<Column>((column, _) =>
        {
            // the name in a TextBlock: a string content loses its first underscore (access key)
            var row = new DockPanel();
            var type = new TextBlock { Text = column?.Type, Opacity = 0.7, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(type, Dock.Right);
            row.Children.Add(type);
            if (column?.Filtered == true)
            {
                // the grid header's funnel: a shape, not only a color
                var funnel = new PathIcon { Data = Funnel, Width = 10, Height = 10, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(funnel, Dock.Right);
                row.Children.Add(funnel);
            }
            Avalonia.Automation.AutomationProperties.SetName(row,
                $"{column?.Name}, {column?.Type}{(column?.Filtered == true ? ", filtered" : "")}");
            row.Children.Add(new TextBlock { Text = column?.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
            return row;
        });
        Avalonia.Automation.AutomationProperties.SetName(_columns, "Columns");
        _search.TextChanged += (_, _) => FillColumns();
        _columns.SelectionChanged += async (_, _) =>
        {
            if (!_filling && _columns.SelectedItem is Column column) await ShowValuesAsync(column.Name);
        };
        _open.Click += (_, _) => OpenInGrid();
        _export.Click += async (_, _) => await ExportAsync();
        _cancel.Click += (_, _) =>
        {
            if (_exporting is { } exporting) exporting.Cancel();
            else Close();
        };

        var left = new DockPanel { Margin = new Thickness(10, 10, 5, 0) };
        DockPanel.SetDock(_search, Dock.Top);
        _search.Margin = new Thickness(0, 0, 0, 6);
        left.Children.Add(_search);
        left.Children.Add(_columns);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*") };
        Grid.SetColumn(_values, 1);
        _values.Margin = new Thickness(5, 10, 10, 0);
        body.Children.Add(left);
        body.Children.Add(_values);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { _open, _export, _cancel },
        };
        var bottom = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(body);
        Content = root;

        Opened += async (_, _) => await LoadAsync();
        Closing += (_, e) =>
        {
            // an export in progress stops first: its work folder goes with it
            if (_exporting is { } exporting)
            {
                e.Cancel = true;
                _closeWhenStopped = true;
                exporting.Cancel();
            }
        };
        Closed += (_, _) =>
        {
            StopValues();
            if (!_handedOff) _session?.Dispose();   // and its converted copy
        };
    }

    /// <summary>The file, as the grid opens it: a sheet or table to choose first, a CSV converted.</summary>
    private async Task LoadAsync()
    {
        try
        {
            var format = await Task.Run(() => DataFrameProvider.DetectFormat(_file));
            int table = 0;
            if (format is SourceFormat.Excel or SourceFormat.Sqlite)
            {
                var names = await Task.Run(() => DataFrameProvider.GetTableNames(_file));
                if (names.Length > 1)
                {
                    table = await new TableChoice(names, format == SourceFormat.Excel ? "Select sheet" : "Select table").ChooseAsync(this);
                    if (table < 0)
                    {
                        Close();   // nothing chosen: nothing to filter
                        return;
                    }
                }
            }
            var session = await Session.OpenAsync(_file, _memory, table, new Progress<string>(message => _status.Text = message));
            if (!IsVisible)
            {
                session.Dispose();   // closed while opening
                return;
            }
            _session = session;
            _all = [.. session.File.Fields.Select((field, i) => new Column(field.Name, session.File.TypeNames[i], false))];
            FillColumns();
            _search.IsEnabled = _columns.IsEnabled = _open.IsEnabled = _export.IsEnabled = true;
            _status.Text = RowsText(session);
            _search.Focus();
        }
        catch (Exception ex)
        {
            await ErrorDialog.ShowAsync(this, "Error", $"Error opening {Path.GetFileName(_file)}:\n\n{PolarsErrors.Describe(ex)}");
            Close();
        }
    }

    private static string RowsText(Session session) => session.Filters.Count == 0
        ? $"{session.File.RowCount:N0} rows, no filter"
        : $"{session.RowCount:N0} of {session.File.RowCount:N0} rows";

    // The columns whose name holds the search, keeping the one chosen. The
    // values on the right stay, even when the search hides their column.
    private void FillColumns()
    {
        var chosen = (_columns.SelectedItem as Column)?.Name;
        var text = _search.Text ?? "";
        var shown = _all.Where(c => c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
        _filling = true;
        try
        {
            _columns.ItemsSource = shown;
            _columns.SelectedItem = shown.FirstOrDefault(c => c.Name == chosen);
        }
        finally
        {
            _filling = false;
        }
    }

    // The values on the right lose their place: the loop that shows them ends
    private void StopValues()
    {
        _shown++;
        _dropdown?.Cancel();
    }

    /// <summary>
    /// The column's values on the right, as in its header's dropdown, again
    /// after each Apply (more changes) or Revert (back to the filter it has).
    /// </summary>
    private async Task ShowValuesAsync(string name)
    {
        if (_session is not { } session) return;
        StopValues();
        int shown = _shown;
        while (shown == _shown)
        {
            var dropdown = new FilterDropdown(name, session.Filters.GetValueOrDefault(name),
                (text, token) => session.ValuesAsync(name, text, token), ok: "Apply", cancel: "Revert");
            _dropdown = dropdown;
            _values.Content = dropdown;
            using var reading = new CancellationTokenSource();
            try
            {
                var values = session.ValuesAsync(name, cancellationToken: reading.Token);
                if (await Task.WhenAny(values, dropdown.Done) != values)
                {
                    reading.Cancel();   // reverted before the values came
                    continue;
                }
                var (list, hasBlanks, capped) = await values;
                if (shown != _shown) return;   // another column took the right side
                dropdown.SetValues(list, hasBlanks, capped);
                if (!await dropdown.Done || shown != _shown) continue;

                session.SetFilter(name, dropdown.Result);
                _status.Text = "Applying filters...";
                if (!await session.ApplyFiltersAsync()) return;   // a newer filter took over
                _status.Text = RowsText(session);
                MarkFiltered(session);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _status.Text = RowsText(session);
                _values.Content = new TextBlock { Text = $"Couldn't read the values of \"{name}\".", Opacity = 0.7, Margin = new Thickness(10) };
                await ErrorDialog.ShowAsync(this, "Error", $"Error filtering column \"{name}\":\n\n{PolarsErrors.Describe(ex)}");
                return;
            }
        }
    }

    private void MarkFiltered(Session session)
    {
        _all = [.. _all.Select(c => c with { Filtered = session.Filters.ContainsKey(c.Name) })];
        FillColumns();
    }

    /// <summary>The grid, with this window's session (filters and rows), in its place.</summary>
    private void OpenInGrid()
    {
        if (_session is not { } session) return;
        StopValues();
        var grid = new MainWindow(session);
        _handedOff = true;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = grid;
        grid.Show();
        Close();
    }

    /// <summary>
    /// The rows that pass, to a file the person names: parquet by a process
    /// of its own, a CSV in slices (memory bounded, see ParquetExport and
    /// CsvExport), written whole or not at all (ExportTarget).
    /// </summary>
    private async Task ExportAsync()
    {
        if (_session is not { } session) return;
        var source = session.SourcePath;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export to",
            SuggestedFileName = Path.GetFileNameWithoutExtension(source) + (session.Filters.Count > 0 ? "_filtered" : ""),
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(source))!),
            DefaultExtension = "parquet",
            FileTypeChoices =
            [
                new FilePickerFileType("Parquet") { Patterns = ["*.parquet"] },
                new FilePickerFileType("CSV for Excel") { Patterns = ["*.csv"] },
            ],
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (extension is not ("parquet" or "csv"))
        {
            await ErrorDialog.ShowAsync(this, "Export", $"Name the file .parquet or .csv: {Path.GetFileName(path)}");
            return;
        }

        using var exporting = _exporting = new CancellationTokenSource();
        SetExporting(true);
        try
        {
            using var target = ExportTarget.Create(source, path, extension);
            var written = Path.Combine(target.WorkFolder, Path.GetFileName(target.Path));
            string done;
            if (extension == "parquet")
            {
                _status.Text = "Exporting to parquet...";
                await ParquetExport.WriteAsync(session.ParquetPath, session.Filters, written, target.WorkFolder, exporting.Token);
                done = $"Exported {session.RowCount:N0} rows to {Path.GetFileName(path)}";
            }
            else
            {
                if (await Task.Run(() => CsvExport.UnwritableColumns(session.ParquetPath)) is { Length: > 0 } cannot)
                    throw new ExportRefusedException($"A CSV can't hold {string.Join(", ", cannot)}; Parquet keeps them.");
                var convention = CsvConvention.ForThisMachine();
                var csv = await CsvExport.WriteInSlicesAsync(session.ParquetPath, FilterEngine.BuildPredicate(session.Filters),
                    written, convention, CsvExport.LocalZone(), new Progress<string>(message => _status.Text = message),
                    cancellationToken: exporting.Token);
                // what came out, for whoever reads it with something other than Excel or Acrux
                done = string.Create(CultureInfo.InvariantCulture, $"Exported {csv.Rows:N0} rows to {Path.GetFileName(path)}: ")
                    + $"separated by '{convention.Separator}' with decimal {(convention.DecimalComma ? "comma" : "point")}"
                    + (csv.Rows > ExcelRows ? string.Create(CultureInfo.InvariantCulture, $"; Excel opens only the first {ExcelRows:N0}") : "");
            }
            target.Commit(written);
            _status.Text = done;
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Export stopped: nothing was written";
        }
        catch (Exception ex)
        {
            _status.Text = RowsText(session);
            if (!_closeWhenStopped)
                await ErrorDialog.ShowAsync(this, "Export", $"Error exporting to {Path.GetFileName(path)}:\n\n{PolarsErrors.Describe(ex)}");
        }
        finally
        {
            _exporting = null;
            SetExporting(false);
            if (_closeWhenStopped) Close();
        }
    }

    private void SetExporting(bool on)
    {
        _open.IsEnabled = _export.IsEnabled = _columns.IsEnabled = _search.IsEnabled = _values.IsEnabled = !on;
        _cancel.Content = on ? "Stop export" : "Cancel";
    }
}
