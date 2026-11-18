"""Gera o instalador a partir de um pacote compilado pelos scripts de empacotamento."""
import argparse
import os
from pathlib import Path
import plistlib
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plataforma", choices=["mac", "windows"])
    parser.add_argument("--dist", type=Path, default=ROOT / "dist")
    args = parser.parse_args()
    dest = args.dist.resolve()
    mac = args.plataforma == "mac"
    version = plistlib.loads((ROOT / "nativo/Info.plist").read_bytes())["CFBundleShortVersionString"]
    if version != ET.parse(ROOT / "windows/IdlePanel.csproj").findtext("PropertyGroup/Version"):
        parser.error("As versões do Mac e do Windows precisam coincidir.")
    platform = "macOS-Apple-Silicon" if mac else "Windows-x64"
    archive = dest / f"IdlePanel-v{version}-{platform}.zip"
    if not archive.is_file():
        parser.error(f"Compile o app primeiro. Pacote esperado em {archive}")
    with tempfile.TemporaryDirectory(dir=dest) as work:
        staging = Path(work)
        payload = staging / "app"
        payload.mkdir()
        if mac:
            subprocess.run(["ditto", "-x", "-k", archive, payload], check=True)
            bundle = payload / "IdlePanel.app"
            subprocess.run(["codesign", "--verify", "--deep", "--strict", bundle], check=True)
            (payload / "Applications").symlink_to("/Applications")
            product = staging / "IdlePanel-macOS-Apple-Silicon.dmg"
            subprocess.run(["hdiutil", "create", "-volname", "IdlePanel", "-srcfolder",
                            payload, "-format", "UDZO", product], check=True)
            subprocess.run(["hdiutil", "verify", product], check=True)
        else:
            with zipfile.ZipFile(archive) as package:
                package.extractall(payload)
            product = staging / "IdlePanel-Windows-x64-Setup.exe"
            flag = "/" if os.name == "nt" else "-"
            defines = {"VERSION": version, "PAYLOAD": payload, "OUTPUT": product,
                       "ICON": ROOT / "windows/Painel.ico"}
            subprocess.run(["makensis", f"{flag}V2", *[f"{flag}D{k}={v}" for k, v in defines.items()],
                            ROOT / "instaladores/windows.nsi"], check=True)
        output = dest / product.name
        product.replace(output)
        print(output)


if __name__ == "__main__":
    main()
