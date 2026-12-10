#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 4 || -z "$1" || -z "$2" || ! "$3" =~ ^https://[a-zA-Z0-9.-]+$ || -z "$4" ]]; then
  echo "Expected resource group, app name, HTTPS origin, and image digest." >&2
  exit 2
fi

resource_group=$1
app_name=$2
origin=$3
expected_image=$4

for attempt in {1..24}; do
  if status=$(az containerapp show \
    --resource-group "$resource_group" \
    --name "$app_name" \
    --query "join('|', [properties.latestRevisionName || '', properties.latestReadyRevisionName || '', properties.template.containers[0].image || ''])" \
    --output tsv); then
    IFS='|' read -r latest ready image <<< "$status"
    if [[ -n "$latest" && "$latest" == "$ready" && "$image" == "$expected_image" ]]; then
      if code=$(curl --silent --show-error --max-time 10 --output /dev/null --write-out '%{http_code}' -- "$origin/health"); then
        if [[ "$code" == '200' ]]; then
          echo "Latest revision is ready and its health endpoint returned HTTP 200."
          exit 0
        fi
        echo "Health endpoint returned HTTP $code (attempt $attempt/24)." >&2
      else
        echo "Health request failed (attempt $attempt/24)." >&2
      fi
    else
      echo "Latest revision or expected image is not ready (attempt $attempt/24)." >&2
    fi
  else
    echo "Unable to read Container App status (attempt $attempt/24)." >&2
  fi
  if [[ $attempt -lt 24 ]]; then sleep 10; fi
done

echo "Deployment did not become ready." >&2
exit 1
