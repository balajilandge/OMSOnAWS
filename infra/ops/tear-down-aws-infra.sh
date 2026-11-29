#!/usr/bin/env bash
# tear-down-aws-infra.sh - removes the whole OMS environment from the AWS account so nothing is left to bill.
#
# DELETES EVERYTHING, DATA INCLUDED: the application stack, all databases, every snapshot and backup, the portals,
# the secrets, the artifacts bucket and container images, the bootstrap stack, and the logs.
#
# Kept on purpose (free, and needed so build-aws-infra.sh and the GitHub pipeline can sign in again):
#   - the IAM OIDC provider token.actions.githubusercontent.com
#   - the IAM role GitHubActions-OMSOnAWS (its permissions policy is removed with the bootstrap stack)
#   - the account's default VPC
#
# Usage:  bash infra/ops/tear-down-aws-infra.sh [--dry-run] [--yes]
#   --dry-run  show what exists and what would be deleted; change nothing
#   --yes      skip the typed confirmation (for when the owner has asked for the tear-down in plain words)
# Safe to re-run: it picks up where a failed run stopped.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=common.sh
. "$HERE/common.sh"

YES=0
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1 ;;
    --yes) YES=1 ;;
    -h|--help) sed -n '2,17p' "$0"; exit 0 ;;
    *) die "Unknown option: $1" ;;
  esac
  shift
done

# ---------- helpers ----------
ACT_QUIET=1                                   # the "deleting ..." lines already say what a dry run would do
DEL="deleting"; [ "$DRY_RUN" = 0 ] || DEL="would delete"

# True when the bucket exists (retried: a single odd response must not make us skip emptying a bucket).
bucket_exists() {
  local i
  for i in 1 2 3; do aws s3api head-bucket --bucket "$1" >/dev/null 2>&1 && return 0; sleep 1; done
  return 1
}

# Deletes every object, version and delete marker in a bucket (a bucket must be empty before CloudFormation can delete it).
empty_bucket() {
  local b=$1 tmp n
  if ! bucket_exists "$b"; then info "bucket $b: not found"; return 0; fi
  if [ "$DRY_RUN" = 1 ]; then info "[dry-run] would empty s3://$b"; return 0; fi
  info "emptying s3://$b"
  aws s3 rm "s3://$b" --recursive --only-show-errors || true
  tmp="$(mktemp)"
  while :; do
    n="$(aws s3api list-object-versions --bucket "$b" --max-items 1000 \
         --query 'length([Versions, DeleteMarkers][][])' --output text 2>/dev/null || echo 0)"
    [ "$(nz "$n")" != "" ] && [ "$n" != 0 ] || break
    aws s3api list-object-versions --bucket "$b" --max-items 1000 --output json \
      --query '{Objects: [Versions, DeleteMarkers][][].{Key:Key,VersionId:VersionId}, Quiet: `true`}' > "$tmp"
    aws s3api delete-objects --bucket "$b" --delete "file://$(winpath "$tmp")" >/dev/null
  done
  rm -f "$tmp"
}

# Removes every image so the repository can be deleted.
empty_ecr_repo() {
  local r=$1 tmp ids
  aws ecr describe-repositories --repository-names "$r" >/dev/null 2>&1 || { info "ECR $r: not found"; return 0; }
  if [ "$DRY_RUN" = 1 ]; then info "[dry-run] would delete all images in ECR $r"; return 0; fi
  info "deleting images in ECR $r"
  tmp="$(mktemp)"
  while :; do
    ids="$(aws ecr list-images --repository-name "$r" --max-items 100 --query 'length(imageIds)' --output text 2>/dev/null || echo 0)"
    [ "$(nz "$ids")" != "" ] && [ "$ids" != 0 ] || break
    aws ecr list-images --repository-name "$r" --max-items 100 --query 'imageIds' --output json > "$tmp"
    aws ecr batch-delete-image --repository-name "$r" --image-ids "file://$(winpath "$tmp")" >/dev/null
  done
  rm -f "$tmp"
}

