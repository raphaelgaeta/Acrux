"""Acrux in Nautilus's right-click menu (nautilus-python): "Acrux", with
"Open in Acrux" and "Filter...", on one local file of a type Acrux opens.

The menu only starts the app (@ACRUX@, filled in by install-menus.sh): a
bug here would run inside Nautilus's own process, the app doesn't. Nautilus
reads extensions when it starts: after a change, `nautilus -q` and open it
again.
"""
from gi.repository import GLib, GObject, Nautilus

APP = "@ACRUX@"

# acrux.desktop's MimeType (installer/linux/install.sh, the RPM, the .deb),
# the types of installer/acrux.iss's extensions: change one list, change all
TYPES = (
    "application/vnd.apache.parquet",
    "text/csv",
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    "application/vnd.sqlite3",
)


class AcruxMenu(GObject.GObject, Nautilus.MenuProvider):
    # Nautilus 43 and later call get_file_items(files); 42 and older
    # (Ubuntu 22.04) get_file_items(window, files)
    def get_file_items(self, *args):
        files = args[-1]
        if len(files) != 1:
            return []
        file = files[0]
        path = file.get_location().get_path()   # None when the file isn't on a local disk
        if path is None or file.is_directory() or not any(file.is_mime_type(t) for t in TYPES):
            return []

        submenu = Nautilus.Menu()
        for name, label, options in (("open", "Open in Acrux", []), ("filter", "Filter...", ["--filter"])):
            item = Nautilus.MenuItem(name=f"Acrux::{name}", label=label)
            item.connect("activate", self.start, [*options, path])
            submenu.append_item(item)
        top = Nautilus.MenuItem(name="Acrux::menu", label="Acrux")
        top.set_submenu(submenu)
        return [top]

    def start(self, _item, arguments):
        # spawn_async, not subprocess: GLib reaps the child, so no zombie stays in Nautilus
        GLib.spawn_async([APP, *arguments])
