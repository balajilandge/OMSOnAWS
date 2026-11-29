# Generates docs/src/aws-cost-estimate.html (monthly AWS bill estimate with charts). Run: python docs/src/gen_costdoc.py
# All prices are us-east-1 on-demand list prices; edit PRICE / WORKLOAD below and re-run to change the estimate.
import os
HERE = os.path.dirname(os.path.abspath(__file__))

HOURS = 730
WORKLOAD = dict(orders_day=10000, fund_share=0.5, regs_day=100, days=30)
ASSUME = dict(
    api_calls_fund=12, api_calls_cash=8, api_calls_reg=30, api_extra=0.10,   # API calls per fund order, per cash request, per registration; back office + chat
    orders_per_session=3, static_req_per_session=40, mb_per_session=0.5, api_kb=3,
    lambda_ms=150, events_ms=150, sweep_ms=500,
    msgs_fund=5, msgs_cash=1, msgs_reg=8, sqs_req_per_msg=3,
    posts_fund=2, posts_cash=2, posts_reg=10, fail_share=0.02,
    log_kb_per_invocation=1.0, releases_per_month=15,
)
P = dict(
    lambda_req=0.20, lambda_gbs=0.0000166667, apigw=1.00, sqs=0.40, cf_req=1.00, cf_gb=0.085, cf_fn=0.10,
    waf_acl=5.0, waf_rule=1.0, waf_req=0.60, ddb_wru=0.625, rds_hr=0.022, gp2=0.115, snap=0.095,
    ep_hr=0.01, ep_gb=0.01, ipv4_hr=0.005, nano_hr=0.0052, gp3=0.08,
    fg_vcpu=0.04048, fg_gb=0.004445, ecr=0.10, s3=0.023, secret=0.40, alarm=0.10, log_in=0.50, log_store=0.03, xray=5.0,
)


