#!/usr/bin/env bash
# Puts Acrux in the right-click menu of three file managers, under <share>:
# ~/.local/share for install.sh, a package's usr/share for the RPM and the
# .deb. <app> is the command they start, written into each file.
# - Nautilus (GNOME): an extension, read only with nautilus-python installed
#   (Fedora: nautilus-python; Debian and Ubuntu: python3-nautilus);
# - Dolphin (KDE): a service menu;
# - Nemo (Cinnamon): two actions.
# Thunar keeps its actions in one file of the user's (uca.xml), which no
# installer should rewrite. Removed by uninstall.sh (per user) or with the
# package.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
app=${1:?app: the command that starts Acrux}
share=${2:?share: where the menus go, e.g. ~/.local/share}

escaped=$(printf '%s' "$app" | sed 's/[\\&|]/\\&/g')   # for sed's replacement
put() {   # file folder mode
    mkdir -p "$share/$2"
    sed "s|@ACRUX@|$escaped|g" "$here/$1" > "$share/$2/$1"
    chmod "$3" "$share/$2/$1"
}
put acrux.py nautilus-python/extensions 644
put acrux-menu.desktop kio/servicemenus 755   # Plasma 6 skips a user's service menu that isn't executable
put acrux-open.nemo_action nemo/actions 644
put acrux-filter.nemo_action nemo/actions 644