# Deletes a stack and waits; returns non-zero (with the reasons) when a resource cannot be deleted.
delete_stack() {
  local stack=$1 role=${2:-} st
  st="$(stack_status "$stack")"
  [ "$st" != NONE ] || { info "stack $stack: not found"; return 0; }
  case "$st" in *_IN_PROGRESS)
    [ "$st" = DELETE_IN_PROGRESS ] || die "Stack $stack is $st (a deploy may be running). Wait for it, or cancel it, then run this again." ;;
  esac
  if [ "$DRY_RUN" = 1 ]; then info "[dry-run] would delete stack $stack (now $st)"; return 0; fi
  info "deleting stack $stack (now $st); CloudFront and the database make this slow, usually 15-30 minutes"
  [ "$st" = DELETE_IN_PROGRESS ] || aws cloudformation delete-stack --stack-name "$stack" ${role:+--role-arn "$role"}
  if ! wait_stack_gone "$stack"; then
    show_stack_failures "$stack"
    return 1
  fi
  info "stack $stack deleted"
}

# ---------- inventory ----------

stack_resources() {  # <stack> <type> -> physical ids
  aws cloudformation list-stack-resources --stack-name "$1" \
    --query "StackResourceSummaries[?ResourceType=='$2' && ResourceStatus!='DELETE_COMPLETE'].PhysicalResourceId" --output text 2>/dev/null || true
}

inventory() {
  log "What exists now"
  local app boot dbid
  app="$(stack_status "$APP_STACK")"; boot="$(stack_status "$BOOT_STACK")"
  info "application stack $APP_STACK: $app"
  info "bootstrap stack   $BOOT_STACK: $boot"
  dbid="$(nz "$(aws rds describe-db-instances --query "DBInstances[?starts_with(DBInstanceIdentifier,'$APP_STACK')].DBInstanceIdentifier | [0]" --output text 2>/dev/null)")"
  info "database instance: ${dbid:-none}"
  info "manual snapshots:  $(aws rds describe-db-snapshots --snapshot-type manual --query "length(DBSnapshots[?starts_with(DBSnapshotIdentifier,'$APP_STACK')])" --output text 2>/dev/null || echo ?)"
  info "buckets:           $(aws s3api list-buckets --query "Buckets[?starts_with(Name,'$APP_STACK-')].Name" --output text 2>/dev/null | tr '\t' ' ')"
  info "secrets:           $(aws secretsmanager list-secrets --include-planned-deletion --query "length(SecretList[?starts_with(Name,'$APP_STACK/')])" --output text 2>/dev/null || echo ?)"
  info "ECR repositories:  $(aws ecr describe-repositories --query "repositories[?starts_with(repositoryName,'$APP_STACK/')].repositoryName" --output text 2>/dev/null | tr '\t' ' ')"
}

confirm() {
  [ "$DRY_RUN" = 1 ] && return 0
  [ "$YES" = 1 ] && return 0
  [ -t 0 ] || die "Not an interactive terminal. Re-run with --yes if you really want everything deleted."
  printf '\nThis permanently deletes the whole OMS environment and ALL its data (no backup is kept).\n'
  printf 'Type the account id and stack name to continue (%s %s): ' "$ACCOUNT_ID" "$APP_STACK"
  local ans; read -r ans
  [ "$ans" = "$ACCOUNT_ID $APP_STACK" ] || die "Not confirmed; nothing was deleted."
}

# ---------- steps ----------

step_application_stack() {
  log "1/5  Application stack ($APP_STACK)"
  local st db b role="" buckets
  st="$(stack_status "$APP_STACK")"
  if [ "$st" = NONE ]; then info "already gone"; return 0; fi

  db="$(stack_resources "$APP_STACK" AWS::RDS::DBInstance)"
  if [ -n "$db" ] && [ "$db" != None ]; then
    info "$( [ "$DRY_RUN" = 1 ] && echo "would turn" || echo turning ) off deletion protection on $db"
    act aws rds modify-db-instance --db-instance-identifier "$db" --no-deletion-protection --apply-immediately >/dev/null
  fi

  buckets="$(stack_resources "$APP_STACK" AWS::S3::Bucket)"
  for b in $buckets; do [ "$b" = None ] || empty_bucket "$b"; done

  aws iam get-role --role-name "$CFN_ROLE" >/dev/null 2>&1 && role="arn:aws:iam::$ACCOUNT_ID:role/$CFN_ROLE"
  delete_stack "$APP_STACK" "$role"
}

