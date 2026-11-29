# Generates docs/src/deployment-sequence.svg (the end-to-end deployment sequence diagram).
# Run: python docs/src/gen_sequence.py [extra output path ...]
import os
import sys
import time

STAMP = 'Updated ' + time.strftime('%Y-%m-%d %H:%M UTC%z')
HERE = os.path.dirname(os.path.abspath(__file__))
P = ['Developer|', 'GitHub|repository', 'Actions job|“build”', 'AWS IAM / STS|(OIDC)', 'ECR + S3|artifacts', 'Actions job|“deploy”',
     'RDS SQL|Server', 'CloudFormation|stack', 'ECS Fargate|db-deploy', 'Lambdas, API GW,|batch jobs', 'S3 + CloudFront|portals']
X = [110 + 172 * i for i in range(len(P))]
DEV, GH, BLD, STS, S3, DEP, RDS, CFN, ECS, LAM, WEB = range(11)

TITLE = 'OMS on AWS: deployment sequence, end to end'
SUB = ('Push to main → GitHub Actions (OIDC, no stored keys) → release artifacts → database snapshot and DACPAC publish → '
       'CloudFormation → portals → smoke test → automatic rollback on failure')

# ('phase', text) | ('msg', from, to, text, dashed) | ('self', who, text) | ('note', x, w, text) | ('alt', text) | ('info', x, w, text)
STEPS = [
    ('phase', '1  Trigger and build  (job “build”)'),
    ('msg', DEV, GH, 'git push to main (api, jobs, db, web, infra paths)', False),
    ('msg', GH, BLD, 'start workflow; release id = first 12 chars of commit SHA', False),
    ('msg', BLD, STS, 'OIDC token: AssumeRoleWithWebIdentity (no stored keys)', False),
    ('msg', STS, BLD, 'short-lived credentials', True),
    ('self', BLD, 'build Lambda zips (.NET 10), Angular portals, DACPACs from the SQL projects'),
    ('msg', BLD, S3, 'push job + db-deploy images to ECR (tag = release id)', False),
    ('msg', BLD, S3, 'upload releases/&lt;id&gt;/ lambda, web, db; manifest.json last', False),
    ('phase', '2  Plan, database and application deploy  (job “deploy”, runs only if build succeeded)'),
    ('msg', BLD, DEP, 'build finished', False),
    ('msg', DEP, STS, 'OIDC AssumeRole for deploy', False),
    ('msg', STS, DEP, 'short-lived credentials', True),
    ('msg', DEP, S3, 'check the release is complete (manifest.json)', False),
    ('msg', DEP, CFN, 'read current ReleaseId / DbReleaseId (the rollback target)', False),
    ('msg', DEP, RDS, 'snapshot the database (keep the last 3; none on a first build)', False),
    ('msg', DEP, CFN, 'stage DB package: new DbReleaseId, apps stay on the old release', False),
    ('msg', CFN, ECS, 'register db-deploy task definition', False),
    ('msg', DEP, ECS, 'run db-deploy task and wait', False),
    ('msg', ECS, RDS, 'create the 4 databases, one at a time (10 min timeout)', False),
    ('msg', ECS, RDS, 'publish 4 DACPACs in parallel; retry on deadlock; data-loss changes refused', False),
    ('msg', ECS, RDS, 'service logins, EF model check, seed reference data (admins, funds)', False),
    ('msg', ECS, DEP, 'exit code 0 (non-zero stops the release: apps stay on the old one)', True),
    ('msg', DEP, CFN, 'deploy stack with the new ReleaseId (template via S3)', False),
    ('msg', CFN, LAM, 'update 11 Lambdas, schedules, job task definitions, alarms', False),
    ('note', 1324, 356, 'any failure: CloudFormation rolls back by itself'),
    ('msg', CFN, DEP, 'stack update complete', True),
    ('phase', '3  Portals, verification and rollback'),
    ('msg', DEP, WEB, 'publish each tenant’s portals + config.json, invalidate cache', False),
    ('msg', DEP, LAM, 'smoke test through each tenant’s CloudFront URL (ALC, ARC), up to 10 tries', False),
    ('msg', LAM, DEP, 'every service healthy on the new release; each tenant sees only its own funds', True),
    ('alt', 'ALT  if db-deploy or any later step fails (build output stays in S3)'),
    ('msg', DEP, CFN, 'roll back the apps to the previous release (the database stays migrated)', False),
    ('msg', DEP, WEB, 'republish the previous portals', False),
    ('msg', DEP, LAM, 'smoke test the previous release', False),
    ('info', 910, 990, 'Manual rollback: run the workflow with release = an earlier id (build and DB steps are skipped)'),
    ('msg', DEP, GH, 'job summary: release id, mode, result', False),
    ('msg', GH, DEV, 'run succeeded (or failed): notification', True),
]


def esc(t):
    return t


