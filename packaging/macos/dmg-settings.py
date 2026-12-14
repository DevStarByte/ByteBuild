# dmgbuild settings for the ByteBuild .dmg: the app and an Applications link to drag it onto.
# package.sh runs: dmgbuild -s dmg-settings.py -D app=<ByteBuild.app> -D icon=<icns> ByteBuild <out.dmg>
import os.path

app = defines["app"]  # noqa: F821 (provided by dmgbuild)
app_name = os.path.basename(app)

format = "UDZO"
filesystem = "HFS+"
files = [app]
symlinks = {"Applications": "/Applications"}
icon = defines["icon"]  # noqa: F821  volume icon
window_rect = ((200, 160), (640, 400))
default_view = "icon-view"
show_status_bar = False
show_toolbar = False
show_sidebar = False
icon_size = 96
icon_locations = {app_name: (170, 190), "Applications": (470, 190)}