step_leftovers_of_app_stack() {
  log "2/5  Database snapshots, secrets and logs the stack leaves behind"
  local x
  # CloudFormation keeps a final snapshot of the database (DeletionPolicy: Snapshot); the owner does not want any backup.
  for x in $(aws rds describe-db-snapshots --snapshot-type manual --query "DBSnapshots[?starts_with(DBSnapshotIdentifier,'$APP_STACK')].DBSnapshotIdentifier" --output text 2>/dev/null); do
    [ "$x" = None ] || { info "$DEL snapshot $x"; act aws rds delete-db-snapshot --db-snapshot-identifier "$x" >/dev/null; }
  done
  for x in $(aws rds describe-db-instance-automated-backups --query "DBInstanceAutomatedBackups[?starts_with(DBInstanceIdentifier,'$APP_STACK')].DbiResourceId" --output text 2>/dev/null); do
    [ "$x" = None ] || { info "$DEL retained automated backups $x"; act aws rds delete-db-instance-automated-backup --dbi-resource-id "$x" >/dev/null || true; }
  done
  # Deleted secrets normally stay recoverable for 30 days and keep their names reserved, which would break a rebuild.
  for x in $(aws secretsmanager list-secrets --include-planned-deletion --query "SecretList[?starts_with(Name,'$APP_STACK/')].Name" --output text 2>/dev/null); do
    [ "$x" = None ] || { info "$DEL secret $x (no recovery window)"; act aws secretsmanager delete-secret --secret-id "$x" --force-delete-without-recovery >/dev/null; }
  done
  local prefix
  for prefix in "/aws/lambda/$APP_STACK" "/$APP_STACK" "/aws/rds/instance/$APP_STACK" "/aws/apigateway/$APP_STACK"; do
    for x in $(MSYS_NO_PATHCONV=1 aws logs describe-log-groups --log-group-name-prefix "$prefix" --query "logGroups[].logGroupName" --output text 2>/dev/null); do
      [ "$x" = None ] || { info "$DEL log group $x"; MSYS_NO_PATHCONV=1 act aws logs delete-log-group --log-group-name "$x"; }
    done
  done
}

step_bootstrap_stack() {
  log "3/5  Bootstrap stack ($BOOT_STACK): artifacts bucket, container repositories, CloudFormation role"
  local st b r
  st="$(stack_status "$BOOT_STACK")"
  # (Also cleans an orphaned artifacts bucket / repositories when the stack itself is already gone.)
  for b in $(aws s3api list-buckets --query "Buckets[?starts_with(Name,'$APP_STACK-artifacts-')].Name" --output text 2>/dev/null); do
    [ "$b" = None ] || empty_bucket "$b"
  done
  for r in $(aws ecr describe-repositories --query "repositories[?starts_with(repositoryName,'$APP_STACK/')].repositoryName" --output text 2>/dev/null); do
    [ "$r" = None ] || empty_ecr_repo "$r"
  done
  delete_stack "$BOOT_STACK"
  if [ "$DRY_RUN" = 0 ]; then
    # Orphans (resources created outside the stack, or left by an earlier failure).
    for b in $(aws s3api list-buckets --query "Buckets[?starts_with(Name,'$APP_STACK-')].Name" --output text 2>/dev/null); do
      [ "$b" = None ] || { info "deleting leftover bucket $b"; empty_bucket "$b"; aws s3api delete-bucket --bucket "$b" || true; }
    done
    for r in $(aws ecr describe-repositories --query "repositories[?starts_with(repositoryName,'$APP_STACK/')].repositoryName" --output text 2>/dev/null); do
      [ "$r" = None ] || { info "deleting leftover ECR repository $r"; aws ecr delete-repository --repository-name "$r" --force >/dev/null || true; }
    done
  fi
}

