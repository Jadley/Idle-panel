"""Teste com WebKit real e duas contas fictícias em um servidor de loopback."""
import http.server
import json
import os
import pathlib
import plistlib
import shutil
import subprocess
import tempfile
import threading
import uuid
import zipfile

here = pathlib.Path(__file__).resolve().parent
source = here.parents[1] / "nativo"


class Fixture(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != "/app":
            self.send_error(404)
            return
        body = (here / "jogo.html").read_bytes()
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


with tempfile.TemporaryDirectory() as folder:
    temp = pathlib.Path(folder)
    bundle = temp / "Teste do painel.app"
    binary = bundle / "Contents/MacOS/Teste"
    assets = bundle / "Contents/Resources"
    binary.parent.mkdir(parents=True)
    assets.mkdir()
    shutil.copy(source / "EstadoDoJogo.js", assets)
    for name in ["simbolo.png", "faixa-clara.png", "faixa-escura.png"]:
        shutil.copy(source.parent / "marca" / name, assets)
    plist = plistlib.loads((source / "Info.plist").read_bytes())
    plist.update(CFBundleIdentifier="com.jadlabs.painelpokeidle.fixture", CFBundleExecutable="Teste",
                 CFBundleName="Teste local do Painel", NSAppTransportSecurity={"NSAllowsLocalNetworking": True})
    (bundle / "Contents/Info.plist").write_bytes(plistlib.dumps(plist))
    subprocess.run(["xcrun", "swiftc", "-module-cache-path", os.getenv("SWIFT_MODULECACHE_PATH", temp / "cache"),
                    "-target", "arm64-apple-macos14.0", *sorted(p for p in source.glob("*.swift") if p.name != "main.swift"),
                    here / "main.swift", "-o", binary], check=True)
    subprocess.run(["codesign", "--force", "--sign", "-", bundle], check=True)
    with zipfile.ZipFile(temp / "extensao.zip", "w") as package:
        package.writestr("manifest.json", json.dumps({
            "manifest_version": 3, "name": "Diagnóstico local", "version": "1.0",
            "description": "Validação das duas sessões", "permissions": ["storage"],
            "content_scripts": [{"matches": ["http://127.0.0.1/*"], "js": ["conta.js"]}]}))
        package.writestr("conta.js", """
            chrome.storage.local.get("identidade", data => {
                const id = data.identidade || String(Math.random());
                chrome.storage.local.set({identidade: id}, () => {
                    document.documentElement.dataset.extensao = id;
                });
            });
        """)
    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Fixture) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        url = f"http://127.0.0.1:{server.server_port}/app"
        ids = [str(uuid.uuid4()) for _ in range(2)]
        def run(phase):
            subprocess.run([binary, phase, url, *ids, temp], timeout=85, check=True)
        try:
            run("gravar")
            run("validar")
        finally:
            run("limpar")
            server.shutdown()
