# OMS on AWS: multi-tenant fund Order Management System (internal environment)

A sample investment OMS, built as a **multi-tenant SaaS** for two client firms: **ALC (Alpha Capital)** and **ARC (Al Rajhi Capital)**. Each microservice owns its own database, and the services talk through integration events. The repo tests, end to end, how 4 kinds of packages are deployed (and rolled back) to serverless AWS.

| # | Package | What | Folder | AWS |
|---|---|---|---|---|
| 1 | Angular builds (3) | **Customer Onboarding** (public KYC), **Customer portal** (public OMS), **Back office**. One build serves both tenants. | [`web/projects/`](web/projects) | S3 bucket each + one CloudFront URL per portal **per tenant** |
| 2 | Lambda packages (6) | **Auth**, **KYC**, **Cash Management**, **Fund Order Management**, **Notifications** (SMS) and **Chat** (customer assistant) microservices (ASP.NET Core 10) | [`api/`](api) | Each package runs as 2 Lambdas: the HTTP API behind API Gateway, and the SQS events consumer. Notifications and Chat run outside the VPC and use DynamoDB. |
| 3 | Container image | Batch jobs: **ANB Cash Deposit**, **ANB Withdrawals**, **APX Sync** (each run covers every tenant) | [`jobs/Oms.Jobs`](jobs/Oms.Jobs) | ECS Fargate tasks on EventBridge schedules |
| 4 | Database package | 4 SQL database projects built into **DACPACs** (the schema of each service database), published by a runner that also creates the service logins, checks the EF model against the schema and seeds reference data per tenant | [`db/sql`](db/sql) (the schema), [`db/Oms.DbDeploy`](db/Oms.DbDeploy) (the runner) | One-off ECS task → RDS SQL Server Express |

```
 ALC URLs ─┐ ┌─ Onboarding  (CloudFront → S3) ─┐  X-Oms-Tenant: ALC|ARC
 ARC URLs ─┴─┼─ Customer    (CloudFront → S3) ─┼── /api/* ──► API Gateway ─┬─► Lambda Auth   ──► OmsAuth   ┐
             └─ Back office (CloudFront → S3) ─┘                           ├─► Lambda KYC    ──► OmsKyc    │ one RDS SQL Server
                                                                           ├─► Lambda Cash   ──► OmsCash   │ Express instance,
                                                                           └─► Lambda Orders ──► OmsOrders ┘ a login per service
   outbox ──► SQS (VPC endpoint) ──► auth/kyc/cash/orders/notify-events queues ──► events Lambdas (+ DLQs)
   Notifications (outside VPC, DynamoDB) ──► ISmsGateway ──► external SMS provider (placeholder: simulated)
   Chat (outside VPC, DynamoDB) ──► Amazon Bedrock (Claude + guardrail); lookups via API Gateway with the customer's own token
   EventBridge Scheduler ─► ECS Fargate: anb-cash-deposit | anb-withdrawals (OmsCash) | apx-sync (OmsOrders)
   Deploy pipeline       ─► ECS Fargate: db-deploy (publishes the 4 DACPACs)
```

## Multi-tenancy (SaaS)

- **Tenant from the URL.** Each tenant has its own set of 3 CloudFront URLs. A tenant's distributions serve `config.<tenant>.json` as `/config.json` (branding: name and accent colour). They also add `X-Oms-Tenant: ALC|ARC` to every API call, overriding any value the browser sends.
- **Tenant in the token.** Logins are per tenant: the same email can exist in both, and back-office users are tenant-scoped. The JWT carries a `tid` claim. A token used on another tenant's URL gets `403`, and the portal signs the user out.
- **Data isolation.** Every table (except the outbox and inbox) has a `TenantId`. `OmsDbContextBase` applies a global query filter for the current tenant, stamps `TenantId` on insert, and throws on any cross-tenant write. With no tenant set, queries return nothing (fail closed). Events carry their tenant, and the batch jobs loop over the tenants.
- **Reference data per tenant.** ALC gets its own back-office admin (`admin@alc.local`) and the AL* funds; ARC gets its own admin (`admin@arc.local`) and the AR* funds.
- **Onboarding another client is configuration only.** The tenant list lives in one file, [`tenants.json`](api/Oms.Core/Tenancy/tenants.json) (code, name, accent colour, SMS sender ID, MFA flag, admin email and mobile, starting funds). The services read it (embedded in `Oms.Core`), and `infra/gen_stack.py` and `infra/scripts/release.sh` read the same file. To add a client: (1) add it to `tenants.json`, (2) run `python infra/gen_stack.py infra/oms-stack.yml` and commit the regenerated template (the deploy workflow fails if it is out of date), (3) push. No C# change. Steps and checks: `docs/OMS-Adding-a-New-Tenant.pdf`.

## Databases and integration events

The four databases (`OmsAuth`, `OmsKyc`, `OmsCash`, `OmsOrders`) share one RDS instance for now (free-tier friendly). Each service has its own SQL login (`oms_auth`, …) with read/write on **its database only**. Any of them can move to its own instance later by changing a connection string.

| Event | From → To | Effect |
|---|---|---|
| `CustomerRegistered` | Auth → KYC, Notify | KYC customer record; Notifications keeps the mobile number |
| `CustomerPhoneVerified` | Auth → Notify | The verified mobile number |
| `SendOtpSms` | Auth → Notify | Send a sign-in or verification code by SMS |
| `OrderOutcome` | Orders (saga) → Notify | Order confirmed / rejected / failed SMS |
| `KycStatusChanged` | KYC → Auth, Cash, Orders | Auth shows the status; on approval Cash opens the account and Orders allows trading |