# Anything that still bills or still carries the project name is listed, so a clean result is proven, not assumed.
step_verify() {
  log "4/5  Checking nothing is left"
  local left=0 out
  VERIFY_ROWS=""
  report() { # <label> <value>
    local v; v="$(nz "$2")"
    if [ -n "$v" ]; then warn "$1 still present: $v"; left=1; VERIFY_ROWS+="| $1 | STILL PRESENT: ${v//$'\t'/ } |"$'\n'
    else VERIFY_ROWS+="| $1 | none left |"$'\n'; fi
  }
  report "stacks"            "$(aws cloudformation list-stacks --query "StackSummaries[?starts_with(StackName,'$APP_STACK') && StackStatus!='DELETE_COMPLETE'].StackName" --output text 2>/dev/null)"
  report "buckets"           "$(aws s3api list-buckets --query "Buckets[?starts_with(Name,'$APP_STACK-')].Name" --output text 2>/dev/null)"
  report "ECR repositories"  "$(aws ecr describe-repositories --query "repositories[?starts_with(repositoryName,'$APP_STACK/')].repositoryName" --output text 2>/dev/null)"
  report "RDS instances"     "$(aws rds describe-db-instances --query "DBInstances[?starts_with(DBInstanceIdentifier,'$APP_STACK')].DBInstanceIdentifier" --output text 2>/dev/null)"
  report "RDS snapshots"     "$(aws rds describe-db-snapshots --query "DBSnapshots[?starts_with(DBSnapshotIdentifier,'$APP_STACK') || starts_with(DBSnapshotIdentifier,'rds:$APP_STACK')].DBSnapshotIdentifier" --output text 2>/dev/null)"
  report "secrets"           "$(aws secretsmanager list-secrets --include-planned-deletion --query "SecretList[?starts_with(Name,'$APP_STACK/')].Name" --output text 2>/dev/null)"
  report "Lambda functions"  "$(aws lambda list-functions --query "Functions[?starts_with(FunctionName,'$APP_STACK')].FunctionName" --output text 2>/dev/null)"
  report "DynamoDB tables"   "$(aws dynamodb list-tables --query "TableNames[?starts_with(@,'$APP_STACK')]" --output text 2>/dev/null)"
  report "SQS queues"        "$(aws sqs list-queues --queue-name-prefix "$APP_STACK" --query "QueueUrls" --output text 2>/dev/null)"
  report "CloudFront"        "$(aws cloudfront list-distributions --query "DistributionList.Items[?starts_with(Comment,'OMS ')].Id" --output text 2>/dev/null)"
  report "WAF web ACLs"      "$(aws wafv2 list-web-acls --scope CLOUDFRONT --region us-east-1 --query "WebACLs[?starts_with(Name,'$APP_STACK')].Name" --output text 2>/dev/null)"
  report "ECS clusters"      "$(aws ecs list-clusters --query "clusterArns[?contains(@,'/$APP_STACK')]" --output text 2>/dev/null)"
  report "EC2 instances"     "$(aws ec2 describe-instances --filters "Name=tag:aws:cloudformation:stack-name,Values=$APP_STACK" "Name=instance-state-name,Values=pending,running,stopping,stopped" --query "Reservations[].Instances[].InstanceId" --output text 2>/dev/null)"
  report "VPC endpoints"     "$(aws ec2 describe-vpc-endpoints --filters "Name=tag:aws:cloudformation:stack-name,Values=$APP_STACK" --query "VpcEndpoints[?State!='deleted'].VpcEndpointId" --output text 2>/dev/null)"
  report "SNS topics"        "$(aws sns list-topics --query "Topics[?contains(TopicArn,':$APP_STACK-')].TopicArn" --output text 2>/dev/null)"
  report "CloudWatch alarms" "$(aws cloudwatch describe-alarms --alarm-name-prefix "$APP_STACK-" --query "MetricAlarms[].AlarmName" --output text 2>/dev/null)"
  report "IAM roles"         "$(aws iam list-roles --query "Roles[?starts_with(RoleName,'$APP_STACK-') || RoleName=='$CFN_ROLE'].RoleName" --output text 2>/dev/null)"
  out="$(MSYS_NO_PATHCONV=1 aws logs describe-log-groups --log-group-name-prefix "/aws/lambda/$APP_STACK" --query "logGroups[].logGroupName" --output text 2>/dev/null)"
  report "log groups" "$out"
  return $left
}

