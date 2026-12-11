"""Build and archive a ScreenLingo release on its target operating system."""
import argparse
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
VERSION = (ROOT / "VERSION").read_text().strip()


def run(*args):
    subprocess.run(args, cwd=ROOT, check=True)


def build(target):
    host = {"windows-x64": ("win32", "amd64"), "macos-arm64": ("darwin", "arm64"),
            "linux-x64": ("linux", "x86_64")}
    if (sys.platform, platform.machine().lower()) != host[target]:
        raise SystemExit(f"Build {target} on a matching host")
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-(alpha|beta|rc)\.[0-9]+", VERSION):
        raise ValueError("Expected a prerelease in VERSION")
    name = f"ScreenLingo-v{VERSION}-{target}"
    stage = BUILD / name
    stage.mkdir(parents=True, exist_ok=True)
    if target == "windows-x64":
        run("powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "build.ps1")
        run("powershell", "-NoProfile", "-Command",
            "if ((Get-Item ScreenLingo.exe).VersionInfo.ProductVersion -ne '" + VERSION + "') { exit 1 }")
        files = ["ScreenLingo.exe", "setup-local.ps1", "local/translate.py", "local/ocr.py", "local/install_ocr.py"]
    else:
        import tkinter  # The frozen interface uses the build interpreter's Tcl/Tk.
        run(sys.executable, "-m", "pip", "install", "pyinstaller==6.16.0")
        bundle = BUILD / "frozen"
        options = ["--distpath", str(bundle), "--workpath", str(BUILD / "pyinstaller"),
                   "--specpath", str(BUILD), "--noconfirm", "--windowed", "--name", "ScreenLingo",
                   "--add-data", str(ROOT / "local/translate.py") + ":local"]
        if sys.platform == "darwin":
            helper = BUILD / "vision-ocr"
            run("xcrun", "swiftc", "-O", "portable/vision.swift", "-o", str(helper))
            options += ["--osx-bundle-identifier", "app.screenlingo.desktop",
                        "--add-binary", str(helper) + ":."]
        run(sys.executable, "-m", "PyInstaller", *options, str(ROOT / "portable/screenlingo.py"))
        app = "ScreenLingo.app" if sys.platform == "darwin" else "ScreenLingo"
        shutil.copytree(bundle / app, stage / app, symlinks=True, dirs_exist_ok=True)
        files = ["setup-local.sh"]
    for rel in [*files, "README.md", "VERSION", "requirements-local.txt", "local/install_model.py"]:
        dest = stage / rel
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(ROOT / rel, dest)
    releases = BUILD / "release"
    releases.mkdir(exist_ok=True)
    if sys.platform == "darwin":
        archive = releases / (name + ".zip")
        run("ditto", "-c", "-k", "--keepParent", str(stage), str(archive))
        run("codesign", "--verify", "--deep", str(stage / "ScreenLingo.app"))
    elif sys.platform == "linux":
        archive = releases / (name + ".tar.gz")
        with tarfile.open(archive, "w:gz") as stream:
            stream.add(stage, arcname=name)
        with tarfile.open(archive) as stream:
            assert stream.getmember(name + "/ScreenLingo/ScreenLingo").mode & 0o111
    else:
        archive = Path(shutil.make_archive(str(releases / name), "zip", BUILD, name))
    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as stream:
            if stream.testzip() is not None:
                raise ValueError("Corrupt release ZIP")
    print(archive)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=["windows-x64", "macos-arm64", "linux-x64"])
    build(parser.parse_args().platform)