### Order saga (Orders → Cash)

The Fund Orders service checks balances and moves cash only through the Cash service, using an **orchestrated saga**. `OrderSagaOrchestrator` in `api/Oms.Core/Orders/OrderSaga.cs` keeps one `OrderSagas` row per order, plus an `OrderSagaSteps` log. It sends commands to Cash and reacts to Cash's replies:

| Step | Command (Orders → Cash) | Replies (Cash → Orders) | Effect |
|---|---|---|---|
| Place buy | `ReserveCash` | `CashReserved` / `CashReservationFailed` | Balance check and hold. The order goes from AwaitingCash to Pending, or is Rejected with the reason. |
| APX executes buy | `CaptureCash` | `CashCaptured` / `CashCaptureFailed` | Debits the hold. If the debit fails, the saga **compensates**: it undoes the holding, marks the order Failed and sends `ReleaseCash`. |
| APX executes sell | `CreditCash` | `CashCredited` / `CashCreditFailed` | Credits the proceeds. If the credit fails, the saga **compensates**: it returns the units and marks the order Failed. |
| Cancel / unwind | `ReleaseCash` | `CashReleased` | Releases the hold. A release that arrives before the reserve leaves a tombstone, so a late reserve is refused. |

- **Idempotent on the Cash side.** Cash handles every command idempotently per order (its `Reservations` row), so re-sending a command never moves money twice.
- **Timeouts.** Each waiting step has a 2-minute deadline. The outbox sweep (every 5 s locally, every 5 min on AWS) re-sends overdue commands up to 3 times.
- **Giving up.**
  - A reservation that never gets an answer: the order is rejected and any hold released.
  - A debit or credit that never gets an answer: the saga is marked **NeedsAttention**. The back office shows a count of these on its dashboard.
- **Visibility.** The back-office *Fund orders* page shows each order's saga state; click the order number to see every step.

### Sign-in MFA and SMS (Notifications service)

- **Registration** needs a mobile number in international format (e.g. `+966501234567`). Auth texts a 6-digit code to it; entering the code verifies the number and returns the token.
- **Sign-in (MFA, all users of both tenants).** `POST /api/auth/login` checks the password and returns a code challenge (masked number, expiry), **not** a token. `POST /api/auth/login/verify` with the code returns the token; `POST /api/auth/login/resend` sends a new code. Rules:
  - Codes are valid for 5 minutes and stored only as a keyed hash.
  - 5 wrong codes lock the challenge.
  - A code can be re-sent at most 3 times, 60 seconds apart.
  - A code only works on its own tenant's URL.
  - Whether MFA is required is set per tenant (`TenantInfo.MfaRequired`).
- **Order SMS.** When an order's saga finishes, Orders publishes `OrderOutcome`: confirmed (units, NAV, amount), rejected (with the reason), or failed and reversed. A customer's own cancellation sends nothing.
- **Notifications service** ([`api/Oms.Notify.Api`](api/Oms.Notify.Api)):
  - Runs outside the VPC so it can reach an external gateway.
  - Its DynamoDB table `omsonaws-notify` holds customer contacts, the SMS log (number and code masked) and the inbox.
  - Each tenant has its own sender ID and texts (`AlphaCap`, `AlRajhiCap`).
- **Gateway placeholder.** `ISmsGateway` currently uses `SimulatedSmsGateway`, which records each message instead of sending it. `HttpSmsGateway` is the placeholder for the real provider, with the integration steps as TODOs. To switch: implement it, fill in the `omsonaws/sms-gateway` secret, and set `Sms__Provider=Http`.
- **Test mode (internal environment only).** The stack parameter `SmsTestMode=true` returns the code in the sign-in response and shows it in the back-office **SMS log**, so testers can sign in while SMS is simulated. **Set it to `false` wherever real SMS are sent.**

### Customer chatbot (Chat service)

A chat assistant in the customer portal answers questions about the customer's own balance, orders, portfolio and KYC status, and explains how deposits, withdrawals and orders work. The service is [`api/Oms.Chat.Api`](api/Oms.Chat.Api): a Lambda outside the VPC with its data in DynamoDB.

- **Model.** `IChatModel` has two implementations:
  - `SimulatedChatModel` is the default locally and on AWS: rules and the FAQ, with the same read-only lookups, and nothing leaves the system.
  - `BedrockChatModel` calls Claude on Amazon Bedrock through the Converse API with tool use. Switch it on with the stack parameters `ChatProvider=Bedrock` and `ChatModelId` (default `us.anthropic.claude-haiku-5-5`), after enabling the model in the account.
- **Read-only tools.** `get_cash_balance`, `get_orders`, `get_portfolio`, `get_funds`, `get_kyc_status`. Each calls the same API the portals use, with the **customer's own token and tenant**, so the assistant can only see that customer's data. It cannot place or change anything.
- **No personal investment advice.** Advice-type questions ("which fund should I buy?") are refused in code before any model is called, and the system prompt and a Bedrock **Guardrail** (denied topic) repeat the rule. Recommendations belong to the robo advisor, with its suitability checks and customer confirmation.
- **Privacy.** IBANs, long numbers, emails and phone numbers are masked before a message is stored or sent to a model. The guardrail also masks personal data and blocks passwords.
- **Limits.** 30 messages per customer per 10 minutes and 1,000 characters per message. Conversations are kept 30 days.
- **Handoff.** "Talk to a person" raises a request with the recent conversation attached; staff see it under **Chat requests** in the back office.
- **FAQ.** The answers are per tenant (`Knowledge` in `Safety.cs`) and sit in the model prompt. A Bedrock Knowledge Base over real fund documents can replace them later.

