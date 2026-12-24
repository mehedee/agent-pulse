#!/bin/bash
# Builds, signs and publishes a Mac release: bash Mac/release.sh [--dry-run]
# Needs a Developer ID certificate, gh signed in, docs/releases/<version>.md and the update key below.
set -euo pipefail
cd "$(dirname "$0")/.."
key="${AGENTPULSE_KEY:-$HOME/.agentpulse/release-signing-key.p8}"
export SIGN_IDENTITY="${SIGN_IDENTITY:-Developer ID Application}"
repo=mehedee/agent-pulse
version=$(sed -n 's/^version=//p' Mac/build.sh)
notes=docs/releases/$version.md
[[ -f "$key" ]] || { echo "No update key at $key" >&2; exit 1; }
[[ -f "$notes" ]] || { echo "Write $notes first" >&2; exit 1; }
bash Mac/build.sh dmg
out/AgentPulse.app/Contents/MacOS/AgentPulse --selftest > out/selftest.txt || { grep '^FAIL' out/selftest.txt; exit 1; }
dmg=out/AgentPulse-$version.dmg
dir=out/release-$version; mkdir -p "$dir"
hash=$(shasum -a 256 "$dmg" | cut -d' ' -f1)
printf '{"version":"%s","notes":"AgentPulse %s","published":"%s","mac":{"url":"https://github.com/%s/releases/download/v%s/AgentPulse-%s.dmg","sha256":"%s","size":%s}}\n' \
  "$version" "$version" "$(date -u +%FT%TZ)" "$repo" "$version" "$version" "$hash" "$(stat -f %z "$dmg")" > "$dir/manifest.json"
xcrun swift Mac/tools/sign-release.swift sign "$key" "$dir/manifest.json" > "$dir/manifest.json.sig"
{ tail -n +3 "$notes"; printf '\nSHA-256 of `AgentPulse-%s.dmg`: `%s`\n' "$version" "$hash"; } > "$dir/notes.md"
cat "$dir/manifest.json"
if [[ "${1:-}" == --dry-run ]]; then echo "Dry run: not published."; exit; fi
[[ -z "$(git status --porcelain)" ]] || { echo "Commit your changes first" >&2; exit 1; }
[[ "$(git rev-parse HEAD)" == "$(git ls-remote origin refs/heads/main | cut -f1)" ]] || { echo "Push main first" >&2; exit 1; }
gh release create "v$version" "$dmg" "$dir/manifest.json" "$dir/manifest.json.sig" --repo "$repo" --target "$(git rev-parse HEAD)" --title "AgentPulse $version" --notes-file "$dir/notes.md"
