# Generates docs/src/rate-limiting.html (diagrams as inline SVG). Run: python docs/src/gen_ratedoc.py
import os
HERE = os.path.dirname(os.path.abspath(__file__))


def box(x, y, w, h, t, kind='n'):
    fill = {'n': '#e6f4f2', 'd': '#fef3c7', 'x': '#fee2e2', 'o': '#dcfce7', 's': '#eef2ff', 'a': '#fef3c7'}[kind]
    stroke = {'n': '#0f766e', 'd': '#b45309', 'x': '#b91c1c', 'o': '#15803d', 's': '#4338ca', 'a': '#b45309'}[kind]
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

# ---- Figure 1: where each limit sits ----
c = [DEFS]
LX, LW, RX, RW, H, P = 10, 230, 290, 420, 62, 82
left = [('Browser or API client', 's'), ('CloudFront + AWS WAF', 'n'), ('API Gateway (HTTP API)', 'n'),
        ('Lambda services|auth, kyc, cash, orders, notify, chat', 'n'), ('DynamoDB table|omsonaws-ratelimit', 's')]
right = [None,
         ('1  WAF rate rule SignInFloodPerIp|20 requests / 60 s per IP on /api/auth/login and /register|Count mode today (Block when WafMode = Block)', 'a'),
         ('2  API Gateway throttle, every route|50 requests/s steady, burst 100 (429 when exceeded)', 'a'),
         ('3  Application limiter (middleware in every service)|IP, tenant, user writes, user reads per minute|4  Feature limits: chat 30 msgs / 10 min; sign-in codes', 'x'),
         ('Counters: one item per key per minute|atomic increment, expires after 2 minutes|shared by every service and Lambda copy', 's')]
for i, (t, k) in enumerate(left):
    y = 10 + i * P
    c.append(box(LX, y, LW, H, t, k))
    if i < len(left) - 1:
        c.append(arrow(LX + LW / 2, y + H, LX + LW / 2, y + P))
    if right[i]:
        c.append(arrow(LX + LW, y + H / 2, RX, y + H / 2, dash=True))
        c.append(box(RX, y, RW, H, right[i][0], right[i][1]))
svg1 = SVG_OPEN.format(h=10 + 5 * P, body=''.join(c))

# ---- Figure 2: decision flow of the application limiter ----
c = [DEFS]
bx, bw = 150, 300
mid = bx + bw / 2
y = 10
c.append(box(bx, y, bw, 40, 'Request reaches a service (tenant and token known)', 's'))
c.append(arrow(mid, y + 40, mid, y + 62)); y += 62
c.append(box(bx, y, bw, 70, 'Exempt path|or mode Off?', 'd'))
c.append(arrow(bx + bw, y + 35, 520, y + 35, 'yes', 6, -6))
c.append(box(520, y + 8, 190, 54, 'Not counted|request runs', 'o'))
c.append(arrow(mid, y + 70, mid, y + 92, 'no', 8, 14)); y += 92
for q, sc in [('Over the IP limit?|30/min test, 100 planned', 'ip'), ('Over the tenant limit?|20/min test, 100 planned', 'tenant'),
              ('Over the user limit?|3 writes, 10 reads/min test', 'user-write or read')]:
    c.append(box(bx, y, bw, 70, q, 'd'))
    c.append(arrow(bx + bw, y + 35, 520, y + 35, 'yes', 6, -6))
    c.append(box(520, y + 4, 190, 62, f'429 + Retry-After|Scope: {sc}|(Log mode: logged only)', 'x'))
    c.append(arrow(mid, y + 70, mid, y + 92, 'no', 8, 14)); y += 92
c.append(box(bx, y, bw, 46, 'Allowed: counters were incremented, request runs', 'o'))
c.append(box(bx - 40, y + 66, bw + 80, 44, 'Counter store unreachable at any check:|request is allowed and a warning is logged', 's'))
svg2 = SVG_OPEN.format(h=y + 120, body=''.join(c))

# ---- Figure 3: caller address ----
c = [DEFS]
c.append('<text x="10" y="18" class="lb">X-Forwarded-For as a service sees it, read left to right</text>')
c.append(box(10, 30, 210, 66, 'Anything the client sent|(ignored: it can be forged)', 'x'))
c.append(arrow(220, 63, 255, 63))
c.append(box(255, 30, 210, 66, 'Viewer address|added by CloudFront|= the caller (2nd from right)', 'o'))
c.append(arrow(465, 63, 500, 63))
c.append(box(500, 30, 210, 66, 'CloudFront edge address|added by API Gateway|(1st from right)', 'n'))
c.append(box(130, 120, 460, 46, 'RateLimit__ForwardedHops = 2: take the 2nd entry from the right|/api/&lt;service&gt;/health shows the resolved address as "caller"', 's'))
svg3 = SVG_OPEN.format(h=176, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Rate limiting')
BODY = open(os.path.join(HERE, 'rate-limiting.body.html'), encoding='utf-8').read()
BODY = BODY.replace('@@SVG1@@', svg1).replace('@@SVG2@@', svg2).replace('@@SVG3@@', svg3)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n'
open(os.path.join(HERE, 'rate-limiting.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
