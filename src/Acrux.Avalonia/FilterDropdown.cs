using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Acrux;

/// <summary>
/// The header's filter, as the WinForms FilterPopupForm: the column's distinct
/// values to check, a search that narrows the list, "(Blanks)" for nulls, and
/// a note when the list stops at FilterEngine.DistinctCap. Everything checked
/// is no filter. The list virtualizes, so 10,000 values cost a screenful.
///
/// A dropdown under the header, as Excel's (design approved 2026-11-15): no
/// title bar; it opens at once, reading the values, and fills when they come;
/// Esc or a click elsewhere closes it without applying, Enter or OK applies.
/// The window that hosts it (a Popup) is the caller's: this is its content.
///
/// On a list cut at the cap, the search looks through the whole column, once
/// the typing stops, and the checks live in a <see cref="FilterChoice"/>,
/// which also covers the values never shown (fix approved 2026-12-05: the
/// search used to look only through the first 10,000, and a value past them
/// seemed not to exist).
/// </summary>
internal sealed class FilterDropdown : Border
{
    private const int SearchDelayMs = 250;

    private Item[] _all = [];         // the list the dropdown opened with
    private string[] _listed = [];
    private FilterChoice? _choice;
    private readonly Func<string, CancellationToken, Task<(string[] Values, bool HasBlanks, bool Capped)>> _searchAll;
    private CancellationTokenSource? _searching;
    private int _matches = -1;        // what the last search of the whole column found; -1: none on show
    private bool _matchesCapped;
    private bool _syncing;            // the boxes follow the choice: those changes aren't the user's
    private readonly ListBox _list = new() { Height = 260, IsEnabled = false };
    private readonly TextBox _search = new() { PlaceholderText = "Search values...", IsEnabled = false };
    private readonly CheckBox _blanks = new() { Content = "(Blanks)", IsVisible = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _checkAll = new() { Content = "Check all", IsEnabled = false };
    private readonly Button _uncheckAll = new() { Content = "Uncheck all", IsEnabled = false };
    private readonly Button _ok = new() { Content = "OK", IsEnabled = false };
    private readonly ColumnFilter? _current;
    private readonly TaskCompletionSource<bool> _done = new();

    /// <summary>The filter chosen on OK; null is no filter (everything checked).</summary>
    public ColumnFilter? Result { get; private set; }

    /// <summary>True on OK; false when it closed without applying.</summary>
    public Task<bool> Done => _done.Task;

    /// <param name="searchAll">The column's values holding a text, from the whole column: the search on a cut list.</param>
    /// <param name="ok">The OK button's text: "Apply" in the filter window, where the window has a Cancel of its own.</param>
    /// <param name="cancel">The Cancel button's text, likewise.</param>
    public FilterDropdown(string column, ColumnFilter? current,
        Func<string, CancellationToken, Task<(string[] Values, bool HasBlanks, bool Capped)>> searchAll,
        string ok = "OK", string cancel = "Cancel")
    {
        _ok.Content = ok;
        _current = current;
        _searchAll = searchAll;
        Avalonia.Automation.AutomationProperties.SetName(this, $"Filter: {column}");   // what a screen reader says as it opens
        Focusable = true;   // while the values are read, Esc needs something with focus to reach
        BorderThickness = new Thickness(1);
        _status.Text = $"Reading the values of \"{column}\"...";

        _list.ItemTemplate = new FuncDataTemplate<Item>((_, _) =>
        {
            // the text in a TextBlock, not as the content itself: a string content is
            // read for an access key, and its first underscore vanished (ITEM_000003
            // showed as ITEM000003, c006_str12k as c006str12k)
            var text = new TextBlock();
            text.Bind(TextBlock.TextProperty, new ReflectionBinding(nameof(Item.Value)));
            var box = new CheckBox { Content = text };
            box.Bind(ToggleButton.IsCheckedProperty, new ReflectionBinding(nameof(Item.IsChecked)) { Mode = BindingMode.TwoWay });
            return box;
        });
        _search.TextChanged += (_, _) => Rebuild();
        _blanks.IsCheckedChanged += (_, _) =>
        {
            if (_choice is not null) _choice.Blanks = _blanks.IsChecked == true;
            UpdateStatus();
        };
        _checkAll.Click += (_, _) => SetVisible(true);
        _uncheckAll.Click += (_, _) => SetVisible(false);
        var cancelButton = new Button { Content = cancel };
        cancelButton.Click += (_, _) => Cancel();
        _ok.Click += (_, _) => Accept();
        // Enter and Esc by hand: IsDefault and IsCancel answer to a window's keys, and this is no window
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { Cancel(); e.Handled = true; }
            else if (e.Key == Key.Enter && _ok.IsEnabled) { Accept(); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        Child = new StackPanel
        {
            Margin = new Thickness(10),
            Spacing = 8,
            Children =
            {
                _search,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _checkAll, _uncheckAll } },
                _list,
                _blanks,
                _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancelButton, _ok },
                },
            },
        };
        ActualThemeVariantChanged += (_, _) => Paint();
        Paint();
    }

    /// <summary>The column's values, once read: the list fills and the buttons wake up.</summary>
    public void SetValues(string[] values, bool hasBlanks, bool capped)
    {
        _choice = new FilterChoice(_current, complete: !capped, hasBlanks);
        _listed = values;
        _all = Items(values);
        _blanks.IsVisible = hasBlanks;
        _blanks.IsChecked = _choice.Blanks;
        _list.IsEnabled = _search.IsEnabled = _checkAll.IsEnabled = _uncheckAll.IsEnabled = true;
        Rebuild();
        _search.Focus();
    }

    /// <summary>Puts the typing in the search box, as soon as the dropdown shows.</summary>
    public void FocusSearch()
    {
        if (_search.IsEnabled) _search.Focus();
        else Focus();   // still reading: Esc must reach the dropdown all the same
    }

    /// <summary>Closes without applying: Esc, Cancel, or the host closing it (a click elsewhere).</summary>
    public void Cancel()
    {
        _searching?.Cancel();
        _done.TrySetResult(false);
    }

    private void Paint()
    {
        var palette = Palette.Chrome(ActualThemeVariant);   // its controls are Fluent's, which has no high contrast
        Background = palette.Background;
        BorderBrush = palette.LineBrush;
    }

    private Item[] Items(IEnumerable<string> values)
    {
        var items = values.Select(v => new Item(v, _choice!.IsChecked(v))).ToArray();
        foreach (var item in items)
            item.PropertyChanged += (_, _) =>
            {
                if (_syncing) return;   // a sweep (Show) updates the status once, at the end
                _choice!.Set(item.Value, item.IsChecked);
                UpdateStatus();
            };
        return items;
    }

    private void Rebuild()
    {
        if (_choice is null) return;
        _searching?.Cancel();
        string search = _search.Text?.Trim() ?? "";
        if (search.Length == 0 || _choice.Complete)
        {
            _matches = -1;
            Show(search.Length == 0 ? _all : [.. _all.Where(i => i.Value.Contains(search, StringComparison.OrdinalIgnoreCase))]);
        }
        else
            _ = SearchAllAsync(search);
    }

    /// <summary>The search on a cut list: the whole column, once the typing stops; a newer search cancels it.</summary>
    private async Task SearchAllAsync(string text)
    {
        var searching = _searching = new CancellationTokenSource();
        try
        {
            await Task.Delay(SearchDelayMs, searching.Token);
            _status.Text = $"Searching all values for \"{text}\"...";
            var (values, _, capped) = await _searchAll(text, searching.Token);
            if (searching.IsCancellationRequested) return;
            (_matches, _matchesCapped) = (values.Length, capped);
            Show(Items(values));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (!searching.IsCancellationRequested)
        {
            _status.Text = $"Search failed: {PolarsErrors.Describe(ex)}";
        }
    }

    /// <summary>Shows these items with the checks the choice holds for them.</summary>
    private void Show(Item[] items)
    {
        _syncing = true;
        foreach (var item in items)
            item.IsChecked = _choice!.IsChecked(item.Value);
        _syncing = false;
        _list.ItemsSource = items;
        UpdateStatus();
    }

    /// <summary>
    /// "Check all" or "Uncheck all": with no search, every value, those past
    /// a cut list too; with a search, only what it shows.
    /// </summary>
    private void SetVisible(bool value)
    {
        if (string.IsNullOrWhiteSpace(_search.Text))
        {
            _choice!.SetAll(value);
            Show(_all);
        }
        else
        {
            var shown = (Item[])_list.ItemsSource!;
            foreach (var item in shown)
                _choice!.Set(item.Value, value);
            Show(shown);
        }
    }

    private void UpdateStatus()
    {
        if (_choice is null) return;
        string text;
        if (_matches >= 0)
        {
            int shown = ((Item[])_list.ItemsSource!).Count(i => i.IsChecked);
            text = $"{shown:N0} of {_matches:N0} matches checked"
                + (_matchesCapped ? $"\nThe first {FilterEngine.DistinctCap:N0} matches: type more to narrow" : "");
        }
        else
            text = $"{_all.Count(i => i.IsChecked):N0} of {_all.Length:N0} values checked";
        if (!_choice.Complete)
            text += $"\nThe list stops at {FilterEngine.DistinctCap:N0} values; the search looks through all of them."
                + (_choice.KeepsUnlisted ? "\nValues not listed: kept" : "\nValues not listed: left out");
        _status.Text = text;
        _ok.IsEnabled = _choice.KeepsAny(_listed);
    }

    private void Accept()
    {
        _searching?.Cancel();
        Result = _choice!.ToFilter(_listed);
        _done.TrySetResult(true);
    }

    private sealed class Item(string value, bool isChecked) : INotifyPropertyChanged
    {
        public string Value { get; } = value;

        public bool IsChecked
        {
            get => isChecked;
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
