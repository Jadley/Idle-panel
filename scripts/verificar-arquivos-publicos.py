"""Rejeita arquivos locais de credenciais e sessões em uma árvore Git pública."""
from pathlib import PurePosixPath
import subprocess
import sys

PRIVATE_DIRECTORIES = {".codex", ".claude", ".cursor", ".openai", ".aws", ".ssh", ".kube"}
PRIVATE_FILES = {
    ".claude.json", ".mcp.json", "mcp.json", ".netrc", ".git-credentials",
    "auth.json", "credentials.json", "storagestate.json", "storage-state.json",
    "cookies", "cookies-journal", "login data",
}
PRIVATE_SUFFIXES = {".pem", ".p12", ".pfx", ".key", ".kdbx", ".har", ".sqlite", ".sqlite3"}


def contains_local_data(path):
    parts = PurePosixPath(path.casefold()).parts
    name = parts[-1]
    local_environment = (name == ".env" or name.startswith(".env.")) and name != ".env.example"
    return bool(
        PRIVATE_DIRECTORIES.intersection(parts)
        or name in PRIVATE_FILES
        or local_environment
        or PurePosixPath(name).suffix in PRIVATE_SUFFIXES
    )


def main():
    tracked = subprocess.check_output(["git", "ls-files", "-z"]).decode(errors="surrogateescape")
    blocked = sum(contains_local_data(path) for path in tracked.split("\0") if path)
    if blocked:
        print(
            f"{blocked} arquivo(s) de configuração local ou sessão no Git. "
            "Revise os arquivos versionados localmente antes de publicar.",
            file=sys.stderr,
        )
        return 1
    print("Nenhum caminho reservado para sessões ou credenciais está no Git.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