def build():
    out = []
    # first pass: layout y positions
    items = []
    cur = 168
    lasty = None
    for s in STEPS:
        k = s[0]
        if k == 'phase':
            py = 168 if lasty is None else lasty + 36
            items.append((s, py)); cur = py + 50
        elif k == 'msg':
            items.append((s, cur)); lasty = cur; cur += 38
        elif k == 'self':
            sy = cur + 5
            items.append((s, sy)); lasty = sy; cur = sy + 41
        elif k in ('note', 'info'):
            items.append((s, lasty + 22)); cur = lasty + 76; lasty = cur - 38
        elif k == 'alt':
            items.append((s, lasty + 24)); cur = lasty + 78; lasty = cur - 38
    last = max(i[1] for i in items) + 70
    H = last
    out.append(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 2000 {H}" width="2000" height="{H}">')
    out.append('<style>\ntext { font-family: "Segoe UI", Arial, sans-serif; fill: #1d2433; }\n.t { font-size: 14px; font-weight: 700; }\n'
               '.h { font-size: 22px; font-weight: 700; }\n.sub { font-size: 13px; fill: #4b5563; }\n.ph { font-size: 14px; font-weight: 700; fill: #1e3a8a; }\n'
               '.lbl { font-size: 12.5px; paint-order: stroke; stroke: #fff; stroke-width: 4px; stroke-linejoin: round; }\n'
               '.num { font-size: 11px; font-weight: 700; fill: #fff; }\n</style>')
    out.append('<defs><marker id="arr" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse"><path d="M0 0 L10 5 L0 10 z" fill="#374151"/></marker></defs>')
    out.append(f'<rect width="2000" height="{H}" fill="#ffffff"/>')
    out.append(f'<text x="24" y="34" class="h">{TITLE}</text>')
    out.append(f'<text x="24" y="58" class="sub">{SUB}</text>')
    out.append(f'<text x="1976" y="34" class="sub" text-anchor="end" style="font-weight:600">{STAMP}</text>')
    for x, name in zip(X, P):
        a, b = name.split('|')
        out.append(f'<line x1="{x}" y1="144" x2="{x}" y2="{H - 20}" stroke="#9ca3af" stroke-width="1.2" stroke-dasharray="3 5"/>')
        out.append(f'<rect x="{x - 68}" y="76" width="136" height="66" rx="8" fill="#ffffff" stroke="#2563eb" stroke-width="1.6"/>')
        out.append(f'<text x="{x}" y="{102 if b else 116}" class="t" text-anchor="middle">{a}</text>')
        out.append(f'<text x="{x}" y="121" class="t" text-anchor="middle">{b}</text>')
    num = 0
    for s, y in items:
        k = s[0]
        if k == 'phase':
            out.append(f'<rect x="20" y="{y}" width="1960" height="26" rx="5" fill="#e8eefc" stroke="#c3d0f0"/>')
            out.append(f'<text x="34" y="{y + 18}" class="ph">{s[1]}</text>')
        elif k == 'msg':
            num += 1
            _, a, b, text, dashed = s
            right = X[b] > X[a]
            x1 = X[a] + (5 if right else -5)
            x2 = X[b] - 2 if right else X[b] + 2
            d = ' stroke-dasharray="6 4"' if dashed else ''
            out.append(f'<line x1="{x1}" y1="{y}" x2="{x2}" y2="{y}" stroke="#374151" stroke-width="1.6"{d} marker-end="url(#arr)"/>')
            cx = x1 - 22 if right else x1 + 22
            out.append(f'<circle cx="{cx}" cy="{y}" r="9" fill="#2563eb"/><text x="{cx}" y="{y + 4}" class="num" text-anchor="middle">{num}</text>')
            out.append(f'<text x="{(x1 + x2) / 2}" y="{y - 6}" class="lbl" text-anchor="middle">{text}</text>')
        elif k == 'self':
            num += 1
            _, a, text = s
            x = X[a]
            out.append(f'<path d="M{x + 5} {y - 11} h38 v22 h-38" fill="none" stroke="#374151" stroke-width="1.6" marker-end="url(#arr)"/>')
            out.append(f'<circle cx="{x - 17}" cy="{y}" r="9" fill="#2563eb"/><text x="{x - 17}" y="{y + 4}" class="num" text-anchor="middle">{num}</text>')
            out.append(f'<text x="{x + 52}" y="{y + 3}" class="lbl">{text}</text>')
        elif k == 'note':
            _, x, w, text = s
            out.append(f'<rect x="{x}" y="{y}" width="{w}" height="26" rx="4" fill="#fff7d6" stroke="#e6c84f"/>')
            out.append(f'<text x="{x + 10}" y="{y + 18}" class="lbl">{text}</text>')
        elif k == 'alt':
            out.append(f'<rect x="910" y="{y}" width="990" height="26" rx="4" fill="#fde8e8" stroke="#f0b4b4"/>')
            out.append(f'<text x="920" y="{y + 18}" class="ph" style="fill:#9b1c1c">{s[1]}</text>')
        elif k == 'info':
            _, x, w, text = s
            out.append(f'<rect x="{x}" y="{y}" width="{w}" height="26" rx="4" fill="#e6f4f2" stroke="#99d3cc"/>')
            out.append(f'<text x="{x + 10}" y="{y + 18}" class="lbl">{text}</text>')
    out.append('</svg>')
    return '\n'.join(out) + '\n'


svg = build()
open(os.path.join(HERE, 'deployment-sequence.svg'), 'w', encoding='utf-8', newline='\n').write(svg)
for extra in sys.argv[1:]:
    open(extra, 'w', encoding='utf-8', newline='\n').write(svg)
