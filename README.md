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

## AWS deployment path (planned)

- **API** → Lambda (.NET 8 managed runtime), handler `Oms.Api` (executable assembly), behind API Gateway **HTTP API**. `AddAWSLambdaHosting(LambdaEventSource.HttpApi)` is already wired up, so no code changes are needed. Run inside a VPC with access to RDS.
- **DB** → Amazon RDS for SQL Server (Express/Web edition is enough for a sample), with credentials in Secrets Manager.
- **UI** → `npm run build`, then upload `web/dist/web/browser` to S3 behind CloudFront. Set `config.json` → `apiBaseUrl` to the API Gateway URL.
- IaC (SAM/CDK/Terraform) is not added yet.
