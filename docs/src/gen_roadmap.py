# Generates docs/src/cost-roadmap.html (infrastructure roadmap that cuts the cost of the DR plan). Run: python docs/src/gen_roadmap.py
import contextlib
import io
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
with contextlib.redirect_stdout(io.StringIO()):
    import gen_warmcost as w
    base = w.base

H = 730
BASE = w.BASE
WARM_SE = BASE + w.A_total                        # warm standby on SQL Server Standard (the DR cost document)
EXPRESS_DB = sum(i[3] for i in base.items_nb if i[0] in ('RDS SQL Server Express', 'RDS storage and snapshots'))
lam_far = sum(i[3] for i in base.items_nb if i[0].startswith('Lambda') or i[0] == 'ECS Fargate')

# prices (us-east-1, from memory, unconfirmed)
PG_S, PG_M = 0.032, 0.065         # RDS PostgreSQL db.t4g.small / medium, per hour
GP3 = 0.115
ACU, ACU_MIN = 0.12, 0.5          # Aurora Serverless v2
RI = 0.30                         # reserved instance discount, 1 year no upfront (assumed)

# quick wins
q_gw = 0.01 * H                   # DynamoDB gateway endpoint is free; interface endpoint costs 730 x $0.01 per region
q_sec = 6 * 0.40                  # six non-rotating secrets to Parameter Store (standard tier, free), per region
q_arm = 0.20 * lam_far            # Graviton / arm64 about 20% cheaper per GB-second (primary region)
q_pri = q_gw + q_sec + q_arm
q_dr = q_gw + q_sec
quick = [
    ('Gateway endpoint for DynamoDB instead of an interface endpoint', 'The gateway type is free; the interface type costs $0.01 an hour. Saved in each region.', q_gw),
    ('Config values to Parameter Store (standard tier)', 'Keep Secrets Manager only for secrets that rotate (database passwords). Six secrets saved per region.', q_sec),
    ('Lambda and Fargate on Graviton (arm64)', 'About 20% less per GB-second. Needs arm64 builds in the pipeline.', q_arm),
    ('Purge old outbox, inbox and saga rows', 'No clean-up job exists today. Keeps Express under its 10 GB limit and the database small. Saves no money by itself; it avoids a paid edition for longer.', 0.0),
    ('Lifecycle rules on ECR and S3 copies', 'Keep the last N images and releases only. Cents, but it also keeps DR copies small.', 0.5),
]
quick_total_pri = q_pri + 0.5

# database path on PostgreSQL
pg_inst = PG_S * H
pg_st = 20 * GP3
pg_one = pg_inst + pg_st
pg_backup = 1.0
pg_xfer = 1.0                                     # cross-region replication traffic, a few GB
pg_primary_only = BASE - q_pri - EXPRESS_DB + pg_one + pg_backup
dr_other_after = w.dr_other - q_dr
pg_warm = pg_primary_only + pg_one + pg_xfer + dr_other_after
pg_warm_ri = pg_warm - RI * 2 * pg_inst
pg_maz = pg_warm + pg_one
pg_med = pg_warm + 2 * (PG_M - PG_S) * H
au_one = ACU_MIN * ACU * H + 20 * 0.10 + 2.5      # min capacity, storage, I/O
pg_aurora = pg_primary_only - pg_one - pg_backup + au_one + au_one + pg_xfer + dr_other_after + 2.0
pilot = BASE + w.PL - q_pri - q_dr                # pilot light on Express, after quick wins
now_quick = BASE - q_pri

STAGES = [
    ('Today', BASE, '#6b7280'),
    ('After quick wins', now_quick, '#1d4ed8'),
    ('Pilot light on Express', pilot, '#1d4ed8'),
    ('PostgreSQL, no DR yet', pg_primary_only, '#0f766e'),
    ('Warm standby on PostgreSQL', pg_warm, '#0f766e'),
    ('Same, with reserved instances', pg_warm_ri, '#0f766e'),
    ('Warm standby on SQL Server Standard', WARM_SE, '#b91c1c'),
]


def money(x):
    return f'${x:,.0f}' if x >= 100 else f'${x:,.2f}'


