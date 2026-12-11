"""Exercise the extracted user package, real English OCR and real OPUS inference."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def run(*args, **kwargs):
    subprocess.run(args, check=True, **kwargs)


def main():
    root = Path(__file__).resolve().parents[1]
    mac = sys.platform == "darwin"
    platform = "macos-arm64" if mac else "linux-x64"
    version = (root / "VERSION").read_text().strip()
    name = f"ScreenLingo-v{version}-{platform}"
    archive = root / "build/release" / (name + (".zip" if mac else ".tar.gz"))
    run(sys.executable, "-m", "pip", "install", "Pillow")
    from PIL import Image, ImageDraw, ImageFont

    with tempfile.TemporaryDirectory(prefix="ScreenLingo test ") as temp:
        folder = Path(temp)
        if mac:
            run("ditto", "-x", "-k", archive, folder)
        else:
            run("tar", "-xzf", archive, "-C", folder)
        package = folder / name
        run("sh", package / "setup-local.sh", "opus", env=dict(os.environ, PYTHON=sys.executable))
        app = package / ("ScreenLingo.app/Contents/MacOS/ScreenLingo" if mac else "ScreenLingo/ScreenLingo")
        image = Image.new("RGB", (640, 120), "white")
        font = "/System/Library/Fonts/Supplemental/Arial.ttf" if mac else "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
        ImageDraw.Draw(image).text((30, 25), "Save changes", font=ImageFont.truetype(font, 44), fill="black")
        fixture, output = folder / "text.png", folder / "translation.json"
        image.save(fixture)
        run(app, "--translate-image", fixture, "--output", output, timeout=240)
        result = json.loads(output.read_text(encoding="utf-8"))
        assert result["source"] == ["Save changes"], result
        assert len(result["translation"]) == 1 and any("\u4e00" <= c <= "\u9fff" for c in result["translation"][0]), result
        print(result)


if __name__ == "__main__":
    main()