def model(mult=1.0, bastion=True):
    w, a = WORKLOAD, ASSUME
    orders = w['orders_day'] * w['days'] * mult
    fund, cash = orders * w['fund_share'], orders * (1 - w['fund_share'])
    regs = w['regs_day'] * w['days'] * mult
    api = (fund * a['api_calls_fund'] + cash * a['api_calls_cash'] + regs * a['api_calls_reg']) * (1 + a['api_extra'])
    sessions = orders / a['orders_per_session']
    static = sessions * a['static_req_per_session']
    https = api + static
    cf_gb = sessions * a['mb_per_session'] / 1024 + api * a['api_kb'] / 1024 / 1024
    msgs = fund * a['msgs_fund'] + cash * a['msgs_cash'] + regs * a['msgs_reg']
    sweeps = 4 * (w['days'] * 24 * 12)
    gbs_api = api * a['lambda_ms'] / 1000 * 1.0
    gbs_ev = msgs * a['events_ms'] / 1000 * 1.0 + sweeps * a['sweep_ms'] / 1000 * 1.0
    inv = api + msgs + sweeps
    traces = fund * a['posts_fund'] + cash * a['posts_cash'] + regs * a['posts_reg'] + api * a['fail_share'] + msgs + 3000 * mult
    log_gb = inv * a['log_kb_per_invocation'] / 1024 / 1024
    runs_hr = (w['days'] * 48 * 1 / 60 + w['days'] * 48 / 60 + w['days'] * 24 * 2 / 60) * max(1.0, mult ** 0.5)   # deposits, withdrawals (1 min), apx (2 min)
    fg_rate = 0.25 * P['fg_vcpu'] + 0.5 * P['fg_gb']
    dbd_hr = a['releases_per_month'] * 10 / 60
    dbd_rate = 2 * P['fg_vcpu'] + 4 * P['fg_gb']
    ep_gb = (api * 3 + msgs * 3) * 1.5 / 1024 / 1024

    items = []   # (group, service, calculation, monthly, fixed?, free allowance in $)

    def add(service, calc, cost, fixed, free=0.0):
        items.append((service, calc, None, round(cost, 2), fixed, round(free, 2)))

    add('RDS SQL Server Express', f'db.t3.micro, single AZ: {HOURS} h x ${P["rds_hr"]}', HOURS * P['rds_hr'], True)
    add('RDS storage and snapshots', f'20 GB gp2 x ${P["gp2"]} + 3 pre-deploy snapshots (about 10 GB each) x ${P["snap"]}', 20 * P['gp2'] + 3 * 10 * P['snap'], True)
    add('VPC interface endpoints (3)', f'SQS, X-Ray, DynamoDB: 3 x {HOURS} h x ${P["ep_hr"]} + {ep_gb:.1f} GB processed', 3 * HOURS * P['ep_hr'] + ep_gb * P['ep_gb'], True)
    add('Public IPv4 addresses', f'bastion {HOURS} h x ${P["ipv4_hr"]}' + ('' if bastion else ' (bastion off)') + f' + job tasks {runs_hr:.0f} h', (HOURS * P['ipv4_hr'] if bastion else 0) + runs_hr * P['ipv4_hr'], True)
    add('Bastion EC2 (optional)', f't3.nano {HOURS} h x ${P["nano_hr"]} + 8 GB EBS' if bastion else 'switched off (BastionState = Disabled)', (HOURS * P['nano_hr'] + 8 * P['gp3']) if bastion else 0, True)
    add('AWS WAF', f'web ACL $5 + 4 rules/groups $4 + {https / 1e6:.1f} M requests x ${P["waf_req"]}/M', P['waf_acl'] + 4 * P['waf_rule'] + https / 1e6 * P['waf_req'], False)
    add('Amazon CloudFront', f'{https / 1e6:.1f} M HTTPS requests + {cf_gb:.0f} GB out + {static / 1e6:.1f} M function runs', https / 1e6 * P['cf_req'] + cf_gb * P['cf_gb'] + static / 1e6 * P['cf_fn'], False,
        min(https / 1e6, 10) * P['cf_req'] + min(cf_gb, 1024) * P['cf_gb'] + min(static / 1e6, 2) * P['cf_fn'])
    add('Lambda: API functions', f'{api / 1e6:.2f} M calls x ${P["lambda_req"]}/M + {gbs_api / 1e3:.0f} k GB-s ({ASSUME["lambda_ms"]} ms, 1 GB)', api / 1e6 * P['lambda_req'] + gbs_api * P['lambda_gbs'], False)
    add('Lambda: events and sweeps', f'{(msgs + sweeps) / 1e6:.2f} M runs, {gbs_ev / 1e3:.0f} k GB-s', (msgs + sweeps) / 1e6 * P['lambda_req'] + gbs_ev * P['lambda_gbs'], False)
    lam_free = min((api + msgs + sweeps) / 1e6, 1.0) * P['lambda_req'] + min(gbs_api + gbs_ev, 400000) * P['lambda_gbs']
    items[-2] = items[-2][:5] + (round(lam_free, 2),)   # the allowance is shared; shown once on the API row
    add('API Gateway (HTTP API)', f'{api / 1e6:.2f} M requests x ${P["apigw"]}/M', api / 1e6 * P['apigw'], False)
    add('DynamoDB on demand', f'rate limiter 3 writes per request: {api * 3 / 1e6:.1f} M write units x ${P["ddb_wru"]}/M + SMS log', api * 3 / 1e6 * P['ddb_wru'] + 0.3 * mult, False)
    add('Amazon SQS', f'{msgs / 1e6:.2f} M messages x {ASSUME["sqs_req_per_msg"]} requests x ${P["sqs"]}/M', msgs * ASSUME['sqs_req_per_msg'] / 1e6 * P['sqs'], False,
        min(msgs * ASSUME['sqs_req_per_msg'] / 1e6, 1) * P['sqs'])
    add('ECS Fargate', f'jobs {runs_hr:.0f} h x ${fg_rate:.4f} + db-deploy {dbd_hr:.1f} h x ${dbd_rate:.4f}', runs_hr * fg_rate + dbd_hr * dbd_rate, False)
    add('ECR and S3', '2 repos x 30 images (about 15 GB) + 6 months of release files (about 23 GB) + portals', 15 * P['ecr'] + 23 * P['s3'] + 0.3, True)
    add('Secrets Manager', f'9 secrets x ${P["secret"]}', 9 * P['secret'], True)
    add('CloudWatch alarms', f'20 alarms x ${P["alarm"]}', 20 * P['alarm'], True, 10 * P['alarm'])
    add('CloudWatch Logs', f'{log_gb:.1f} GB ingested x ${P["log_in"]} + 14-day storage', log_gb * P['log_in'] + log_gb * 0.5 * P['log_store'], False, min(log_gb, 5) * P['log_in'])
    add('AWS X-Ray', f'{traces / 1e6:.2f} M traces kept (writes, failures, events, jobs) x ${P["xray"]}/M', max(traces - 100000, 0) / 1e6 * P['xray'], False, min(traces, 100000) / 1e6 * P['xray'])
    add('Amazon SNS, EventBridge Scheduler', 'alarm mails and about 40 k schedule runs: inside the free allowance', 0.0, True)
    return items, dict(orders=orders, api=api, https=https, msgs=msgs, traces=traces, sessions=sessions, cf_gb=cf_gb, log_gb=log_gb)


