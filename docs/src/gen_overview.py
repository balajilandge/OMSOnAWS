# Generates docs/src/aws-architecture-overview.svg: the high-level, easy-to-read block diagram.
# Run: python docs/src/gen_overview.py [extra output path ...]
import os
import sys
import time
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))
W, H = 1800, 1060
out = []
C = {
    'client': ('#eef2ff', '#4338ca'), 'edge': ('#f3e8ff', '#7e22ce'), 'origin': ('#ecfdf5', '#047857'),
    'compute': ('#fff4e5', '#c2410c'), 'data': ('#e0ecff', '#1d4ed8'), 'queue': ('#fce7f3', '#be185d'),
    'secret': ('#fdecec', '#b91c1c'), 'ext': ('#f3f4f6', '#6b7280'), 'bg': ('#e8f5e9', '#15803d'),
    'obs': ('#fef9c3', '#a16207'), 'ci': ('#f3f4f6', '#374151'),
}


def node(x, y, w, h, title, lines=(), kind='edge', dash=False):
    fill, stroke = C[kind]
    d = ' stroke-dasharray="7 5"' if dash else ''
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="12" fill="{fill}" stroke="{stroke}" stroke-width="2"{d}/>')
    out.append(f'<text x="{x + w / 2}" y="{y + 28}" class="t" text-anchor="middle">{escape(title)}</text>')
    for i, l in enumerate(lines):
        out.append(f'<text x="{x + w / 2}" y="{y + 54 + 22 * i}" class="s" text-anchor="middle">{escape(l)}</text>')


def group(x, y, w, h, label, stroke='#94a3b8'):
    out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="16" fill="#fbfcfe" stroke="{stroke}" stroke-width="1.8" stroke-dasharray="9 6"/>')
    out.append(f'<text x="{x + 16}" y="{y + 26}" class="reg">{escape(label)}</text>')


def arrow(pts, dash=False, badge=None, bpos=None, label=None, lpos=None, color='#374151'):
    p = ' '.join(f'{a},{b}' for a, b in pts)
    d = ' stroke-dasharray="7 5"' if dash else ''
    out.append(f'<polyline points="{p}" fill="none" stroke="{color}" stroke-width="2.4"{d} marker-end="url(#ar)"/>')
    if badge is not None:
        bx, by = bpos or pts[0]
        out.append(f'<circle cx="{bx}" cy="{by}" r="14" fill="#1e3a8a"/><text x="{bx}" y="{by + 5}" class="num" text-anchor="middle">{badge}</text>')
    if label:
        lx, ly = lpos
        out.append(f'<text x="{lx}" y="{ly}" class="lbl" text-anchor="middle">{escape(label)}</text>')


