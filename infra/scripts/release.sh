#!/usr/bin/env bash
# Release helpers used by .github/workflows/deploy.yml and run-job.yml (multi-tenant: ALC, ARC). Needs AWS credentials and these env vars:
#   STACK_NAME, AWS_REGION   (optional: RATE_LIMIT_MODE / _IP / _TENANT / _USER_WRITES / _USER_READS; ACCOUNT_ID, VPC_ID, SUBNET_IDS, ARTIFACTS_BUCKET, CFN_ROLE_ARN are resolved by `env`)
# Usage: release.sh <command> [args]
set -euo pipefail

STACK_NAME=${STACK_NAME:-omsonaws}
APPS=(onboarding customer backoffice)

log() { echo "::notice::$*"; }

output() { aws cloudformation describe-stacks --stack-name "$STACK_NAME" --query "Stacks[0].Outputs[?OutputKey=='$1'].OutputValue" --output text 2>/dev/null; }
param()  { aws cloudformation describe-stacks --stack-name "$STACK_NAME" --query "Stacks[0].Parameters[?ParameterKey=='$1'].ParameterValue" --output text 2>/dev/null | sed 's/^None$//'; }
stack_status() { aws cloudformation describe-stacks --stack-name "$STACK_NAME" --query 'Stacks[0].StackStatus' --output text 2>/dev/null || echo NONE; }

# Prints KEY=VALUE lines for $GITHUB_ENV: account, default VPC and subnets, bucket and role names.
cmd_env() {
  local account vpc subnets
  account=$(aws sts get-caller-identity --query Account --output text)
  vpc=$(aws ec2 describe-vpcs --filters Name=is-default,Values=true --query 'Vpcs[0].VpcId' --output text)
  # Lambda doesn't support every AZ (use1-az3 in us-east-1), so leave that one out.
  subnets=$(aws ec2 describe-subnets --filters Name=vpc-id,Values="$vpc" Name=default-for-az,Values=true \
    --query "Subnets[?AvailabilityZoneId!='use1-az3'].SubnetId" --output text | tr '\t' ',')
  echo "ACCOUNT_ID=$account"
  echo "VPC_ID=$vpc"
  echo "SUBNET_IDS=$subnets"
  echo "ARTIFACTS_BUCKET=$STACK_NAME-artifacts-$account"
  echo "ECR_REGISTRY=$account.dkr.ecr.$AWS_REGION.amazonaws.com"
  echo "CFN_ROLE_ARN=arn:aws:iam::$account:role/OMSOnAWS-CloudFormationExecution"
}

# Current release ids on the stack (empty if the stack is new or predates release ids).
cmd_current() { echo "RELEASE=$(param ReleaseId)"; echo "DB_RELEASE=$(param DbReleaseId)"; }

cmd_check_release() {
  local r=$1
  aws s3api head-object --bucket "$ARTIFACTS_BUCKET" --key "releases/$r/manifest.json" >/dev/null \
    || { echo "::error::Release $r not found in s3://$ARTIFACTS_BUCKET/releases/ (expired or never built)"; exit 1; }
}

