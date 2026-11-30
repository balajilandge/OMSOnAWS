# Generates docs/src/warm-standby-cost.html (monthly cost of a warm-standby DR setup). Run: python docs/src/gen_warmcost.py
import contextlib
import io
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
with contextlib.redirect_stdout(io.StringIO()):
    import gen_costdoc as base   # today's bill model (same workload)

HOURS = 730
BASE = base.total
BASE_VAR = base.var
EXPRESS_HR = base.P['rds_hr']                    # db.t3.micro SQL Server Express (today)
SE_HR = 0.977                                    # db.m5.large SQL Server Standard, license included, single AZ (third-party price lists, unconfirmed)
GP2 = base.P['gp2']
EE_FACTOR = 2.0                                  # Enterprise per instance vs Standard: indicative only

express = HOURS * EXPRESS_HR
se = HOURS * SE_HR
st20 = 20 * GP2

dr_items = [  # DR-region pieces that exist in every warm-standby variant
    ('VPC interface endpoints (3, one AZ)', 'SQS, X-Ray, DynamoDB: 3 x 730 h x $0.01', 3 * HOURS * 0.01),
    ('AWS WAF in the DR region', 'web ACL $5 + 4 rules $4 (requests cost nothing while idle)', 9.0),
    ('Secrets Manager replicas', '9 x $0.40', 9 * 0.40),
    ('CloudWatch alarms', '20 x $0.10', 20 * 0.10),
    ('ECR, S3 copies of images and releases', '15 GB x $0.10 + 23 GB x $0.023 + replication transfer', 15 * 0.10 + 23 * 0.023 + 0.2),
    ('Route 53 and domain', 'hosted zone, 2 health checks, domain share', 3.0),
    ('Logs, traces and log-copy jobs', 'small, idle', 1.0),
    ('Lambda, API Gateway, SQS, DynamoDB, CloudFront, Fargate', 'deployed, no traffic, schedules paused: pay per use only', 0.0),
]
dr_other = sum(i[2] for i in dr_items)

A_rows = [
    ('Primary database: Express to Standard', f'db.m5.large Standard {HOURS} h x ${SE_HR} replaces Express ${express:.2f}', se - express),
    ('DR database (running standby)', f'db.m5.large Standard, single AZ: {HOURS} h x ${SE_HR}', se),
    ('DR database storage', '20 GB gp2 x $0.115', st20),
    ('Tracking instance (assumed small Express)', f'db.t3.micro {HOURS} h x ${EXPRESS_HR} + 20 GB', express + st20),
    ('Log backup copy to the DR region', 'about 6 GB a month stored and transferred', 0.5),
] + [(a, b, c) for a, b, c in dr_items]
A_total = sum(r[2] for r in A_rows)
Maz = se + st20           # Multi-AZ primary: second instance and second copy of storage
A_maz_total = A_total + Maz
EE_total = A_total + 2 * se * (EE_FACTOR - 1) - 0.0   # both instances at Enterprise price

BR = 12.0    # backup and restore (copies only), from the DR plan
PL = 52.0    # pilot light = copies + about $40
TOT = {
    'Today': BASE,
    'Backup and restore': BASE + BR,
    'Pilot light': BASE + PL,
    'Warm standby, Standard': BASE + A_total,
    'Warm standby, Standard + Multi-AZ': BASE + A_maz_total,
    'Warm standby, Enterprise replica (indicative)': BASE + EE_total,
}


def money(x):
    return f'${x:,.0f}' if x >= 100 else f'${x:,.2f}'


def chart():
    rows = list(TOT.items())
    mx = max(v for _, v in rows)
    c = []
    cols = ['#6b7280', '#1d4ed8', '#1d4ed8', '#c2410c', '#c2410c', '#b91c1c']
    for k, (n, v) in enumerate(rows):
        y = 12 + 38 * k
        w = 330 * v / mx
        c.append(f'<text x="272" y="{y + 17}" text-anchor="end" class="lb2">{n}</text>')
        c.append(f'<rect x="280" y="{y}" width="{max(w, 3):.1f}" height="24" rx="3" fill="{cols[k]}"/>')
        c.append(f'<text x="{288 + w:.1f}" y="{y + 17}" class="lb2" style="font-weight:700">{money(v)}</text>')
    h = 12 + 38 * len(rows)
    return f'<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" fill="#1d2433"><style>.lb2{{font-size:12px}}</style>{"".join(c)}</svg>'


