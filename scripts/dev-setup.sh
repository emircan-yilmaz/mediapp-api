#!/usr/bin/env bash
# Fills in missing local secrets in .env; existing values are kept.
set -euo pipefail
cd "$(dirname "$0")/.."

existing="$(cat .env 2>/dev/null || true)"

# Last non-empty value of a name in .env.
value_of() {
  grep -E "^$1=." <<< "$existing" | tail -n 1 | cut -d= -f2- || true
}

password="$(value_of POSTGRES_PASSWORD)"
if [[ -z "$password" ]]; then
  password="$(openssl rand -hex 24)"
  echo "Generated a random database password"
  echo "If a database volume already exists, recreate it so the new password applies: docker compose down -v"
fi

connection="$(value_of ConnectionStrings__Default)"
if [[ -z "$connection" ]]; then
  connection="Host=localhost;Port=5432;Database=mediapp;Username=mediapp;Password=$password"
  echo "Generated the API's connection string"
fi

signing_key="$(value_of Jwt__SigningKey)"
if [[ -z "$signing_key" ]]; then
  signing_key="$(openssl rand -base64 48)"
  echo "Generated a new JWT signing key"
fi

# Other lines in .env stay.
others="$(grep -vE '^(POSTGRES_PASSWORD|ConnectionStrings__Default|Jwt__SigningKey)=' <<< "$existing" || true)"
(
  umask 077
  {
    if [[ -n "$others" ]]; then printf '%s\n' "$others"; fi
    printf 'POSTGRES_PASSWORD=%s\n' "$password"
    printf 'ConnectionStrings__Default=%s\n' "$connection"
    printf 'Jwt__SigningKey=%s\n' "$signing_key"
  } > .env.tmp
)
mv .env.tmp .env
echo ".env is ready (ignored by git)"
