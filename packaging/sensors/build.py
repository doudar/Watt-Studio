"""Build a platform-native, directory-based sensor helper with its own runtime."""
import argparse
import importlib.metadata
import os
from pathlib import Path
import shutil
import subprocess
import sys
import sysconfig
import tempfile
import venv

HERE = Path(__file__).resolve().parent


def notices(destination):
    """Run inside the build environment to copy the bundled packages' license files."""
    destination.mkdir(parents=True, exist_ok=True)
    versions = []
    for dist in importlib.metadata.distributions():
        name = dist.metadata["Name"]
        if name == "pip":
            continue
        versions.append(f"{name} {dist.version}    https://pypi.org/project/{name}/{dist.version}/")
        for file in dist.files or []:
            if file.name.lower().startswith(("license", "licence", "copying", "notice")) and file.suffix != ".py":
                source = Path(dist.locate_file(file))
                if source.is_file():
                    shutil.copyfile(source, destination / f"{name}-{file.name}")
    (destination / "Packages.txt").write_text("\n".join(sorted(versions)) + "\n", encoding="utf-8")
    license_file = Path(sysconfig.get_path("stdlib")) / "LICENSE.txt"
    if not license_file.is_file():
        license_file = Path(sys.base_prefix) / "LICENSE.txt"
    if license_file.is_file():
        shutil.copyfile(license_file, destination / "Python-LICENSE.txt")


def freeze(python, work, output):
    env = {**os.environ, "PYINSTALLER_CONFIG_DIR": str(work / "cache")}
    subprocess.run([python, "-m", "PyInstaller", "--onedir", "--noupx", "--noconfirm",
                    "--name", "watt-sensors", "--collect-submodules", "zeroconf",
                    "--distpath", work / "dist", "--workpath", work / "build",
                    "--specpath", work, HERE / "bridge.py"], cwd=work, env=env, check=True)
    package = work / "dist" / "watt-sensors"
    subprocess.run([python, Path(__file__).resolve(), "--notices", package / "Notices"], check=True)
    # Keep symlinks intact, including macOS framework layouts.
    shutil.copytree(package, output, symlinks=True, dirs_exist_ok=True)
    helper = output / ("watt-sensors.exe" if os.name == "nt" else "watt-sensors")
    subprocess.run([helper, "self-test"], timeout=60, check=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", required=True, type=Path)
    output = parser.parse_args().output.resolve()
    with tempfile.TemporaryDirectory(prefix="watt-sensors-") as tmp:
        work = Path(tmp)
        venv.EnvBuilder(with_pip=True).create(work / "venv")
        python = work / "venv" / ("Scripts/python.exe" if os.name == "nt" else "bin/python")
        subprocess.run([python, "-m", "pip", "install", "--disable-pip-version-check",
                        "-r", HERE / "requirements.txt"], check=True)
        freeze(python, work, output)


if __name__ == "__main__":
    if sys.argv[1:2] == ["--notices"]:
        notices(Path(sys.argv[2]))
    else:
        main()
