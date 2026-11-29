# Generates docs/src/db-deploy-guide.html (flow charts as inline SVG). Run: python docs/src/gen_dbguide.py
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

# ---- Figure 1: life of a schema change ----
c = [DEFS]
bx, bw, bh, gap = 150, 300, 46, 22
mid = bx + bw / 2
y = 10
for t, k in [('1  Edit the table file in db/sql/OmsX/dbo/Tables|and the EF entity / DbContext mapping', 's'),
             ('2  Run db-deploy locally against local SQL Server|prints the change script, applies it, verifies the EF model', 'n'),
             ('3  Fix what it reports (data-loss block,|model mismatch); run again: no changes', 'n'),
             ('4  Commit and push to main (after approval)|db/** starts the release pipeline', 'n'),
             ('5  Pipeline: build, snapshot, db-deploy in AWS|(Figures 2 and 3)', 'n')]:
    c.append(box(bx, y, bw, 52, t, k))
    c.append(arrow(mid, y + 52, mid, y + 52 + gap))
    y += 52 + gap
c.append(box(bx, y, bw, 80, 'db-deploy succeeded and|smoke test passed?', 'd'))
c.append(arrow(bx + bw, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'Apps stay or return to the|old release; read the log,|fix, push again', 'x'))
c.append(arrow(mid, y + 80, mid, y + 80 + gap, 'yes', 8, 16))
y += 80 + gap
c.append(box(bx, y, bw, 46, '6  Verify on AWS and stamp the release in the docs', 'o'))
svg1 = SVG_OPEN.format(h=y + 56, body=''.join(c))

# ---- Figure 2: one database inside db-deploy ----
c = [DEFS]
y = 10
c.append(box(150, y, 300, 46, 'For each of OmsAuth, OmsKyc, OmsCash, OmsOrders', 's')); c.append(arrow(mid, y + 46, mid, y + 68)); y += 68
c.append(box(150, y, 300, 80, 'Database exists?', 'd'))
c.append(arrow(450, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'CREATE DATABASE|(sequential, 10 min timeout)', 'n'))
c.append(arrow(615, y + 72, 615, y + 112)); c.append(f'<path d="M615,{y+112} L{mid + 150},{y+112}" fill="none" stroke="#475569" stroke-width="1.6"/>')
c.append(arrow(mid, y + 80, mid, y + 112, 'yes', 8, 14)); y += 112
c.append(box(150, y, 300, 56, 'Compare DACPAC with the live database|generate the deploy script', 'n')); c.append(arrow(mid, y + 56, mid, y + 78)); y += 78
c.append(box(150, y, 300, 80, 'Any change statements?', 'd'))
c.append(arrow(450, y + 40, 520, y + 40, 'no', 6, -6))
c.append(box(520, y + 8, 190, 64, 'Log: schema already|matches, nothing to do', 'o'))
c.append(arrow(mid, y + 80, mid, y + 102, 'yes', 8, 14)); y += 102
c.append(box(150, y, 300, 80, 'Could any change lose data?|(drop column with rows, narrower type)', 'd'))
c.append(arrow(450, y + 40, 520, y + 40, 'yes', 6, -6))
c.append(box(520, y + 8, 190, 64, 'Refused: the task fails and|nothing is applied. Rewrite the|change as expand, then contract', 'x'))
c.append(arrow(mid, y + 80, mid, y + 102, 'no', 8, 14)); y += 102
c.append(box(150, y, 300, 46, 'Apply the script (deadlock: retry, up to 3 more)', 'n')); c.append(arrow(mid, y + 46, mid, y + 68)); y += 68
c.append(box(150, y, 300, 46, 'Ensure the service login (read/write, own DB only)', 'n')); c.append(arrow(mid, y + 46, mid, y + 68)); y += 68
c.append(box(150, y, 300, 56, 'Verify the EF model matches the schema|(mismatch fails the release)', 'n'))
svg2 = SVG_OPEN.format(h=y + 66, body=''.join(c))

# ---- Figure 3: the AWS run ----
c = [DEFS]
c.append(box(10, 10, 200, 76, 'Pipeline step "Run DB package"|release.sh run-task db-deploy', 's'))
c.append(arrow(210, 48, 250, 48))
c.append(box(250, 10, 220, 76, 'ECS Fargate task|2 vCPU, 4 GB|image db-deploy:DbReleaseId', 'n'))
c.append(arrow(470, 48, 510, 48))
c.append(box(510, 10, 200, 76, 'RDS SQL Server|four databases on one instance|admin login from Secrets Manager', 'o'))
c.append(box(10, 120, 200, 76, 'Reads Secrets Manager:|admin password, a password|per service login, seed admins', 'n'))
c.append(arrow(110, 120, 300, 86, dash=True))
c.append(box(250, 120, 220, 76, 'Logs to CloudWatch|/omsonaws/ecs|stream db-deploy/db-deploy/TASKID', 'n'))
c.append(arrow(360, 86, 360, 120))
c.append(box(510, 120, 200, 76, 'Exit code 0 = pipeline continues|non-zero = pipeline stops,|apps not switched', 'x'))
c.append(arrow(470, 158, 510, 158))
svg3 = SVG_OPEN.format(h=210, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Database deployment guide')
BODY = open(os.path.join(HERE, 'db-deploy-guide.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1).replace('@@SVG2@@', svg2).replace('@@SVG3@@', svg3)
NL = chr(10)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }' + NL + '  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }' + NL
open(os.path.join(HERE, 'db-deploy-guide.html'), 'w', encoding='utf-8').write(head + extra + '</style>' + NL + '</head>' + NL + '<body>' + NL + BODY + NL + '</body></html>' + NL)
