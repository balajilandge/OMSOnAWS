# Generates docs/src/service-communication.html (diagrams as inline SVG). Run: python docs/src/gen_commdoc.py
import os
HERE = os.path.dirname(os.path.abspath(__file__))


def box(x, y, w, h, t, kind='n'):
    fill = {'n': '#e6f4f2', 'd': '#fef3c7', 'x': '#fee2e2', 'o': '#dcfce7', 's': '#eef2ff', 'a': '#fef3c7'}[kind]
    stroke = {'n': '#0f766e', 'd': '#b45309', 'x': '#b91c1c', 'o': '#15803d', 's': '#4338ca', 'a': '#b45309'}[kind]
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
SVG_OPEN = '<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433"><style>.lb{{font-size:11px;fill:#475569;font-weight:600}}.lbc{{font-size:11px;fill:#1d2433;font-weight:600}}</style>{body}</svg>'


def sequence(cols, steps):
    """cols: [(x, title)], steps: ('msg', a, b, text, dashed) | ('work', col, [lines], kind)."""
    c = [DEFS]
    for x, t in cols:
        lines = t.split('|')
        c.append(box(x - 70, 6, 140, 40, t, 's'))
    y = 70
    ys = []
    for s in steps:
        if s[0] == 'msg':
            ys.append(('msg', y)); y += 30
        else:
            h = 14 * len(s[2]) + 12
            ys.append(('work', y, h)); y += h + 18
    end = y
    for x, _ in cols:
        c.insert(1, f'<line x1="{x}" y1="46" x2="{x}" y2="{end}" stroke="#9ca3af" stroke-width="1.2" stroke-dasharray="3 5"/>')
    n = 0
    for s, pos in zip(steps, ys):
        if s[0] == 'msg':
            n += 1
            _, a, b, text, dashed = s
            xa, xb = cols[a][0], cols[b][0]
            right = xb > xa
            x1, x2 = xa + (4 if right else -4), xb - (3 if right else -3)
            yy = pos[1]
            c.append(arrow(x1, yy, x2, yy, dash=dashed))
            c.append(f'<text x="{(x1 + x2) / 2}" y="{yy - 6}" class="lb" text-anchor="middle">{n}  {text}</text>')
        else:
            _, col, lines, kind = s
            n += 1
            h = pos[2]
            x = cols[col][0]
            fill = {'o': '#dcfce7', 'n': '#e6f4f2', 'x': '#fee2e2', 'a': '#fef3c7'}[kind]
            stroke = {'o': '#15803d', 'n': '#0f766e', 'x': '#b91c1c', 'a': '#b45309'}[kind]
            c.append(f'<rect x="{x - 92}" y="{pos[1]}" width="184" height="{h}" rx="6" fill="{fill}" stroke="{stroke}" stroke-width="1.4"/>')
            for i, l in enumerate(lines):
                c.append(f'<text x="{x}" y="{pos[1] + 18 + i * 14}" class="lbc" text-anchor="middle">{l}</text>')
    return SVG_OPEN.format(h=end + 6, body=''.join(c))


# ---- Figure 1: architecture ----
c = [DEFS]
c.append('<text x="10" y="14" class="lb">ORDERS SERVICE</text><text x="500" y="14" class="lb">CASH SERVICE</text><text x="300" y="14" class="lb">AMAZON SQS</text>')
c.append(box(10, 24, 210, 56, 'Orders API (Lambda) and|APX sync job (ECS task)|run the order saga', 'n'))
c.append(box(10, 114, 210, 62, 'Orders DB (SQL Server)|orders, saga log,|outbox, inbox', 's'))
c.append(box(10, 210, 210, 50, 'Orders events Lambda|reads the replies', 'n'))
c.append(box(270, 40, 180, 48, 'omsonaws-cash-events|(+ dead-letter queue)', 'a'))
c.append(box(270, 196, 180, 48, 'omsonaws-orders-events|(+ dead-letter queue)', 'a'))
c.append(box(500, 24, 210, 56, 'Cash events Lambda|handles the commands', 'o'))
c.append(box(500, 114, 210, 62, 'Cash DB (SQL Server)|accounts, reservations,|ledger, outbox, inbox', 's'))
c.append(box(500, 210, 210, 50, 'Cash API (Lambda)|balance and statements|for the portal', 'n'))
c.append(arrow(115, 80, 115, 114))
c.append(arrow(220, 56, 270, 62))
c.append('<text x="222" y="46" class="lb">commands</text>')
c.append(arrow(450, 62, 500, 52))
c.append(arrow(605, 80, 605, 114))
c.append(arrow(500, 160, 450, 214))
c.append('<text x="404" y="188" class="lb">replies</text>')
c.append(arrow(270, 220, 220, 236))
c.append(arrow(115, 210, 115, 176))
svg1 = SVG_OPEN.format(h=272, body=''.join(c))