### Connecting to the database from your laptop (SSMS)

The database is not publicly accessible. A small bastion instance (`omsonaws-bastion`, t3.nano, about $4/month) lets you reach it through **AWS Systems Manager Session Manager port forwarding**: it has no inbound ports and no key pair, and access is controlled by IAM.

1. Install the AWS CLI and the [Session Manager plugin](https://docs.aws.amazon.com/systems-manager/latest/userguide/session-manager-working-with-install-plugin.html), and sign in with an IAM identity that may call `ssm:StartSession` (for example `aws configure sso`).
2. Open the stack outputs (CloudFormation → `omsonaws` → Outputs) and copy `BastionPortForwardCommand`. It looks like this: `aws ssm start-session --target <bastion id> --document-name AWS-StartPortForwardingSessionToRemoteHost --parameters host=<database endpoint>,portNumber=1433,localPortNumber=14333 --region us-east-1`. Leave it running.
3. In SSMS connect to **Server name** `localhost,14333`, **Authentication** SQL Server Authentication, and tick **Trust server certificate**. Port 14333 avoids a clash with a local SQL Server on 1433.
4. **Login:** `omsadmin` with the password from the Secrets Manager secret `omsonaws/db-master` (sees every database), or a service login such as `oms_cash` (`omsonaws/db-cash`), which sees only its own database (`OmsAuth`, `OmsKyc`, `OmsCash`, `OmsOrders`).

Turn the bastion off with the repository variable `BASTION_STATE=Disabled` and a re-run of the deploy; the stack parameter `BastionState` removes the instance and the extra database security group rule. Use a read-only login for routine looking around: `omsadmin` can change anything.

### AWS WAF and Shield

An AWS WAF web ACL (`omsonaws-web`, global scope, in us-east-1) is attached to all six CloudFront distributions, so it sees the real caller address before any Lambda starts. **Shield Standard** is on automatically and costs nothing. Shield Advanced (about $3,000/month) is not used.

| Rule | What it does |
|---|---|
| `SignInFloodPerIp` | Rate-based rule: sign-in, verify-code, resend-code and register requests per caller IP per 60 seconds (test value 20, minimum allowed 10) |
| `IpReputation` | AWS managed list of known bad sources |
| `KnownBadInputs` | AWS managed rules for known exploit patterns |
| `CommonRules` | AWS managed core rule set (common web attacks) |

- **Mode:** the stack parameter `WafMode` is `Count` (rules only record what they would block) or `Block` (403; the default now). Review the sampled requests and the `omsonaws-*` metrics in the WAF console. Set the repository variables `WAF_MODE` and `WAF_SIGNIN_PER_MINUTE` to change them without a code change.
- **Cost:** about $5 for the web ACL plus $1 for each of the 4 rules a month, and $0.60 per million requests. Bot Control and account-takeover prevention are not enabled (each costs about $10 a month extra). WAF logging is not enabled.
- **Next to the app limits:** WAF stops floods at CloudFront; the per-IP, per-tenant and per-user limits below still apply inside the services.

### API rate limiting

Every API call is counted against three limits, in one middleware shared by all six services (`api/Oms.Core/RateLimiting`, `RateLimitMiddleware` in `ServiceDefaults.cs`). Over a limit, the request gets **429 Too Many Requests** with a `Retry-After` header and an `X-RateLimit-Scope` header (`ip`, `tenant`, `user-write` or `user-read`). The portals show "Too many requests. Please try again in N seconds."

| Limit | Counted for | Test value | Planned value |
|---|---|---|---|
| IP | the caller's address, every request (including sign-in and register) | 30/min | 100/min |
| Tenant | all requests of one tenant (ALC or ARC), all its users together | 20/min | 100/min |
| User, writes | a signed-in user's POST, PUT, PATCH, DELETE | 3/min | 10/min |
| User, reads | a signed-in user's GET | 10/min | 120/min |

- **Order of checks:** IP, then tenant, then user. A rejected request stops at the first limit it breaks, so a flood from one address cannot use up other callers' allowance. Not counted: health checks, Swagger, internal event calls, `OPTIONS`, the SQS consumers and the batch jobs.
- **Shared counters:** one DynamoDB item per key per minute (`omsonaws-ratelimit`, atomic increment, time-to-live of 2 minutes), so the count is exact across every service and Lambda copy. It is a fixed one-minute window: a caller can send up to twice the limit across a window boundary. The four Lambdas in the VPC reach the table through a DynamoDB interface endpoint (about $7/month). If DynamoDB cannot be reached the request is allowed and a warning is logged.
- **Caller address:** the service sees `X-Forwarded-For` as `[anything the client sent,] viewer, CloudFront edge`: CloudFront appends the viewer's address and API Gateway appends CloudFront's. The caller is therefore the second entry from the right (`RateLimit__ForwardedHops=2`); entries to the left are supplied by the client and ignored. `/api/<service>/health` shows the address it resolved (`caller`). The Chat service passes the customer's address on to the lookups it makes, so they count against that customer. (Found by testing on AWS: reading only the first header value, or the wrong position, let a client change its identity by sending its own header.)
- **Settings (stack parameters):** `RateLimitMode` (`Off`, `Log`, `Enforce`), `RateLimitIpPerMinute`, `RateLimitTenantPerMinute`, `RateLimitUserWritesPerMinute`, `RateLimitUserReadsPerMinute`. In `Log` mode requests over a limit are only logged (`Rate limit ... exceeded ... log only, allowed`); in `Enforce` they get 429. The deploy script (`infra/scripts/release.sh`) passes the mode and the limits explicitly (the stack keeps old values otherwise): it enforces with the test values by default, and the repository variables `RATE_LIMIT_MODE`, `RATE_LIMIT_IP`, `RATE_LIMIT_TENANT`, `RATE_LIMIT_USER_WRITES` and `RATE_LIMIT_USER_READS` override them. Raise the limits to the planned values when testing is done.
- **Unchanged:** the chat's own 30 messages per 10 minutes and the sign-in code limits still apply, and API Gateway's own throttle (50 requests/second) is still the outer guard.
- **Locally:** off unless `RateLimit__Mode=Enforce` (or `Log`) is set. The counters are then in memory.

### Tracing (AWS X-Ray)

Every microservice, event consumer and batch job is traced with **OpenTelemetry**, and the traces are sent to **AWS X-Ray**. AWS put the X-Ray SDKs in maintenance mode in February 2026 (end of support February 2027) and recommends OpenTelemetry for new instrumentation.

- **What is traced:**
  - incoming requests (ASP.NET Core)
  - SQL Server queries (EF Core)
  - SQS and DynamoDB calls (AWS SDK)
  - outgoing HTTP calls
  - each event published (`publish {Type}`) and consumed (`process {Type}`)
  - each batch job run, per tenant
- **Only meaningful traces are kept.** A trace may only start at a request, an event or a job, and a filter (`MeaningfulTraceProcessor`) holds a request's spans until it ends:
  - *Kept:* every state-changing request (POST, PUT, PATCH, DELETE), failed requests (4xx other than 401 and 404, and 5xx), reads slower than 1.5 s (`Tracing:SlowRequestMs`), every event consumed, and batch runs that processed something or failed.
  - *Dropped:* ordinary reads (GET), health checks, Swagger, idle batch runs, the outbox sweep and saga-timeout sweeps, and the inbox and outbox look-ups.
  - Set `Tracing:KeepEverything=true` to keep all traces when debugging.
- **One trace across services.** The outbox stores the trace of the change that raised an event, and the message carries it into the consumer. A buy order is therefore one trace: Orders request → `ReserveCash` → Cash → `CashReserved` → Orders → `OrderOutcome` → Notifications.
- **Searchable annotations:** `tenant`, `role`, `event_type`, `order`, `job`. The X-Ray groups `omsonaws-alc` and `omsonaws-arc` filter on `annotation.tenant`.
- **How traces get to X-Ray:** `XRaySegmentExporter` (`api/Oms.Core/Observability`) converts the spans to X-Ray segments and sends them with `PutTraceSegments`, so no daemon or collector is needed. Lambdas send their spans at the end of each invocation. Only this exporter is X-Ray-specific; switching to OTLP/ADOT later is a one-line change.
- **AWS setup:**
  - Lambda active tracing is on for the 6 API functions. The 5 events functions use pass-through, so queue polls and scheduled sweeps do not create empty traces; each event is traced by the application.
  - An X-Ray VPC endpoint serves the Lambdas in the VPC.
  - A 100% sampling rule (`omsonaws-all`) applies to the traces that are kept, because the filter has already removed the noise.
  - API Gateway HTTP APIs have no X-Ray support, so traces start at the Lambdas.
- **Locally:** tracing is off. Set `Tracing:Enabled=true` (with `Exporter=Log`) to see the segment JSON in each service's log.

How delivery works:
- **Outbox.** Events are written to the service's `OutboxMessages` table in the same transaction as the change, and sent after the request.
- **Retries.** An `outbox-sweep` schedule re-sends anything that couldn't be sent straight away.
- **De-duplication.** Consumers record handled message ids in `ProcessedMessages`, so redelivered messages are ignored.
- **Failures.** A failing message is retried 5 times, then moves to the service's dead-letter queue.
- **Local runs.** Without SQS (`Messaging:Transport=Http`), events are POSTed straight to `/api/{service}/internal/events`.

## Business flow

1. **Onboarding portal** (tenant URL): the customer creates a login (Auth), then submits KYC details (KYC). Status: Pending.
2. **Back office → KYC**: compliance approves or rejects. Approval opens the customer's SAR **cash account** (Cash) and enables trading (Orders).
3. **Customer portal → Cash**: the customer notifies a deposit (ANB transfer reference) or requests a withdrawal to an IBAN (the amount is reserved).
4. **ANB Cash Deposit job** credits matched deposits; a reference starting `REJECT` simulates an unmatched transfer. **ANB Withdrawals job** pays withdrawals.
5. **Customer portal → Funds**: buy (cash amount) or sell (units).
   - A buy starts an order saga: it is **Awaiting cash** until the Cash service reserves the amount (usually within a second), then **Pending**, or **Rejected** with the reason.
   - A sell is Pending straight away.
6. **APX Sync job** pulls new NAVs (simulated ±1%) and executes pending orders, updating units and holdings. The saga then debits (buy) or credits (sell) the cash in the Cash service, compensating if that fails.
7. **Back office** shows the dashboard, customers, fund orders, cash requests, funds (NAV override) and batch job runs, all for its own tenant only. Its screens combine data from several services.

## Run locally

Prerequisites: .NET 10 SDK, Node 22+, local SQL Server (default instance, Windows auth).

```bash
dotnet run --project db/Oms.DbDeploy            # builds the DACPACs and publishes OmsAuth, OmsKyc, OmsCash, OmsOrders; seeds both tenants
                                                # (admin@alc.local / admin@arc.local, password in appsettings.Development.json)
dotnet run --project api/Oms.Auth.Api   --launch-profile http   # :5101
dotnet run --project api/Oms.Kyc.Api    --launch-profile http   # :5102
dotnet run --project api/Oms.Cash.Api   --launch-profile http   # :5103
dotnet run --project api/Oms.Orders.Api --launch-profile http   # :5104
dotnet run --project api/Oms.Chat.Api   --launch-profile http   # :5106 (chat assistant: simulated model)
dotnet run --project api/Oms.Notify.Api --launch-profile http   # :5105 (SMS: simulated; sign-in codes are shown in test mode)
cd web && npm install
npm run start:onboarding    # http://localhost:4201          (add ?tenant=ARC to switch tenant; remembered per tab)
npm run start:customer      # http://localhost:4202
npm run start:backoffice    # http://localhost:4200
# batch jobs (one pass each, for every tenant)
dotnet run --project jobs/Oms.Jobs --launch-profile anb-cash-deposit   # or anb-withdrawals / apx-sync
```

Locally all four services must be running, because events are delivered over HTTP; a sweeper retries every 5 seconds. Calling the API directly needs the `X-Oms-Tenant` header (Swagger shows it as a parameter).

## Code layout

| Path | Notes |
|---|---|
| `api/Oms.Core/Tenancy` | Tenant list, `TenantContext`, `ITenantEntity` |
| `api/Oms.Core/Data` | `OmsDbContextBase`: tenant filters and stamping, outbox and inbox tables, connection strings (`ConnectionStrings:{Service}` + `Database:Passwords:{Service}`) |
| `api/Oms.Core/Messaging` | Event contracts and routes, outbox publisher, dispatcher, consumer (inbox), SQS and HTTP transports, local sweeper |
| `api/Oms.Core/{Auth,Kyc,Cash,Orders}` | Each service's entities, DbContext and reference data (EF Core, data access only) |
| `db/sql/Oms{Auth,Kyc,Cash,Orders}` | The schema of each service database: one SQL database project each (`Microsoft.Build.Sql`), one `.sql` file per table, built into a DACPAC |
| `api/Oms.ServiceDefaults` | Shared hosting: Lambda/Kestrel, tenant middleware, JWT, ProblemDetails, `/api/{svc}/health`, Swagger at `/api/{svc}/swagger`, and the events-consumer mode (`OMS_LAMBDA_MODE=events`) |
| `api/Oms.Chat.Api` | Chat: customer assistant (simulated or Bedrock model), read-only tools, safety rules, DynamoDB (or in-memory) store, handoff requests |
| `api/Oms.Notify.Api` | Notifications: SMS sender (gateway placeholder), DynamoDB (or in-memory locally) store, back-office SMS log |
| `api/Oms.{Auth,Kyc,Cash,Orders}.Api` | Controllers and event handlers of each microservice |
| `jobs/Oms.Jobs` | `Oms.Jobs <job-name>`. Runs per tenant and records a `JobRun` per tenant. Exit code 1 means it failed for at least one tenant. |
| `db/Oms.DbDeploy` | Publishes the 4 DACPACs (DacFx), ensures the service logins, checks the EF model against the schema and seeds each tenant. Re-running it changes nothing. |
| `web/projects/{onboarding,customer,backoffice}` | Angular 22 apps. `web/projects/shared` holds the API client (combines cross-service screens), tenant config and branding, the auth store and interceptor (tenant header, per-tenant session) and the models. |
| `docs/` | Architecture diagram and PDFs (summary; use cases and components; AWS services used and reasons). Sources in `docs/src`; rebuild with `powershell -ExecutionPolicy Bypass -File docs/build-docs.ps1` after every change that affects them. |

**Changing the schema** (the SQL project owns the schema; EF Core only reads and writes it):
1. Edit or add the `.sql` file in `db/sql/Oms<Service>/dbo/Tables` (a new table is a new file; a new column is a line in the table file).
2. Update the matching entity and `DbContext` mapping in `api/Oms.Core/<Service>`.
3. Run `dotnet run --project db/Oms.DbDeploy`. It builds the DACPACs, prints the exact change script it is about to apply, applies it, and **checks the EF model against the schema** (`dotnet run --project db/Oms.DbDeploy -- verify` runs only the check). A model/schema mismatch fails here, not at runtime.
4. Write changes expand/contract (add first, remove in a later release) so the previous release keeps working after an app rollback.

How the publish behaves: it works out the difference between the project and the live database and applies it. A change that could lose data (dropping a column that holds rows, narrowing a type) is **refused**. A column added by hand to a table in the project is dropped again on the next publish (that is the drift protection), as long as it holds no data. Objects that are not in the project, such as the old `__EFMigrationsHistory` tables, are left alone. Logins, users and permissions are not part of the project: the runner manages them.

## AWS deployment

### One-time setup
1. **GitHub → AWS OIDC**: IAM provider `token.actions.githubusercontent.com` and role `GitHubActions-OMSOnAWS`, trusting `repo:balajilandge@25320657/OMSOnAWS@1469657320:ref:refs/heads/main`. The repo variable `AWS_ROLE_ARN` holds the role ARN.
2. **Bootstrap stack** `omsonaws-bootstrap` from [`infra/bootstrap.yml`](infra/bootstrap.yml), created in the console. It provides the release artifacts bucket, the ECR repos `omsonaws/jobs` and `omsonaws/db-deploy`, the CloudFormation execution role, and the GitHub role's least-privilege deploy policy.

The app stack template [`infra/oms-stack.yml`](infra/oms-stack.yml) is generated: the per-service and per-tenant blocks repeat, and CloudFormation has no YAML anchors. Edit [`infra/gen_stack.py`](infra/gen_stack.py) and regenerate it if you add a service or tenant.

### Release pipeline: [`.github/workflows/deploy.yml`](.github/workflows/deploy.yml)
Runs on every push to `main` that touches app code or infra.

| Stage | What happens |
|---|---|
| **Build** | 4 Lambda zips, 3 Angular builds, 4 DACPACs (one per service database), and 2 container images. Stored immutably under the release id (first 12 chars of the commit SHA): `s3://omsonaws-artifacts-<acct>/releases/<id>/` and ECR tag `<id>`. The manifest is written last. |
| **DB** | Manual RDS snapshot (`omsonaws-predeploy-*`, newest 3 kept). Then the stack is updated with only the new DB package, and the `db-deploy` ECS task (2 vCPU, 4 GB; the schema compare is CPU-heavy, about 5 minutes per database on 0.5 vCPU) publishes the 4 DACPACs in parallel, logs the change script it applies, ensures the service logins and checks that the EF model matches the schema. If it fails, the pipeline stops and the apps stay on the old release. |
| **Apps** | The stack is updated with `ReleaseId=<id>`: the 11 Lambdas (6 API, 5 events) and 3 job task definitions switch together. |
| **Portals** | The 3 builds sync to their buckets with a `config.<tenant>.json` per tenant; all 6 distributions are invalidated. |
| **Smoke test** | For each tenant: every portal serves this release and that tenant's config, every service's `/health` reports the release, and the tenant sees only its own funds from its database. |
| **Auto-rollback** | If any step after the build fails, the previous release's Lambdas, jobs and portals are redeployed and smoke-tested. |

**Deployment sequence, end to end** (source: `docs/src/deployment-sequence.svg`):

![Deployment sequence](docs/deployment-sequence.png)

### Build and tear down the whole environment (two scripts)
Both live in [`infra/ops`](infra/ops) (deliberately not in `infra/scripts`, so editing them never starts a deploy). Run them from Git Bash after `aws login --region us-east-1`; both refuse to run against any account other than the OMS one, and both accept `--dry-run`.

| Script | What it does |
|---|---|
| `bash infra/ops/build-aws-infra.sh` | Makes sure the GitHub sign-in (OIDC provider + role `GitHubActions-OMSOnAWS`) exists, deploys the `omsonaws-bootstrap` stack, starts the release pipeline (through `gh` if installed, otherwise by pushing a one-line marker commit, `infra/scripts/rebuild-marker.txt`), then waits until every portal and service reports the new release and prints the URLs. The databases are created empty and only the master data and the two back-office admin logins are seeded. Allow 30-45 minutes. |
| `bash infra/ops/tear-down-aws-infra.sh` | Deletes everything that costs money, **data and backups included**: turns off RDS deletion protection, empties the buckets, deletes the application stack, then deletes every snapshot and retained backup, the secrets (no 30-day recovery window, so a rebuild can reuse the names), the logs, the artifacts bucket, the container images and the bootstrap stack. It finishes by listing anything still present. It asks you to type the account id and stack name; `--yes` skips that. Allow 20-40 minutes (CloudFront is slow to delete). |

**Kept on purpose** (free, and needed to build again): the IAM OIDC provider `token.actions.githubusercontent.com`, the role `GitHubActions-OMSOnAWS` and the account's default VPC. The GitHub repository variable `AWS_ROLE_ARN` stays valid. After a rebuild the URLs, secrets and back-office passwords are new, and any `ALARM_EMAIL` subscription must be confirmed again.

**Tear-down report and checks.** After every tear-down the script writes `docs/reports/teardown-report-<UTC time>.md`: what was inventoried and deleted (resources by type, snapshots, secrets, images) and 20 post-delete checks showing nothing is left. Both scripts check the AWS sign-in during their long waits and stop with a clear "run `aws login`" message if it expires; run the script again and it continues. A full tear-down and rebuild was tested on 2026-11-28/29. The rebuild exposed two first-run problems in `db-deploy`, now fixed: creating the four databases at the same time deadlocked on an empty server, so they are now created one after the other (10 minute timeout) and each publish retries on a deadlock.

### Rollback
Full explanation with flow charts: [`docs/OMS-Database-Deployment-and-Rollback.pdf`](docs/OMS-Database-Deployment-and-Rollback.pdf) (source `docs/src/database-deployment.body.html`, charts generated by `docs/src/gen_dbdoc.py`; rebuild with `docs/build-docs.ps1`).

Application rollback (automatic and manual, with flow charts): [`docs/OMS-Application-Rollback.pdf`](docs/OMS-Application-Rollback.pdf) (source `docs/src/app-rollback.body.html`, charts from `docs/src/gen_appdoc.py`).

Database deployment guide (writing, testing and shipping a schema change, what db-deploy does, troubleshooting): [`docs/OMS-Database-Deployment-Guide.pdf`](docs/OMS-Database-Deployment-Guide.pdf) (source `docs/src/db-deploy-guide.body.html`, charts from `docs/src/gen_dbguide.py`).

Interview guide, real AWS issues and how each was resolved: [`docs/AWS-Production-Issues-Interview-Guide.pdf`](docs/AWS-Production-Issues-Interview-Guide.pdf) (source `docs/src/interview-incidents.body.html`, chart from `docs/src/gen_interview.py`).

Rate limiting (WAF, API Gateway, application limiter, feature limits, with diagrams): [`docs/OMS-Rate-Limiting.pdf`](docs/OMS-Rate-Limiting.pdf) (source `docs/src/rate-limiting.body.html`, charts from `docs/src/gen_ratedoc.py`).

Microservice communication, Orders and Cash (balance check, cash debit, saga, messages, with diagrams): [`docs/OMS-Orders-Cash-Communication.pdf`](docs/OMS-Orders-Cash-Communication.pdf) (source `docs/src/service-communication.body.html`, charts from `docs/src/gen_commdoc.py`).

AWS architecture block diagram (browser to background jobs, every component): [`docs/aws-architecture-blocks.png`](docs/aws-architecture-blocks.png) (source `docs/src/aws-architecture-blocks.svg`, generated by `docs/src/gen_blocks.py`).

High-level architecture diagram (simple, easy to read): [`docs/aws-architecture-overview.png`](docs/aws-architecture-overview.png) (source `docs/src/aws-architecture-overview.svg`, generated by `docs/src/gen_overview.py`).

Estimated monthly AWS bill (100 registrations and 10,000 orders a day, with assumptions, charts and ways to lower it): [`docs/OMS-AWS-Monthly-Cost-Estimate.pdf`](docs/OMS-AWS-Monthly-Cost-Estimate.pdf) (source `docs/src/aws-cost-estimate.html`, numbers from `docs/src/gen_costdoc.py`).

Disaster recovery plan (targets, gaps, backup-and-restore design, failover runbook, phased work and cost): [`docs/OMS-Disaster-Recovery-Plan.pdf`](docs/OMS-Disaster-Recovery-Plan.pdf) (source `docs/src/disaster-recovery.body.html`, figures from `docs/src/gen_drdoc.py`).

Warm standby monthly cost (extra over today for the same workload, with options): [`docs/OMS-Warm-Standby-Monthly-Cost.pdf`](docs/OMS-Warm-Standby-Monthly-Cost.pdf) (source `docs/src/warm-standby-cost.html`, numbers from `docs/src/gen_warmcost.py`).

Infrastructure cost roadmap (how to cut the cost of the DR plan, step by step): [`docs/OMS-Infrastructure-Cost-Roadmap.pdf`](docs/OMS-Infrastructure-Cost-Roadmap.pdf) (source `docs/src/cost-roadmap.html`, numbers from `docs/src/gen_roadmap.py`).

Interview story, fixed outbound IP for a third-party bank API (NAT Gateway + Elastic IP, with the options considered): [`docs/Interview-Fixed-IP-for-Third-Party-Bank-API.pdf`](docs/Interview-Fixed-IP-for-Third-Party-Bank-API.pdf) (source `docs/src/static-ip-integration.html`, generated by `docs/src/gen_staticip.py`).

AWS developer tools (AWS CLI, Session Manager plugin, .NET Lambda tools, SAM CLI, AWS Toolkit: what they do here and where to download): [`docs/AWS-Developer-Tools-and-Downloads.pdf`](docs/AWS-Developer-Tools-and-Downloads.pdf) (source `docs/src/aws-dev-tools.html`, generated by `docs/src/gen_devtools.py`).

Adding a new tenant (configuration-only steps from `tenants.json`, checks, risks and limits): [`docs/OMS-Adding-a-New-Tenant.pdf`](docs/OMS-Adding-a-New-Tenant.pdf) (source `docs/src/tenant-onboarding.html`, generated by `docs/src/gen_tenant.py`).

- **Code and portals**: *Actions → Deploy to AWS → Run workflow* with `release` set to an earlier release id. This skips the build and the DB step. Releases are kept for 180 days; images for the last 30 releases.
- **Releases from before the database split** (single `AlphaOms` database, no tenants) can no longer be rolled back to: the old `AlphaOms` and `OmsDb` databases and the stack's legacy settings were removed on 2026-11-28 (the snapshot `omsonaws-cleanup-202611281303` was taken first). Rolling back to any release since the split still works.
- **Database**: schema changes are forward-only. Write them expand/contract (add first, remove in a later release), so the previous code still works after an app rollback. To truly undo a change, restore the `omsonaws-predeploy-*` snapshot to a new instance and point the stack at it.
- **CloudFormation**: a failed stack update rolls itself back automatically.

### Batch jobs
They are scheduled by EventBridge Scheduler: deposits and withdrawals every 30 minutes, APX sync hourly (stack parameter `JobsScheduleState` turns them off). Each run processes every tenant. To run one now, use *Actions → Run batch job* ([`run-job.yml`](.github/workflows/run-job.yml)), which can also re-run `db-deploy`. Logs go to CloudWatch `/omsonaws/ecs`.

### Secrets (generated by CloudFormation, never in GitHub)
| Secret | Used by |
|---|---|
| `omsonaws/db-master` | RDS master login. Used only by `db-deploy` (to create the databases and logins), plus the fallback settings for releases before the split |
| `omsonaws/db-{auth,kyc,cash,orders}` | Each service's own SQL login password: the Lambdas via a dynamic reference, the jobs via task-definition secrets |
| `omsonaws/jwt-signing-key` | Auth signs tokens (and keys the code hashes); all services validate with it |
| `omsonaws/sms-gateway` | External SMS gateway URL and API key: a **placeholder** until a provider is chosen |
| `omsonaws/backoffice-admin-{alc,arc}` | Each tenant's first back-office login (`admin@alc.local`, `admin@arc.local`), created by `db-deploy`. Read the password in the Secrets Manager console |

### Alarms and database durability
- **Alarms (20), all notifying the SNS topic `omsonaws-alerts`:** each of the 11 Lambdas (3+ errors in 5 minutes), each of the 5 dead-letter queues (any message), the API (5+ 5xx responses in 5 minutes), and the database (free memory under 40 MB for 15 minutes, CPU above 85% for 15 minutes, free storage under 4 GB). The alarms cost about $0.10 each per month.
- **Who gets the emails:** set the repository variable `ALARM_EMAIL` and redeploy; the address must click the confirmation link AWS sends. The release script now refuses to deploy while `ALARM_EMAIL` is empty (the alarms would notify nobody); set the repository variable `ALLOW_NO_ALARM_EMAIL=true` only for a throwaway environment.
- **Database durability:** 7 days of automated backups (point-in-time restore), deletion protection on, a final snapshot if the stack is ever deleted, and a manual snapshot before every deploy. To delete the stack on purpose, switch deletion protection off first.
- **Housekeeping (retention):** each service deletes outbox rows that were sent and inbox rows (`ProcessedMessages`) older than 30 days (`Retention:MessageDays`, never below 15, the SQS dead-letter retention is 14 days). Orders also deletes finished sagas (Completed, Rejected, Cancelled, Compensated) and their step logs after 90 days (`Retention:SagaDays`, never below 30); sagas that need attention are kept. It runs on the outbox sweep, at most once an hour per process, in small batches (`api/Oms.Core/Messaging/Retention.cs`, `OrderSagaRetentionTask` in `OrderSaga.cs`). This keeps the databases at roughly 4 to 5 GB a year at 10,000 orders a day instead of about 13 GB.
- **Encryption at rest:** the database storage, its backups and snapshots are encrypted with the AWS-managed KMS key (`DbStorageEncrypted`, default `true`). Queries and connections are unchanged. Changing it on a stack that already has a database would replace the instance with an empty one, so for an existing unencrypted database copy a snapshot with encryption on, restore it, and keep the parameter `false` until then. Connections already use TLS (`Encrypt=True`).
- **Not covered:** RDS Multi-AZ. SQL Server Express does not support it; automatic failover needs Standard edition (roughly double the cost), which is a production decision.

### Monitoring events
- **Dead-letter queues.** Messages that keep failing land in `omsonaws-<service>-events-dlq`; the stack outputs `<Service>EventsDlqUrl`. Check the `/aws/lambda/omsonaws-<service>-events` logs, fix the problem, then redrive the messages from the SQS console.
- **Unsent events.** Rows that could not be sent stay in each database's `OutboxMessages` table with `SentAt` empty, and the sweeper retries them.

### Cost (sample traffic)
- **Chatbot:** Amazon Bedrock is pay-per-token and is only used when `ChatProvider=Bedrock` (the default is the simulated model). The Chat Lambda and DynamoDB stay within the free tier.
- **X-Ray:** the free tier covers 100,000 traces a month. The X-Ray VPC endpoint is about $7/month.
- **Bastion:** about $4/month for the t3.nano (less if disabled); Session Manager itself is free.
- **Rate limiting:** the DynamoDB VPC endpoint is about $7/month. The counter writes (three per request at most) cost a few dollars per million requests.
- **Free tier:** Lambda, API Gateway, SQS, CloudFront (6 distributions), S3, ECR and EventBridge Scheduler stay within it.
- **RDS** `db.t3.micro` SQL Server Express: covered by the free tier or free-plan credits. It is the only always-on database, shared by the 4 service databases.
- **SQS interface endpoint:** about $7/month (one AZ). It is what lets the Lambdas reach SQS without a NAT gateway.
- **Fargate jobs:** about $2/month at the default schedules.
- **Secrets Manager:** about $3.60/month for 9 secrets.

Deleting the `omsonaws` stack removes everything; RDS keeps a final snapshot.

### Moving to the enterprise setup (AlphaCentrix account, private enterprise repo)
- Deploy `infra/bootstrap.yml` in that account. Create the OIDC provider and role there, with a trust condition for the enterprise repo's `sub` (the *AWS OIDC check* workflow prints it). If the enterprise uses a custom OIDC issuer (GHE.com), use that issuer URL.
- To gate deployments, add a GitHub Environment (e.g. `internal`) with required reviewers. The `sub` then becomes `...:environment:internal`, so update the trust policy to match.
- Stack and resource names come from `STACK_NAME` / `AppStackName` (`omsonaws`), so a second environment is a second stack name.
- Give each tenant custom domains (e.g. `alc.oms.example.com`, `arc.oms.example.com`) by adding ACM certificates and aliases to its distributions.