def rows_html(rows):
    return ''.join(f'<tr><td><b>{a}</b></td><td>{b}</td><td style="text-align:right"><b>{money(c)}</b></td></tr>' for a, b, c in rows)


sens = []
for m in (0.5, 1, 2, 5):
    it, _ = base.model(mult=m)
    v = sum(i[3] for i in it if not i[4])
    sens.append((m, v))
sens_html = ''.join(f'<tr><td>{int(10000 * m):,} per day</td><td style="text-align:right">{money(A_total)}</td><td style="text-align:right">{money(v)}</td><td style="text-align:right"><b>{money(base.total + A_total + 0)}</b></td></tr>' for m, v in sens[:0])

BODY = f'''<div class="cover">
  <h1>Warm standby: what it adds to the monthly bill</h1>
  <div class="sub">Cost of running a second, always-on copy of the OMS in another region, for 100 registrations and 10,000 orders a day</div>
  <div class="meta">
    <div>Today<b>about {money(BASE)} / month</b></div>
    <div>Warm standby adds<b>about {money(A_total)}</b></div>
    <div>New total<b>about {money(BASE + A_total)}</b></div>
    <div>Main driver<b>SQL Server licence</b></div>
  </div>
</div>

<div class="callout"><b>Read this as an estimate.</b> Warm standby is mostly a database decision. SQL Server Express (what runs today) cannot feed a live standby, so a warm standby needs a paid SQL Server edition on both sides. That licence, not the extra AWS services, is almost all of the cost. The SQL Server prices come from third-party price summaries and are not confirmed against AWS (section 6).</div>

<h2>1. Summary</h2>
<figure>{chart()}<figcaption>Figure 1. Estimated total monthly bill for each disaster recovery level, same workload (list prices, us-east-1 plus the DR region).</figcaption></figure>
<table>
  <tr><th style="width:30%">Level</th><th style="width:14%;text-align:right">Extra per month</th><th style="width:14%;text-align:right">Total</th><th>Region-loss recovery (estimate)</th></tr>
  <tr><td>Today (no copy elsewhere)</td><td style="text-align:right">$0</td><td style="text-align:right">{money(BASE)}</td><td>No data copy: the data would be lost.</td></tr>
  <tr><td>Backup and restore</td><td style="text-align:right">about {money(BR)}</td><td style="text-align:right">{money(BASE + BR)}</td><td>about 4 hours, up to 15 minutes of data lost</td></tr>
  <tr><td>Pilot light</td><td style="text-align:right">about {money(PL)}</td><td style="text-align:right">{money(BASE + PL)}</td><td>about 2 hours, up to 15 minutes of data lost</td></tr>
  <tr><td><b>Warm standby (Standard edition)</b></td><td style="text-align:right"><b>about {money(A_total)}</b></td><td style="text-align:right"><b>{money(BASE + A_total)}</b></td><td>about 30 to 60 minutes, a few minutes of data lost</td></tr>
  <tr><td>Warm standby + Multi-AZ primary</td><td style="text-align:right">about {money(A_maz_total)}</td><td style="text-align:right">{money(BASE + A_maz_total)}</td><td>as above, and an AZ failure is also handled automatically</td></tr>
  <tr><td>Warm standby, Enterprise replica</td><td style="text-align:right">about {money(EE_total)} (indicative)</td><td style="text-align:right">{money(BASE + EE_total)}</td><td>about 15 to 30 minutes, seconds of data lost</td></tr>
</table>
<p>In plain terms: a warm standby costs roughly <b>{(BASE + A_total) / BASE:.0f} times today's bill</b>. The standby adds about {money(dr_other)} for the services around the database, and about {money(A_total - dr_other)} for the two SQL Server Standard databases and their small helpers.</p>

<h2 class="pb">2. What warm standby means for this system</h2>
<ul>
  <li><b>A second copy that is already running</b> in another region: the same stack (Lambdas, API, queues, portals, alarms) deployed and kept ready but with its job schedules paused, plus a database that is kept up to date continuously. On a failover you promote the database and switch the domain.</li>
  <li><b>The database is the hard part.</b> The data lives in four SQL Server databases. SQL Server Express supports neither Multi-AZ nor replicas. AWS documents two ways to keep a live standby in another region:
    <ul>
      <li><b>Standard edition with transaction-log shipping:</b> RDS exposes the transaction log backups, which are copied to the other region and applied to a standby instance that runs all the time. AWS says this gives the lowest recovery-point objective for Standard edition; the sample design uses a production instance, a DR instance and a small tracking instance, and the DR instance can be single-AZ to save cost.</li>
      <li><b>Enterprise edition with a cross-region read replica:</b> simpler and faster, and much more expensive.</li>
    </ul></li>
  <li><b>Everything else is cheap to keep warm.</b> Lambda, API Gateway, SQS, DynamoDB, CloudFront and Fargate charge only when used, so a standby stack with no traffic costs almost nothing. The always-on items are the three network endpoints, the firewall, the secret replicas and the alarms.</li>
  <li><b>It also needs the primary database to change edition</b> (Express to Standard), which means a planned migration with a short outage. As a side effect the 10 GB per database limit of Express goes away.</li>
</ul>

<h2>3. Cost by component: warm standby on Standard edition</h2>
<table>
  <tr><th style="width:31%">Item</th><th>Calculation</th><th style="width:13%;text-align:right">Monthly</th></tr>
  {rows_html(A_rows)}
  <tr><td><b>Total added</b></td><td></td><td style="text-align:right"><b>{money(A_total)}</b></td></tr>
</table>
<table>
  <tr><th style="width:31%">Variant</th><th>What changes</th><th style="width:13%;text-align:right">Added in total</th></tr>
  <tr><td><b>Standard, single-AZ primary</b></td><td>the table above</td><td style="text-align:right"><b>{money(A_total)}</b></td></tr>
  <tr><td>Standard + Multi-AZ primary</td><td>a second primary instance in another AZ ({money(se)}) and its storage; assumes Multi-AZ costs twice the single-AZ price</td><td style="text-align:right">{money(A_maz_total)}</td></tr>
  <tr><td>Enterprise with read replica (indicative)</td><td>both instances priced at about {EE_FACTOR:.0f} times the Standard rate; Enterprise price not verified, get a quote</td><td style="text-align:right">{money(EE_total)}</td></tr>
</table>

<h2 class="pb">4. How the workload changes it</h2>
<p>The standby is a fixed cost. It barely moves with volume: the only part that grows is the log copy (a few GB a month at 10,000 orders a day, a few cents per GB). What does move with volume is the bill after a failover, when the DR region carries the whole workload and costs the same as the primary region does today.</p>
<table>
  <tr><th>Orders per day</th><th style="text-align:right">Standby added (fixed)</th><th style="text-align:right">Primary region today (variable part only)</th><th style="text-align:right">Total in normal times</th></tr>
  {''.join(f'<tr><td>{int(10000 * m):,}</td><td style="text-align:right">{money(A_total)}</td><td style="text-align:right">{money(v)}</td><td style="text-align:right"><b>{money(base.model(mult=m)[0] and sum(i[3] for i in base.model(mult=m)[0]) + A_total)}</b></td></tr>' for m, v in sens)}
</table>
<p>Two volume effects to watch. First, db.m5.large is the smallest Standard instance I assumed; at several times the current volume a larger instance (about twice the price per size step) will be needed on <b>both</b> sides, which doubles the main cost. Second, during a failover you pay for two regions for as long as both run (the failed region is usually idle).</p>

<h2>5. Is it worth it?</h2>
<ul>
  <li><b>For about {money(A_total)} more a month</b> recovery drops from hours to under an hour, and data loss from minutes to a few minutes. Against orders worth money, the question is the cost of an hour of downtime and of 15 minutes of lost orders, compared with about {money(A_total - BR)} a month more than backup and restore.</li>
  <li><b>The cheaper step is the pilot light</b> (about {money(PL)} extra): about 2 hours of recovery for under a tenth of the warm standby cost. Many systems of this size stop there.</li>
  <li><b>If you want warm standby without paying SQL Server licences,</b> the long-term answer is a different database engine (for example Aurora PostgreSQL with a global database, which replicates across regions in seconds). That is a migration project, not a configuration change, and is not priced here.</li>
  <li><b>An alternative for the licence cost:</b> run Standard in the DR region only after a disaster (restore on demand) and keep Express in normal times. That is the pilot light, and it does not need the edition change.</li>
</ul>

<h2 class="pb">6. Assumptions and how sure the numbers are</h2>
<table>
  <tr><th style="width:36%">Price used</th><th>Confidence</th></tr>
  <tr><td>SQL Server Standard, db.m5.large, single AZ, licence included: ${SE_HR} per hour ({money(se)} a month)</td><td><b>Not confirmed.</b> Several third-party price lists agree on $0.977, but I could not read AWS's own page. Check the <a href="https://aws.amazon.com/rds/sqlserver/pricing/">RDS SQL Server pricing page</a>. Every $0.10 per hour of difference changes the total by about $146 (two instances).</td></tr>
  <tr><td>Multi-AZ at twice the single-AZ price</td><td>Standard rule of thumb for RDS; confirm for SQL Server.</td></tr>
  <tr><td>Smallest usable Standard instance is db.m5.large</td><td>Assumption. A smaller class would lower the cost; I could not verify which smaller classes allow Standard edition.</td></tr>
  <tr><td>Tracking instance is a small Express instance</td><td>Assumption from the AWS design (it names a tracking instance but I did not read its sizing). Adds about {money(express + st20)}.</td></tr>
  <tr><td>Enterprise at about twice the Standard rate</td><td>Indicative only; no price found. Ask AWS or use the Pricing Calculator.</td></tr>
  <tr><td>Cross-region copy, S3, ECR, endpoints, WAF, Secrets Manager, Route 53, alarms</td><td>Same unit prices as the monthly cost estimate (see that document).</td></tr>
  <tr><td>Not included</td><td>The one-off cost of migrating Express to Standard and building the failover, engineering time for drills, SQL Server licences you might bring yourself, tax and support plans, and SMS charges.</td></tr>
</table>
<p class="small">Design facts from the AWS guidance on <a href="https://docs.aws.amazon.com/prescriptive-guidance/latest/dr-standard-edition-amazon-rds/native-transaction-log-backup.html">native transaction log backup replication</a> and the AWS database blog on <a href="https://aws.amazon.com/blogs/database/implement-amazon-rds-for-sql-server-standard-edition-cross-region-disaster-recovery-using-access-to-transaction-log-backups-feature">Standard edition cross-region disaster recovery</a>; I read search summaries of these pages, not the full text. The baseline of {money(BASE)} comes from <code>OMS-AWS-Monthly-Cost-Estimate.pdf</code>; the recovery plan is in <code>OMS-Disaster-Recovery-Plan.pdf</code>. Regenerate with <code>python docs/src/gen_warmcost.py</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Warm standby monthly cost')
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n  td, th { vertical-align: top; }\n'
open(os.path.join(HERE, 'warm-standby-cost.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
print(f'base {BASE:.2f}  warm A {A_total:.2f}  A+MAZ {A_maz_total:.2f}  EE {EE_total:.2f}  dr_other {dr_other:.2f}')
for r in A_rows:
    print(f'{r[0]:55s} {r[2]:9.2f}')