# ---------- report ----------
REPO="$(cd "$HERE/../.." && pwd)"
REPORT_DIR="${REPORT_DIR:-$REPO/docs/reports}"
BEFORE="$(mktemp -d)"
STARTED="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

# Records what exists, before anything is deleted, so the report can list what was taken down.
capture_before() {
  local st
  for st in "$APP_STACK" "$BOOT_STACK"; do
    aws cloudformation list-stack-resources --stack-name "$st"       --query "StackResourceSummaries[].[ResourceType,LogicalResourceId,PhysicalResourceId]" --output text > "$BEFORE/$st.tsv" 2>/dev/null || : > "$BEFORE/$st.tsv"
  done
  aws rds describe-db-instances --query "DBInstances[?starts_with(DBInstanceIdentifier,'$APP_STACK')].[DBInstanceIdentifier,DBInstanceClass,Engine,AllocatedStorage,MultiAZ,BackupRetentionPeriod]" --output text > "$BEFORE/db.tsv" 2>/dev/null || : > "$BEFORE/db.tsv"
  aws rds describe-db-snapshots --query "DBSnapshots[?starts_with(DBSnapshotIdentifier,'$APP_STACK') || starts_with(DBSnapshotIdentifier,'rds:$APP_STACK')].[DBSnapshotIdentifier,SnapshotType,AllocatedStorage]" --output text > "$BEFORE/snapshots.tsv" 2>/dev/null || : > "$BEFORE/snapshots.tsv"
  aws secretsmanager list-secrets --include-planned-deletion --query "SecretList[?starts_with(Name,'$APP_STACK/')].Name" --output text | tr '\t' '\n' > "$BEFORE/secrets.txt" 2>/dev/null || : > "$BEFORE/secrets.txt"
  MSYS_NO_PATHCONV=1 aws logs describe-log-groups --log-group-name-prefix "/aws/lambda/$APP_STACK" --query "logGroups[].logGroupName" --output text | tr '\t' '\n' > "$BEFORE/logs.txt" 2>/dev/null || : > "$BEFORE/logs.txt"
  MSYS_NO_PATHCONV=1 aws logs describe-log-groups --log-group-name-prefix "/$APP_STACK" --query "logGroups[].logGroupName" --output text | tr '\t' '\n' >> "$BEFORE/logs.txt" 2>/dev/null || :
  aws s3api list-buckets --query "Buckets[?starts_with(Name,'$APP_STACK-')].Name" --output text | tr '\t' '\n' > "$BEFORE/buckets.txt" 2>/dev/null || : > "$BEFORE/buckets.txt"
  : > "$BEFORE/ecr.txt"
  local r n
  for r in $(aws ecr describe-repositories --query "repositories[?starts_with(repositoryName,'$APP_STACK/')].repositoryName" --output text 2>/dev/null); do
    [ "$r" = None ] && continue
    n="$(aws ecr list-images --repository-name "$r" --query 'length(imageIds)' --output text 2>/dev/null || echo ?)"
    echo "$r|$n" >> "$BEFORE/ecr.txt"
  done
}

