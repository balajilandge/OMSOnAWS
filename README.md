# OMS on AWS — sample Order Management System

A sample Order Management System:

| Layer | Tech | Folder |
|---|---|---|
| UI | Angular 22 (standalone components, signals) | [`web/`](web) |
| API | ASP.NET Core 8 Web API + EF Core 8 | [`api/Oms.Api/`](api/Oms.Api) |
| DB | SQL Server (EF Core migrations) | [`api/Oms.Api/Data/Migrations`](api/Oms.Api/Data/Migrations) |

It runs locally today. The API is already set up to run on **AWS Lambda** (`Amazon.Lambda.AspNetCoreServer.Hosting`), and the UI reads its API URL from a runtime `config.json`, so the same build can be hosted on S3/CloudFront.

## Features

- **Dashboard**: order counts by status, revenue (excluding cancelled orders), low-stock count, recent orders
- **Orders**: list with status and text filters, order detail, create an order with multiple lines
- **Order lifecycle**: `Pending → Confirmed → Shipped → Delivered`, and `Pending/Confirmed → Cancelled`. Invalid transitions are rejected.
- **Inventory**: stock is reserved when an order is placed and returned when it is cancelled. Orders that exceed stock are rejected.
- **Products / Customers**: create, read, update, delete. Records used by orders can't be deleted (deactivate products instead).

## Prerequisites

- .NET 8 SDK
- Node.js 22+ (LTS)
- SQL Server (local default instance, Windows auth). Change the connection string in `api/Oms.Api/appsettings.Development.json` for other setups.

## Run locally

```bash
# 1. API — creates and migrates the OmsDb database and seeds sample data on first run
dotnet run --project api/Oms.Api --launch-profile http
#    -> http://localhost:5076/swagger

# 2. UI
cd web
npm install
npm start
#    -> http://localhost:4200
```

The UI's API address is in [`web/public/config.json`](web/public/config.json).

## API

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/health` | Health check |
| GET | `/api/dashboard` | Summary metrics |
| GET/POST | `/api/customers` | List (`?search=`) / create |
| GET/PUT/DELETE | `/api/customers/{id}` | |
| GET/POST | `/api/products` | List (`?search=&activeOnly=`) / create |
| GET/PUT/DELETE | `/api/products/{id}` | |
| GET/POST | `/api/orders` | List (`?status=&customerId=&search=`) / create |
| GET | `/api/orders/{id}` | Detail with lines |
| GET | `/api/orders/{id}/next-statuses` | Allowed transitions |
| PUT | `/api/orders/{id}/status` | Change status `{ "status": "Shipped" }` |

Errors are returned as RFC 7807 `ProblemDetails` (400 for business rules, 409 for conflicts).

## Configuration (API)

| Key | Dev default | Notes |
|---|---|---|
| `ConnectionStrings:OmsDb` | local SQL Server, Windows auth | On AWS: RDS endpoint from Secrets Manager or environment variable `ConnectionStrings__OmsDb` |
| `Cors:AllowedOrigins` | `http://localhost:4200` | On AWS: CloudFront URL |
| `Database:MigrateOnStartup` | `true` | Keep `false` on Lambda; run migrations from CI instead |
| `Database:SeedSampleData` | `true` | |

## Database migrations

```bash
dotnet tool restore
dotnet ef migrations add <Name> -p api/Oms.Api -o Data/Migrations
dotnet ef database update -p api/Oms.Api
# Idempotent SQL script for RDS / CI:
dotnet ef migrations script --idempotent -p api/Oms.Api -o deploy/oms-db.sql
```

## GitHub Actions → AWS (OIDC)

GitHub Actions authenticates to AWS with OIDC, so no AWS access keys are stored in GitHub.

| Piece | Value |
|---|---|
| IAM identity provider | `token.actions.githubusercontent.com` (audience `sts.amazonaws.com`) |
| IAM role | `arn:aws:iam::796494496353:role/GitHubActions-OMSOnAWS` |
| Trust condition (`sub`) | `repo:balajilandge@25320657/OMSOnAWS@1469657320:ref:refs/heads/main`, so only the `main` branch of this repo can assume it |
| GitHub repo variable | `AWS_ROLE_ARN` = the role ARN above |
| Role permissions | inline policy `OMSOnAWS-Deploy`, created by [`infra/bootstrap.yml`](infra/bootstrap.yml) |

GitHub's OIDC `sub` claim uses the immutable owner and repo IDs (`owner@id/repo@id`). If you add triggers such as pull requests or environments, add their matching `sub` values to the role's trust policy. The [AWS OIDC check](.github/workflows/aws-oidc-check.yml) workflow prints the claims it sends.

Use it in a workflow:

```yaml
permissions:
  id-token: write
  contents: read
steps:
  - uses: aws-actions/configure-aws-credentials@v5
    with:
      role-to-assume: ${{ vars.AWS_ROLE_ARN }}
      aws-region: us-east-1
```

## AWS deployment

```
Browser ─► CloudFront ─┬─ /*      ─► S3 (Angular build, private, OAC)
                       └─ /api/*  ─► API Gateway HTTP API ─► Lambda (.NET 8) ─► RDS SQL Server Express
                                                               (default VPC, no NAT)   (private, SG-restricted)
```

- The UI and API share the CloudFront domain, so the UI's `config.json` uses `"apiBaseUrl": "/api"` and no CORS is needed.
- Lambda runs in the default VPC with no NAT gateway: it only needs to reach RDS. The database is not publicly accessible; only the Lambda's security group can reach port 1433.
- The DB master password is generated by Secrets Manager (`omsonaws/db-master`) and resolved by CloudFormation into the Lambda environment. It never passes through GitHub.
- EF migrations (and sample seed data) run on Lambda cold start.

| File | Purpose |
|---|---|
| [`infra/bootstrap.yml`](infra/bootstrap.yml) | One-time stack `omsonaws-bootstrap`, created from the console: artifacts bucket, the `OMSOnAWS-CloudFormationExecution` role, and the GitHub role's deploy policy |
| [`infra/oms-stack.yml`](infra/oms-stack.yml) | App stack `omsonaws`: RDS, Lambda, HTTP API, S3, CloudFront |
| [`.github/workflows/deploy.yml`](.github/workflows/deploy.yml) | On push to `main` (api/, web/, infra/oms-stack.yml): build, upload, deploy the stack, publish the UI, smoke test |

The first deploy takes about 20–30 minutes because RDS SQL Server is slow to create. The app URL is printed in the workflow summary.

**Cost:** Lambda, API Gateway, CloudFront and S3 stay within free tier at sample traffic. RDS `db.t3.micro` SQL Server Express is covered by the free tier or free-plan credits. It is the only always-on resource, so stop or delete it when you don't need it. Secrets Manager costs about $0.40/month. Delete the `omsonaws` stack to remove everything, including the database.