items, vol = model()
total = sum(i[3] for i in items)
fixed = sum(i[3] for i in items if i[4])
free = sum(i[5] for i in items)
var = total - fixed
items_nb, _ = model(bastion=False)
total_nb = sum(i[3] for i in items_nb)
orders_m = vol['orders']


def money(x):
    return f'${x:,.2f}'


# ---------- Figure 1: bar chart by service ----------
def bar_chart():
    rows = sorted([i for i in items if i[3] > 0.05], key=lambda i: -i[3])
    h = 40 + 30 * len(rows)
    mx = max(r[3] for r in rows)
    c = []
    for k, r in enumerate(rows):
        y = 30 + 30 * k
        w = 330 * r[3] / mx
        col = '#1d4ed8' if r[4] else '#c2410c'
        c.append(f'<text x="212" y="{y + 15}" text-anchor="end" class="lb2">{r[0]}</text>')
        c.append(f'<rect x="220" y="{y}" width="{w:.1f}" height="20" rx="3" fill="{col}"/>')
        c.append(f'<text x="{228 + w:.1f}" y="{y + 15}" class="lb2">{money(r[3])}</text>')
    c.append(f'<rect x="470" y="{h - 60}" width="12" height="12" fill="#1d4ed8"/><text x="488" y="{h - 50}" class="lb2">fixed (runs all month)</text>')
    c.append(f'<rect x="470" y="{h - 40}" width="12" height="12" fill="#c2410c"/><text x="488" y="{h - 30}" class="lb2">varies with volume</text>')
    return f'<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433"><style>.lb2{{font-size:11.5px}}</style>{"".join(c)}</svg>'


# ---------- Figure 2: volume sensitivity ----------
def scale_chart():
    mults = [0.5, 1, 2, 5]
    data = []
    for m in mults:
        it, _ = model(mult=m)
        f = sum(i[3] for i in it if i[4]); v = sum(i[3] for i in it if not i[4])
        data.append((m, f, v))
    mx = max(f + v for _, f, v in data)
    c = []
    for k, (m, f, v) in enumerate(data):
        x = 70 + k * 160
        hf, hv = 200 * f / mx, 200 * v / mx
        c.append(f'<rect x="{x}" y="{230 - hf:.1f}" width="90" height="{hf:.1f}" fill="#1d4ed8"/>')
        c.append(f'<rect x="{x}" y="{230 - hf - hv:.1f}" width="90" height="{hv:.1f}" fill="#c2410c"/>')
        c.append(f'<text x="{x + 45}" y="{222 - hf - hv:.1f}" text-anchor="middle" class="lb2" style="font-weight:700">{money(f + v)}</text>')
        c.append(f'<text x="{x + 45}" y="250" text-anchor="middle" class="lb2">{int(10000 * m):,} orders/day</text>')
    c.append('<rect x="20" y="20" width="12" height="12" fill="#1d4ed8"/><text x="38" y="30" class="lb2">fixed</text>')
    c.append('<rect x="20" y="40" width="12" height="12" fill="#c2410c"/><text x="38" y="50" class="lb2">varies with volume</text>')
    return f'<svg viewBox="0 0 720 262" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433"><style>.lb2{{font-size:11.5px}}</style>{"".join(c)}</svg>', data


svg1 = bar_chart()
svg2, sens = scale_chart()

rows_html = ''.join(f'<tr><td><b>{s}</b></td><td>{c}</td><td style="text-align:right"><b>{money(m)}</b></td></tr>' for s, c, _, m, fx, fr in items)
sens_html = ''.join(f'<tr><td>{int(10000 * m):,} per day ({int(m * 100)} registrations)</td><td style="text-align:right">{money(f)}</td><td style="text-align:right">{money(v)}</td><td style="text-align:right"><b>{money(f + v)}</b></td><td style="text-align:right">{money((f + v) / (10000 * m * 30) * 1000)}</td></tr>' for m, f, v in sens)
low = total - free - (total - total_nb)
high = total * 1.35

