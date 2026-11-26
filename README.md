# OMS on AWS: fund Order Management System (internal environment)

A sample investment OMS built to test, end to end, how 4 kinds of packages are deployed (and rolled back) to serverless AWS. All services share one SQL Server database for now.

| # | Package | What | Folder | AWS |
|---|---|---|---|---|
| 1 | Angular builds (3) | **Customer Onboarding** (public KYC), **Customer portal** (public OMS), **Back office** | [`web/projects/`](web/projects) | S3 bucket + CloudFront each |
| 2 | Lambda packages (4) | **Auth**, **KYC**, **Cash Management**, **Fund Order Management** microservices (ASP.NET Core 8) | [`api/`](api) | Lambda behind one API Gateway HTTP API |
| 3 | Container image | Batch jobs: **ANB Cash Deposit**, **ANB Withdrawals**, **APX Sync** | [`jobs/Oms.Jobs`](jobs/Oms.Jobs) | ECS Fargate tasks on EventBridge schedules |
| 4 | Database package | EF Core migrations + reference data, plus an idempotent SQL script for review | [`db/Oms.DbDeploy`](db/Oms.DbDeploy), [`api/Oms.Core/Data/Migrations`](api/Oms.Core/Data/Migrations) | One-off ECS task → RDS SQL Server Express |

```
                 ┌─ Onboarding  (CloudFront → S3) ─┐
 Browser ───────►├─ Customer    (CloudFront → S3) ─┼── /api/* ──► API Gateway HTTP API ─┬─ /api/auth/*   ─► Lambda Auth
                 └─ Back office (CloudFront → S3) ─┘                                    ├─ /api/kyc/*    ─► Lambda KYC
                                                                                        ├─ /api/cash/*   ─► Lambda Cash
                                                                                        └─ /api/orders/* ─► Lambda Fund Orders
                                                                                                  │ (VPC, no NAT)
 EventBridge Scheduler ─► ECS Fargate: anb-cash-deposit | anb-withdrawals | apx-sync ───► RDS SQL Server Express
 Deploy pipeline       ─► ECS Fargate: db-deploy (migrations) ────────────────────────────►   (private, SG-restricted)
```

## Business flow

1. **Onboarding portal**: the customer creates a login (Auth), then submits KYC details (KYC). Status: Pending.
2. **Back office → KYC**: compliance approves or rejects. Approval opens the customer's SAR **cash account**.
3. **Customer portal → Cash**: the customer notifies a deposit (ANB transfer reference) or requests a withdrawal (to an IBAN; the amount is reserved).
4. **ANB Cash Deposit job** credits matched deposits; a reference starting `REJECT` simulates an unmatched transfer. **ANB Withdrawals job** pays withdrawals.
5. **Customer portal → Funds**: buy (cash amount, reserved) or sell (units). Orders stay **Pending**.
6. **APX Sync job** pulls new NAVs (simulated ±1%) and executes pending orders at that NAV: units and holdings update and cash is debited or credited.
7. **Back office** shows the dashboard, customers, fund orders, cash requests, funds (NAV override) and batch job runs.

## Run locally

Prerequisites: .NET 10 SDK, Node 22+, local SQL Server (default instance, Windows auth).

```bash
dotnet run --project db/Oms.DbDeploy            # creates/migrates AlphaOms, seeds funds + admin@oms.local / LocalAdmin#2026
dotnet run --project api/Oms.Auth.Api   --launch-profile http   # :5101
dotnet run --project api/Oms.Kyc.Api    --launch-profile http   # :5102
dotnet run --project api/Oms.Cash.Api   --launch-profile http   # :5103
dotnet run --project api/Oms.Orders.Api --launch-profile http   # :5104
cd web && npm install
npm run start:onboarding    # http://localhost:4201
npm run start:customer      # http://localhost:4202
npm run start:backoffice    # http://localhost:4200
# batch jobs (one pass each)
dotnet run --project jobs/Oms.Jobs --launch-profile anb-cash-deposit   # or anb-withdrawals / apx-sync
```

The portals call `/api/...` on their own origin. Locally, [`web/proxy.conf.json`](web/proxy.conf.json) forwards each prefix to its service; on AWS, CloudFront forwards to API Gateway. The same build runs in both places, and only `config.json` (written at deploy time) differs.

## Code layout

| Path | Notes |
|---|---|
| `api/Oms.Core` | Entities, `OmsDbContext`, migrations, cash/holding movement rules (`Trading`), PBKDF2 password hashing |
| `api/Oms.ServiceDefaults` | Shared service hosting: Lambda/Kestrel, JWT validation, ProblemDetails errors, `/api/{svc}/health`, Swagger UI at `/api/{svc}/swagger` (disable with `Swagger__Enabled=false`) |
| `api/Oms.{Auth,Kyc,Cash,Orders}.Api` | One Lambda package each. Auth issues HS256 JWTs; the other services validate them (`BackOffice` / `Customer` policies) |
| `jobs/Oms.Jobs` | `Oms.Jobs <job-name>`. Each run is recorded in `JobRuns` (visible in the back office). Exit code 1 means failure. |
| `db/Oms.DbDeploy` | Migrate + seed. Re-running it changes nothing. The admin password comes from config (Secrets Manager on AWS). |
| `web/projects/{onboarding,customer,backoffice}` | Angular 22 apps; `web/projects/shared` holds the API client, auth store/interceptor, login page and models |

