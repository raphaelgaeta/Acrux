"""Writes make_stress_parquet.py's files at larger scales, into one folder. By
default the wide file at 5 and 50 million rows (700 columns, ~9 and ~90 GB)
and the narrow one at 100, 200 and 500 million (10 columns, ~2.6, ~5 and
~13 GB): a column of the narrow file is as long as one of a wide file with
that many rows, which would not fit on most disks (500 million × 700 is ~900 GB).

Each file is the smaller one made longer: the seeds are per column and per row
group, so the first 5 million rows of the 50 million file are the 5 million
file, value for value. Files are named as bench.py names them (tall_ up to 10
columns, stress_ above). A file already in the folder is kept, so a run that
stopped picks up at the first missing file; before each file, the script
checks that it and the ones after it fit on the disk.
Usage: python3 make_scale_series.py <folder> [COLUMNSxROWS ...]   e.g. 700x50M 10x1B   (needs numpy and pyarrow)"""
import argparse, os, re, shutil, sys
from make_stress_parquet import write

SERIES = ["700x5M", "700x50M", "10x100M", "10x200M", "10x500M"]
BYTES_PER_CELL = 2.7   # measured: 2.58 on the wide file, 2.61 on the tall one
UNITS = {"": 1, "K": 10**3, "M": 10**6, "B": 10**9}

def parse(spec):
    m = re.fullmatch(r"(\d+)x(\d+)([KMB]?)", spec)
    if not m:
        raise argparse.ArgumentTypeError(f"{spec}: expected COLUMNSxROWS, like 700x50M")
    return int(m[1]), int(m[2]) * UNITS[m[3]]

def name(columns, rows):
    count = f"{rows // 10**6}M" if rows % 10**6 == 0 else str(rows)
    return f"{'tall' if columns <= 10 else 'stress'}_{columns}cols_{count}rows.parquet"

def main():
    p = argparse.ArgumentParser()
    p.add_argument("folder")
    p.add_argument("specs", nargs="*", type=parse, default=[parse(s) for s in SERIES], metavar="COLUMNSxROWS")
    a = p.parse_args()
    os.makedirs(a.folder, exist_ok=True)
    todo = []
    for columns, rows in a.specs:
        out = os.path.join(a.folder, name(columns, rows))
        if os.path.exists(out):
            print(f"{out}: already there, kept", file=sys.stderr)
        else:
            todo.append((out, columns, rows, columns * rows * BYTES_PER_CELL))
    for k, (out, columns, rows, size) in enumerate(todo):
        need = sum(t[3] for t in todo[k:]) * 1.1
        partial = out + ".partial"   # left by a run that stopped; written over
        free = shutil.disk_usage(a.folder).free + (os.path.getsize(partial) if os.path.exists(partial) else 0)
        if need > free:
            sys.exit(f"{out}: the {len(todo) - k} file(s) left need ~{need / 1e9:.0f} GB with a 10% margin, "
                     f"and the disk has {free / 1e9:.0f} GB free")
        print(f"{out}: {columns} columns × {rows:,} rows, ~{size / 1e9:.1f} GB ({k + 1} of {len(todo)})", file=sys.stderr)
        write(out, rows, columns)

if __name__ == "__main__":
    main()
