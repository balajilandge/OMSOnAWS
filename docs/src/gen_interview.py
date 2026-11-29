# Generates docs/src/interview-incidents.html (flow charts as inline SVG). Run: python docs/src/gen_interview.py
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

# ---- Figure 1: how every incident was handled ----
c = [DEFS]
xs = [10, 150, 290, 430, 570]
labels = [('1  Detect|pipeline step fails,|alarm, smoke test,|stuck wait', 's'),
          ('2  Contain|fail closed: apps stay|on the old release,|auto-rollback', 'x'),
          ('3  Diagnose|stack events, ECS|stopped tasks, logs,|S3 and ECR state', 'd2'),
          ('4  Fix root cause|code or template|change, tested|locally first', 'n'),
          ('5  Prevent|retry, alarm, check,|docs and a drill|so it cannot repeat', 'o')]
for x, (t, k) in zip(xs, labels):
    c.append(box(x, 20, 130, 90, t, 'd' if False else ('n' if k == 'd2' else k)))
for i in range(4):
    c.append(arrow(xs[i] + 130, 65, xs[i + 1], 65))
c.append(f'<path d="M635,110 L635,150 L75,150 L75,112" fill="none" stroke="#475569" stroke-width="1.6" stroke-dasharray="5 4" marker-end="url(#a)"/>')
c.append('<text x="250" y="168" class="lb">next release: the same safeguards catch the next surprise</text>')
svg1 = SVG_OPEN.format(h=185, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'AWS production issues interview guide')
BODY = open(os.path.join(HERE, 'interview-incidents.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1)
NL = chr(10)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }' + NL + '  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }' + NL + '  .story { border: 1px solid #d9dee7; border-left: 5px solid #0f766e; border-radius: 6px; padding: 8px 12px; margin: 10px 0; break-inside: avoid; } .story h3 { margin: 0 0 5px; } .story p { margin: 0 0 4px; } .story b.k { color: #0f766e; }' + NL
open(os.path.join(HERE, 'interview-incidents.html'), 'w', encoding='utf-8').write(head + extra + '</style>' + NL + '</head>' + NL + '<body>' + NL + BODY + NL + '</body></html>' + NL)
