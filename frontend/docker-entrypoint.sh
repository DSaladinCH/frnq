#!/bin/sh
set -e

# Validate required environment variables
REQUIRED_VARS="API_BASE_URL"

for var in $REQUIRED_VARS; do
  eval value=\$$var
  if [ -z "$value" ]; then
    echo "ERROR: Required environment variable $var is not set"
    exit 1
  fi
  echo "$var is set"
done

# /config.js is served by a SvelteKit route that reads API_BASE_URL at runtime
# All environment variables are automatically passed to the exec'd process
echo ""
echo "Starting application with environment variables available to Node.js"

exec "$@"