New migration: `dotnet ef migrations add <Name> -p api/Oms.Core -s db/Oms.DbDeploy -o Data/Migrations`

## AWS deployment

### One-time setup
1. **GitHub → AWS OIDC**: IAM provider `token.actions.githubusercontent.com` and role `GitHubActions-OMSOnAWS`, trusting `repo:balajilandge@25320657/OMSOnAWS@1469657320:ref:refs/heads/main`. The repo variable `AWS_ROLE_ARN` holds the role ARN.
2. **Bootstrap stack** `omsonaws-bootstrap` from [`infra/bootstrap.yml`](infra/bootstrap.yml), created in the console. It provides the release artifacts bucket, the ECR repos `omsonaws/jobs` and `omsonaws/db-deploy`, the CloudFormation execution role, and the GitHub role's least-privilege deploy policy.

### Release pipeline: [`.github/workflows/deploy.yml`](.github/workflows/deploy.yml)
Runs on every push to `main` that touches app code or infra.

| Stage | What happens |
|---|---|
| **Build** | 4 Lambda zips, 3 Angular builds, `oms-db.sql` (idempotent) and 2 container images. Stored immutably under the release id (first 12 chars of the commit SHA): `s3://omsonaws-artifacts-<acct>/releases/<id>/` and ECR tag `<id>`. The manifest is written last. |
| **DB** | Manual RDS snapshot (`omsonaws-predeploy-*`, newest 3 kept), then the stack is updated with only the new DB package, and the `db-deploy` ECS task runs migrations. If it fails, the pipeline stops and the apps stay on the old release. |
| **Apps** | The stack is updated with `ReleaseId=<id>`: 4 Lambdas and 3 job task definitions switch together. |
| **Portals** | The 3 builds sync to their buckets; `config.json` gets the portal URLs and release id; CloudFront is invalidated. |
| **Smoke test** | Each portal serves this release, each service's `/health` responds, and a DB query succeeds. |
| **Auto-rollback** | If any step after the build fails, the previous release's Lambdas, jobs and portals are redeployed and smoke-tested. |

### Rollback
- **Code and portals**: *Actions → Deploy to AWS → Run workflow* with `release` set to an earlier release id. This skips the build and the DB step. Releases are kept for 180 days; images for the last 30 releases.
- **Database**: migrations are forward-only. Write them expand/contract (add first, remove in a later release), so the previous code still works after an app rollback. To truly undo a migration, restore the `omsonaws-predeploy-*` snapshot to a new instance and point the stack at it.
- **CloudFormation**: a failed stack update rolls itself back automatically.

### Batch jobs
They are scheduled by EventBridge Scheduler: deposits and withdrawals every 30 minutes, APX sync hourly (stack parameter `JobsScheduleState` turns them off). To run one now, use *Actions → Run batch job* ([`run-job.yml`](.github/workflows/run-job.yml)), which can also re-run `db-deploy`. Logs go to CloudWatch `/omsonaws/ecs`.

### Secrets (generated by CloudFormation, never in GitHub)
| Secret | Used by |
|---|---|
| `omsonaws/db-master` | RDS master login. Lambdas get it via a dynamic reference; ECS tasks get it via task-definition secrets |
| `omsonaws/jwt-signing-key` | Auth signs tokens; all services validate with it |
| `omsonaws/backoffice-admin` | First back-office login (`admin@oms.local`), created by `db-deploy`. Read the password in the Secrets Manager console |

### Cost (sample traffic)
Lambda, API Gateway, CloudFront, S3, ECR and EventBridge Scheduler stay within the free tier. RDS `db.t3.micro` SQL Server Express is covered by the free tier or free-plan credits, and it is the only always-on resource. Fargate jobs cost about $2/month at the default schedules, and Secrets Manager about $1.20/month. There is no NAT gateway. Deleting the `omsonaws` stack removes everything; RDS keeps a final snapshot.

### Moving to the enterprise setup (AlphaCentrix account, private enterprise repo)
- Deploy `infra/bootstrap.yml` in that account. Create the OIDC provider and role there, with a trust condition for the enterprise repo's `sub` (the *AWS OIDC check* workflow prints it). If the enterprise uses a custom OIDC issuer (GHE.com), use that issuer URL.
- To gate deployments, add a GitHub Environment (e.g. `internal`) with required reviewers. The `sub` then becomes `...:environment:internal`, so update the trust policy to match.
- Stack and resource names come from `STACK_NAME` / `AppStackName` (`omsonaws`), so a second environment is a second stack name.
