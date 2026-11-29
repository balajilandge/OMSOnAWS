#!/usr/bin/env bash
# build-aws-infra.sh - brings the whole OMS environment up on an AWS account that has been torn down (or is new).
#
#   1. makes sure the GitHub -> AWS sign-in exists (OIDC provider + role GitHubActions-OMSOnAWS)
#   2. deploys the bootstrap stack (artifacts bucket, ECR repositories, CloudFormation execution role)
#   3. starts the release pipeline, which builds the code and creates the application stack and the databases
#      (the database package creates empty databases, then seeds only the reference/master data and the two
#      back-office admin logins; there is no customer data)
#   4. waits until every portal and service answers with the new release, then prints the URLs
#
# Usage:  bash infra/ops/build-aws-infra.sh [--dry-run] [--no-wait] [--timeout <minutes>]
# Needs:  the AWS CLI signed in to the OMS account (aws login --region us-east-1) and git push access to the repo.
# Safe to re-run: every step is skipped when it is already done.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
# shellcheck source=common.sh
. "$HERE/common.sh"

WAIT=1
TIMEOUT_MIN=75
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1 ;;
    --no-wait) WAIT=0 ;;
    --timeout) TIMEOUT_MIN="${2:?minutes}"; shift ;;
    -h|--help) sed -n '2,15p' "$0"; exit 0 ;;
    *) die "Unknown option: $1" ;;
  esac
  shift
done

# The GitHub OIDC "sub" claim of the repository (it uses the repo's immutable ids). Only used when the role has to be
# re-created; an existing role is never modified.
GITHUB_SUB='repo:balajilandge@25320657/OMSOnAWS@1469657320:ref:refs/heads/main'

ensure_github_signin() {
  log "1/4  GitHub -> AWS sign-in (kept across tear-downs)"
  local provider="arn:aws:iam::$ACCOUNT_ID:oidc-provider/$OIDC_URL"
  if aws iam get-open-id-connect-provider --open-id-connect-provider-arn "$provider" >/dev/null 2>&1; then
    info "OIDC provider exists"
  else
    info "Creating the OIDC provider"
    act aws iam create-open-id-connect-provider --url "https://$OIDC_URL" --client-id-list sts.amazonaws.com \
      --thumbprint-list 6938fd4d98bab03faadb97b34396831e3780aea1 >/dev/null
  fi
  if aws iam get-role --role-name "$GITHUB_ROLE" >/dev/null 2>&1; then
    info "Role $GITHUB_ROLE exists"
  else
    info "Creating role $GITHUB_ROLE (its permissions are added by the bootstrap stack)"
    local trust; trust="$(mktemp)"
    cat > "$trust" <<EOF
{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Federated":"$provider"},
 "Action":"sts:AssumeRoleWithWebIdentity",
 "Condition":{"StringEquals":{"$OIDC_URL:aud":"sts.amazonaws.com"},"StringLike":{"$OIDC_URL:sub":["$GITHUB_SUB"]}}}]}
EOF
    act aws iam create-role --role-name "$GITHUB_ROLE" --assume-role-policy-document "file://$(winpath "$trust")" >/dev/null
    rm -f "$trust"
    info "The role ARN is arn:aws:iam::$ACCOUNT_ID:role/$GITHUB_ROLE - the GitHub repository variable AWS_ROLE_ARN must match it."
  fi
}

deploy_bootstrap() {
  log "2/4  Bootstrap stack ($BOOT_STACK)"
  act aws cloudformation deploy --stack-name "$BOOT_STACK" --template-file "$(winpath "$REPO/infra/bootstrap.yml")" \
    --capabilities CAPABILITY_NAMED_IAM --no-fail-on-empty-changeset
}

