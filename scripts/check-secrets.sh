#!/usr/bin/env bash
#
# Scans for secret-shaped strings before they reach a commit.
#
#   scripts/check-secrets.sh          # staged files (pre-commit)
#   scripts/check-secrets.sh --all    # every tracked file (CI)
#
# This is a tripwire, not a guarantee: it raises the cost of the obvious mistake.
# The real control is that no credential belongs in the repository at all
# (08-ARCHITECTURE-DECISIONS-ADDENDUM §6, NFR-SEC-03).

set -euo pipefail

root=$(git rev-parse --show-toplevel)
cd "$root"

if [ "${1:-}" = "--all" ]; then
  mapfile -t files < <(git ls-files)
else
  mapfile -t files < <(git diff --cached --name-only --diff-filter=ACM)
fi

if [ "${#files[@]}" -eq 0 ]; then
  exit 0
fi

# Files that legitimately contain the words "password" or "secret" in prose or as identifiers.
allowed='^(docs/.*\.md|README\.md|scripts/check-secrets\.sh|\.github/.*)$'

status=0

scan() {
  local label=$1 pattern=$2 flags=$3 file=$4
  local matches
  # An exemption is explicit and on the line itself, so it is visible in review and cannot quietly
  # cover a whole file. `// secret-scan:allow <reason>` is the only form honoured.
  matches=$(grep -EnI $flags -- "$pattern" "$file" 2>/dev/null | grep -v 'secret-scan:allow' || true)
  if [ -n "$matches" ]; then
    while IFS= read -r line; do
      printf 'secret-scan: %s in %s:%s\n' "$label" "$file" "${line%%:*}"
    done <<< "$matches"
    status=1
  fi
}

for file in "${files[@]}"; do
  [ -f "$file" ] || continue
  case "$file" in
    *.png|*.jpg|*.jpeg|*.gif|*.ico|*.zip|*.db|*.pfx|*.p12) continue ;;
  esac

  scan "AWS access key id"      'AKIA[0-9A-Z]{16}'                                   ''  "$file"
  scan "private key block"      '-----BEGIN ([A-Z]+ )?PRIVATE KEY-----'              ''  "$file"
  scan "JSON web token"         'eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,}\.'        ''  "$file"
  scan "connection string"      '(server|data source|host)=[^;]+;[^;]*(password|pwd)=' '-i' "$file"

  if ! echo "$file" | grep -Eq "$allowed"; then
    scan "assigned credential"  '(password|passwd|pwd|secret|api[_-]?key|access[_-]?key|token)[[:space:]]*[:=][[:space:]]*["'"'"'][^"'"'"']{8,}' '-i' "$file"
  fi
done

if [ "$status" -ne 0 ]; then
  printf '\nCommit refused: a secret-shaped string was found.\n'
  printf 'If it is a false positive, add the file to the allow-list in scripts/check-secrets.sh.\n'
  printf 'If it is a real credential, remove it from the working tree and rotate it.\n'
fi

exit "$status"
