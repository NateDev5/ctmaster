#!/usr/bin/env bash
# Usage (from the repo root, after `az login`):
#   SEED_DEFAULT_PASSWORD='...' ./deploy/azure.sh setup    create everything, then deploy
#   ./deploy/azure.sh deploy                               rebuild, push and roll out images
#   ./deploy/azure.sh teardown                             delete everything
# Every name below is globally unique on Azure; override with env vars if one is taken.
set -euo pipefail

LOCATION="${LOCATION:-swedencentral}"
RG="${RG:-ctmaster-rg}"
ACR="${ACR:-ctmasteracr}"
SQL_SERVER="${SQL_SERVER:-ctmaster-sql}"
SQL_DB="${SQL_DB:-ctmaster-db}"
SQL_ADMIN="${SQL_ADMIN:-ctmasteradmin}"
SQL_SKU="${SQL_SKU:-free}"
KV="${KV:-ctmaster-kv}"
LOGS="${LOGS:-ctmaster-logs}"
APPI="${APPI:-ctmaster-appi}"
PLAN="${PLAN:-ctmaster-plan}"
PLAN_SKU="${PLAN_SKU:-B1}"
API_APP="${API_APP:-ctmaster-api}"
WEB_APP="${WEB_APP:-ctmaster-mvc}"

REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TAG="$(git -C "$REPO_ROOT" rev-parse --short HEAD)$(git -C "$REPO_ROOT" diff --quiet HEAD || echo -dirty)"

log() { printf '\n==> %s\n' "$*"; }

retry() {
  local n
  for n in 1 2 3 4 5 6 7 8 9 10; do
    "$@" && return 0
    echo "   retry $n/10 in 15s (waiting for Azure to catch up)..." >&2
    sleep 15
  done
  return 1
}

exists() { "$@" --only-show-errors >/dev/null 2>&1; }

grant() {
  local principal=$1 role=$2 scope=$3 type=${4:-ServicePrincipal}
  if [[ -z "$(az role assignment list --assignee "$principal" --role "$role" --scope "$scope" --query '[0].id' -o tsv 2>/dev/null)" ]]; then
    retry az role assignment create --assignee-object-id "$principal" --assignee-principal-type "$type" \
      --role "$role" --scope "$scope" --only-show-errors -o none
  fi
}

set_secret_if_missing() {
  local name=$1 value=$2
  if ! exists az keyvault secret show --vault-name "$KV" -n "$name"; then
    retry az keyvault secret set --vault-name "$KV" -n "$name" --value "$value" --only-show-errors -o none
  fi
}

kv_ref() { echo "@Microsoft.KeyVault(VaultName=$KV;SecretName=$1)"; }

push_images() {
  log "Building and pushing images :$TAG"
  retry az acr login -n "$ACR" --only-show-errors
  local app
  for app in api web; do
    local project=CTMaster.Api
    [[ $app == web ]] && project=CTMaster.Web
    docker buildx build --platform linux/amd64 --provenance=false -f "$REPO_ROOT/src/$project/Dockerfile" \
      -t "$ACR.azurecr.io/ctmaster-$app:$TAG" --push "$REPO_ROOT"
  done
}

set_image() {
  retry az webapp config set -g "$RG" -n "$1" --linux-fx-version "DOCKER|$ACR.azurecr.io/$2:$TAG" --only-show-errors -o none
}

point_apps_at_tag() {
  log "Rolling out :$TAG"
  set_image "$API_APP" ctmaster-api
  set_image "$WEB_APP" ctmaster-web
}

print_urls() {
  local api web
  api=$(az webapp show -g "$RG" -n "$API_APP" --query defaultHostName -o tsv)
  web=$(az webapp show -g "$RG" -n "$WEB_APP" --query defaultHostName -o tsv)
  log "Done. First start takes a few minutes (image pull + migrations + seeding)."
  echo "   MVC: https://$web"
  echo "   API: https://$api  (GET /api/venues should return 401)"
  echo "   Logs: az webapp log tail -g $RG -n $API_APP"
}