# Starts the pipeline for the current main. gh is used when it is installed and signed in; otherwise a one-line marker
# file under infra/scripts is committed and pushed (that path starts the pipeline).
trigger_pipeline() {
  log "3/4  Starting the release pipeline"
  cd "$REPO"
  [ "$(git branch --show-current)" = main ] || die "Check out the main branch first."
  git fetch -q origin main
  [ -z "$(git rev-list HEAD..origin/main)" ] || die "Local main is behind origin/main. Run: git pull --rebase"
  if [ "$DRY_RUN" = 1 ]; then info "[dry-run] would start .github/workflows/deploy.yml on main"; RELEASE="dryrun"; return; fi

  if command -v gh >/dev/null 2>&1 && gh auth status >/dev/null 2>&1; then
    info "Dispatching the workflow with gh"
    git push -q origin HEAD:main 2>/dev/null || true
    gh workflow run deploy.yml --ref main
  else
    info "gh is not available; pushing a marker commit to start the pipeline"
    printf 'Rebuilt by build-aws-infra.sh at %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" > infra/scripts/rebuild-marker.txt
    git add infra/scripts/rebuild-marker.txt
    git -c user.name=balajilandge -c user.email=25320657+balajilandge@users.noreply.github.com \
      commit -q -m "Rebuild AWS infrastructure (build-aws-infra.sh)" -- infra/scripts/rebuild-marker.txt
    git push -q origin main
  fi
  RELEASE="$(git ls-remote origin refs/heads/main | cut -c1-12)"
  info "Pipeline started for release $RELEASE (progress: https://github.com/balajilandge/OMSOnAWS/actions)"
}

# Waits for the stack to reach this release and for every portal and service to answer.
wait_until_live() {
  log "4/4  Waiting for release $RELEASE to go live (up to $TIMEOUT_MIN minutes; first build is usually 30-45)"
  local deadline=$(( $(date +%s) + TIMEOUT_MIN * 60 )) st rel last=""
  while [ "$(date +%s)" -lt "$deadline" ]; do
    aws sts get-caller-identity >/dev/null 2>&1 || die "Your AWS sign-in expired. Run: aws login --region $AWS_REGION  then run this script again (it skips finished steps and keeps waiting for release $RELEASE)."
    st="$(stack_status "$APP_STACK")"; rel="$(stack_param "$APP_STACK" ReleaseId)"
    case "$st" in
      ROLLBACK_COMPLETE|CREATE_FAILED|DELETE_*|*_FAILED)
        show_stack_failures "$APP_STACK"; die "The application stack is in $st. See the failures above and the pipeline run." ;;
    esac
    [ "$st:$rel" = "$last" ] || { info "$(date +%H:%M:%S)  stack $st, release ${rel:-none}"; last="$st:$rel"; }
    if [ "$st" = CREATE_COMPLETE -o "$st" = UPDATE_COMPLETE ] && [ "$rel" = "$RELEASE" ] && portals_answer; then
      info "All portals and services report release $RELEASE"
      return 0
    fi
    sleep 30
  done
  die "Timed out. Check the pipeline run: https://github.com/balajilandge/OMSOnAWS/actions"
}

# Every tenant portal serves its config, and the auth service behind it reports the new release.
portals_answer() {
  local key url health
  for key in AlcOnboarding AlcCustomer AlcBackoffice ArcOnboarding ArcCustomer ArcBackoffice; do
    url="$(stack_output "$APP_STACK" "${key}Url")"
    [ -n "$url" ] || return 1
    [ "$(curl -s -o /dev/null -w '%{http_code}' "$url/config.json")" = 200 ] || return 1
    health="$(curl -s "$url/api/auth/health" || true)"
    case "$health" in *"\"release\":\"$RELEASE\""*) ;; *) return 1 ;; esac
  done
}

print_summary() {
  log "Environment is up"
  local key
  for key in AlcOnboarding AlcCustomer AlcBackoffice ArcOnboarding ArcCustomer ArcBackoffice; do
    printf '   %-16s %s\n' "$key" "$(stack_output "$APP_STACK" "${key}Url")"
  done
  cat <<EOF

   Back-office logins: admin@alc.local / admin@arc.local. Passwords are in Secrets Manager
   (omsonaws/backoffice-admin-alc and -arc); they are new after every rebuild.
   Sign-in codes show on screen while SmsTestMode is on, so keep these URLs private.
   Database: empty apart from master data. Alarm emails need the ALARM_EMAIL repository variable.
EOF
}

if [ "$DRY_RUN" = 1 ]; then log "Build the OMS environment on AWS (dry run: nothing is changed)"; else log "Build the OMS environment on AWS"; fi
require_tools
require_account
ensure_github_signin
deploy_bootstrap
trigger_pipeline
if [ "$DRY_RUN" = 1 ]; then log "Dry run finished"; exit 0; fi
if [ "$WAIT" = 1 ]; then wait_until_live; print_summary; else info "Not waiting (--no-wait). The pipeline continues on GitHub."; fi
