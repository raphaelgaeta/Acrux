<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/acrux-logo-horizontal-gradient.svg">
    <img src="assets/brand/acrux-logo-horizontal-purple.svg" alt="Acrux" width="360">
  </picture>
</h1>

Acrux opens the tabular files that are too big or too messy for Excel —
Parquet, CSV, Excel workbooks and SQLite databases — so you can look at them,
filter them and query them without writing a loader first.

Underneath is one core built on [Polars.NET](https://www.nuget.org/packages/Polars.NET).
It works out the format from the file's bytes, types every column by what the
data actually holds, and turns each question into a lazy query that reads only
what it needs. Two front ends sit on top: a desktop grid for Windows and
Linux that never loads the data it isn't showing, and a command line for a
quick look from any terminal.

<p align="center">
  <img src="assets/open_grid.gif" width="49%" alt="The desktop app opening the 5-million-row, 700-column parquet: the whole first screen of columns 0.9 seconds after Open">
  <img src="assets/cli.gif" width="49%" alt="The acrux command line on the same parquet: row count, schema, a column, the first rows and a time filter">
</p>
<p align="center"><sub>The same 9 GB file, 700 columns × 5 million rows: the desktop app on Windows, the first screen 0.9 s after Open · the command line in a terminal (click either to enlarge)</sub></p>

## Download

The latest build is on the [Releases](https://github.com/raphaelgaeta/Acrux/releases/latest) page:

- **Windows app** — `Acrux-vX.Y.Z-setup.exe` installs it for your user, no
  admin rights needed. Acrux also needs the Microsoft Visual C++ runtime. If
  your PC doesn't have it, setup downloads it from Microsoft, and Windows asks
  for permission to install it. Setup also puts Acrux in Explorer's
  **Open with** menu for Parquet, CSV, xlsx and SQLite files, and a Parquet
  file opens in Acrux with a double click. On Windows 11, it adds an
  **Acrux** item to the right-click menu of those files (an option, checked
  by default): open the file, filter it, or convert it to Parquet or to a CSV
  for Excel, written next to it.
- **Windows app, no install** — `Acrux-vX.Y.Z-win-x64.zip`: unzip it and run
  `Acrux.exe` (the .NET runtime is inside), or drop a file on it. It needs the
  [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe),
  which most PCs already have.
- **Command line, Windows** — in the setup, check **Install the acrux command
  and add it to PATH** (it comes unchecked), then open a new terminal and run
  `acrux`. Or extract `acrux-cli-vX.Y.Z-win-x64.zip` and put the `acrux-cli`
  folder on your `PATH`; like the app's zip, it needs the Visual C++ runtime.
- **Linux app** — `Acrux-vX.Y.Z-linux-x64.tar.gz`: extract it and run
  `acrux/install.sh`. It installs Acrux for your user, no root needed, with a
  menu entry and **Open with** for Parquet, CSV, xlsx and SQLite files, and
  an **Acrux** entry in the right-click menu of Nautilus, Dolphin and Nemo
  (Nautilus needs `nautilus-python`, `python3-nautilus` on Debian and
  Ubuntu); `uninstall.sh`, next to it, removes it. A Parquet file opens in Acrux with
  a double click unless another app already claims the type (LibreOffice
  Calc does since 26.2); the script prints how to switch.
- **Command line, Linux** — `acrux-cli-vX.Y.Z-linux-x64.tar.gz` (Intel or AMD)
  or `acrux-cli-vX.Y.Z-linux-arm64.tar.gz` (64-bit ARM, from a Raspberry Pi to
  a cloud server): extract it and put the `acrux-cli` folder on your `PATH`;
  no .NET needed.

On **Debian and Ubuntu**, the release also has `.deb` packages, installed for
the whole system with a menu entry and **Open with**; apt brings what they
need:

```
sudo apt install ./acrux_X.Y.Z_amd64.deb ./acrux-desktop_X.Y.Z_amd64.deb
```

`acrux` is the command line and `acrux-desktop` the desktop app. On 64-bit
ARM there's the command line only, `acrux_X.Y.Z_arm64.deb`, for Debian 13,
Ubuntu 24.04 and later. They're tested on Debian 12 and 13 and Ubuntu 22.04
and 24.04; to update, install the next release's files the same way.

On **Fedora** (43 and later, Intel/AMD or 64-bit ARM), install from
[Copr](https://copr.fedorainfracloud.org/coprs/raphaelgaeta/Acrux/), Fedora's
community package service, and `dnf` keeps it updated:

```
sudo dnf copr enable raphaelgaeta/Acrux
sudo dnf install acrux acrux-desktop    # the command line and the desktop app
```

`acrux-desktop` is for Intel and AMD, like the Linux app above; on 64-bit ARM,
install `acrux` alone. The packages are the release's own files, repackaged.

The x64 builds, Windows and Linux, need a CPU with AVX2: Intel since 2013, AMD
since 2015, though some Celeron and Pentium models lack it. The Linux arm64
build needs glibc 2.39 or newer (Ubuntu 24.04, Debian 13, Fedora 40 and
later), so it doesn't run on Debian 12, Raspberry Pi OS Bookworm or Ubuntu
22.04 yet. Both requirements come from the Polars engine's native library.

From the release after v0.3.3 on, the Windows files are code-signed by
"Open Source Developer Raphael Henrique Gaeta Moreno" (a Certum certificate).
Until the certificate builds a reputation, Windows SmartScreen may still warn
on first run, showing that name as the publisher: **More info → Run anyway**.
Each release lists the SHA-256 of its files in `SHA256SUMS`.

## Why this exists

When I started working with data, I got used to how fast Polars and pandas read
large volumes in Python. For big database extracts — especially Parquet files —
I fell into a habit: open the Python terminal, load the file, and write custom
filters to pull out exactly the rows I needed. Doing the same thing in Excel was
frustrating by comparison: rigid built-in functions, heavy processing, and the
long wait just to *open* the file.

But the terminal habit had its own gap. Sometimes I didn't want to write code —
I just wanted to *see* the data: scroll it, click a column, filter it visually,
without spinning up an interpreter for a quick look.

As soon as I found [Polars.NET](https://www.nuget.org/packages/Polars.NET) — the same
Rust engine, now reachable from C# — I saw the read performance I was used to,
and a way to close that gap: a simple, flexible visual environment for the work
I do every day. Open the file, see the grid, click a header to filter like in
Excel, and — when clicking isn't enough — drop into a terminal and query with
real code.

It started as a Parquet viewer. Then the command line, written only to check
that the core ran on Linux, turned out to be a second way in: same files, same
reading path, a different place to look from. The viewer was one face of
something else — a core that reads honestly and chains operations, and front
ends that only decide how you ask and how you see.

## The name

Acrux is α Crucis, the brightest star of the Southern Cross — the constellation
on the Brazilian flag, and the guide star of the sky this project was built
under. Yes, the Polars mascot is a polar bear and polar bears live under the
*northern* star. He didn't mind the trip south.

The logo by [Kat Ribeiro](https://www.instagram.com/design.da.kat/) tells the
same story: the five stars of the Southern Cross around the bear, with Acrux,
the brightest, shining above him.

The bear has a name of his own: **Ginan the Snooper**. Ginan is the official
name of ε Crucis, the faintest of the cross's five stars — the one Brazilians
call *Intrometida*, "the nosy one", for squeezing in among the four bright
stars that draw the cross. A polar bear who came south to snoop around the
sky, now snooping around your data.

## How it fits together

```
Parquet ─┐                                          ┌─► desktop grid  (Windows, Linux)
CSV ─────┤   detected       typed by what the       ├─► C# terminal   (inside the app)
Excel ───┼─► by content ──► data holds, queried ────┤
SQLite ──┘                  as one lazy plan        └─► command line  (Linux, Windows)
```

Every format lands in the same shape: a Polars table typed by what the data
actually holds. Every front end does the same two jobs: build a lazy query —
from a header click, a `--last "2 days"` or a line of C# — and show the Arrow
data that comes back. A new format costs one converter; a new front end costs
one renderer, never one per format.

Sharing the path pays off both ways. The command line reads cells through the
exact code the grid uses, so its first run on Linux found column types the
grid had been showing as type names — fixed once, for both.

## Reading honestly

The rule behind every reader: **when the data is ambiguous, Acrux keeps it as
text rather than guess.** A wrong guess looks exactly like a right one, and
nothing downstream can tell.

- **The format comes from the bytes, not the name.** A `.db`, a `.sqlite`, a
  CSV saved as `.txt` or a file with no extension at all just opens. CSV,
  .xlsx and SQLite are converted once to a temporary Parquet file, and the
  desktop app works on Parquet from then on.
- **CSV the way it really comes.** `;` vs `,` separators (with empty lines
  or Excel's `sep=;` line above the header), decimal commas,
  Excel's "ANSI" (Windows-1252) and UTF-16 encodings, and columns that change
  type a million rows in. Each of those started as a bug report — usually
  mine.
- **Dates stored as text become dates only when they can't be wrong.** ISO
  dates (`2026-11-07`, `2026-11-07T19:47:04Z`) always convert. But
  `07/11/2026` is November 7 in Brazil and July 11 in the US, so a `dd/mm` or
  `mm/dd` column converts only when the data itself proves the order (a `25`
  in the first position settles it); if every value is ≤ 12, it stays text.
  Times with a zone are shown in your local zone.
- **SQLite by what each column holds.** SQLite lets any column hold any type,
  and the usual .NET reader types a column by its first row — a stray `'abc'`
  in an INTEGER column silently becomes 0. Acrux types each column by the
  values it actually holds, so that `'abc'` stays text.
- **Excel, within a simple contract** (read through Polars' native calamine
  engine): headers on row 1, rectangular data, no merged cells — you pick the
  sheet when there's more than one. Excel stores every number as floating
  point, so integer columns arrive as doubles.

<p align="center">
  <img src="assets/messy_csv.gif" alt="Side by side: a pandas session that hits three errors and one silently wrong table on a CSV saved by Excel in Portuguese, and acrux reading the same file with the right types in its first command">
</p>
<p align="center"><sub>A CSV the way Excel saves it in Portuguese: Windows-1252, <code>;</code>, decimal commas, day/month dates. pandas reads it once you find the encoding, the separator, the decimal mark and <code>dayfirst</code>; Acrux works them out from the data. Real commands, output and run times, with the typing replayed (<a href="docs/demo">how it was recorded</a>).</sub></p>

## The desktop app (Windows and Linux)

- **Open a file of any width, whole.** Every column is there from the start,
  and each one is read from disk when it scrolls into view, a screenful in a
  fraction of a second. The test file above would take ~25 GB in memory;
  the app keeps what fits in half of the free memory and lets the least
  recently seen columns go, so it gives memory back when other programs need
  it. The status bar says how much of the file is in memory. Copying a
  selection loads its columns first, and the **Columns** button hides the
  ones you don't want to see. Height is the limit for now: each column on
  screen is held whole, so with 100 million rows the first screen needs
  10 to 12 GB ([benchmarks](docs/benchmarks.md#what-the-tall-files-first-screen-needs)).
  Height costs no setup time: the grid keeps nothing per row. In a Windows 11
  virtual machine, the 5-million-row test file shows its whole first screen
  0.9 s after Open (the recording at the top), where the previous Windows
  grid took about 9 s.
- **Read it like a spreadsheet.** Row numbers down the side, a band on the
  current row and column to follow a row across hundreds of columns, and a
  value bar above the grid with the current cell whole, as Excel's formula
  bar. Each header shows the column's type under its name; columns open as
  wide as their content; decimal separators line up.
- **Filter like Excel.** Every header has a filter button: the distinct
  values drop down (blanks included), you check what you want, and the
  button turns into a funnel. Filters compose across columns. A column with
  more than 10,000 values lists the first 10,000, and the search looks
  through all of them.

  ![A header filter on the 5-million-row file: false and the blanks checked, 2,545,975 rows in 0.2 seconds](assets/header_filter.gif)

- **The grid never bends the data to fit the screen.** A missing value shows
  as a muted *null*, never as an empty string. A number too wide for its
  column shows `###`, as in Excel, never cut-off digits that read as another
  number. Text with line breaks stays on one line, with `↵` where each break
  was. All of that is drawing only: copying a cell copies the data. Dates
  without a time show only the day.
- **Light, dark, high contrast, screen readers.** The app follows the
  system's light or dark mode, and in a high contrast theme the grid takes
  the system's colors (Windows' contrast themes; the desktop's contrast
  setting on Linux). As you move, the grid tells a screen reader the column,
  the row and the whole value (tested with Narrator; not yet with Orca), and
  Alt+↓ opens the current column's filter.
- **Drop into a C# terminal.** The full Polars expression API, with `df` as
  your table — starting from exactly what you see: the columns shown and
  the active header filters are inherited by the script as an implicit first
  step:

  ```csharp
  df.Filter(Col("city") == "São Paulo")
  df.GroupBy("product").Agg(Col("value").Sum().Alias("total"))
  ```

  `df` is lazy, a Polars `LazyFrame`: a plan, so nothing is read until the
  grid shows it. Each command chains on the previous result — applied steps, Power Query
  style — with one-click undo and restore. The result loads column by column
  as you scroll, like the file, so a filter over all 700 columns still fits
  in memory; an optional 1M-row cap keeps results bounded.

  ![The C# terminal on the 700-column file: a filter, a group-by and a sort, chained, then undo and restore](assets/script_terminal.gif)

## The command line

The same core from a terminal: a quick look without opening an interpreter.
The animation at the top runs it on a 9 GB Parquet file with 700 columns;
below, a SQLite database and a CSV with US dates. A database answers table
by table — adding up or merging different tables gives numbers that mean
nothing.

```
$ acrux schema shop.db
== channels
id    i64
name  str
== messages
channel_id  i64
sent_at     datetime[μs, UTC]
text        str
price       str

$ acrux filter shop.db sent_at --last "2 days"
from 2026-11-06 13:50:15 -03:00 to 2026-11-08 13:50:15 -03:00 (--last "2 days")
== messages
channel_id | sent_at                    | text                | price
-----------+----------------------------+---------------------+------
1          | 2026-11-08 10:20:00 -03:00 | Coffee beans, 1 kg  | 89
2          | 2026-11-07 19:05:00 -03:00 | Wireless headphones | free
(2 rows × 4 columns)
2 matching rows

$ acrux values shop.db price
== messages
45
89
free
(3 values)

$ acrux rows shop.db --where price=free
messages -> 1

$ acrux head us_orders.csv
order | shipped    | code
------+------------+-----------
1     | 2026-01-13 | 01/02/2026
2     | 2026-02-01 | 03/04/2026
3     | 2026-12-25 | 05/06/2026
(3 rows × 3 columns)
```

`price` is text because one row says `free`; `shipped` became a date because
`13` and `25` prove month/day order; `code` stayed text because nothing does.

| Command | What it shows |
|---|---|
| `type <file>` | The detected format, and its tables or sheets |
| `schema <file>` | Every column with its type |
| `columns <file>` | Column names only |
| `rows <file> [--where col=value]...` | Row count — read from Parquet metadata, without the data; with `--where`, the rows that match |
| `values <file> <column> [--where col=value]... [-n N]` | A column's distinct values, sorted (100 by default) |
| `head <file> [-n N]` | The first rows (5 by default) |
| `column <file> <name> [-n N]` | One column's first values (10 by default) |
| `filter <file> <column> --last <span> [-n N]` | Rows from the last span, newest first |
| `convert <file> --to parquet\|csv --output <file> [--table <name>] [--where col=value]...` | The file as the other commands read it, written to a file of its own: one sheet or table per output; with `--where`, only the rows that match |
| `open gui <file> [--filter]` | Opens the file in the window app, when it is installed, and returns at once; `--filter` opens the filter window alone: pick a column's values, then open the rows that pass in the grid or export them |
| `version` | The commit a deployed build came from (`scripts/deploy-cli.sh`) |

Spans follow `journalctl` and systemd: `30min`, `1h 30min`, `2 days`, `1M`
(a month — `m` is a minute). The window ends now, so rows dated in the future
stay out. `--where col=value` keeps the rows whose column, as text, is that
value — the same text `values` prints. Repeat it: the same column again is an
OR, another column an AND, and `col=` matches empty cells. Errors are one line
with exit code 1; a usage error exits with 2.

`convert` writes a CSV the way Excel on this machine opens it in columns with
a double click: the regional format's list separator and decimal (`;` and a
decimal comma in Portuguese, `,` and a point in English), UTF-8 with a BOM,
dates as `2026-12-06 10:30:00`, zoned times in local time. Acrux reads it back
on its own; pandas needs `sep=';', decimal=','`, and DuckDB
`decimal_separator=','`, or the numbers come in as text. The output only
replaces an existing file once it is complete. A wide file is written in
slices of rows, so memory stays bounded whatever its width: 2.4 million rows
of a 700-column file, filtered with `--where`, took 2.1 GB to Parquet and
2.5 GB to CSV.

## How it stays fast

Three rules, no exceptions:

1. **Nothing is materialized.** The data lives in Arrow buffers, a column at a
   time: read when it scrolls into view, dropped when memory runs short. The
   grid asks for one cell at a time, only for cells on screen. There is no
   `DataTable`, no paging, no copy.
2. **Filters are queries, not loops.** Every filter re-scans the file through
   Polars' lazy engine — which sounds slow and is actually tens of
   milliseconds, because only the filtered columns are read.
3. **Script steps compose one lazy plan.** Chained terminal commands aren't
   executed one by one; they're replayed as a single query, so the optimizer
   sees the whole pipeline.

## How it compares

Next to pandas, Polars and DuckDB on an ordinary PC: 4 threads, 8 GB of
memory and a SATA-speed disk, emulated on a laptop.

| | pandas | Polars | DuckDB | Acrux |
|---|---|---|---|---|
| Excel's Portuguese CSV, no parameters | error | error | error | all 6 columns right |
| First 10 rows of the 9 GB, 700-column file | out of memory¹ | out of memory¹ | 0.89 s · 595 MB | 0.78 s · 41 MB |
| The 10 newest rows of that file | out of memory | 18.5 s · 3.5 GB | 1.07 s · 665 MB | 1.20 s · 100 MB |

<sub>¹ With `read_parquet`, what people type first. Reading only the first
rows, pandas takes 3.0 s and Polars 0.75 s. pandas and Polars are timed in an
open session; DuckDB and Acrux as whole commands.</sub>

Acrux runs on Polars, so it isn't faster than Polars in expert hands: it gets
there without the shortcuts, and it never read a messy column wrong without
a word, where DuckDB did once. Its weak spot is height: a file with 100
million rows doesn't fit the desktop app's first screen in 8 GB yet.

Checked on a real 2017 notebook (Core i7-7500U, 8 GB, SATA SSD, Windows 10
with Defender on): `acrux head` showed the first rows of the 9 GB file in
0.4 s with 55 MB (2.1 s the first time after a reboot), and the desktop
app read its first screen's columns in 0.95 s (2.7 s right after the
reboot). DuckDB took 0.8 s and 656 MB for the first rows, and was faster at
the 10 newest rows, 1.2 s against 2.2 s. The notebook also showed what the
benchmark misses, since it times the data and not the window: the window
of the previous, Windows-only app stayed blank for 47 s while its grid set
up the 5 million rows. The current grid keeps nothing per row: in a
Windows 11 virtual machine it shows the file's first screen 0.9 s after
Open. The notebook hasn't been timed with it.
[All the numbers, the method, and where Acrux loses](docs/benchmarks.md).

## Building

```
dotnet build
dotnet run --project src/Acrux.Avalonia -- data.parquet      # the desktop app
dotnet run --project src/Acrux.Cli -- schema data.parquet     # the command line
```

The repo is a three-project solution (`Acrux.sln`): `src/Acrux.Core`, the
UI-less core; `src/Acrux.Avalonia`, the desktop app, on
[Avalonia](https://avaloniaui.net); and `src/Acrux.Cli`, the command line.
Needs the .NET 10 SDK. Both front ends build and run on Windows and Linux.
Point a publish at the project you want:

```
dotnet publish src/Acrux.Avalonia/Acrux.Avalonia.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
dotnet publish src/Acrux.Avalonia/Acrux.Avalonia.csproj -c Release -r linux-x64 --self-contained true
```

Two hard-earned rules are baked into the project file — don't fight them:
never `PublishTrimmed` (the terminal's Roslyn scripting needs the metadata
trimming removes), and the terminal needs `IncludeAllContentForSelfExtract`
in a single file (Roslyn resolves references through `Assembly.Location`,
which is empty inside a pure single-file bundle).

`tests/smoke/run.sh <built acrux binary>` runs every CLI command over small
fixtures and compares the output with `tests/smoke/expected.txt`. Releases are
built by GitHub Actions (`.github/workflows/release.yml`) from a `v*` tag; the
same workflow checks every pull request.

## Dependencies

Everything is restored automatically by `dotnet build` — nothing to install by
hand. The self-contained publish bundles the runtime too, so end users need
nothing at all.

| Package | Version | What it's for |
|---|---|---|
| [Polars.NET](https://www.nuget.org/packages/Polars.NET) (+ `Linq`, `Native.win-x64`, `Native.linux-x64`, `Native.linux-arm64`) | 1.0.1 | The data engine — Rust Polars, reachable from C#; the native package matches the OS and the architecture |
| [Apache.Arrow](https://www.nuget.org/packages/Apache.Arrow) | 23.0.0 | The in-memory columnar format cells are read from (Polars.NET 1.0.1 requires ≥ 23) |
| [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite) | 10.0.14 | Reads SQLite databases; brings the native SQLite for Windows and Linux |
| [Microsoft.CodeAnalysis.CSharp.Scripting](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp.Scripting) | 5.6.0 | Roslyn — compiles the terminal's C# scripts at runtime |
| [Avalonia](https://www.nuget.org/packages/Avalonia) (+ `Desktop`, `Themes.Fluent`) | 12.1.6 | The desktop app's windows, on Windows and Linux |
| [Tmds.DBus.Protocol](https://www.nuget.org/packages/Tmds.DBus.Protocol) | 0.94.1 | Reads the Linux desktop's high contrast setting (the D-Bus client Avalonia itself uses) |

## Under the hood

| File | Role |
|---|---|
| `src/Acrux.Core/DataFrameProvider.cs` | Format detection by content and CSV/Excel/SQLite→parquet conversion |
| `src/Acrux.Core/TextDates.cs` | Dates stored as text become dates only when unambiguous |
| `src/Acrux.Core/FilterEngine.cs` | Excel-style filters as Polars lazy queries |
| `src/Acrux.Core/FilterChoice.cs` | A column filter's checks without a screen, the values past the list included |
| `src/Acrux.Core/PolarsErrors.cs` | Polars errors without the query plan Polars appends |
| `src/Acrux.Core/TimeFilter.cs` | Relative time windows (`--last "2 days"`) as Polars expressions |
| `src/Acrux.Core/ColumnCache.cs` | A table's columns (the file's or a script result's), read as the screen reaches them |
| `src/Acrux.Core/MemoryBudget.cs` | The memory the caches share: half of what is free, theirs included |
| `src/Acrux.Core/PlanOrder.cs` | Reads a Polars plan to tell whether its rows come in the same order every run |
| `src/Acrux.Core/SystemMemory.cs` | The physical memory free right now, on Windows and Linux |
| `src/Acrux.Core/PolarsTableAdapter.cs` | O(1) per-cell reads from Arrow arrays, for every column type |
| `src/Acrux.Core/ScriptHost.cs` | Roslyn evaluation of chained Polars scripts into one lazy plan |
| `src/Acrux.Core/Session.cs` | An open file without a screen: its parquet copy, column cache, filters, hidden columns and script chain |
| `src/Acrux.Core/NativeHeap.cs` | On Linux, gives the memory Polars freed back to the system |
| `src/Acrux.Avalonia/Program.cs` | Entry point: heap limits, stale temp sweep and guaranteed process exit |
| `src/Acrux.Avalonia/MainWindow.cs` | The window: opening files, the bar with the memory, the terminal, filter orchestration |
| `src/Acrux.Avalonia/Grid/TableGrid.cs` | The drawn grid: nothing kept per row, selection, row numbers, keys, Ctrl+C |
| `src/Acrux.Avalonia/Grid/Cells.cs` | What a cell shows without changing the data: null, `###`, `↵`, aligned decimals |
| `src/Acrux.Avalonia/Grid/Palette.cs` | The grid's colors: the brand where it reads, the system's in high contrast |
| `src/Acrux.Avalonia/Grid/ValueBar.cs` | The current cell whole, above the grid |
| `src/Acrux.Avalonia/Grid/Announcer.cs` | What a screen reader hears as you move around the grid |
| `src/Acrux.Avalonia/HighContrast.cs` | The system's high contrast, on Windows and Linux |
| `src/Acrux.Avalonia/FilterDropdown.cs` | The header's filter: distinct values, search, blanks |
| `src/Acrux.Avalonia/ColumnChoice.cs` | The Columns dialog: which columns the grid shows |
| `src/Acrux.Avalonia/TableChoice.cs` | Sheet or table picker for .xlsx and SQLite |
| `src/Acrux.Avalonia/TerminalPanel.cs` | The C# terminal, under the grid |
| `installer/` | The Windows installer (Inno Setup) and the Linux `install.sh` |
| `src/Acrux.Cli/Program.cs` | The command line: one reading route per detected format |

The deeper docs live in [CLAUDE.md](CLAUDE.md): the design principles above in
their strict form, and a catalog of Polars.NET pitfalls. I develop this with
[Claude Code](https://claude.com/claude-code), and every API quirk in that
file was validated in an isolated probe before the app relied on it.

## Status

Personal project, maintained in my free time. Issues and PRs are welcome —
just don't expect an SLA. The desktop app and the command line run on
Windows and Linux; the command line also on 64-bit ARM Linux.

## Privacy

Acrux doesn't send any information to other networked systems unless the
person using it asks it to (a script in the C# terminal can, like any code).
The installer's only download is the Microsoft Visual C++ runtime, from
Microsoft, and only when it is missing
([Microsoft's privacy statement](https://privacy.microsoft.com/privacystatement)).

## License

[MIT](LICENSE) for the code. The logo and icon, by Kat Ribeiro, are under
[CC BY-ND 4.0](https://creativecommons.org/licenses/by-nd/4.0/): share them
unchanged, with credit. A fork goes by its own name and icon. Details in
[assets/brand/NOTICE.md](assets/brand/NOTICE.md).

Every download also carries `THIRD-PARTY-NOTICES.txt` and
`THIRD-PARTY-NOTICES-polars.html`: the licenses of what Acrux includes (.NET,
Avalonia, Skia, Apache Arrow, SQLite, Roslyn, Polars and its Rust crates).