def chart():
    mx = max(v for _, v, _ in STAGES)
    c = []
    for k, (n, v, col) in enumerate(STAGES):
        y = 10 + 36 * k
        wd = 320 * v / mx
        c.append(f'<text x="262" y="{y + 16}" text-anchor="end" class="lb2">{n}</text>')
        c.append(f'<rect x="270" y="{y}" width="{max(wd, 3):.1f}" height="22" rx="3" fill="{col}"/>')
        c.append(f'<text x="{278 + wd:.1f}" y="{y + 16}" class="lb2" style="font-weight:700">{money(v)}</text>')
    h = 10 + 36 * len(STAGES)
    return f'<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" fill="#1d2433"><style>.lb2{{font-size:12px}}</style>{"".join(c)}</svg>'


MONTHS = ['Dec', 'Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov']
PHASES = [  # name, start month index (0-based), length, colour
    ('0  Quick wins', 0, 1, '#1d4ed8'),
    ('1  Pilot light on Express', 0, 3, '#1d4ed8'),
    ('2  PostgreSQL proof', 1, 3, '#0f766e'),
    ('3  Migrate service by service', 4, 3, '#0f766e'),
    ('4  Warm standby on PostgreSQL', 6, 3, '#0f766e'),
    ('5  Optimise and review', 8, 4, '#7c3aed'),
]


def gantt():
    x0, cw = 230, 40
    c = []
    for i, m in enumerate(MONTHS):
        c.append(f'<text x="{x0 + i * cw + cw / 2}" y="14" text-anchor="middle" class="lb2" style="fill:#5b6475">{m}</text>')
        c.append(f'<line x1="{x0 + i * cw}" y1="22" x2="{x0 + i * cw}" y2="{22 + 32 * len(PHASES)}" stroke="#e5e7eb"/>')
    c.append(f'<line x1="{x0 + 12 * cw}" y1="22" x2="{x0 + 12 * cw}" y2="{22 + 32 * len(PHASES)}" stroke="#e5e7eb"/>')
    for k, (n, s, ln, col) in enumerate(PHASES):
        y = 28 + 32 * k
        c.append(f'<text x="{x0 - 8}" y="{y + 15}" text-anchor="end" class="lb2">{n}</text>')
        c.append(f'<rect x="{x0 + s * cw + 2}" y="{y}" width="{ln * cw - 4}" height="22" rx="4" fill="{col}"/>')
    h = 30 + 32 * len(PHASES)
    return f'<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" fill="#1d2433"><style>.lb2{{font-size:12px}}</style>{"".join(c)}</svg>'


def qrows():
    return ''.join(f'<tr><td><b>{a}</b></td><td>{b}</td><td style="text-align:right"><b>{money(c) if c else "-"}</b></td></tr>' for a, b, c in quick)


LIC = w.A_rows[0][2] + w.A_rows[1][2]
MID = w.A_rows[2][2] + w.A_rows[3][2] + w.A_rows[4][2]

