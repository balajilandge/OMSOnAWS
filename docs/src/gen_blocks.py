# Generates docs/src/aws-architecture-blocks.svg: the detailed AWS block diagram, browser to background jobs.
# Run: python docs/src/gen_blocks.py [extra output path ...]
import os
import sys
import textwrap
import time
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))
W, H = 2400, 1900
out = []
warn = []

C = {  # fill, stroke
    'client': ('#eef2ff', '#4338ca'), 'edge': ('#f3e8ff', '#7e22ce'), 'origin': ('#ecfdf5', '#047857'),
    'compute': ('#fff4e5', '#c2410c'), 'data': ('#e0ecff', '#1d4ed8'), 'queue': ('#fce7f3', '#be185d'),
    'secret': ('#fdecec', '#b91c1c'), 'ext': ('#f3f4f6', '#6b7280'), 'note': ('#ffffff', '#94a3b8'),
    'bg': ('#e8f5e9', '#15803d'), 'obs': ('#fef9c3', '#a16207'), 'ci': ('#f3f4f6', '#374151'),
}


def node(x, y, w, h, title, lines=(), kind='note', dash=False, small=False):
    fill, stroke = C[kind]
    need = 20 + 16 * len(lines) + 14
    if need > h:
        warn.append(f'{title}: needs {need}, has {h}')
    d = ' stroke-dasharray="6 4"' if dash else ''
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="9" fill="{fill}" stroke="{stroke}" stroke-width="1.6"{d}/>')
    out.append(f'<text x="{x + 12}" y="{y + 21}" class="t">{escape(title)}</text>')
    for i, l in enumerate(lines):
        out.append(f'<text x="{x + 12}" y="{y + 41 + 16 * i}" class="s">{escape(l)}</text>')


def group(x, y, w, h, label, stroke='#94a3b8', fill='none', dash=True):
    d = ' stroke-dasharray="8 5"' if dash else ''
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="14" fill="{fill}" stroke="{stroke}" stroke-width="1.5"{d}/>')
    out.append(f'<text x="{x + 14}" y="{y + 22}" class="reg">{escape(label)}</text>')


def arrow(pts, color='#374151', dash=False, label=None, badge=None, lpos=None):
    p = ' '.join(f'{a},{b}' for a, b in pts)
    d = ' stroke-dasharray="6 4"' if dash else ''
    out.append(f'<polyline points="{p}" fill="none" stroke="{color}" stroke-width="1.9"{d} marker-end="url(#ar)"/>')
    if badge is not None:
        bx, by = lpos or pts[0]
        out.append(f'<circle cx="{bx}" cy="{by}" r="11" fill="#1e3a8a"/><text x="{bx}" y="{by + 4}" class="num" text-anchor="middle">{badge}</text>')
    if label:
        lx, ly = (lpos or pts[0])
        out.append(f'<text x="{lx + 16}" y="{ly + 4}" class="lbl">{escape(label)}</text>')


