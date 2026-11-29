# Generates docs/src/database-deployment.html (flow charts as inline SVG). Run: python docs/src/gen_dbdoc.py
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

# ---- Figure 1: deployment flow ----
c = [DEFS]
bx, bw, bh, gap = 150, 300, 46, 22
mid = bx + bw / 2
steps = [('Push to main (db, api, web ...)', 's'),
         ('Build: SQL projects to DACPACs,|db-deploy image, Lambdas, portals', 'n'),
         ('Snapshot database|omsonaws-predeploy-RELEASE (newest 3 kept)', 'n'),
         ('Stage release: stack gets the new DB package,|apps stay on the current release', 'n'),
         ('Run db-deploy ECS task (detail in figure 2)', 'n')]
y = 10
for i, (t, k) in enumerate(steps):
    c.append(box(bx, y, bw, bh, t, k))
    c.append(arrow(mid, y + bh, mid, y + bh + gap))
    y += bh + gap
c.append(box(bx, y, bw, 80, 'db-deploy exit code 0?', 'd'))
c.append(arrow(bx + bw, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'STOP: apps not switched|old release keeps running', 'x'))
c.append(arrow(mid, y + 80, mid, y + 80 + gap, 'yes', 8, 16))
y += 80 + gap
c.append(box(bx, y, bw, bh, 'Switch Lambdas and batch jobs to new release', 'n'))
c.append(arrow(mid, y + bh, mid, y + bh + gap))
y += bh + gap
c.append(box(bx, y, bw, bh, 'Publish portals (S3 + CloudFront invalidation)', 'n'))
c.append(arrow(mid, y + bh, mid, y + bh + gap))
y += bh + gap
c.append(box(bx, y, bw, 80, 'Smoke test passes?', 'd'))
c.append(arrow(bx + bw, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'Auto-rollback of apps + portals|(database stays migrated)', 'x'))
c.append(arrow(mid, y + 80, mid, y + 80 + gap, 'yes', 8, 16))
y += 80 + gap
c.append(box(bx, y, bw, bh, 'Release live', 'o'))
svg1 = SVG_OPEN.format(h=y + bh + 10, body=''.join(c))

# ---- Figure 2: db-deploy steps ----
c = [DEFS]
x, w, y = 100, 520, 10
det = [('1  Create the empty database if missing (one database at a time)', 40),
       ('2  Publish the DACPAC: diff against the live database, log the script, apply|changes that could lose data are refused; unknown objects are left alone', 52),
       ('3  Ensure the service login (db_datareader + db_datawriter, own database only)', 40),
       ('4  Verify the EF Core model matches the schema|a mismatch fails the release before the apps switch', 52),
       ('5  Seed reference data per tenant (back-office admins, fund list)', 40)]
for i, (t, h) in enumerate(det):
    c.append(box(x, y, w, h, t, 'n'))
    if i < len(det) - 1:
        c.append(arrow(x + w / 2, y + h, x + w / 2, y + h + 16))
    y += h + 16
svg2 = SVG_OPEN.format(h=y - 6, body=''.join(c))

# ---- Figure 3: rollback decision ----
c = [DEFS]
c.append(box(240, 8, 240, 44, 'Problem found after a release', 's'))
c.append(arrow(360, 52, 360, 74))
c.append(box(220, 74, 280, 80, 'Does it involve the database?|(schema or data)', 'd'))
c.append(arrow(220, 114, 170, 114, 'no', -24, -6))
c.append(arrow(170, 114, 170, 170))
c.append(arrow(500, 114, 555, 114, 'yes', 6, -6))
c.append(arrow(555, 114, 555, 170))
c.append(box(30, 170, 280, 70, 'Rollback A: code only|Run Deploy to AWS with release = earlier id|(skips the build and the DB step)', 'n'))
c.append(box(400, 170, 300, 84, 'Can the old code run on the|migrated schema?|(expand/contract rule)', 'd'))
c.append(arrow(400, 212, 310, 205, 'yes', 30, 22))
c.append(arrow(550, 254, 550, 278, 'no, but data is fine', 8, 14))
c.append(box(400, 278, 300, 66, 'Rollback B: fix forward|Ship a new release that corrects the schema|(expand first, remove in a later release)', 'n'))
c.append(arrow(400, 232, 310, 300, 'no, data damaged', -150, 24, dash=True))
c.append(box(30, 268, 280, 84, 'Rollback C: restore data|Restore the predeploy snapshot to a new|instance and point the stack at it|(last resort: loses recent writes)', 'x'))
svg3 = SVG_OPEN.format(h=364, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Database deployment and rollback')
BODY = open(os.path.join(HERE, 'database-deployment.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1).replace('@@SVG2@@', svg2).replace('@@SVG3@@', svg3)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n'
open(os.path.join(HERE, 'database-deployment.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