BODY = f'''<div class="cover">
  <h1>Infrastructure roadmap: the same DR plan for much less</h1>
  <div class="sub">How to keep the warm-standby recovery targets of the OMS while cutting the monthly cost, step by step (planning from December 2026)</div>
  <div class="meta">
    <div>Warm standby on SQL Server<b>about {money(WARM_SE)} / month</b></div>
    <div>Same plan, after this roadmap<b>about {money(pg_warm)} / month</b></div>
    <div>Saving<b>about {money(WARM_SE - pg_warm)} / month</b></div>
    <div>Main change<b>SQL Server to PostgreSQL</b></div>
  </div>
</div>

<div class="callout"><b>The idea in one paragraph.</b> The disaster recovery plan (a second, always-on copy in another region, recovery in under an hour, a few minutes of data lost) does not need to change. What makes it expensive is the database: SQL Server Express cannot feed a standby, so the plan needs two SQL Server Standard instances, about {money(LIC)} of the {money(w.A_total)} it adds. The application reaches its data only through EF Core with no stored procedures, so the database engine can be swapped. On PostgreSQL the same standby costs about {money(pg_warm - BASE)} more than today, not {money(w.A_total)}. All prices are estimates, and the PostgreSQL ones come from memory and are unconfirmed (section 7).</div>

<h2>1. Summary</h2>
<figure>{chart()}<figcaption>Figure 1. Estimated monthly bill after each step (100 registrations and 10,000 orders a day). Grey is today, blue is on SQL Server Express, green is on PostgreSQL, red is the SQL Server Standard warm standby from the earlier cost document.</figcaption></figure>
<ul>
  <li><b>Step 1, now:</b> small clean-ups save about {money(quick_total_pri)} a month and cost a few days.</li>
  <li><b>Step 2, first protection:</b> a pilot light on today's Express database for about {money(w.PL)} extra a month. It covers a region loss in about 2 hours while the larger work is done. Skipping the warm standby on SQL Server avoids paying about {money(w.A_total)} a month in the meantime.</li>
  <li><b>Step 3, the big one:</b> move the four databases from SQL Server to PostgreSQL (RDS), then run a cross-region read replica as the standby. Estimated {money(pg_warm)} a month for a warm standby, about {WARM_SE / pg_warm:.0f} times cheaper than {money(WARM_SE)}. That is about {money((WARM_SE - pg_warm) * 12)} a year.</li>
  <li><b>Step 4, later:</b> reserved instances once sizes are proven, and a review of Aurora, the DR region choice and the Saudi region.</li>
</ul>
<p><b>Honest comparison.</b> The saving is measured against a warm standby on SQL Server Standard. Against the pilot light the warm standby on PostgreSQL costs about {money(pg_warm - pilot)} more a month and in return gives roughly 30 to 60 minutes of recovery instead of about 2 hours, and a few minutes of data loss instead of up to 15. Whether that is worth it is the business decision already listed in the DR plan.</p>

<h2 class="pb">2. Where the DR money goes today</h2>
<table>
  <tr><th style="width:56%">Part of the warm standby (SQL Server Standard)</th><th style="text-align:right">Monthly</th><th style="text-align:right">Share</th></tr>
  <tr><td>Two SQL Server Standard instances (primary upgrade + DR standby)</td><td style="text-align:right">{money(LIC)}</td><td style="text-align:right">{100 * LIC / w.A_total:.0f}%</td></tr>
  <tr><td>Storage, helper instance, log copy</td><td style="text-align:right">{money(MID)}</td><td style="text-align:right">{100 * MID / w.A_total:.0f}%</td></tr>
  <tr><td>Everything else in the DR region (endpoints, firewall, secrets, alarms, copies, DNS)</td><td style="text-align:right">{money(w.dr_other)}</td><td style="text-align:right">{100 * w.dr_other / w.A_total:.0f}%</td></tr>
</table>
<p>So the order of the roadmap follows the money: remove the SQL Server licence first, tidy the rest after. The tidy-ups are worth doing but are only a few percent of the problem.</p>

<h2>3. The roadmap</h2>
<figure>{gantt()}<figcaption>Figure 2. Suggested sequence over twelve months. Phases overlap on purpose: the pilot light protects the system while the migration is built and tested. Durations are estimates for one or two engineers.</figcaption></figure>
<table>
  <tr><th style="width:24%">Phase</th><th>What is done</th><th style="width:22%">Done when</th></tr>
  <tr><td><b>0. Quick wins</b><br>month 1</td><td>The five clean-ups in section 4. Also turn on the budget alert and set the alarm email, so cost and failures are seen.</td><td>Bill drops by about {money(q_pri)}; outbox purge job live.</td></tr>
  <tr><td><b>1. Pilot light on Express</b><br>months 1 to 3</td><td>Build the pilot light phases of the DR plan: cross-region copies of backups, images and releases, a stack template deployable in the DR region, runbook, first drill.</td><td>A drill restores service in the DR region and the measured time is written down.</td></tr>
  <tr><td><b>2. PostgreSQL proof</b><br>months 2 to 4</td><td>Switch the EF Core provider, rewrite the 25 SQL scripts and the DACPAC-based <code>db-deploy</code> job for PostgreSQL, fix SQL Server specific code (the provider setup in three places and error-number checks), run the full test suite on PostgreSQL in CI, load test with 10,000 orders a day.</td><td>All tests green on PostgreSQL; load test within today's response times.</td></tr>
  <tr><td><b>3. Migrate service by service</b><br>months 5 to 7</td><td>Move one database at a time (suggest Auth, then Kyc, then Orders, then Cash last because it holds balances). Copy data with AWS DMS or a one-off export, reconcile counts and balances, cut over in a quiet window, keep SQL Server for two weeks as the way back, then remove it.</td><td>All four databases on PostgreSQL; SQL Server instance deleted after the rollback window.</td></tr>
  <tr><td><b>4. Warm standby on PostgreSQL</b><br>months 7 to 9</td><td>Add a cross-region read replica per database (or one instance holding all four), deploy the stack in the DR region with schedules paused, add the failover switch and the health checks, drill the failover and the return.</td><td>Failover drill meets the target; cost matches section 5.</td></tr>
  <tr><td><b>5. Optimise and review</b><br>months 9 to 12</td><td>Reserved instances once sizes are stable, right-size from real metrics, review Aurora, review the DR region choice (Saudi region), review WAF block mode and the cost of X-Ray sampling.</td><td>Bill reviewed against this document; next roadmap written.</td></tr>
</table>

<h2 class="pb">4. The upgrades in detail</h2>
<h3>4.1 Quick wins (phase 0)</h3>
<table>
  <tr><th style="width:34%">Upgrade</th><th>Detail</th><th style="width:13%;text-align:right">Saves / month</th></tr>
  {qrows()}
  <tr><td><b>Total, primary region</b></td><td>The first two items repeat in the DR region later ({money(q_dr)} saved there)</td><td style="text-align:right"><b>{money(quick_total_pri)}</b></td></tr>
</table>

<h3>4.2 SQL Server to PostgreSQL (phases 2 to 4)</h3>
<ul>
  <li><b>Why it is realistic here.</b> The application talks to the database through EF Core only; there are no stored procedures. In the code the SQL Server specific places are the provider setup in three places (the shared service defaults, the jobs host and <code>db-deploy</code>) and the SqlClient use in the base DbContext. The schema lives in 25 SQL scripts in four SQL projects and is published by a DACPAC step, which is the part that must be rebuilt (for example EF Core migrations or a PostgreSQL migration tool, run by the same <code>db-deploy</code> job).</li>
  <li><b>What it gives.</b> No licence fee at all, a cross-region read replica on every instance size, simple promotion on failover, no 10 GB database limit, and Graviton instances for the lowest price.</li>
  <li><b>What it costs.</b> A one-off project, roughly 8 to 12 person-weeks (estimate, not measured), a short outage per database at cutover, and AWS DMS or export costs of a few dollars to tens of dollars. The earlier DR document names this as the long-term way out of the licence cost; this roadmap makes it the main step.</li>
  <li><b>Biggest risks.</b> Behaviour differences between the engines (case-sensitive text comparison, date and time handling, decimal precision for money), and migrating Cash balances. Mitigation: reconcile every balance and order count before and after, keep the old database for two weeks, and migrate Cash last.</li>
</ul>

<h3>4.3 Database choices after the move</h3>
<table>
  <tr><th style="width:34%">Option</th><th>Standby behaviour</th><th style="width:14%;text-align:right">Warm standby total</th></tr>
  <tr><td><b>RDS PostgreSQL db.t4g.small + cross-region replica (recommended start)</b></td><td>Replica is promoted on failover; a replica lags the primary by a short time, with no guaranteed figure.</td><td style="text-align:right"><b>{money(pg_warm)}</b></td></tr>
  <tr><td>Same with db.t4g.medium (twice the memory)</td><td>Choose this if load tests show memory pressure on small.</td><td style="text-align:right">{money(pg_med)}</td></tr>
  <tr><td>Same, with Multi-AZ on the primary</td><td>Also covers a single AZ failure automatically.</td><td style="text-align:right">{money(pg_maz)}</td></tr>
  <tr><td>Aurora PostgreSQL Serverless v2, global database</td><td>Replication in about a second and faster failover, but a small database costs more because of the {ACU_MIN} ACU minimum.</td><td style="text-align:right">{money(pg_aurora)}</td></tr>
  <tr><td>RDS option with reserved instances (1 year, no upfront)</td><td>About {RI * 100:.0f}% off the two instances; only once sizes are proven.</td><td style="text-align:right">{money(pg_warm_ri)}</td></tr>
</table>

<h2>5. Cost after each step</h2>
<table>
  <tr><th style="width:36%">Stage</th><th>What is in it</th><th style="width:13%;text-align:right">Monthly total</th></tr>
  <tr><td>Today</td><td>current setup, no copy elsewhere</td><td style="text-align:right">{money(BASE)}</td></tr>
  <tr><td>After quick wins</td><td>phase 0</td><td style="text-align:right">{money(now_quick)}</td></tr>
  <tr><td>Pilot light on Express</td><td>phases 0 and 1 (DR copies, stack ready to deploy)</td><td style="text-align:right">{money(pilot)}</td></tr>
  <tr><td>PostgreSQL, no DR region yet</td><td>phase 3 finished, Express database removed</td><td style="text-align:right">{money(pg_primary_only)}</td></tr>
  <tr><td><b>Warm standby on PostgreSQL</b></td><td>phase 4: replica, DR stack, endpoints, firewall, alarms</td><td style="text-align:right"><b>{money(pg_warm)}</b></td></tr>
  <tr><td>With reserved instances</td><td>phase 5</td><td style="text-align:right">{money(pg_warm_ri)}</td></tr>
  <tr><td>For comparison: warm standby on SQL Server Standard</td><td>earlier document</td><td style="text-align:right">{money(WARM_SE)}</td></tr>
</table>
<p>The pilot light is a temporary stage: when the warm standby on PostgreSQL is live, it replaces the pilot light copies. The standby is a fixed cost, so volume changes the figures only slightly (see the warm standby cost document); at several times the current volume use db.t4g.medium or larger on both sides.</p>

<h2 class="pb">6. What must stay the same</h2>
<ul>
  <li><b>The recovery targets.</b> Re-measure them after every database change: a drill after the cutover (phase 3) and another after the standby is live (phase 4). The times in this document are estimates until a drill measures them.</li>
  <li><b>Tenant separation.</b> ALC and ARC keep separate data and separate domains; the standby must follow the same split.</li>
  <li><b>Data residency.</b> The tenants are Saudi financial institutions. Decide the DR region with them before phase 4. The AWS Saudi region was announced for December 2026; confirm that it is open, and which services (RDS cross-region replication, CloudFront, WAF) it supports, before planning on it.</li>
  <li><b>Money correctness.</b> Cash balances are the highest risk in the migration. Do not cut Cash over without a full balance reconciliation and a tested way back.</li>
  <li><b>Keep the documents current.</b> Each phase updates the README, the architecture diagrams and the PDFs, as for every change to this repository.</li>
</ul>

<h2>7. Assumptions and confidence</h2>
<table>
  <tr><th style="width:38%">Number used</th><th>Confidence</th></tr>
  <tr><td>RDS PostgreSQL db.t4g.small ${PG_S}/h, db.t4g.medium ${PG_M}/h, gp3 $0.115 per GB-month</td><td><b>Unconfirmed;</b> recalled from the public price list, not re-checked. Verify on the <a href="https://aws.amazon.com/rds/postgresql/pricing/">RDS for PostgreSQL pricing page</a>.</td></tr>
  <tr><td>Aurora Serverless v2 ${ACU} per ACU-hour, {ACU_MIN} ACU minimum, I/O and storage rough</td><td>Unconfirmed; the I/O part depends on real traffic.</td></tr>
  <tr><td>Reserved instance discount {RI * 100:.0f}% for 1 year, no upfront</td><td>Assumption; the real figure depends on the instance class.</td></tr>
  <tr><td>Graviton saves 20% on Lambda and Fargate; the gateway endpoint for DynamoDB is free</td><td>Well known AWS behaviour; the Lambda and Fargate figures are small either way.</td></tr>
  <tr><td>Cross-region replica traffic about $1 a month</td><td>Assumption from the small data volume; a few GB a month at $0.02 per GB.</td></tr>
  <tr><td>Migration effort 8 to 12 person-weeks</td><td>Rough estimate from the size of the code base; the proof in phase 2 gives a real figure.</td></tr>
  <tr><td>Everything else (Lambda, API Gateway, CloudFront, WAF, SQS and the rest)</td><td>As in the monthly cost estimate and the warm standby cost document.</td></tr>
  <tr><td>Not included</td><td>Engineering time, tax, support plans, SMS charges and any Bedrock use.</td></tr>
</table>
<p class="small">Related documents: <code>OMS-AWS-Monthly-Cost-Estimate.pdf</code> (today's bill), <code>OMS-Disaster-Recovery-Plan.pdf</code> (the plan and runbook), <code>OMS-Warm-Standby-Monthly-Cost.pdf</code> (the SQL Server warm standby this roadmap replaces). Regenerate with <code>python docs/src/gen_roadmap.py</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Infrastructure cost roadmap')
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n  td, th { vertical-align: top; }\n'
open(os.path.join(HERE, 'cost-roadmap.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
for n, v, _ in STAGES:
    print(f'{n:40s} {v:9.2f}')
print(f'aurora {pg_aurora:.2f} maz {pg_maz:.2f} med {pg_med:.2f} quick {quick_total_pri:.2f}')
