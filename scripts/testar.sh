#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
runtime="${1:?Passe o caminho para o executável Electron}"
profile="$(mktemp -d)"
trap 'rm -rf "$profile"' EXIT
port="$(node -e 'const s=require("net").createServer();s.listen(0,"127.0.0.1",()=>{console.log(s.address().port);s.close()})')"
"$runtime" "$root/test" "$profile" "$port" seed
"$runtime" "$root/test" "$profile" "$port" verify
