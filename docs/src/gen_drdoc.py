# Generates docs/src/disaster-recovery.html (DR plan, diagrams as inline SVG). Run: python docs/src/gen_drdoc.py
import os
HERE = os.path.dirname(os.path.abspath(__file__))


def box(x, y, w, h, t, kind='n'):
    fill = {'n': '#e6f4f2', 'd': '#fef3c7', 'x': '#fee2e2', 'o': '#dcfce7', 's': '#eef2ff', 'a': '#fef3c7', 'g': '#f3f4f6'}[kind]
    stroke = {'n': '#0f766e', 'd': '#b45309', 'x': '#b91c1c', 'o': '#15803d', 's': '#4338ca', 'a': '#b45309', 'g': '#6b7280'}[kind]
    lines = t.split('|')
    ty = y + h / 2 - (len(lines) - 1) * 7 + 4
    tx = ''.join(f'<text x="{x + w / 2}" y="{ty + i * 14}" text-anchor="middle">{l}</text>' for i, l in enumerate(lines))
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="8" fill="{fill}" stroke="{stroke}" stroke-width="1.6"/>{tx}'


def arrow(x1, y1, x2, y2, label=None, lx=0, ly=0, dash=False):
    d = ' stroke-dasharray="5 4"' if dash else ''
    s = f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="#475569" stroke-width="1.6"{d} marker-end="url(#a)"/>'
    if label:
        s += f'<text x="{x1 + lx}" y="{y1 + ly}" class="lb">{label}</text>'
    return s


DEFS = '<defs><marker id="a" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#475569"/></marker></defs>'
SVG_OPEN = '<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433"><style>.lb{{font-size:11px;fill:#1e3a8a;font-weight:600}}.gl{{font-size:12px;font-weight:700;fill:#4b5563}}</style>{body}</svg>'

# ---- Figure 1: DR design ----
c = [DEFS]
c.append('<rect x="5" y="52" width="330" height="372" rx="12" fill="#fbfcfe" stroke="#94a3b8" stroke-dasharray="7 5"/><text x="16" y="72" class="gl">PRIMARY REGION  us-east-1 (live)</text>')
c.append('<rect x="385" y="52" width="330" height="372" rx="12" fill="#fbfcfe" stroke="#15803d" stroke-dasharray="7 5"/><text x="396" y="72" class="gl">DR REGION  (to be chosen)</text>')
c.append(box(240, 4, 240, 40, 'GitHub: code, IaC, pipeline|(deploys to either region)', 'g'))
rows = [
    ('RDS SQL Server Express|4 databases, 7-day PITR', 'Restored on demand from|replicated automated backups', 'RDS backups + logs', 'x'),
    ('S3 artifacts bucket|releases/&lt;id&gt;/, versioned', 'Copy of every release|(Lambda zips, portals, DACPACs)', 'S3 replication', 'o'),
    ('ECR: jobs and db-deploy images', 'Replicated images|(same tags)', 'ECR replication', 'o'),
    ('Secrets Manager (9)', 'Replica secrets|(keys, logins, admins)', 'secret replicas', 'o'),
    ('CloudFormation stack omsonaws|Lambdas, API, SQS, jobs, alarms', 'Same stack, created|on failover (or kept as pilot light)', 'same template', 'a'),
    ('CloudFront + WAF + custom domain|(global service)', 'DNS record switched to the|DR stack (low TTL)', 'DNS cut-over', 'a'),
]
y = 84
for left, right, label, k in rows:
    c.append(box(16, y, 238, 46, left, 's'))
    c.append(box(400, y, 238, 46, right, k))
    c.append(arrow(254, y + 23, 399, y + 23, dash=True))
    c.append(f'<text x="326" y="{y + 17}" text-anchor="middle" class="lb">{label}</text>')
    y += 54
svg1 = SVG_OPEN.format(h=436, body=''.join(c))

# ---- Figure 2: failover flow ----
c = [DEFS]
steps = [
    ('1  Detect and declare', 'alarms, health page, AWS Health; owner declares a disaster', '15 to 30 min', 's'),
    ('2  Freeze', 'stop deploys, note the last good release id, set the status page', '5 min', 'n'),
    ('3  Restore the database', 'point-in-time restore in the DR region, snapshot it', '30 to 60 min', 'x'),
    ('4  Create the stack', 'run the pipeline in the DR region: restored snapshot + release id', '25 to 40 min', 'n'),
    ('5  Verify', 'db-deploy (no-op), smoke test for both tenants, rate limits, SMS', '10 min', 'n'),
    ('6  Switch traffic', 'move the custom domain to the DR CloudFront URLs', '5 to 60 min (TTL)', 'a'),
    ('7  Reconcile', 'resend outbox, saga timeouts, ANB and APX statements for the gap', '30 to 60 min', 'o'),
]
y = 6
for t, d, tm, k in steps:
    c.append(box(10, y, 470, 50, f'{t}|{d}', k))
    c.append(f'<text x="494" y="{y + 30}" class="lb" style="font-size:12px">{tm}</text>')
    if y < 6 + 56 * (len(steps) - 1):
        c.append(arrow(245, y + 50, 245, y + 62))
    y += 62
c.append(box(10, y + 4, 470, 40, 'Target: back in service within 4 hours (estimate 2.5 to 4 hours, not yet measured)', 'o'))
svg2 = SVG_OPEN.format(h=y + 54, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Disaster recovery plan')
BODY = open(os.path.join(HERE, 'disaster-recovery.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1).replace('@@SVG2@@', svg2)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n  td, th { vertical-align: top; }\n'
open(os.path.join(HERE, 'disaster-recovery.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
