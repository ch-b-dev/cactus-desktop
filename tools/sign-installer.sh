#!/usr/bin/env bash
# Signs an installer, so that installed copies of Cactus accept it as an update. Publish both files in the release.
# The private key is never in this repository. Without it, installed copies can't be updated any more.
set -euo pipefail
file=${1:?Give the path of the installer}
key=${CACTUS_UPDATE_KEY:-$HOME/AndroidKeys/cactus-desktop/update-key.pem}
app=$(dirname "$0")/../src/Cactus.Desktop/AppUpdate.cs
grep -q "$(openssl pkey -in "$key" -pubout -outform DER | base64 -w0)" "$app" || { echo "This key doesn't belong to the one in AppUpdate.cs." >&2; exit 1; }
openssl dgst -sha256 -sign "$key" -out "$file.sig" "$file"
echo "Made $file.sig"