def build():
    out.append(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}">')
    out.append('<style>text{font-family:"Segoe UI",Arial,sans-serif;fill:#1d2433}.t{font-size:18px;font-weight:700}.s{font-size:15px;fill:#374151}'
               '.reg{font-size:14px;font-weight:700;fill:#4b5563;letter-spacing:.6px}.h{font-size:32px;font-weight:700}.sub{font-size:16px;fill:#4b5563}'
               '.num{font-size:14px;font-weight:700;fill:#fff}.lbl{font-size:14px;font-weight:600;fill:#1e3a8a;paint-order:stroke;stroke:#fff;stroke-width:4px}</style>')
    out.append('<defs><marker id="ar" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="9" markerHeight="9" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#374151"/></marker></defs>')
    out.append(f'<rect width="{W}" height="{H}" fill="#ffffff"/>')
    out.append('<text x="30" y="46" class="h">OMS on AWS: high-level architecture</text>')
    out.append('<text x="30" y="76" class="sub">Multi-tenant fund order management for two tenants (ALC and ARC) on AWS us-east-1 · numbers 1 to 6 follow a request from the browser to the data · dashed boxes are placeholders</text>')

    # ---- 1 users ----
    group(30, 100, 220, 500, 'USERS')
    node(50, 140, 180, 110, 'Customers', ['customer portal', 'orders, cash, chat'], 'client')
    node(50, 280, 180, 110, 'Prospects', ['onboarding portal', 'register, KYC'], 'client')
    node(50, 420, 180, 110, 'Back-office staff', ['back-office portal', 'review, administer'], 'client')

    # ---- 2 edge ----
    group(290, 100, 270, 500, 'EDGE')
    node(310, 140, 230, 190, 'AWS WAF + CloudFront', ['6 portal URLs', '(ALC and ARC)', 'HTTPS, caching', 'sets the tenant header'], 'edge')
    node(310, 400, 230, 130, 'Amazon S3', ['Angular portals', '(static files)'], 'origin')

    # ---- 3 api ----
    group(600, 100, 210, 500, 'API')
    node(620, 230, 170, 150, 'API Gateway', ['one HTTP API', '/api/{service}'], 'edge')

    # ---- 4 services ----
    group(850, 100, 430, 500, 'AWS LAMBDA MICROSERVICES')
    node(870, 140, 190, 100, 'Auth', ['sign-in, MFA, JWT'], 'compute')
    node(1070, 140, 190, 100, 'KYC', ['KYC applications'], 'compute')
    node(870, 260, 190, 100, 'Cash', ['accounts, ledger'], 'compute')
    node(1070, 260, 190, 100, 'Fund Orders', ['orders, order saga'], 'compute')
    node(870, 380, 190, 100, 'Notify', ['SMS messages'], 'compute')
    node(1070, 380, 190, 100, 'Chat', ['customer assistant'], 'compute')
    node(870, 500, 190, 80, 'SMS gateway', [], 'ext', dash=True)
    node(1070, 500, 190, 80, 'Amazon Bedrock', [], 'ext', dash=True)

    # ---- 5 data ----
    group(1330, 100, 440, 500, 'DATA AND MESSAGING')
    node(1350, 140, 400, 115, 'Amazon RDS SQL Server', ['one database per service', 'OmsAuth · OmsKyc · OmsCash · OmsOrders'], 'data')
    node(1350, 275, 400, 105, 'Amazon SQS', ['events between services', 'order saga: Orders <-> Cash'], 'queue')
    node(1350, 400, 400, 90, 'Amazon DynamoDB', ['rate limits, SMS log, chat'], 'data')
    node(1350, 510, 400, 70, 'AWS Secrets Manager', [], 'secret')

    # ---- main arrows ----
    arrow([(230, 195), (270, 195), (270, 235), (309, 235)], badge=1, bpos=(270, 215))
    arrow([(230, 335), (270, 335), (270, 235)])
    arrow([(230, 475), (270, 475), (270, 335)])
    arrow([(425, 330), (425, 399)], badge=2, bpos=(425, 365))
    arrow([(540, 235), (575, 235), (575, 290), (619, 290)], badge=2, bpos=(575, 262))
    arrow([(790, 305), (850, 305)], badge=3, bpos=(820, 290))
    arrow([(1260, 190), (1305, 190), (1305, 197), (1349, 197)], badge=4, bpos=(1305, 170))
    arrow([(1260, 310), (1330, 327)], dash=True, badge=5, bpos=(1295, 345))
    arrow([(1260, 430), (1305, 430), (1305, 445), (1349, 445)])
    arrow([(965, 480), (965, 499)])
    arrow([(1165, 480), (1165, 499)])

    # ---- background processing ----
    group(30, 630, 1740, 190, 'BACKGROUND PROCESSING', stroke='#15803d')
    node(50, 665, 250, 130, 'EventBridge Scheduler', ['7 schedules', '30 min, hourly, 5 min'], 'bg')
    node(350, 665, 220, 130, 'ANB deposits', ['Fargate job', 'every 30 minutes'], 'compute')
    node(590, 665, 220, 130, 'ANB withdrawals', ['Fargate job', 'every 30 minutes'], 'compute')
    node(830, 665, 220, 130, 'APX sync', ['Fargate job: NAVs,', 'executes orders, hourly'], 'compute')
    node(1070, 665, 330, 130, 'Outbox and saga sweep', ['events functions, every 5 minutes', 're-send, order timeouts'], 'compute')
    node(1420, 665, 330, 130, 'db-deploy task', ['Fargate, on every release', 'schema, logins, seed data'], 'compute')
    arrow([(300, 730), (349, 730)], dash=True)
    arrow([(1580, 665), (1580, 640), (1318, 640), (1318, 232), (1349, 232)], dash=True, badge=6, bpos=(1580, 645))

    # ---- operations and delivery ----
    group(30, 850, 800, 180, 'OPERATIONS', stroke='#a16207')
    node(50, 885, 240, 125, 'CloudWatch', ['logs, 14 days', '20 alarms'], 'obs')
    node(305, 885, 240, 125, 'AWS X-Ray', ['request traces', 'one group per tenant'], 'obs')
    node(560, 885, 250, 125, 'Amazon SNS', ['alarm notifications', 'by email'], 'obs')
    group(860, 850, 910, 180, 'DELIVERY (GitHub Actions, no stored keys)', stroke='#374151')
    node(880, 885, 160, 125, 'GitHub', ['push to main'], 'ci')
    node(1075, 885, 200, 125, 'Build', ['Lambdas, portals,', 'images, schema'], 'ci')
    node(1310, 885, 200, 125, 'S3 + ECR', ['immutable', 'release artifacts'], 'origin')
    node(1545, 885, 205, 125, 'CloudFormation', ['deploy, smoke test,', 'auto rollback'], 'ci')
    for a, b in [(1040, 1075), (1275, 1310), (1510, 1545)]:
        arrow([(a, 947), (b - 1, 947)])

    out.append(f'<text x="1770" y="1052" class="s" text-anchor="end" style="font-size:13px">Updated {escape(STAMP)} · detailed diagram: aws-architecture-blocks.png</text>')
    out.append('</svg>')


STAMP = time.strftime('%Y-%m-%d %H:%M UTC%z')
build()
svg = '\n'.join(out) + '\n'
open(os.path.join(HERE, 'aws-architecture-overview.svg'), 'w', encoding='utf-8', newline='\n').write(svg)
for extra in sys.argv[1:]:
    open(extra, 'w', encoding='utf-8', newline='\n').write(svg)
