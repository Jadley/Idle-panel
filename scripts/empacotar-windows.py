"""Compila o painel x64 e cria o ZIP portátil para Windows."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import tempfile
from urllib.request import urlopen
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "windows/IdlePanel.csproj"
HUNT_NAME = "Hunt-for-PokeIdle-1.0.20.zip"
HUNT_SHA256 = "8425c5d25d0f2a31acb958be1719b8db53514fc9c69fb2a5ec81bd9a3ccf2150"
HUNT_URL = ("https://clients2.google.com/service/update2/crx?response=redirect&"
            "prodversion=152.0.0.0&acceptformat=crx3&x=id%3Dmhnplloljgchpfpcpbhmcokmnefodjnh%26uc")

AUTOHUNT_NAME = "Auto-Hunt-for-PokeIdle-1.1.1.zip"
AUTOHUNT_SHA256 = "4c9e1d9601842ee20efcf7fa3bdaae0083eb425ca001bffe84c0eacb5362c98c"
AUTOHUNT_URL = ("https://clients2.google.com/service/update2/crx?response=redirect&"
                "prodversion=152.0.0.0&acceptformat=crx3&x=id%3Dnjdfockaafkfolaocfkocpcieieokndb%26uc")


def crx_zip_payload(source, url, expected_sha256, label):
    if source:
        payload = source.read_bytes()
    else:
        with urlopen(url, timeout=45) as response:
            crx = response.read()
        magic, version, header = struct.unpack_from("<4sII", crx)
        if magic != b"Cr24" or version != 3:
            raise ValueError(f"O Google não retornou o pacote CRX3 da {label}.")
        payload = crx[12 + header:]
    if hashlib.sha256(payload).hexdigest() != expected_sha256:
        raise ValueError(f"O pacote da {label} mudou (SHA-256 inválido).")
    return payload


def hunt_payload(source):
    return crx_zip_payload(source, HUNT_URL, HUNT_SHA256, "/hunt")


def protect_executable(staging):
    assets = json.loads((PROJECT.parent / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    key = next(k for k in assets["libraries"] if k.lower().startswith("microsoft.netframework.referenceassemblies.net48/"))
    relative = Path(assets["libraries"][key]["path"]) / "build/.NETFramework/v4.8"
    refs = next(Path(folder) / relative for folder in assets["packageFolders"] if (Path(folder) / relative).is_dir())
    config = ET.parse(ROOT / "instaladores/obfuscar.xml")
    for name, path in [("InPath", staging / "build"), ("OutPath", staging / "protegido")]:
        config.find(f"Var[@name='{name}']").set("value", str(path))
    ET.SubElement(config.getroot(), "AssemblySearchPath", path=str(refs))
    config_path = staging / "obfuscar.xml"
    config.write(config_path, encoding="utf-8", xml_declaration=True)
    subprocess.run(["dotnet", "tool", "restore"], cwd=ROOT, check=True)
    subprocess.run(["dotnet", "tool", "run", "obfuscar.console", str(config_path)], cwd=ROOT, check=True)
    return staging / "protegido" / "IdlePanel.exe"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--destino", type=Path, default=ROOT / "dist")
    parser.add_argument("--hunt-zip", type=Path, help="ZIP original verificado da /hunt 1.0.20")
    parser.add_argument("--sem-restaurar", action="store_true", help="usar dependências NuGet já restauradas")
    args = parser.parse_args()
    included = ROOT / "downloads" / HUNT_NAME
    payload = hunt_payload(args.hunt_zip or (included if included.is_file() else None))
    included_auto = ROOT / "downloads" / AUTOHUNT_NAME
    auto_payload = crx_zip_payload(included_auto if included_auto.is_file() else None, AUTOHUNT_URL, AUTOHUNT_SHA256, "Auto Hunt")
    args.destino.mkdir(parents=True, exist_ok=True)
    version = ET.parse(PROJECT).findtext("PropertyGroup/Version")
    output = args.destino / f"IdlePanel-v{version}-Windows-x64.zip"
    with tempfile.TemporaryDirectory(dir=args.destino) as staging:
        staging = Path(staging)
        build = staging / "build"
        command = ["dotnet", "build", str(PROJECT), "-c", "Release", "-o", str(build)]
        if args.sem_restaurar:
            command.append("--no-restore")
        subprocess.run(command, check=True)
        protected = protect_executable(staging.resolve())
        files = ["IdlePanel.exe", "IdlePanel.exe.config", "Microsoft.Web.WebView2.Core.dll",
                 "Microsoft.Web.WebView2.WinForms.dll", "runtimes/win-x64/native/WebView2Loader.dll", "Licencas/WebView2.txt"]
        archive = staging / output.name
        with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED) as package:
            for name in files:
                package.write(protected if name == "IdlePanel.exe" else build / name, name)
            package.writestr(f"Extensoes/{HUNT_NAME}", payload)
            package.writestr(f"Extensoes/{AUTOHUNT_NAME}", auto_payload)
        with zipfile.ZipFile(archive) as package:
            if package.testzip() is not None:
                raise ValueError("Falha na verificação do ZIP.")
        archive.replace(output)
    print(output)


if __name__ == "__main__":
    main()
