#!/usr/bin/env bash
# Shared helpers for build-aws-infra.sh and tear-down-aws-infra.sh. Source it; do not run it.
#
# These scripts live in infra/ops (not infra/scripts) on purpose: a push that touches infra/scripts starts the
# deploy pipeline, and editing a clean-up script must never redeploy the application.

# Overridable through the environment.
EXPECTED_ACCOUNT="${OMS_AWS_ACCOUNT:-796494496353}"
export AWS_REGION="${AWS_REGION:-us-east-1}" AWS_DEFAULT_REGION="${AWS_REGION:-us-east-1}" AWS_PAGER=""

APP_STACK="${STACK_NAME:-omsonaws}"          # the application stack (infra/oms-stack.yml)
BOOT_STACK="${APP_STACK}-bootstrap"          # artifacts bucket, ECR repos, CloudFormation execution role
GITHUB_ROLE="GitHubActions-OMSOnAWS"         # kept on purpose: how the GitHub pipeline signs in to AWS
CFN_ROLE="OMSOnAWS-CloudFormationExecution"  # created by the bootstrap stack
OIDC_URL="token.actions.githubusercontent.com"

DRY_RUN=0

log()  { printf '\n== %s\n' "$*"; }
info() { printf '   %s\n' "$*"; }
warn() { printf '   WARNING: %s\n' "$*" >&2; }
die()  { printf '\nERROR: %s\n' "$*" >&2; exit 1; }

# Prints the command instead of running it when --dry-run was given.
act() {
  if [ "$DRY_RUN" = 1 ]; then [ -n "${ACT_QUIET:-}" ] || printf '   [dry-run] %s\n' "$*" >&2; else "$@"; fi
}

# The Windows AWS CLI ends its lines with CRLF; the stray CR would stick to the last word of every list and break names.
# Pipe through tr (pipefail keeps the CLI's own exit code). Not used for interactive commands.
aws() { command aws "$@" | tr -d '\r'; }

# "None" (the CLI's text output for null) and blanks become empty.
nz() { case "${1:-}" in None|null) echo "" ;; *) echo "${1:-}" ;; esac; }

# A path the native Windows AWS CLI understands, when running under Git Bash.
winpath() { cygpath -m "$1" 2>/dev/null || echo "$1"; }

require_tools() {
  command -v aws >/dev/null 2>&1 || die "The AWS CLI is not installed or not on PATH."
}

# Confirms the credentials work and belong to the expected account (so a script can never touch another account).
require_account() {
  ACCOUNT_ID=$(aws sts get-caller-identity --query Account --output text 2>/dev/null) \
    || die "No usable AWS credentials. Run:  aws login --region $AWS_REGION"
  [ "$ACCOUNT_ID" = "$EXPECTED_ACCOUNT" ] \
    || die "Signed in to account $ACCOUNT_ID, but these scripts are for account $EXPECTED_ACCOUNT (set OMS_AWS_ACCOUNT to override)."
  info "Account $ACCOUNT_ID, region $AWS_REGION"
}

stack_status() {
  aws cloudformation describe-stacks --stack-name "$1" --query "Stacks[0].StackStatus" --output text 2>/dev/null || echo NONE
}

stack_param() {
  nz "$(aws cloudformation describe-stacks --stack-name "$1" --query "Stacks[0].Parameters[?ParameterKey=='$2'].ParameterValue | [0]" --output text 2>/dev/null)"
}

stack_output() {
  nz "$(aws cloudformation describe-stacks --stack-name "$1" --query "Stacks[0].Outputs[?OutputKey=='$2'].OutputValue | [0]" --output text 2>/dev/null)"
}

# The first failures of a stack operation (later ones are only "cancelled" by them).
show_stack_failures() {
  aws cloudformation describe-stack-events --stack-name "$1" --max-items 300 --output text \
    --query "StackEvents[?contains(ResourceStatus,'FAILED') && ResourceStatusReason!='Resource update cancelled'].[Timestamp,LogicalResourceId,ResourceStatus,ResourceStatusReason]" \
    2>/dev/null | tail -n 15 || true
}

# Waits for a stack operation to leave *_IN_PROGRESS. Unlike "aws cloudformation wait" it notices an expired sign-in
# and says so, instead of failing with a confusing waiter error half-way through a long delete.
wait_stack_gone() {  # <stack>  (returns 0 when the stack is gone, 1 when the delete failed)
  local st out
  while :; do
    out="$(aws cloudformation describe-stacks --stack-name "$1" --query "Stacks[0].StackStatus" --output text 2>&1)" || true
    case "$out" in
      *ExpiredToken*|*"session has expired"*) die "Your AWS sign-in expired. Run: aws login --region $AWS_REGION  then run this script again; it continues where it stopped." ;;
      *"does not exist"*) return 0 ;;
      DELETE_IN_PROGRESS) ;;
      DELETE_FAILED) return 1 ;;
      *) st="$out"; warn "unexpected state: $st" ;;
    esac
    sleep 30
  done
}