write_report() {  # <result: clean|leftovers>
  mkdir -p "$REPORT_DIR"
  local f="$REPORT_DIR/teardown-report-$(date -u +%Y%m%d-%H%M).md" ended; ended="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  {
    echo "# AWS tear-down report"
    echo
    echo "- Account: $ACCOUNT_ID, region $AWS_REGION"
    echo "- Started: $STARTED (UTC)   Finished: $ended (UTC)"
    case "$1" in
      clean) echo "- Result: everything was taken down, nothing from the OMS environment is left" ;;
      dryrun) echo "- Result: DRY RUN PREVIEW, nothing was deleted" ;;
      *) echo "- Result: FINISHED WITH LEFTOVERS, see the checks below" ;;
    esac
    echo
    echo "## Stacks deleted"
    echo "| Stack | State before | State now |"
    echo "|---|---|---|"
    echo "| $APP_STACK | $(cat "$BEFORE/state-app" 2>/dev/null) | $(stack_status "$APP_STACK") |"
    echo "| $BOOT_STACK | $(cat "$BEFORE/state-boot" 2>/dev/null) | $(stack_status "$BOOT_STACK") |"
    echo
    echo "## Resources that were in the stacks"
    local st total
    for st in "$APP_STACK" "$BOOT_STACK"; do
      total="$(wc -l < "$BEFORE/$st.tsv" | tr -d ' ')"
      echo "### $st ($total resources)"
      echo "| Type | Count |"
      echo "|---|---|"
      cut -f1 "$BEFORE/$st.tsv" | sort | uniq -c | sort -rn | awk '{printf "| %s | %s |\n", $2, $1}'
      echo
    done
    echo "## Data and extras removed outside the stacks"
    echo "- Database: $(awk '{printf "%s (%s, %s, %s GB, Multi-AZ %s, %s days of backups)", $1,$2,$3,$4,$5,$6}' "$BEFORE/db.tsv")"
    echo "- Snapshots and backups deleted: $(wc -l < "$BEFORE/snapshots.tsv" | tr -d ' ')"
    sed 's/^/  - /' "$BEFORE/snapshots.tsv" | awk -F'\t' '{printf "%s (%s, %s GB)\n", $1,$2,$3}'
    echo "- Secrets deleted without recovery window: $(grep -c . "$BEFORE/secrets.txt" || true)"
    sed 's/^/  - /' "$BEFORE/secrets.txt"
    echo "- Log groups deleted: $(grep -c . "$BEFORE/logs.txt" || true)"
    echo "- Buckets emptied and deleted:"
    sed 's/^/  - /' "$BEFORE/buckets.txt"
    echo "- Container repositories deleted (images in each):"
    awk -F'|' '{printf "  - %s (%s images)\n", $1, $2}' "$BEFORE/ecr.txt"
    echo
    echo "## Check after the tear-down"
    echo "| Resource type | Result |"
    echo "|---|---|"
    printf '%s' "$VERIFY_ROWS"
    echo
    echo "## Kept on purpose"
    echo "- IAM OIDC provider $OIDC_URL and IAM role $GITHUB_ROLE (free; the GitHub pipeline signs in through them)"
    echo "- The account's default VPC and its subnets"
    echo "- GitHub repository variables and the repository itself"
    echo
    echo "## Full resource list that existed"
    for st in "$APP_STACK" "$BOOT_STACK"; do
      echo "### $st"
      echo '```'
      awk -F'\t' '{printf "%-34s %-34s %s\n", $1,$2,$3}' "$BEFORE/$st.tsv"
      echo '```'
    done
  } > "$f"
  REPORT_FILE="$f"
  info "Report written: $f"
}

if [ "$DRY_RUN" = 1 ]; then log "Tear down the OMS environment on AWS (dry run: nothing is deleted)"; else log "Tear down the OMS environment on AWS"; fi
require_tools
require_account
inventory
confirm
capture_before
stack_status "$APP_STACK" > "$BEFORE/state-app"; stack_status "$BOOT_STACK" > "$BEFORE/state-boot"

step_application_stack
step_leftovers_of_app_stack
step_bootstrap_stack
if [ "$DRY_RUN" = 1 ]; then
  REPORT_DIR="$(mktemp -d)"; VERIFY_ROWS="| (dry run) | not checked |"$'\n'
  write_report dryrun
  log "Dry run finished (preview of the report: $REPORT_FILE)"; exit 0
fi

if step_verify; then
  write_report clean
  log "5/5  Done. Nothing from the OMS environment is left, so nothing bills."
else
  write_report leftovers
  log "5/5  Finished with leftovers (see warnings above). Run this script again; it continues where it stopped."
  exit 2
fi
info "Kept: IAM OIDC provider + role $GITHUB_ROLE (free) and the default VPC. Rebuild with: bash infra/ops/build-aws-infra.sh"