# ---- Figure 2: reserve (balance check) ----
svg2 = sequence(
    [(96, 'Customer portal'), (260, 'Orders service'), (450, 'SQS queues'), (624, 'Cash service')],
    [('msg', 0, 1, 'POST /api/orders/me (buy, amount)', False),
     ('work', 1, ['Save the order as AwaitingCash,', 'the saga as ReservingCash and', 'ReserveCash in the outbox', '(one transaction)'], 'n'),
     ('msg', 1, 0, 'answers at once: AwaitingCash', True),
     ('msg', 1, 2, 'send ReserveCash (cash queue)', False),
     ('msg', 2, 3, 'Cash events Lambda reads it', False),
     ('work', 3, ['Balance check:', 'amount <= balance - reserved?', 'yes: reserved += amount', 'no: record the reason'], 'a'),
     ('msg', 3, 2, 'CashReserved or CashReservationFailed', True),
     ('msg', 2, 1, 'Orders events Lambda reads it', False),
     ('work', 1, ['Order becomes Pending', '(or Rejected with the reason);', 'saga AwaitingExecution'], 'o')])

# ---- Figure 3: debit on execution ----
svg3 = sequence(
    [(96, 'APX sync job'), (260, 'Orders DB|(saga + outbox)'), (450, 'SQS queues'), (624, 'Cash service')],
    [('work', 0, ['Executes each Pending', 'order at the fund NAV'], 'n'),
     ('msg', 0, 1, 'save the execution', False),
     ('work', 1, ['Order Executed; saga', 'CapturingCash; CaptureCash', 'in the outbox (one commit)'], 'n'),
     ('msg', 1, 2, 'send CaptureCash (cash queue)', False),
     ('msg', 2, 3, 'Cash events Lambda reads it', False),
     ('work', 3, ['Hold still Active? Debit:', 'reserved -= amount', 'ledger entry -amount', 'reservation Consumed'], 'a'),
     ('msg', 3, 2, 'CashCaptured (new balance)', True),
     ('msg', 2, 1, 'Orders events Lambda reads it', False),
     ('work', 1, ['Saga Completed; OrderOutcome', 'event asks Notify to send', 'the confirmation SMS'], 'o')])

# ---- Figure 4: saga states ----
c = [DEFS]
W, H = 120, 46
c.append(box(10, 20, W, H, 'ReservingCash', 'n'))
c.append(box(210, 20, W, H, 'AwaitingExecution', 'n'))
c.append(box(410, 20, W, H, 'CapturingCash', 'n'))
c.append(box(580, 20, 130, H, 'Completed', 'o'))
c.append(arrow(130, 43, 210, 43, 'reserved', 14, -8))
c.append(arrow(330, 43, 410, 43, 'executed', 14, -8))
c.append(arrow(530, 43, 580, 43, 'captured', 0, -8))
c.append(box(10, 150, W, H, 'Rejected', 'x'))
c.append(arrow(80, 66, 80, 150, 'no funds / no account', 6, 40))
c.append(box(290, 150, W, H, 'ReleasingCash', 'a'))
c.append(arrow(290, 66, 330, 150, 'cancelled', -62, 62))
c.append(arrow(470, 66, 420, 150, 'debit failed', 14, 52))
c.append(box(200, 260, W, H, 'Cancelled', 'x'))
c.append(box(390, 260, W, H, 'Compensated', 'x'))
c.append(arrow(330, 196, 290, 260, 'hold released', -92, 24))
c.append(arrow(400, 196, 450, 260, 'hold released', 8, 24))
c.append(box(580, 150, 130, H, 'NeedsAttention', 'x'))
c.append(box(10, 340, 700, 40, 'No reply from Cash within 2 minutes: the same command is sent again (up to 3 times). A lost reserve ends as Rejected|(and any hold is released); any other step ends as NeedsAttention for operations.', 's'))
svg4 = SVG_OPEN.format(h=392, body=''.join(c))

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Service communication')
BODY = open(os.path.join(HERE, 'service-communication.body.html'), encoding='utf-8').read()
for i, s in enumerate([svg1, svg2, svg3, svg4], 1):
    BODY = BODY.replace(f'@@SVG{i}@@', s)
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n'
open(os.path.join(HERE, 'service-communication.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