def build():
    out.append(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}">')
    out.append('<style>text{font-family:"Segoe UI",Arial,sans-serif;fill:#1d2433}.t{font-size:13.5px;font-weight:700}.s{font-size:11.6px;fill:#374151}'
               '.reg{font-size:13px;font-weight:700;fill:#374151;letter-spacing:.5px}.h{font-size:27px;font-weight:700}.sub{font-size:14px;fill:#4b5563}'
               '.num{font-size:11.5px;font-weight:700;fill:#fff}.lbl{font-size:11.5px;font-weight:600;fill:#1e3a8a;paint-order:stroke;stroke:#fff;stroke-width:3px}</style>')
    out.append('<defs><marker id="ar" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#374151"/></marker></defs>')
    out.append(f'<rect width="{W}" height="{H}" fill="#ffffff"/>')
    out.append('<text x="30" y="44" class="h">OMS on AWS: architecture block diagram, from the web browser to the background jobs</text>')
    out.append('<text x="30" y="70" class="sub">Multi-tenant fund order management (tenants ALC and ARC) · AWS us-east-1 · numbered arrows follow one request (see the box in the middle) · '
               'dashed boxes are placeholders or optional</text>')

    # ---------------- CLIENT ----------------
    group(20, 100, 230, 1130, 'CLIENT · WEB BROWSERS')
    node(35, 140, 200, 106, 'Onboarding portal', ['Angular single-page app', 'register, verify the mobile', 'with an SMS code, submit the', 'KYC application'], 'client')
    node(35, 262, 200, 122, 'Customer portal', ['Angular single-page app', 'cash balance and statements', 'deposit and withdraw requests', 'place and cancel fund orders', 'portfolio and chat assistant'], 'client')
    node(35, 400, 200, 106, 'Back-office portal', ['Angular single-page app', 'staff: review KYC, all orders,', 'cash requests, administration', 'role BackOffice'], 'client')
    node(35, 524, 200, 106, 'Same for every portal', ['loads /config.json first', '(tenant, API base, release id)', 'sends the sign-in token (JWT)', 'on every API call'], 'note', dash=True)
    node(35, 650, 200, 106, 'Six portal URLs', ['ALC and ARC, three each:', 'onboarding, customer,', 'back office. The URL alone', 'decides the tenant.'], 'note', dash=True)
    node(35, 1070, 200, 92, 'Developer (SSMS)', ['port-forward through SSM to', 'the database; optional bastion', 'EC2, no inbound ports'], 'ext', dash=True)

    # ---------------- EDGE ----------------
    group(290, 100, 420, 580, 'EDGE · GLOBAL')
    node(305, 135, 390, 142, 'AWS WAF · web ACL (CloudFront scope)',
         ['SignInFloodPerIp: 20 requests / 60 s per IP', '   on /api/auth/login and /register',
          'AWS managed rules: IP reputation, known bad', '   inputs, common rule set',
          'Count mode today; Block when WafMode = Block'], 'edge')
    node(305, 292, 390, 262, 'Amazon CloudFront · 6 distributions',
         ['ALC and ARC x onboarding, customer, back office', 'HTTPS only, HTTP/2 + HTTP/3, PriceClass_100',
          'Viewer-request CloudFront Function (per tenant):', '   path without file extension -> /index.html',
          '   /config.json -> /config.<tenant>.json',
          'Default behavior: S3 origin through OAC,', '   CachingOptimized, gzip',
          'Behavior /api/*: API Gateway origin, no cache,', '   GET POST PUT PATCH DELETE OPTIONS',
          '   adds header X-Oms-Tenant: ALC or ARC', '   (overwrites anything the browser sent)'], 'edge')
    node(305, 568, 390, 96, 'Tenant isolation starts here',
         ['The tenant comes from the CloudFront header', 'and the token claim, never from browser input;', 'the smoke test checks each tenant sees only its own data'], 'note', dash=True)

    # ---------------- ORIGINS ----------------
    group(750, 100, 360, 580, 'ORIGINS')
    node(765, 135, 330, 142, 'Amazon S3 · portal buckets (3)',
         ['onboarding · customer · backoffice', 'one Angular build serves both tenants', 'config.alc.json and config.arc.json',
          'private: read only through CloudFront', 'published by the pipeline per release'], 'origin')
    node(765, 330, 330, 158, 'Amazon API Gateway · HTTP API',
         ['ANY /api/{service}/{proxy+}', '   auth, kyc, cash, orders, notify, chat', 'throttle 50 requests/s, burst 100',
          'Swagger at /api/{service}/swagger', 'Lambda proxy integrations (payload v2)', 'alarm on 5xx errors'], 'edge')
    node(765, 520, 330, 144, 'Not in the path',
         ['no load balancer', 'no EC2 web servers', 'no NAT gateway', 'no always-on containers for the API'], 'note', dash=True)

    # ---------------- COMPUTE ----------------
    group(1150, 100, 600, 740, 'AWS LAMBDA · .NET 10 MICROSERVICES (each = API function + events function)')
    group(1165, 135, 570, 520, 'DEFAULT VPC · security groups · interface endpoints, no NAT', stroke='#c2410c')
    node(1180, 165, 275, 150, 'Auth service · OmsAuth',
         ['users, customers, sign-in', 'SMS one-time codes (MFA)', 'issues the JWT with tenant claim', 'sends CustomerRegistered, SendOtpSms', 'DB login oms_auth'], 'compute')
    node(1465, 165, 275, 150, 'KYC service · OmsKyc',
         ['KYC applications and review', 'approve or reject, then sends', '   KycStatusChanged', 'consumes CustomerRegistered', 'DB login oms_kyc'], 'compute')
    node(1180, 325, 275, 150, 'Cash service · OmsCash',
         ['cash accounts, ledger, statements', 'deposit and withdrawal requests', 'order saga participant: Reserve,', '   Capture, Release, Credit cash', 'DB login oms_cash'], 'compute')
    node(1465, 325, 275, 150, 'Fund Orders service · OmsOrders',
         ['funds, holdings, fund orders', 'order saga orchestrator: commands', '   to Cash, replies from Cash', 'OrderOutcome event for SMS', 'DB login oms_orders'], 'compute')
    node(1180, 487, 545, 104, 'Request pipeline in every service (5)',
         ['tenant from the X-Oms-Tenant header · JWT validation and role policy', 'rate limiter: IP, tenant, user (reads and writes) -> 429 + Retry-After',
          'outbox flush to SQS after the request · OpenTelemetry trace to X-Ray'], 'compute')
    node(1180, 601, 545, 52, 'VPC endpoints', ['SQS · X-Ray · DynamoDB (interface endpoints)'], 'note', dash=True)
    node(1180, 690, 275, 132, 'Notify service · outside the VPC',
         ['API + notify-events functions', 'consumes SendOtpSms, OrderOutcome', 'SMS log with masked numbers', 'DynamoDB omsonaws-notify'], 'compute')
    node(1465, 690, 275, 132, 'Chat service · outside the VPC',
         ['chat function (assistant)', 'read-only lookups through the API', 'with the customer\'s own token', 'DynamoDB omsonaws-chat'], 'compute')
    node(1180, 868, 275, 108, 'External SMS gateway', ['ISmsGateway adapter', 'provider is a placeholder', '(simulated today)'], 'ext', dash=True)
    node(1465, 868, 275, 108, 'Amazon Bedrock', ['Claude (Converse + tools)', 'Guardrail: no investment advice,', 'PII masked; simulated until on'], 'ext', dash=True)
    node(1165, 1000, 570, 160, 'How the functions are built and run',
         ['one package per service: releases/<id>/lambda/<service>.zip in S3', 'API function behind API Gateway; events function reads SQS',
          '   (1024 MB, 60 s timeout, batch 10, partial batch failure)', 'runtime dotnet10 · the release id is set in every function',
          'log groups /aws/lambda/omsonaws-<service>, 14 days', 'VPC functions: auth, kyc, cash, orders; notify and chat run',
          '   outside the VPC to reach the internet'], 'note')

    # ---------------- DATA ----------------
    group(1790, 100, 590, 1130, 'DATA, MESSAGING AND SECRETS')
    node(1805, 135, 560, 245, 'Amazon RDS for SQL Server Express (private)',
         ['one instance, one database per service, a login per database', '20 GB · 7-day backups · deletion protection · final snapshot',
          'pre-deploy snapshots (newest 3) · no public access · single AZ'], 'data')
    for x, t, ls in [(1820, 'OmsAuth', ['users', 'customers', 'MFA codes', 'outbox, inbox']), (1955, 'OmsKyc', ['applications', 'review notes', '', 'outbox, inbox']),
                     (2090, 'OmsCash', ['accounts, ledger', 'reservations', 'cash requests', 'outbox, inbox']), (2225, 'OmsOrders', ['funds, holdings', 'fund orders', 'saga log, steps', 'outbox, inbox'])]:
        node(x, 232, 120, 136, t, [l for l in ls if l] if t == 'OmsKyc' else ls, 'data')
    node(1805, 395, 560, 232, 'Amazon SQS · integration events (encrypted)',
         ['5 queues, one per consuming service, each with a dead-letter queue:', 'auth-events · kyc-events · cash-events · orders-events · notify-events',
          'outbox in each database -> queue -> events function -> inbox', 'batch of 10, partial batch failure, visibility timeout 360 s',
          '5 receives, then the dead-letter queue (kept 14 days, alarmed)', 'events: CustomerRegistered, KycStatusChanged, SendOtpSms,',
          '   OrderOutcome, CustomerPhoneVerified, 4 Cash commands and', '   7 Cash replies (order saga Orders <-> Cash)'], 'queue')
    node(1805, 642, 560, 112, 'Amazon DynamoDB · 3 on-demand tables (encrypted)',
         ['ratelimit: one counter per IP, tenant, user per minute (TTL 2 min)', 'notify: contacts, SMS log (masked), inbox (TTL)',
          'chat: conversations (PII masked), chat limit, handoff requests'], 'data')
    node(1805, 769, 560, 112, 'AWS Secrets Manager · 9 secrets',
         ['database master login · 4 service-login passwords', 'JWT signing key · back-office admin per tenant (2)', 'SMS gateway credentials (placeholder)'], 'secret')
    node(1805, 896, 560, 96, 'IAM (least privilege)',
         ['separate roles for Lambdas, notify, chat, Scheduler, ECS tasks, bastion', 'GitHub OIDC role trusted for main only; no stored AWS keys'], 'secret')
    node(1805, 1007, 560, 160, 'Network',
         ['default VPC, 5 security groups', 'RDS reachable only from the functions, tasks and bastion', 'interface endpoints: SQS, X-Ray, DynamoDB',
          'no NAT gateway; notify and chat are outside the VPC', 'bastion: EC2 + SSM Session Manager (optional switch)'], 'note', dash=True)

    # ---------------- FLOW LIST ----------------
    node(290, 700, 820, 530, 'Request path, step by step (numbers on the arrows)', [], 'note')
    steps = [
        'The browser opens a portal URL over HTTPS; AWS WAF inspects every request at the CloudFront edge.',
        'A CloudFront Function maps the path; static files (Angular bundles, config.json) come from the private S3 bucket and are cached.',
        'Calls to /api/* go to API Gateway with X-Oms-Tenant set by CloudFront. They are never cached.',
        'API Gateway (50 requests/s) routes by path to the service function: auth, kyc, cash, orders, notify or chat.',
        'The service resolves the tenant, checks the JWT and role, and counts the request in the rate limiter (429 when over a limit).',
        'It reads and writes only its own SQL Server database, with its own login (EF Core; schema from the DACPAC).',
        'Changes other services need go to the outbox in the same transaction, then to the target SQS queue after the request.',
        'The target events function reads the queue, skips duplicates (inbox), updates its database and replies on the sender\'s queue.',
        'Rate-limit counters live in DynamoDB, reached through the VPC endpoint; all functions and tenants share them.',
        'Notify sends SMS through the gateway adapter; Chat calls Bedrock and reads data only through the same API.',
    ]
    yy = 746
    for i, s in enumerate(steps, 1):
        out.append(f'<circle cx="314" cy="{yy - 4}" r="11" fill="#1e3a8a"/><text x="314" y="{yy}" class="num" text-anchor="middle">{i}</text>')
        for j, line in enumerate(textwrap.wrap(s, 98)):
            out.append(f'<text x="336" y="{yy + 16 * j}" class="s">{escape(line)}</text>')
        yy += 16 * len(textwrap.wrap(s, 98)) + 11
    out.append(f'<text x="306" y="{yy + 6}" class="t">Order saga (cash balance check and debit)</text>')
    saga = ['Place buy order -> Orders saves the order and ReserveCash in one transaction -> SQS cash-events -> Cash checks',
            'balance minus holds and holds the amount -> CashReserved on orders-events -> order Pending. When the APX job',
            'executes it: CaptureCash -> Cash debits the ledger -> CashCaptured -> saga Completed -> OrderOutcome -> SMS.']
    for j, l in enumerate(saga):
        out.append(f'<text x="306" y="{yy + 26 + 16 * j}" class="s">{escape(l)}</text>')

    # ---------------- main arrows ----------------
    arrow([(235, 193), (270, 193), (270, 420), (304, 420)], badge=1, lpos=(270, 300))
    arrow([(235, 323), (270, 323)]); arrow([(235, 453), (270, 453), (270, 420)])
    arrow([(500, 277), (500, 291)], dash=True)
    arrow([(695, 340), (730, 340), (730, 205), (764, 205)], badge=2, lpos=(730, 270))
    arrow([(695, 470), (764, 410)], badge=3, lpos=(729, 440))
    arrow([(1095, 400), (1130, 400), (1130, 240), (1179, 240)], badge=4, lpos=(1130, 330))
    arrow([(1130, 400), (1130, 755), (1179, 755)])
    arrow([(1130, 400), (1130, 560), (1179, 560)])
    arrow([(1130, 400), (1179, 400)])
    arrow([(1460, 590), (1460, 600)], dash=True)
    arrow([(1735, 280), (1804, 280)], badge=6, lpos=(1770, 262))
    arrow([(1735, 520), (1804, 520)], badge=7, lpos=(1770, 504))
    arrow([(1804, 560), (1735, 560)], dash=True, badge=8, lpos=(1770, 580))
    arrow([(1735, 625), (1804, 690)], badge=9, lpos=(1770, 660))
    arrow([(1318, 822), (1318, 867)], badge=10, lpos=(1330, 845))
    arrow([(1602, 822), (1602, 867)])
    arrow([(1740, 730), (1778, 730), (1778, 715), (1804, 715)], dash=True)   # notify, chat to their DynamoDB tables
    arrow([(1740, 790), (1804, 810)], dash=True)                              # to secrets
    arrow([(235, 1116), (262, 1116), (262, 1246), (1772, 1246), (1772, 340), (1804, 340)], dash=True)  # developer to RDS (SSMS)

    # ---------------- BACKGROUND ----------------
    group(20, 1260, 2360, 300, 'BACKGROUND PROCESSING · scheduled jobs, sweeps and the deployment task', stroke='#15803d')
    node(40, 1295, 420, 190, 'Amazon EventBridge Scheduler · 7 schedules',
         ['anb-cash-deposit: every 30 minutes', 'anb-withdrawals: every 30 minutes', 'apx-sync: every hour',
          'outbox + saga-timeout sweep x4: every 5 minutes', '   (auth, kyc, cash, orders events functions)', 'job schedules can be paused (JobsScheduleState)'], 'bg')
    group(495, 1290, 910, 235, 'ECS FARGATE CLUSTER · tasks start, run and stop; nothing runs between runs', stroke='#15803d', dash=False)
    node(510, 1322, 285, 160, 'ANB cash deposit job',
         ['matches pending deposit notices with', 'the ANB statement (simulated bank)', 'posts the deposit to the cash ledger', 'unmatched transfer: rejected', 'database: OmsCash'], 'compute')
    node(805, 1322, 285, 160, 'ANB withdrawals job',
         ['"sends" each pending withdrawal to ANB', '(simulated), then debits the cash', 'that was held for it', 'database: OmsCash'], 'compute')
    node(1100, 1322, 295, 160, 'APX sync job (per tenant)',
         ['moves fund NAVs (simulated feed)', 'executes Pending orders at the NAV', 'starts the saga: CaptureCash / CreditCash', '   through SQS; confirmation SMS', 'database: OmsOrders'], 'compute')
    out.append('<text x="510" y="1508" class="s">Fargate 0.25 vCPU / 0.5 GB per run · image omsonaws/jobs:&lt;release&gt; · logs /omsonaws/ecs · a non-zero exit code marks the run failed</text>')
    node(1420, 1295, 430, 190, 'db-deploy task (started by the pipeline)',
         ['Fargate 2 vCPU / 4 GB, image omsonaws/db-deploy:<release>', 'creates the 4 databases one at a time', 'publishes 4 DACPACs in parallel, deadlock retry',
          'data-loss changes refused; logins, EF check', 'seeds admins and funds per tenant', 'not scheduled: runs on every release'], 'compute')
    node(1865, 1295, 500, 190, 'Background work inside the events functions',
         ['always on, event driven: read SQS, update the database', 'outbox sweep re-sends unsent messages (up to 50 tries)',
          'order saga timeout check (Orders): if Cash is silent for', '   2 minutes the command is sent again, 3 times, then the',
          '   order is Rejected or the saga NeedsAttention', 'notify-events sends the SMS from the queue'], 'compute')
    arrow([(460, 1390), (494, 1390)], dash=True)
    arrow([(250, 1485), (250, 1547), (2115, 1547), (2115, 1486)], dash=True, label='every 5 minutes: outbox sweep and saga timeout check', lpos=(900, 1547))

    # ---------------- OBSERVABILITY ----------------
    group(20, 1585, 1130, 295, 'OBSERVABILITY AND ALERTING', stroke='#a16207')
    node(40, 1620, 350, 130, 'Amazon CloudWatch Logs', ['12 log groups: each Lambda function and', '   /omsonaws/ecs (jobs, db-deploy)', 'retention 14 days', 'structured warnings: Oms.RateLimit, Oms.Outbox'], 'obs')
    node(410, 1620, 350, 130, 'AWS X-Ray · OpenTelemetry', ['sampling 100%, one trace group per tenant', 'a trace follows request -> outbox -> SQS -> events', 'tags: oms.tenant, oms.role, oms.order',
                                                            'writes, failures and events are traced'], 'obs')
    node(780, 1620, 350, 130, 'CloudWatch alarms (20) -> SNS', ['11 Lambda error alarms · 5 queue-depth (DLQ)', 'API Gateway 5xx · RDS memory, CPU, storage',
                                                                 'SNS topic omsonaws-alerts -> email', '(subscribed when ALARM_EMAIL is set)'], 'obs')
    node(40, 1770, 1090, 92, 'Health and release checks', ['/api/{service}/health on every portal URL returns the live release id and the caller address (rate-limit check)',
                                                          'portal config.json carries the release id; the smoke test compares all of them after each deploy'], 'note', dash=True)

    # ---------------- DELIVERY ----------------
    group(1170, 1585, 1210, 295, 'DELIVERY PIPELINE · GitHub Actions to CloudFormation (OIDC, no stored keys)', stroke='#374151')
    node(1190, 1620, 170, 130, 'GitHub', ['private repository', 'push to main, or run', 'with a release id'], 'ci')
    node(1385, 1620, 190, 130, 'Actions · build', ['6 Lambda zips (.NET 10)', '3 Angular builds', '2 images, 4 DACPACs', 'manifest.json last'], 'ci')
    node(1600, 1620, 165, 130, 'IAM OIDC role', ['short-lived credentials', 'trusted for main only', 'least-privilege policy'], 'secret')
    node(1790, 1620, 200, 130, 'S3 artifacts + ECR', ['releases/<id>/ lambda, web,', '   db, cfn (kept 180 days)', 'ECR jobs and db-deploy', '   images (last 30)'], 'origin')
    node(2015, 1620, 190, 130, 'Actions · deploy', ['snapshot RDS, db-deploy,', 'CloudFormation, portals,', 'smoke test each tenant', 'auto rollback on failure'], 'ci')
    node(2230, 1620, 135, 130, 'CloudFormation', ['stack omsonaws', 'template from', 'infra/gen_stack.py'], 'ci')
    for a, b in [(1360, 1385), (1575, 1600), (1765, 1790), (1990, 2015), (2205, 2230)]:
        arrow([(a, 1685), (b - 1, 1685)])
    node(1190, 1770, 1175, 92, 'Release rules', ['release id = first 12 characters of the commit SHA · artifacts are immutable, so a rollback redeploys stored files',
                                                 'database first (snapshot, db-deploy), then the 11 Lambdas and 3 jobs, then the portals, then the smoke test',
                                                 'the live release is stamped in the portals and in /health'], 'note', dash=True)

    out.append(f'<text x="2380" y="1894" class="s" text-anchor="end">Generated {escape(STAMP)} · see README and docs/ for the details behind each box</text>')
    out.append('</svg>')


STAMP = time.strftime('%Y-%m-%d %H:%M UTC%z')
build()
svg = '\n'.join(out) + '\n'
for w in warn:
    print('WARN', w)
open(os.path.join(HERE, 'aws-architecture-blocks.svg'), 'w', encoding='utf-8', newline='\n').write(svg)
for extra in sys.argv[1:]:
    open(extra, 'w', encoding='utf-8', newline='\n').write(svg)