BODY = f'''<div class="cover">
  <h1>Estimated AWS bill for one month</h1>
  <div class="sub">What the current OMS setup costs at 100 customer registrations and 10,000 orders a day, with the background jobs running</div>
  <div class="meta">
    <div>Estimate<b>about {money(total)} / month</b></div>
    <div>Range<b>{money(low)} to {money(high)}</b></div>
    <div>Region<b>us-east-1, on-demand prices</b></div>
    <div>Workload<b>{int(orders_m):,} orders, 3,000 registrations</b></div>
  </div>
</div>

<div class="callout"><b>Read this as an estimate, not a quote.</b> The usage numbers (API calls per order, message counts, run times) are assumptions listed in section 2; the unit prices are AWS list prices for us-east-1, listed in section 8, and a few of them could not be checked against AWS directly. Change an assumption in <code>docs/src/gen_costdoc.py</code> and re-run to get a new estimate. SMS delivery and the AI assistant are <b>not</b> in these numbers (section 7).</div>

<h2>1. Summary</h2>
<table>
  <tr><th style="width:42%">Item</th><th>Monthly cost</th></tr>
  <tr><td><b>Expected total, list price</b></td><td><b>{money(total)}</b></td></tr>
  <tr><td>of which fixed (runs all month, whatever the traffic)</td><td>{money(fixed)} ({fixed / total * 100:.0f}%)</td></tr>
  <tr><td>of which varies with orders and registrations</td><td>{money(var)} ({var / total * 100:.0f}%)</td></tr>
  <tr><td>Always-free allowances that may apply (Lambda, CloudFront, SQS, alarms, logs, X-Ray)</td><td>about {money(free)} less</td></tr>
  <tr><td>Bastion switched off (<code>BastionState = Disabled</code>)</td><td>{money(total - total_nb)} less</td></tr>
  <tr><td>Cost per 1,000 orders (all included)</td><td>{money(total / (orders_m / 1000))}</td></tr>
</table>
<p>In plain terms: the environment costs about <b>{money(fixed)} a month just to exist</b> (database, network endpoints, firewall, secrets) and about <b>{money(var)} more</b> to carry 10,000 orders a day. The background jobs are almost free: scheduled Fargate runs cost about {money([i for i in items if i[0] == 'ECS Fargate'][0][3])} a month because each task runs for a minute or two and stops.</p>

<h2 class="pb">2. What was assumed</h2>
<table>
  <tr><th style="width:36%">Assumption</th><th>Value</th></tr>
  <tr><td>Registrations (KYC)</td><td>100 a day = 3,000 a month; about 30 API calls each (register, verify mobile, KYC form, status) and 8 messages (events, SMS requests)</td></tr>
  <tr><td>Orders</td><td>10,000 a day = {int(orders_m):,} a month, split evenly: half fund orders (buy or sell), half cash requests (deposits and withdrawals)</td></tr>
  <tr><td>API calls</td><td>12 per fund order and 8 per cash request (sign-in share, lists, the order itself, status refreshes), plus 10% for back office and chat: <b>{vol['api'] / 1e6:.1f} million</b> a month</td></tr>
  <tr><td>Messages between services</td><td>5 per fund order (reserve, reserved, capture, captured, SMS request), 1 per cash request: <b>{vol['msgs'] / 1e6:.2f} million</b> a month</td></tr>
  <tr><td>Portal visits</td><td>one session per 3 orders ({vol['sessions']:,.0f} sessions), 40 cached file requests and 0.5 MB each: {vol['https'] / 1e6:.1f} million HTTPS requests, about {vol['cf_gb']:.0f} GB out</td></tr>
  <tr><td>Lambda</td><td>1 GB memory; 150 ms per API call and per event; the four 5-minute sweeps run 0.5 s each</td></tr>
  <tr><td>Background jobs</td><td>ANB deposits and withdrawals every 30 minutes, APX sync hourly (about 417 orders per run); Fargate 0.25 vCPU / 0.5 GB; one to two minutes per run</td></tr>
  <tr><td>Releases</td><td>15 a month, each with a 10-minute db-deploy task (2 vCPU / 4 GB) and a pre-deploy snapshot (newest 3 kept)</td></tr>
  <tr><td>Setup as built</td><td>db.t3.micro SQL Server Express (single AZ, 20 GB), 3 interface endpoints in one AZ, WAF with 4 rules, 9 secrets, 20 alarms, 14-day logs, X-Ray tracing of writes, failures, events and jobs, bastion enabled (the default)</td></tr>
</table>

<h2>3. Cost by service</h2>
<figure>{svg1}<figcaption>Figure 1. Estimated monthly cost by service (list price). Blue items cost the same whatever the traffic.</figcaption></figure>
<table>
  <tr><th style="width:24%">Service</th><th>How it was calculated</th><th style="width:13%;text-align:right">Monthly</th></tr>
  {rows_html}
  <tr><td><b>Total</b></td><td></td><td style="text-align:right"><b>{money(total)}</b></td></tr>
</table>

<h2 class="pb">4. How the cost grows with volume</h2>
<figure>{svg2}<figcaption>Figure 2. The same setup at half, one, two and five times the volume (registrations scale with orders).</figcaption></figure>
<table>
  <tr><th>Orders</th><th style="text-align:right">Fixed</th><th style="text-align:right">Varies</th><th style="text-align:right">Total</th><th style="text-align:right">Per 1,000 orders</th></tr>
  {sens_html}
</table>
<p>The fixed part dominates, so the cost per order falls as volume rises. The model keeps the same database instance at every volume; section 6 explains why that stops being realistic well before five times the volume.</p>

<h2>5. Where the money goes</h2>
<ul>
  <li><b>Network endpoints ({money([i for i in items if i[0].startswith('VPC')][0][3])}):</b> three interface endpoints (SQS, X-Ray, DynamoDB) cost about $7.30 each all month. They exist so the VPC functions can reach those services without a NAT gateway (which would cost more).</li>
  <li><b>Database ({money(items[0][3] + items[1][3])}):</b> the smallest SQL Server instance plus storage and snapshots. Together with the endpoints it is about a third of the bill, and it does not grow with traffic until the instance is replaced.</li>
  <li><b>Firewall and CDN ({money(sum(i[3] for i in items if i[0] in ('AWS WAF', 'Amazon CloudFront')))}):</b> priced per request. They look at every request, including the cached portal files, which is why they cost more than API Gateway and Lambda together.</li>
  <li><b>Rate limiting ({money([i for i in items if i[0].startswith('DynamoDB')][0][3])}):</b> three DynamoDB writes per API call. It protects the system and is cheap at this volume.</li>
  <li><b>Background jobs:</b> the three scheduled jobs and the 5-minute sweeps together stay under {money(sum(i[3] for i in items if i[0] in ('ECS Fargate',)) + 0.5)} a month. They are not a cost driver.</li>
</ul>

<h2 class="pb">6. Risks to the estimate (and to the system)</h2>
<table>
  <tr><th style="width:28%">Risk</th><th>What it means</th></tr>
  <tr><td><b>Database size limit</b></td><td>SQL Server Express allows 10 GB per database. At roughly 4 KB per order (order, saga log, outbox and inbox rows) the Orders database grows about 0.6 to 1 GB a month at this volume, so it could reach the limit in about a year unless old outbox, inbox and saga rows are archived. I did not find a clean-up job for those tables in the code. Standard edition removes the limit but costs far more.</td></tr>
  <tr><td><b>Instance memory and CPU</b></td><td>db.t3.micro has 1 GB of memory. At 10,000 orders a day, with the hourly APX run executing hundreds of orders in one go, it will be tight (the pipeline's own notes already say to revisit it if memory stays near zero). Each size step roughly doubles the instance price: about +{money(HOURS * P['rds_hr'])} for db.t3.small, +{money(3 * HOURS * P['rds_hr'])} for db.t3.medium. T3 instances also charge for CPU credits used above the baseline ($0.144 per vCPU-hour).</td></tr>
  <tr><td><b>Single AZ</b></td><td>No Multi-AZ on Express: an AZ outage takes the database down. Multi-AZ needs Standard edition, a large cost step.</td></tr>
  <tr><td><b>Assumed usage</b></td><td>If a typical order needs twice the API calls assumed here (about 10), most of the variable cost roughly doubles. The sensitivity table shows the trend.</td></tr>
</table>

<h2>7. Not included</h2>
<table>
  <tr><th style="width:28%">Item</th><th>Why it matters</th></tr>
  <tr><td><b>SMS delivery</b></td><td>The SMS gateway is a placeholder (simulated), so it costs nothing today. With a real provider, every confirmation and sign-in code is billed per message. Fund orders alone would send about {int(orders_m * WORKLOAD['fund_share']):,} confirmations a month plus sign-in codes; at an illustrative $0.01 to $0.05 per SMS that is {money(orders_m * WORKLOAD['fund_share'] * 0.01)} to {money(orders_m * WORKLOAD['fund_share'] * 0.05)} <b>before</b> sign-in codes. This will likely be larger than the whole AWS bill, so check the provider price per message for your country.</td></tr>
  <tr><td><b>Amazon Bedrock (chat)</b></td><td>The assistant is simulated today. When switched on, it is billed per input and output token; the cost depends on how many conversations customers start.</td></tr>
  <tr><td><b>Tax, support plan, domain</b></td><td>No VAT or sales tax, no AWS Support plan, and no custom domain or certificate costs (the portals use CloudFront domains).</td></tr>
  <tr><td><b>Dev or test copies</b></td><td>A second environment (staging) would add its own fixed part of about {money(fixed)}.</td></tr>
</table>

<h2 class="pb">8. Ways to lower the bill</h2>
<ul>
  <li><b>Switch the bastion off</b> when nobody needs SSMS: saves about {money(total - total_nb)} a month (set <code>BastionState = Disabled</code>).</li>
  <li><b>Use the always-free allowances:</b> if the account has no other workloads, about {money(free)} of the bill is covered.</li>
  <li><b>Scale the WAF with intent:</b> the WAF costs about {money([i for i in items if i[0] == 'AWS WAF'][0][3])}, mostly per request; keep it, but avoid adding paid rule groups (Bot Control and similar cost much more).</li>
  <li><b>Reduce log volume:</b> lower the Lambda log level if logs grow; ingestion is $0.50 per GB.</li>
  <li><b>Savings that need a design change:</b> dropping the interface endpoints means a NAT gateway (more expensive), so the current choice is the cheaper one for this design.</li>
</ul>

<h2>9. Prices used and how they were checked</h2>
<table>
  <tr><th style="width:34%">Unit price (us-east-1)</th><th>Basis</th></tr>
  <tr><td>AWS WAF: $5 per web ACL, $1 per rule or rule group, $0.60 per million requests</td><td>Checked on the <a href="https://aws.amazon.com/waf/pricing">AWS WAF pricing page</a>.</td></tr>
  <tr><td>DynamoDB on-demand writes: $0.625 per million</td><td>Reported by several sources after the late-2024 price cut (<a href="https://aws.amazon.com/dynamodb/pricing/on-demand">AWS page</a>); the older price was $1.25, which would add about {money(vol['api'] * 3 / 1e6 * 0.625)}.</td></tr>
  <tr><td>X-Ray: $5 per million traces recorded, first 100,000 free</td><td>Matches AWS's <a href="https://aws.amazon.com/cloudwatch/pricing/">CloudWatch pricing page</a> examples.</td></tr>
  <tr><td>RDS SQL Server Express db.t3.micro: $0.022 per hour</td><td><b>Not confirmed.</b> Taken from a third-party summary of the AWS price list; sources gave $0.022 and an implied $0.038. At $0.038 the bill rises by about {money(HOURS * (0.038 - P['rds_hr']))}. Check the <a href="https://aws.amazon.com/rds/sqlserver/pricing/">RDS SQL Server pricing page</a>.</td></tr>
  <tr><td>Lambda, API Gateway, SQS, CloudFront, Fargate, ECR, S3, Secrets Manager, CloudWatch, interface endpoints, IPv4, EC2, EBS</td><td>Standard published list prices as I know them; not re-checked online for this document. Confirm in the AWS Pricing Calculator before budgeting.</td></tr>
</table>
<p class="small">Regenerate: <code>python docs/src/gen_costdoc.py</code>, then <code>docs/build-docs.ps1</code>. Source of the setup facts: <code>infra/gen_stack.py</code>, <code>api/Oms.Core</code>, <code>jobs/Oms.Jobs</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Estimated AWS monthly bill')
extra = '  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }\n  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }\n  td, th { vertical-align: top; }\n'
open(os.path.join(HERE, 'aws-cost-estimate.html'), 'w', encoding='utf-8').write(head + extra + '</style>\n</head>\n<body>\n' + BODY + '\n</body></html>\n')
print(f'total {total:.2f} fixed {fixed:.2f} var {var:.2f} free {free:.2f} nobastion {total_nb:.2f}')
for i in items:
    print(f'{i[0]:36s} {i[3]:8.2f} {"F" if i[4] else "V"} free {i[5]}')
for m, f, v in sens:
    print(m, round(f, 2), round(v, 2), round(f + v, 2))
