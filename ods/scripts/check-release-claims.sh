#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MANIFEST="${ROOT_DIR}/manifest.json"
MATRIX="${ROOT_DIR}/docs/SUPPORT-MATRIX.md"
TRUTH="${ROOT_DIR}/docs/PLATFORM-TRUTH-TABLE.md"

fail() { echo "[FAIL] $1"; exit 1; }
pass() { echo "[PASS] $1"; }

command -v jq >/dev/null 2>&1 || fail "jq is required"
test -f "$MANIFEST" || fail "manifest.json missing"
test -f "$MATRIX" || fail "docs/SUPPORT-MATRIX.md missing"
test -f "$TRUTH" || fail "docs/PLATFORM-TRUTH-TABLE.md missing"

# Manifest support expectations
linux_supported="$(jq -r '.compatibility.os.linux.supported' "$MANIFEST")"
wsl_supported="$(jq -r '.compatibility.os.windows_wsl2.supported' "$MANIFEST")"
macos_supported="$(jq -r '.compatibility.os.macos.supported' "$MANIFEST")"
windows_native_supported="$(jq -r '.compatibility.os.windows_native.supported' "$MANIFEST")"

[[ "$linux_supported" == "true" ]] || fail "manifest must mark linux supported"
[[ "$wsl_supported" == "true" ]] || fail "manifest must mark windows_wsl2 supported"
[[ "$macos_supported" == "true" ]] || fail "manifest must mark macos supported"
[[ "$windows_native_supported" == "false" ]] || fail "manifest must mark windows_native unsupported"

# The support matrix owns platform status. It uses the word statuses only; the
# retired letter grades must not return.
grep -q "Windows (Docker Desktop + WSL2).*Supported" "$MATRIX" || fail "support matrix missing Windows Supported claim"
grep -q "macOS (Apple Silicon).*Supported" "$MATRIX" || fail "support matrix missing macOS Supported claim"
grep -q "install\.ps1" "$MATRIX" || fail "support matrix missing Windows installer reference"

# The truth table defines the evidence behind each claim and defers status.
grep -q "^| Windows through Ubuntu/WSL2 + Docker Desktop | ." "$TRUTH" || fail "truth table missing Windows evidence requirement"
grep -q "^| macOS Apple Silicon | ." "$TRUTH" || fail "truth table missing macOS evidence requirement"
grep -qF "[Support Matrix](SUPPORT-MATRIX.md)" "$TRUTH" || fail "truth table must defer platform status to the support matrix"
grep -q "^## Release language guardrails" "$TRUTH" || fail "truth table missing release language guardrails section"
if grep -qE "\bTier [ABC]\b" "$MATRIX" "$TRUTH"; then
    fail "platform claims must use the support matrix statuses, not letter grades"
fi

pass "release claim gates"
