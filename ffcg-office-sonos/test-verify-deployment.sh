#!/usr/bin/env bash
set -euo pipefail

root=$(cd -- "$(dirname -- "$0")" && pwd)
mock_dir=$(mktemp -d)
trap 'rm -f "$mock_dir/az" "$mock_dir/curl" "$mock_dir/sleep"; rmdir "$mock_dir"' EXIT

cat > "$mock_dir/az" <<'EOF'
#!/usr/bin/env bash
if [[ "${MOCK_AZ_FAILURE:-false}" == 'true' ]]; then exit 1; fi
printf '%s\n' "$MOCK_STATUS"
EOF
cat > "$mock_dir/curl" <<'EOF'
#!/usr/bin/env bash
printf '%s' "$MOCK_HTTP_STATUS"
exit "${MOCK_CURL_EXIT:-0}"
EOF
cat > "$mock_dir/sleep" <<'EOF'
#!/usr/bin/env bash
exit 0
EOF
chmod +x "$mock_dir/az" "$mock_dir/curl" "$mock_dir/sleep"
export PATH="$mock_dir:$PATH"
export MOCK_STATUS='revision-a|revision-a|ghcr.io/office/app@sha256:abc'
export MOCK_HTTP_STATUS='200'

bash "$root/verify-deployment.sh" rg app https://example.test 'ghcr.io/office/app@sha256:abc'

export MOCK_STATUS='revision-b|revision-a|ghcr.io/office/app@sha256:abc'
if bash "$root/verify-deployment.sh" rg app https://example.test 'ghcr.io/office/app@sha256:abc' 2>/dev/null; then
  echo 'A stale ready revision must fail.' >&2
  exit 1
fi

export MOCK_STATUS='revision-a|revision-a|ghcr.io/office/app@sha256:wrong'
if bash "$root/verify-deployment.sh" rg app https://example.test 'ghcr.io/office/app@sha256:abc' 2>/dev/null; then
  echo 'An unexpected image must fail.' >&2
  exit 1
fi

export MOCK_STATUS='revision-a|revision-a|ghcr.io/office/app@sha256:abc'
export MOCK_HTTP_STATUS='503'
if bash "$root/verify-deployment.sh" rg app https://example.test 'ghcr.io/office/app@sha256:abc' 2>/dev/null; then
  echo 'An unhealthy application must fail.' >&2
  exit 1
fi

export MOCK_AZ_FAILURE='true'
if bash "$root/verify-deployment.sh" rg app https://example.test 'ghcr.io/office/app@sha256:abc' 2>/dev/null; then
  echo 'A failed Azure status check must fail.' >&2
  exit 1
fi
echo 'Readiness checks passed.'
