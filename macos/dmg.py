"""Build a read-only Finder installer from a signed PactLock.app on macOS."""
from importlib.metadata import distribution
from pathlib import Path
import subprocess
import sys
import tempfile

if sys.platform != "darwin":
    raise SystemExit("Build the disk image on macOS with Xcode command line tools.")

from dmgbuild import build_dmg


def make_image(app: Path, output: Path) -> None:
    if app.name != "PactLock.app" or not app.is_dir() or output.suffix != ".dmg":
        raise ValueError("Expected a PactLock.app bundle and a .dmg destination")
    subprocess.run(["codesign", "--verify", "--deep", "--strict", str(app)], check=True)
    # Keep the previous installer intact until the new image passes verification.
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        image = Path(temp, output.name)
        # Include the license of the bundled, Retina-ready Finder arrow.
        notice = Path(temp, ".dmgbuild-license.txt")
        notice.write_text(distribution("dmgbuild").read_text("licenses/LICENSE"), encoding="utf-8")
        build_dmg(str(image), "PactLock", settings={
            "format": "UDZO",
            "compression_level": 9,
            "filesystem": "HFS+",
            "files": [str(app), str(notice)],
            "symlinks": {"Applications": "/Applications"},
            "icon": str(Path(__file__).with_name("PactLock.icns")),
            "background": "builtin-arrow",
            "window_rect": ((140, 160), (640, 240)),
            "icon_size": 112,
            "text_size": 14,
            "icon_locations": {app.name: (148, 115), "Applications": (492, 115)},
        })
        subprocess.run(["hdiutil", "verify", str(image)], check=True)
        image.replace(output)
    print(f"Built {output.name}")


if __name__ == "__main__":
    make_image(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