# deploy_stack <release> <db-release>
cmd_deploy_stack() {
  local release=$1 db_release=$2
  if [ "$(stack_status)" = "ROLLBACK_COMPLETE" ]; then
    log "Previous first create failed; deleting the empty stack before retrying."
    aws cloudformation delete-stack --stack-name "$STACK_NAME"
    aws cloudformation wait stack-delete-complete --stack-name "$STACK_NAME"
  fi
  # A service added in a newer release (e.g. notify) has no package in an older one. The stack is deployed with the
  # older release while the DB package is staged, and on rollback, so give the older release the newer package.
  for z in auth kyc cash orders notify chat; do
    if ! aws s3api head-object --bucket "$ARTIFACTS_BUCKET" --key "releases/$release/lambda/$z.zip" >/dev/null 2>&1; then
      # --copy-props none: a plain copy (copying tags would need extra S3 permissions the deploy role does not have).
      if ! aws s3 cp "s3://$ARTIFACTS_BUCKET/releases/$db_release/lambda/$z.zip" "s3://$ARTIFACTS_BUCKET/releases/$release/lambda/$z.zip" \
          --copy-props none --only-show-errors; then
        echo "::error::Release $release has no $z package and it could not be copied from $db_release"
        return 1
      fi
      log "Release $release has no $z package; using the one from $db_release"
    fi
  done
  # One-time cleanup: the single-portal version used this bucket; empty it so CloudFormation can delete it.
  aws s3 rm "s3://$STACK_NAME-web-$ACCOUNT_ID" --recursive --quiet 2>/dev/null || true

  if [ -z "${ALARM_EMAIL:-}" ] && [ "${ALLOW_NO_ALARM_EMAIL:-}" != "true" ]; then
    log "ALARM_EMAIL is not set: the 20 alarms would notify nobody. Set the repository variable ALARM_EMAIL (or ALLOW_NO_ALARM_EMAIL=true for a throwaway environment)."
    return 1
  fi

  log "Deploying stack: app release $release, DB release $db_release"
  if ! aws cloudformation deploy \
      --stack-name "$STACK_NAME" \
      --template-file infra/oms-stack.yml \
      --s3-bucket "$ARTIFACTS_BUCKET" --s3-prefix "releases/$release/cfn" \
      --role-arn "$CFN_ROLE_ARN" \
      --capabilities CAPABILITY_IAM \
      --no-fail-on-empty-changeset \
      --parameter-overrides \
        VpcId="$VPC_ID" SubnetIds="$SUBNET_IDS" ArtifactsBucket="$ARTIFACTS_BUCKET" \
        ReleaseId="$release" DbReleaseId="$db_release"         RateLimitMode="${RATE_LIMIT_MODE:-Enforce}" RateLimitIpPerMinute="${RATE_LIMIT_IP:-30}"         RateLimitTenantPerMinute="${RATE_LIMIT_TENANT:-20}" RateLimitUserWritesPerMinute="${RATE_LIMIT_USER_WRITES:-3}"         RateLimitUserReadsPerMinute="${RATE_LIMIT_USER_READS:-10}" WafMode="${WAF_MODE:-Block}" WafSignInRequestsPer60Seconds="${WAF_SIGNIN_PER_MINUTE:-20}" BastionState="${BASTION_STATE:-Enabled}" AlarmEmail="${ALARM_EMAIL:-}"; then
    # The first failures explain the rollback (later ones are just "cancelled" by it).
    echo "---- stack failures ----"
    aws cloudformation describe-stack-events --stack-name "$STACK_NAME" --max-items 300 --output text \
      --query "StackEvents[?contains(ResourceStatus,'FAILED') && ResourceStatusReason!='Resource update cancelled'].[Timestamp,LogicalResourceId,ResourceStatus,ResourceStatusReason]" \
      | tail -n 15 || true
    return 1
  fi
}

# Manual RDS snapshot before migrations (keeps the newest 3). Restore from it to roll the database back.
cmd_snapshot_db() {
  local release=$1 db id
  db=$(output DbInstanceId)
  [ -z "$db" ] && { log "No database yet; skipping snapshot."; return 0; }
  id="$STACK_NAME-predeploy-$(date -u +%Y%m%d%H%M)-${release:0:7}"
  log "Snapshotting $db as $id"
  aws rds create-db-snapshot --db-instance-identifier "$db" --db-snapshot-identifier "$id" >/dev/null
  aws rds wait db-snapshot-available --db-snapshot-identifier "$id"
  aws rds describe-db-snapshots --snapshot-type manual \
    --query "reverse(sort_by(DBSnapshots[?starts_with(DBSnapshotIdentifier,'$STACK_NAME-predeploy-')],&SnapshotCreateTime))[3:].DBSnapshotIdentifier" \
    --output text | tr '\t' '\n' | while read -r old; do
      [ -n "$old" ] && [ "$old" != "None" ] && { log "Pruning old snapshot $old"; aws rds delete-db-snapshot --db-snapshot-identifier "$old" >/dev/null; }
    done
}

