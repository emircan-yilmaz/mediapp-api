#!/usr/bin/env bash
# Prepares local development secrets in .env, which git ignores. Safe to run more than once:
# values already in .env are kept and only missing ones are generated.
#   POSTGRES_PASSWORD           database password; docker compose reads it
#   ConnectionStrings__Default  how the API reaches that database
#   Jwt__SigningKey             the key the API signs access tokens with
# The API reads .env only in Development. In production the same names come as environment variables.
set -euo pipefail
cd "$(dirname "$0")/.."

existing="$(cat .env 2>/dev/null || true)"

# The last non-empty value of a name in .env, or nothing.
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

# Writes the three values back; any other lines already in .env stay. Only this user can read the file.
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
