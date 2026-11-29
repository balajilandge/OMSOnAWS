# Generates docs/src/app-rollback.html (flow charts as inline SVG). Run: python docs/src/gen_appdoc.py
import os
HERE = os.path.dirname(os.path.abspath(__file__))


def box(x, y, w, h, t, kind='n'):
    fill = {'n': '#e6f4f2', 'd': '#fef3c7', 'x': '#fee2e2', 'o': '#dcfce7', 's': '#eef2ff'}[kind]
    stroke = {'n': '#0f766e', 'd': '#b45309', 'x': '#b91c1c', 'o': '#15803d', 's': '#4338ca'}[kind]
    lines = t.split('|')
    ty = y + h / 2 - (len(lines) - 1) * 7 + 4
    tx = ''.join(f'<text x="{x + w / 2}" y="{ty + i * 14}" text-anchor="middle">{l}</text>' for i, l in enumerate(lines))
    if kind == 'd':
        pts = f'{x + w / 2},{y} {x + w},{y + h / 2} {x + w / 2},{y + h} {x},{y + h / 2}'
        return f'<polygon points="{pts}" fill="{fill}" stroke="{stroke}" stroke-width="1.6"/>{tx}'
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="8" fill="{fill}" stroke="{stroke}" stroke-width="1.6"/>{tx}'


def arrow(x1, y1, x2, y2, label=None, lx=0, ly=0, dash=False):
    d = ' stroke-dasharray="5 4"' if dash else ''
    s = f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="#475569" stroke-width="1.6"{d} marker-end="url(#a)"/>'
    if label:
        s += f'<text x="{x1 + lx}" y="{y1 + ly}" class="lb">{label}</text>'
    return s


DEFS = '<defs><marker id="a" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#475569"/></marker></defs>'
SVG_OPEN = '<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433"><style>.lb{{font-size:11px;fill:#475569;font-weight:600}}</style>{body}</svg>'

# ---- Figure 1: what a release is ----
c = [DEFS]
c.append(box(10, 10, 160, 60, 'Commit on main|release id = first 12|characters of the SHA', 's'))
c.append(arrow(170, 40, 210, 40))
c.append(box(210, 10, 270, 150, 'Immutable store, one set per release|S3 releases/ID/lambda (6 packages)|S3 releases/ID/web (3 portals)|S3 releases/ID/db + manifest.json|ECR jobs:ID and db-deploy:ID', 'n'))
c.append(arrow(480, 40, 520, 40))
c.append(box(520, 10, 190, 150, 'Live stack omsonaws|ReleaseId = what the apps run|DbReleaseId = what the DB|package is at|Portals in S3 = one release', 'o'))
c.append(box(210, 180, 270, 44, 'Kept 180 days (S3), last 30 images (ECR)', 's'))
c.append(arrow(345, 160, 345, 180))
c.append(box(520, 180, 190, 44, 'Rollback = point the live stack back|at an older, untouched release', 'x'))
c.append(arrow(615, 160, 615, 180))
svg1 = SVG_OPEN.format(h=240, body=''.join(c))

# ---- Figure 2: automatic rollback ----
c = [DEFS]
bx, bw, bh, gap = 150, 300, 46, 22
mid = bx + bw / 2
y = 10
for t, k in [('New release: DB step done, then switch', 's'),
             ('Deploy Lambdas + batch jobs (CloudFormation update)', 'n'),
             ('Publish portals (S3 sync + CloudFront invalidation)', 'n')]:
    c.append(box(bx, y, bw, bh, t, k))
    c.append(arrow(mid, y + bh, mid, y + bh + gap))
    y += bh + gap
c.append(box(bx, y, bw, 80, 'Smoke test (10 tries, 15 s apart)|all steps passed?', 'd'))
c.append(arrow(bx + bw, y + 40, 520, y + 40, 'yes', 6, -6))
c.append(box(520, y + 12, 190, 56, 'Release is live|summary written', 'o'))
c.append(arrow(mid, y + 80, mid, y + 80 + gap, 'no (or an earlier step failed)', 8, 16))
y += 80 + gap
c.append(box(bx - 40, y, bw + 80, 70, 'Roll back to PREVIOUS release|1  deploy-stack(previous, current DB release)|2  publish-web(previous)   3  smoke(previous)', 'x'))
c.append(arrow(mid, y + 70, mid, y + 70 + gap))
y += 70 + gap
c.append(box(bx - 40, y, bw + 80, 56, 'Workflow is marked failed on purpose|the summary says: rolled back to PREVIOUS|database stays migrated (see DB document)', 'n'))
svg2 = SVG_OPEN.format(h=y + 66, body=''.join(c))

# ---- Figure 3: manual rollback ----
c = [DEFS]
y = 10
c.append(box(150, y, 300, 46, 'Problem seen in a live release', 's')); c.append(arrow(mid, y + 46, mid, y + 68)); y += 68
c.append(box(150, y, 300, 56, 'Pick the target: the last good release id|(Actions history, or GitHub commit list: 12 chars)', 'n')); c.append(arrow(mid, y + 56, mid, y + 78)); y += 78
c.append(box(150, y, 300, 56, 'Actions, Deploy to AWS, Run workflow|release = that id', 'n')); c.append(arrow(mid, y + 56, mid, y + 78)); y += 78
c.append(box(150, y, 300, 80, 'check-release: manifest.json|exists in S3?', 'd'))
c.append(arrow(450, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'Stop: release expired or|never built. Use fix-forward|(push a corrected commit)', 'x'))
c.append(arrow(mid, y + 80, mid, y + 102, 'yes', 8, 14)); y += 102
c.append(box(150, y, 300, 56, 'Redeploy mode: build and DB step skipped|stack gets target app release, DB release unchanged', 'n')); c.append(arrow(mid, y + 56, mid, y + 78)); y += 78
c.append(box(150, y, 300, 46, 'Switch Lambdas and jobs, publish portals', 'n')); c.append(arrow(mid, y + 46, mid, y + 68)); y += 68
c.append(box(150, y, 300, 70, 'Smoke test passes?', 'd'))
c.append(arrow(450, y + 35, 520, y + 35, 'no', 6, -6))
c.append(box(520, y + 5, 190, 60, 'Automatic rollback to the|release that was live before|(the one you were leaving)', 'x'))
c.append(arrow(mid, y + 70, mid, y + 92, 'yes', 8, 14)); y += 92
c.append(box(150, y, 300, 46, 'Verify: health shows the target release', 'o'))
svg3 = SVG_OPEN.format(h=y + 56, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Application rollback')
BODY = open(os.path.join(HERE, 'app-rollback.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1).replace('@@SVG2@@', svg2).replace('@@SVG3@@', svg3)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n'
open(os.path.join(HERE, 'app-rollback.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