# run_task <family-suffix>: runs an ECS task (db-deploy or a batch job), waits, prints its log, fails on non-zero exit.
cmd_run_task() {
  local name=$1 cluster sg task_arn task_id exit_code reason container
  cluster=$(output ClusterName); sg=$(output TasksSecurityGroupId)
  container=$([ "$name" = db-deploy ] && echo db-deploy || echo job)
  log "Running ECS task $STACK_NAME-$name"
  task_arn=$(aws ecs run-task --cluster "$cluster" --task-definition "$STACK_NAME-$name" --launch-type FARGATE \
    --network-configuration "awsvpcConfiguration={subnets=[$SUBNET_IDS],securityGroups=[$sg],assignPublicIp=ENABLED}" \
    --started-by github-actions --query 'tasks[0].taskArn' --output text)
  task_id=${task_arn##*/}
  aws ecs wait tasks-stopped --cluster "$cluster" --tasks "$task_arn" || aws ecs wait tasks-stopped --cluster "$cluster" --tasks "$task_arn"
  exit_code=$(aws ecs describe-tasks --cluster "$cluster" --tasks "$task_arn" --query 'tasks[0].containers[0].exitCode' --output text)
  reason=$(aws ecs describe-tasks --cluster "$cluster" --tasks "$task_arn" --query 'tasks[0].stoppedReason' --output text)
  echo "---- $name log ----"
  aws logs get-log-events --log-group-name "/$STACK_NAME/ecs" --log-stream-name "$name/$container/$task_id" \
    --query 'events[].message' --output text 2>/dev/null | tr '\t' '\n' || echo "(no log stream)"
  echo "-------------------"
  if [ "$exit_code" != "0" ]; then echo "::error::$name failed (exit code $exit_code, $reason)"; return 1; fi
  log "$name finished OK"
}

# The tenants come from api/Oms.Core/Tenancy/tenants.json, the same file the services and infra/gen_stack.py read.
# To add a tenant, edit that file and regenerate the stack (see docs: Adding a new tenant); nothing here changes.
TENANT_FILE="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)/api/Oms.Core/Tenancy/tenants.json"
command -v cygpath >/dev/null 2>&1 && TENANT_FILE=$(cygpath -w "$TENANT_FILE")   # Git Bash on Windows: native Python needs a Windows path
PY=$(command -v python3 || command -v python)
# tjson <tenant-code> <field>: a field of one tenant ("funds" prints the fund codes, one per line). With no tenant, lists all codes lower-case.
tjson() {
  "$PY" - "$TENANT_FILE" "${1:-}" "${2:-}" <<'PYEOF'
import json, sys
sys.stdout.reconfigure(newline="\n")
path, code, field = sys.argv[1:4]
data = json.load(open(path, encoding="utf-8"))
if not code:
    print(chr(10).join(t["code"].lower() for t in data)); sys.exit()
t = next(x for x in data if x["code"].lower() == code.lower())
v = t.get(field)
print(chr(10).join(f["code"] for f in v) if field == "funds" else ("" if v is None else v))
PYEOF
}
mapfile -t TENANTS < <(tjson)
tenant_code() { tr '[:lower:]' '[:upper:]' <<< "$1"; }
tenant_name() { tjson "$1" name; }
tenant_accent() { tjson "$1" accent; }
cap() { echo "$(tr '[:lower:]' '[:upper:]' <<< "${1:0:1}")${1:1}"; }

# publish_web <release>: copies the release's three portal builds to their buckets (shared by the tenants) and writes
# one config.<tenant>.json per tenant; each tenant's CloudFront distributions serve theirs as /config.json.
cmd_publish_web() {
  local release=$1 tmp
  tmp=$(mktemp -d)
  for app in "${APPS[@]}"; do
    local bucket
    bucket=$(output "$(cap "$app")Bucket")
    aws s3 cp "s3://$ARTIFACTS_BUCKET/releases/$release/web/$app.zip" "$tmp/$app.zip" --quiet
    mkdir -p "$tmp/$app" && unzip -q -o "$tmp/$app.zip" -d "$tmp/$app"
    for t in "${TENANTS[@]}"; do
      local T; T=$(cap "$t")
      cat > "$tmp/$app/config.$t.json" <<JSON
{
  "apiBaseUrl": "/api",
  "release": "$release",
  "tenant": { "code": "$(tenant_code "$t")", "name": "$(tenant_name "$t")", "accent": "$(tenant_accent "$t")" },
  "apps": { "onboarding": "$(output "${T}OnboardingUrl")", "customer": "$(output "${T}CustomerUrl")", "backoffice": "$(output "${T}BackofficeUrl")" }
}
JSON
    done
    rm -f "$tmp/$app/config.json"
    # Hashed bundles can be cached forever; index.html and the config files must always be revalidated.
    aws s3 sync "$tmp/$app" "s3://$bucket" --delete --exclude index.html --exclude 'config*.json' \
      --cache-control "public,max-age=31536000,immutable" --quiet
    aws s3 cp "$tmp/$app/index.html" "s3://$bucket/index.html" --cache-control no-cache --quiet
    for t in "${TENANTS[@]}"; do
      aws s3 cp "$tmp/$app/config.$t.json" "s3://$bucket/config.$t.json" --cache-control no-cache --quiet
      aws cloudfront create-invalidation --distribution-id "$(output "$(cap "$t")$(cap "$app")DistributionId")" --paths "/index.html" "/config*" >/dev/null
    done
    log "Published $app ($release) to $bucket for ${TENANTS[*]}"
  done
  rm -rf "$tmp"
}

# smoke <release>: for every tenant, every portal serves this release and that tenant's config; every service is
# healthy on this release through the tenant's URL; the tenant sees only its own funds (from its database).
cmd_smoke() {
  local release=$1 ok
  for attempt in $(seq 1 10); do
    ok=1
    for t in "${TENANTS[@]}"; do
      local T code base; T=$(cap "$t"); code=$(tenant_code "$t"); base=$(output "${T}BackofficeUrl")
      for app in "${APPS[@]}"; do
        local url config; url=$(output "${T}$(cap "$app")Url")
        curl -fsS "$url/" | grep -q '<app-root' || { echo "$code $app: index not served"; ok=0; }
        config=$(curl -fsS "$url/config.json" || true)
        grep -q "\"$release\"" <<< "$config" || { echo "$code $app: config.json is not release $release yet"; ok=0; }
        grep -q "\"code\": \"$code\"" <<< "$config" || { echo "$code $app: config.json is not for tenant $code"; ok=0; }
      done
      local multitenant=0
      for svc in auth kyc cash orders notify chat; do
        local health
        if ! health=$(curl -fsS "$base/api/$svc/health"); then echo "$code $svc: health check failed"; ok=0; continue; fi
        # Services built after release ids were added report theirs; it must match what we deployed.
        if grep -q '"release"' <<< "$health" && ! grep -q "\"$release\"" <<< "$health"; then
          echo "$code $svc: still serving $(sed -E 's/.*"release":"([^"]*)".*//' <<< "$health")"; ok=0
        fi
        grep -q '"tenants"' <<< "$health" && multitenant=1
      done
      local funds; funds=$(curl -fsS "$base/api/orders/funds" || true)
      grep -q '"code"' <<< "$funds" || { echo "$code orders: funds query failed (database?)"; ok=0; }
      # Multi-tenant releases: each tenant sees only its own funds (the fund codes listed for it in tenants.json, none of the others').
      if [ $multitenant = 1 ]; then
        local fc
        while read -r fc; do
          [ -n "$fc" ] && { grep -q "\"code\":\"$fc\"" <<< "$funds" || { echo "$code orders: fund $fc missing"; ok=0; }; }
        done < <(tjson "$t" funds)
        for o in "${TENANTS[@]}"; do
          [ "$o" = "$t" ] && continue
          while read -r fc; do
            [ -n "$fc" ] && grep -q "\"code\":\"$fc\"" <<< "$funds" && { echo "$code orders: another tenant's fund $fc returned!"; ok=0; }
          done < <(tjson "$o" funds)
        done
      fi
    done
    if [ $ok = 1 ]; then log "Smoke test passed for $release (tenants: ${TENANTS[*]})"; return 0; fi
    echo "Smoke attempt $attempt failed; retrying in 15s..."; sleep 15
  done
  for svc in auth kyc cash orders notify chat; do
    for fn in "$svc" "$svc-events"; do
      echo "---- recent $fn errors ----"
      aws logs filter-log-events --log-group-name "/aws/lambda/$STACK_NAME-$fn" --start-time $(( ($(date +%s) - 900) * 1000 )) \
        --filter-pattern '?fail ?Exception ?error' --query 'events[-15:].message' --output text 2>/dev/null || true
    done
  done
  return 1
}

cmd_summary() {
  local release=$1
  {
    echo "### OMS internal environment - release \`$release\`"
    echo "| Tenant | Onboarding (KYC) | Customer OMS | Back office |"
    echo "|---|---|---|---|"
    for t in "${TENANTS[@]}"; do
      local T; T=$(cap "$t")
      echo "| $(tenant_code "$t") $(tenant_name "$t") | $(output "${T}OnboardingUrl") | $(output "${T}CustomerUrl") | $(output "${T}BackofficeUrl") |"
    done
    echo
    echo "Back-office logins (passwords in Secrets Manager):"
    echo
    for t in "${TENANTS[@]}"; do
      echo "- $(tenant_code "$t"): \`$(tjson "$t" adminEmail)\`, secret \`$(output "$(cap "$t")AdminSecretName")\`"
    done
  } >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
}

cmd=$1; shift
"cmd_${cmd//-/_}" "$@"