setup() {
  : "${SEED_DEFAULT_PASSWORD:?Set SEED_DEFAULT_PASSWORD (8+ chars, upper, lower, digit, symbol): the demo accounts log in with it}"
  command -v docker >/dev/null || { echo "docker is required"; exit 1; }
  az account show --query "{subscription:name, user:user.name}" -o table

  log "Registering resource providers"
  local p
  for p in Microsoft.Web Microsoft.Sql Microsoft.KeyVault Microsoft.ContainerRegistry Microsoft.Insights Microsoft.OperationalInsights; do
    az provider register -n "$p" --only-show-errors -o none
  done

  log "Resource group $RG ($LOCATION)"
  exists az group show -n "$RG" || az group create -n "$RG" -l "$LOCATION" --only-show-errors -o none

  log "Key Vault $KV"
  exists az keyvault show -n "$KV" -g "$RG" ||
    az keyvault create -n "$KV" -g "$RG" -l "$LOCATION" --enable-rbac-authorization true --only-show-errors -o none
  local kv_id me
  kv_id=$(retry az keyvault show -n "$KV" -g "$RG" --query id -o tsv)
  me=$(az ad signed-in-user show --query id -o tsv)
  grant "$me" "Key Vault Secrets Officer" "$kv_id" User
  retry exists az keyvault secret list --vault-name "$KV"

  # Generated once and kept in the vault, so re-running setup never drifts from the SQL server's password.
  set_secret_if_missing sql-admin-password "Ct1!$(openssl rand -hex 16)"
  set_secret_if_missing Jwt--Key "$(openssl rand -base64 48)"
  set_secret_if_missing Seed--DefaultPassword "$SEED_DEFAULT_PASSWORD"
  local sql_password
  sql_password=$(retry az keyvault secret show --vault-name "$KV" -n sql-admin-password --query value -o tsv)

  log "Azure SQL $SQL_SERVER/$SQL_DB ($SQL_SKU)"
  exists az sql server show -n "$SQL_SERVER" -g "$RG" ||
    az sql server create -n "$SQL_SERVER" -g "$RG" -l "$LOCATION" \
      --admin-user "$SQL_ADMIN" --admin-password "$sql_password" --only-show-errors -o none
  exists az sql server firewall-rule show -g "$RG" -s "$SQL_SERVER" -n AllowAzureServices ||
    az sql server firewall-rule create -g "$RG" -s "$SQL_SERVER" -n AllowAzureServices \
      --start-ip-address 0.0.0.0 --end-ip-address 0.0.0.0 --only-show-errors -o none
  if ! exists az sql db show -g "$RG" -s "$SQL_SERVER" -n "$SQL_DB"; then
    if [[ $SQL_SKU == free ]]; then
      # Free offer: pauses after 1 h idle, and pauses for the month if the free vCore budget runs out.
      az sql db create -g "$RG" -s "$SQL_SERVER" -n "$SQL_DB" -e GeneralPurpose -f Gen5 -c 1 --compute-model Serverless \
        --use-free-limit --free-limit-exhaustion-behavior AutoPause --backup-storage-redundancy Local --only-show-errors -o none
    else
      az sql db create -g "$RG" -s "$SQL_SERVER" -n "$SQL_DB" --service-objective "$SQL_SKU" \
        --backup-storage-redundancy Local --only-show-errors -o none
    fi
  fi
  set_secret_if_missing ConnectionStrings--DefaultConnection \
    "Server=tcp:$SQL_SERVER.database.windows.net,1433;Database=$SQL_DB;User ID=$SQL_ADMIN;Password=$sql_password;Encrypt=True;TrustServerCertificate=False;Connection Timeout=60;MultipleActiveResultSets=True"

  log "Application Insights $APPI"
  az config set extension.use_dynamic_install=yes_without_prompt --only-show-errors >/dev/null
  exists az monitor log-analytics workspace show -g "$RG" -n "$LOGS" ||
    az monitor log-analytics workspace create -g "$RG" -n "$LOGS" -l "$LOCATION" --only-show-errors -o none
  exists az monitor app-insights component show -g "$RG" -a "$APPI" ||
    az monitor app-insights component create -g "$RG" -a "$APPI" -l "$LOCATION" --workspace "$LOGS" \
      --application-type web --only-show-errors -o none
  local appi_cs
  appi_cs=$(retry az monitor app-insights component show -g "$RG" -a "$APPI" --query connectionString -o tsv)

  log "Container registry $ACR"
  exists az acr show -n "$ACR" -g "$RG" ||
    az acr create -n "$ACR" -g "$RG" -l "$LOCATION" --sku Basic --only-show-errors -o none
  local acr_id
  acr_id=$(retry az acr show -n "$ACR" -g "$RG" --query id -o tsv)
  push_images

  log "App Service plan $PLAN ($PLAN_SKU, Linux)"
  exists az appservice plan show -g "$RG" -n "$PLAN" ||
    az appservice plan create -g "$RG" -n "$PLAN" -l "$LOCATION" --is-linux --sku "$PLAN_SKU" --only-show-errors -o none

  local app image
  for app in "$API_APP" "$WEB_APP"; do
    image=ctmaster-api
    [[ $app == "$WEB_APP" ]] && image=ctmaster-web
    log "Web app $app"
    # Created from a public placeholder image: the app needs its identity and AcrPull before it can pull from the registry.
    # az webapp create can fail on its own follow-up read even though the app was created.
    exists az webapp show -g "$RG" -n "$app" ||
      az webapp create -g "$RG" -p "$PLAN" -n "$app" --container-image-name mcr.microsoft.com/dotnet/samples:aspnetapp \
        --https-only true --only-show-errors -o none || retry exists az webapp show -g "$RG" -n "$app"
    local principal
    principal=$(retry az webapp identity assign -g "$RG" -n "$app" --query principalId -o tsv --only-show-errors)
    grant "$principal" AcrPull "$acr_id"
    [[ $app == "$API_APP" ]] && grant "$principal" "Key Vault Secrets User" "$kv_id"
    retry az webapp config set -g "$RG" -n "$app" --generic-configurations '{"acrUseManagedIdentityCreds": true}' --only-show-errors -o none
    set_image "$app" "$image"
    az webapp config set -g "$RG" -n "$app" --always-on "$([[ $PLAN_SKU == F1 ]] && echo false || echo true)" --ftps-state Disabled --only-show-errors -o none
  done

  local api_host
  api_host=$(retry az webapp show -g "$RG" -n "$API_APP" --query defaultHostName -o tsv)

  log "App settings"
  az webapp config appsettings set -g "$RG" -n "$API_APP" --only-show-errors -o none --settings \
    WEBSITES_PORT=8080 \
    WEBSITES_ENABLE_APP_SERVICE_STORAGE=false \
    ASPNETCORE_ENVIRONMENT=Production \
    APPLICATIONINSIGHTS_CONNECTION_STRING="$appi_cs" \
    ConnectionStrings__DefaultConnection="$(kv_ref ConnectionStrings--DefaultConnection)" \
    Jwt__Key="$(kv_ref Jwt--Key)" \
    Seed__DefaultPassword="$(kv_ref Seed--DefaultPassword)"
  az webapp config appsettings set -g "$RG" -n "$WEB_APP" --only-show-errors -o none --settings \
    WEBSITES_PORT=8080 \
    WEBSITES_ENABLE_APP_SERVICE_STORAGE=true \
    ASPNETCORE_ENVIRONMENT=Production \
    APPLICATIONINSIGHTS_CONNECTION_STRING="$appi_cs" \
    Api__BaseUrl="https://$api_host/" \
    DataProtection__KeysPath=/home/DataProtection-Keys

  # App Service only re-resolves Key Vault references on restart, and new role assignments can take minutes.
  log "Waiting 60s for Key Vault access to propagate, then restarting"
  sleep 60
  az webapp restart -g "$RG" -n "$API_APP" -o none
  az webapp restart -g "$RG" -n "$WEB_APP" -o none

  print_urls
}

deploy() {
  push_images
  point_apps_at_tag
  print_urls
}

teardown() {
  read -r -p "Delete resource group $RG and everything in it? Type the name to confirm: " answer
  [[ $answer == "$RG" ]] || { echo "Aborted."; exit 1; }
  az group delete -n "$RG" --yes
  # Deleted vaults are soft-deleted and keep their name reserved until purged.
  az keyvault purge -n "$KV" -l "$LOCATION" || true
}

case "${1:-}" in
  setup) setup ;;
  deploy) deploy ;;
  teardown) teardown ;;
  *) sed -n '2,6p' "$0"; exit 1 ;;
esac
