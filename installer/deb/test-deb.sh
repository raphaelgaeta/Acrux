#!/usr/bin/env bash
# Installs the .deb files of a folder with apt, as root in a clean Debian or
# Ubuntu (a container), and checks them: the smoke test through /usr/bin/acrux
# and, on amd64, the desktop app opening a parquet on Xvfb. With
# --expect-refused, apt must turn the command line down instead (the arm64
# build on a glibc older than 2.39).
#
#   installer/deb/test-deb.sh <folder with the .deb files> [--expect-refused]
#
# CI runs it in each container of the "deb" job; locally:
#   podman run --rm -v .:/repo:ro,Z -v <debs>:/debs:ro,Z debian:13 /repo/installer/deb/test-deb.sh /debs
set -uo pipefail

# absolute: apt reads "debs/acrux_….deb" as package "debs" from release
# "acrux_….deb"; only a path starting with / or ./ is a file to it
debs=$(cd "${1:?folder with the .deb files}" && pwd)
here=$(cd "$(dirname "$0")/../.." && pwd)
export DEBIAN_FRONTEND=noninteractive
. /etc/os-release
arch=$(dpkg --print-architecture)

packages=("$debs"/acrux_*_"$arch".deb)
[[ $arch == amd64 ]] && packages+=("$debs"/acrux-desktop_*_amd64.deb)
extra=(sqlite3 tzdata diffutils)
[[ $arch == amd64 ]] && extra+=(xvfb procps)   # procps: pgrep, missing from Debian's images

apt-get update -qq > /dev/null
if [[ ${2:-} == --expect-refused ]]; then
    # without -qq: it hides the line that says why apt refused
    if apt-get install -y "${packages[@]}" > /tmp/apt.log 2>&1; then
        echo "$PRETTY_NAME $arch: apt installed acrux, which should have been refused" >&2
        exit 1
    fi
    grep -E 'Depends: libc6' /tmp/apt.log || { cat /tmp/apt.log; exit 1; }
    echo "$PRETTY_NAME $arch: refused, as expected"
    exit 0
fi

apt-get install -y -qq "${packages[@]}" "${extra[@]}" > /tmp/apt.log 2>&1 || { cat /tmp/apt.log; exit 1; }
echo "$PRETTY_NAME $arch: $(acrux version), $(dpkg-query -W -f '${Package} ' acrux acrux-desktop 2>/dev/null)"

work=$(mktemp -d)
cp -r "$here/tests" "$work/"
bash "$work/tests/smoke/run.sh" /usr/bin/acrux || exit 1

if [[ $arch == amd64 ]]; then
    # "Acrux" in the right-click menu of Nautilus, Dolphin and Nemo, starting the packaged app
    for f in nautilus-python/extensions/acrux.py kio/servicemenus/acrux-menu.desktop \
        nemo/actions/acrux-open.nemo_action nemo/actions/acrux-filter.nemo_action; do
        grep -q /usr/bin/acrux-desktop "/usr/share/$f" || { echo "the right-click menu $f is missing or doesn't start the app" >&2; exit 1; }
    done
    dpkg-query -W -f '${Suggests}\n' acrux-desktop | grep -q python3-nautilus || { echo "acrux-desktop doesn't suggest python3-nautilus" >&2; exit 1; }
    echo "the right-click menus are in place"

    Xvfb :99 -screen 0 1280x800x24 > /dev/null 2>&1 &
    sleep 2
    DISPLAY=:99 timeout 10 acrux-desktop "$work/tests/smoke/fixtures/tipos.parquet" > "$work/app.log" 2>&1
    status=$?
    # 124: still open when the timeout ended it, which is what we want
    if [[ $status != 124 || -s $work/app.log ]]; then
        echo "the desktop app exited with $status:" >&2
        cat "$work/app.log" >&2
        exit 1
    fi
    echo "the desktop app opened a parquet and stayed open"

    # the CLI's open gui finds the app the .deb installed (<lib>/acrux next to
    # <lib>/acrux-cli) and returns at once; --filter opens the filter window
    fixtures=$work/tests/smoke/fixtures
    DISPLAY=:99 acrux open gui "$fixtures/tipos.parquet" > "$work/gui.log" 2>&1 || { cat "$work/gui.log" >&2; exit 1; }
    DISPLAY=:99 acrux open gui "$fixtures/vendas.csv" --filter >> "$work/gui.log" 2>&1 || { cat "$work/gui.log" >&2; exit 1; }
    sleep 5
    running=$(pgrep -a -x Acrux)
    if ! grep -q -- " $fixtures/tipos.parquet\$" <<< "$running" || ! grep -q -- " --filter $fixtures/vendas.csv\$" <<< "$running"; then
        echo "open gui: the app didn't stay open with its arguments; running: $running" >&2
        cat "$work/gui.log" >&2
        exit 1
    fi
    pkill -x Acrux
    echo "open gui opened the grid and the filter window"
    kill %1 2> /dev/null

    # with no display, open gui refuses instead of starting a window no one sees
    if env -u DISPLAY -u WAYLAND_DISPLAY acrux open gui "$fixtures/vendas.csv" 2> "$work/nodisplay.log"; then
        echo "open gui with no display should have refused" >&2
        exit 1
    fi
    grep -q 'no graphical session' "$work/nodisplay.log" || { cat "$work/nodisplay.log" >&2; exit 1; }
    echo "open gui refused with no display"
fi
