# Generates docs/src/static-ip-integration.html (interview story: fixed outbound IP for a third-party bank API). Run: python docs/src/gen_staticip.py
import os

HERE = os.path.dirname(os.path.abspath(__file__))


def box(x, y, w, h, t, kind='n'):
    fill = {'n': '#e6f4f2', 'x': '#fee2e2', 'o': '#dcfce7', 's': '#eef2ff', 'a': '#fef3c7'}[kind]
    stroke = {'n': '#0f766e', 'x': '#b91c1c', 'o': '#15803d', 's': '#4338ca', 'a': '#b45309'}[kind]
    lines = t.split('|')
    ty = y + h / 2 - (len(lines) - 1) * 7 + 4
    tx = ''.join(f'<text x="{x + w / 2}" y="{ty + i * 14}" text-anchor="middle">{l}</text>' for i, l in enumerate(lines))
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="8" fill="{fill}" stroke="{stroke}" stroke-width="1.6"/>{tx}'


def arrow(x1, y1, x2, y2, label=None, lx=0, ly=-6, dash=False):
    d = ' stroke-dasharray="5 4"' if dash else ''
    s = f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="#475569" stroke-width="1.6"{d} marker-end="url(#a)"/>'
    if label:
        s += f'<text x="{(x1 + x2) / 2 + lx}" y="{(y1 + y2) / 2 + ly}" text-anchor="middle" class="lb">{label}</text>'
    return s


DEFS = '<defs><marker id="a" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#475569"/></marker></defs>'


def svg(h, body):
    return (f'<svg viewBox="0 0 720 {h}" xmlns="http://www.w3.org/2000/svg" font-family="Segoe UI, Arial, sans-serif" font-size="11.5" fill="#1d2433">'
            f'<style>.lb{{font-size:11px;fill:#475569;font-weight:600}}.gr{{font-size:11px;fill:#64748b}}</style>{DEFS}{body}</svg>')


# Figure 1: before - a new public IP every run
b = []
b.append('<rect x="150" y="14" width="290" height="104" rx="10" fill="none" stroke="#94a3b8" stroke-dasharray="6 4"/>')
b.append('<text x="160" y="30" class="gr">AWS: public subnet of the default VPC</text>')
b.append(box(10, 44, 120, 56, 'EventBridge|Scheduler|every 30 min', 's'))
b.append(box(170, 44, 250, 56, 'Fargate task (ANB job)|public IP: NEW on every run|e.g. 3.91.x.x, then 54.20.x.x', 'a'))
b.append(box(470, 44, 110, 56, 'Internet', 'n'))
b.append(box(610, 30, 100, 84, 'ANB API|allow-list:|1 fixed IP|', 'x'))
b.append(arrow(130, 72, 170, 72))
b.append(arrow(420, 72, 470, 72))
b.append(arrow(580, 72, 610, 72))
b.append('<text x="360" y="150" text-anchor="middle" class="lb">The source IP changes every run, so it can never be on the bank allow-list: calls are rejected.</text>')
fig1 = svg(166, ''.join(b))

# Figure 2: after - private subnet, NAT gateway, one Elastic IP
c = []
c.append('<rect x="8" y="12" width="262" height="108" rx="10" fill="none" stroke="#94a3b8" stroke-dasharray="6 4"/>')
c.append('<text x="18" y="28" class="gr">Private subnet (no public IP)</text>')
c.append('<rect x="288" y="12" width="196" height="108" rx="10" fill="none" stroke="#94a3b8" stroke-dasharray="6 4"/>')
c.append('<text x="298" y="28" class="gr">Public subnet</text>')
c.append(box(18, 42, 118, 62, 'EventBridge|Scheduler', 's'))
c.append(box(152, 42, 108, 62, 'Fargate task|ANB job|private IP only', 'n'))
c.append(box(298, 42, 176, 62, 'NAT Gateway|Elastic IP 203.0.113.10|(fixed, reserved)', 'o'))
c.append(box(500, 42, 90, 62, 'Internet|Gateway', 'n'))
c.append(box(610, 30, 100, 84, 'ANB API|allow-list:|203.0.113.10|(one IP)', 'o'))
c.append(arrow(136, 73, 152, 73))
c.append(arrow(260, 73, 298, 73))
c.append(arrow(474, 73, 500, 73))
c.append(arrow(590, 73, 610, 73))
c.append(box(152, 138, 220, 40, 'VPC endpoints: SQS, DynamoDB, X-Ray|(AWS traffic skips the NAT)', 'a'))
c.append(arrow(206, 104, 206, 138, dash=True))
c.append('<text x="360" y="204" text-anchor="middle" class="lb">Every ANB call leaves through the same Elastic IP, so the bank whitelists it once.</text>')
fig2 = svg(216, ''.join(c))

BODY = f'''<div class="cover">
  <h1>Third-party integration: a fixed IP for a bank API</h1>
  <div class="sub">Interview story: the bank must whitelist our server IP, but our job containers get a new IP on every run. The problem, the options and why a NAT Gateway with an Elastic IP is the recommended fix</div>
  <div class="meta">
    <div>Integration<b>ANB bank API (cash deposits, withdrawals)</b></div>
    <div>Compute<b>ECS Fargate jobs on a schedule</b></div>
    <div>Chosen fix<b>NAT Gateway + Elastic IP</b></div>
    <div>Extra cost<b>about $36 / month</b></div>
  </div>
</div>

<div class="callout"><b>Be accurate when you tell this.</b> In this project the ANB jobs are simulated today: the deposit job confirms pending notifications itself and makes no real bank call. The fixed-IP design was worked out and costed ahead of the real integration; the NAT Gateway is not deployed yet. Say "I designed it and sized the cost" and not "I run it in production". The reasoning, the options and the trade-offs below are the real content of the answer.</div>

<h2>1. The 60-second answer</h2>
<p>"Our bank partner only accepts API calls from IP addresses it has whitelisted. Our integration runs as scheduled Fargate containers, and a Fargate task with a public IP gets a different address from the AWS pool on every run, so there was nothing stable to give the bank. I moved the jobs into private subnets with no public IP and sent all their outbound internet traffic through a NAT Gateway with an Elastic IP. Now every call to the bank leaves from that one fixed address, and the bank whitelists it once. I chose a managed NAT Gateway over a NAT instance because there is no server to patch or fail, and I created the Elastic IP outside the stack so a rebuild cannot change it. I also planned a second Elastic IP for the disaster-recovery region so a failover does not break the allow-list."</p>

<h2>2. The problem in detail</h2>
<figure>{fig1}<figcaption>Figure 1. Before: the job runs in a public subnet with an automatically assigned public IP. Each run gets a different address, so an IP allow-list cannot work.</figcaption></figure>
<ul>
  <li><b>What the bank requires.</b> The bank's API accepts connections only from a list of IP addresses that the client gives to the bank in advance. Adding an address is a manual request on the bank's side and can take days.</li>
  <li><b>What the platform does.</b> The ANB cash-deposit and withdrawal jobs run on Fargate every 30 minutes (and the APX sync every hour). They are launched into public subnets with <code>AssignPublicIp: ENABLED</code>, so each task gets a public IP from the shared AWS pool and gives it back when the task ends. The next run gets a different one.</li>
  <li><b>Why it matters.</b> There is no server whose address you can note down, so there is nothing to give the bank. Whitelisting a whole AWS range would be unsafe and the bank would refuse it.</li>
  <li><b>Failure mode if ignored.</b> The jobs would work in test, where the bank sandbox is open, and fail on go-live with connection refused or 403, with deposits never credited and withdrawals never sent.</li>
</ul>

<h2 class="pb">3. Options I considered</h2>
<table>
  <tr><th style="width:24%">Option</th><th>How it works</th><th style="width:26%">Verdict</th></tr>
  <tr><td><b>1. NAT Gateway + Elastic IP</b></td><td>Jobs in private subnets; internet traffic goes through a managed NAT Gateway that owns one fixed Elastic IP.</td><td><b>Chosen.</b> Fixed IP, no server to run, jobs not reachable from the internet.</td></tr>
  <tr><td>2. NAT instance (small EC2 + Elastic IP)</td><td>Same idea, but the NAT is a small server you run.</td><td>Cheaper (about $4 a month) but you patch it, monitor it and it is a single point of failure. Wrong trade-off for a financial flow.</td></tr>
  <tr><td>3. Keep a public IP, whitelist an AWS range</td><td>Give the bank the published AWS range for the region.</td><td>Rejected. Thousands of addresses owned by other customers; no bank will accept it and it defeats the purpose.</td></tr>
  <tr><td>4. Run the call from a server with an Elastic IP</td><td>A permanent EC2 instance with an Elastic IP makes the bank calls.</td><td>Works, but it adds a server to patch and keep alive just to make a few calls. Against the serverless design.</td></tr>
  <tr><td>5. Lambda for the call</td><td>Move the call to a Lambda function.</td><td>A Lambda outside a VPC has no fixed IP, and inside a VPC it still needs a NAT Gateway. It does not remove the need for option 1.</td></tr>
  <tr><td>6. Ask the bank for a different control</td><td>Mutual TLS (client certificate), OAuth client credentials or a signed request instead of, or as well as, an IP list.</td><td>Worth asking first, and it is stronger security, but I cannot depend on it: many banks require the IP list regardless.</td></tr>
  <tr><td>7. Global Accelerator or a Network Load Balancer</td><td>Both give static IPs.</td><td>Both are for inbound traffic. They do not change the source address of calls we make to the bank.</td></tr>
</table>

<h2>4. The solution and why it is recommended</h2>
<figure>{fig2}<figcaption>Figure 2. After: the job runs in a private subnet with no public IP. Calls to the bank go out through the NAT Gateway and its Elastic IP. Calls to AWS services use the VPC endpoints and do not pass through the NAT.</figcaption></figure>
<h3>How it works</h3>
<ol>
  <li><b>Reserve one Elastic IP</b> and give it to the bank to whitelist. It never changes while you keep it.</li>
  <li><b>Create two private subnets</b> and a route table that sends <code>0.0.0.0/0</code> to the NAT Gateway. The NAT Gateway sits in a public subnet and uses the Elastic IP.</li>
  <li><b>Launch the Fargate jobs in the private subnets</b> with <code>AssignPublicIp: DISABLED</code>. They have only a private address.</li>
  <li><b>Keep the VPC endpoints</b> for SQS, DynamoDB and X-Ray, so AWS traffic stays on the AWS network and does not pay NAT data charges.</li>
  <li><b>Test it</b> from a one-off task by calling an IP echo service and checking that it reports the Elastic IP, before the bank whitelists it.</li>
</ol>
<h3>Why option 1 is the right one</h3>
<table>
  <tr><th style="width:28%">Reason</th><th>Detail</th></tr>
  <tr><td><b>One fixed address</b></td><td>It is the only thing the bank needs, and a managed NAT Gateway gives exactly that. The same address serves every job and any future third party that wants a whitelist.</td></tr>
  <tr><td><b>Nothing to operate</b></td><td>AWS runs, patches and scales the NAT Gateway, up to 100 Gbps. No operating system, no failover scripts. That matches the rest of the system, where the only server is the optional bastion.</td></tr>
  <tr><td><b>Safer jobs</b></td><td>Without a public IP the tasks cannot be reached from the internet at all. The outbound path is also one place to watch and to restrict (egress allowed only to the bank's address on port 443).</td></tr>
  <tr><td><b>Small cost for the risk removed</b></td><td>About $36 a month: the gateway at $0.045 an hour (about $33), the Elastic IP at $0.005 an hour (about $4; AWS now charges for all public IPv4), and $0.045 per GB processed, which is cents at this volume. That is about 30% on top of today's bill, against a failed bank integration.</td></tr>
  <tr><td><b>No application change</b></td><td>It is a network change only. The code that calls the bank is unchanged.</td></tr>
  <tr><td><b>Easy to repeat</b></td><td>It is in CloudFormation like everything else, and the DR region gets the same pieces from the same template.</td></tr>
</table>

<h2 class="pb">5. Trade-offs and traps I planned for</h2>
<table>
  <tr><th style="width:30%">Risk</th><th>What I did about it</th></tr>
  <tr><td><b>The Elastic IP disappears with the stack</b></td><td>The tear-down and rebuild process deletes everything, and a new Elastic IP is a new address, so the bank would have to whitelist again. Create the Elastic IP outside the main stack (or in a small stack that is never deleted) and pass its allocation ID in as a parameter.</td></tr>
  <tr><td><b>Disaster recovery</b></td><td>A second region has its own NAT Gateway and its own Elastic IP. Give both addresses to the bank in advance, otherwise a failover means rejected calls until the bank updates its list. It is a line in the DR runbook.</td></tr>
  <tr><td><b>Single AZ for the NAT</b></td><td>One NAT Gateway lives in one AZ. For batch jobs that run every 30 minutes this is acceptable, since a missed run is retried. For a customer-facing path I would use one per AZ.</td></tr>
  <tr><td><b>Cost of NAT traffic</b></td><td>Anything leaving through the NAT is charged per GB. The VPC endpoints keep SQS, DynamoDB and X-Ray traffic off it. Image pulls from ECR and log traffic also cross it unless endpoints are added; at this size it is small, and I watch the NAT byte metrics.</td></tr>
  <tr><td><b>Port exhaustion</b></td><td>A NAT Gateway has a connection limit per destination. A few batch jobs are far below it; I would alarm on <code>ErrorPortAllocation</code> if the call volume grew.</td></tr>
  <tr><td><b>Jobs can reach the whole internet</b></td><td>Tighten the task security group so outbound traffic is allowed only to the bank's address and to the AWS endpoints.</td></tr>
</table>

<h2>6. Questions an interviewer may ask</h2>
<div class="story"><h3>Why not just use a NAT instance to save money?</h3>
<p>It saves about $30 a month and costs an operating system to patch, a server to monitor and a single point of failure on a path that moves money. A managed gateway is the better trade for a financial flow.</p></div>
<div class="story"><h3>Does the Lambda side need the same fix?</h3>
<p>Only if a Lambda calls the bank. A Lambda outside a VPC has no stable IP. A Lambda inside the VPC would use the same NAT Gateway, so the same Elastic IP covers it.</p></div>
<div class="story"><h3>How do you prove it works before asking the bank?</h3>
<p>Run a one-off task in the private subnet that calls a public IP echo service and compare the answer with the reserved Elastic IP. Then ask the bank to whitelist it and test against their sandbox.</p></div>
<div class="story"><h3>What if the bank changes its own address?</h3>
<p>Our side resolves the bank's host name through DNS, so a change on their side needs nothing from us. The allow-list is on the bank's side and holds only our address. If the bank also asks us to send traffic to a fixed address of theirs, I would restrict the task security group to that address.</p></div>
<div class="story"><h3>What would you do differently?</h3>
<p>Ask the bank first for mutual TLS or OAuth client credentials, which give stronger identity than an IP address, and keep the IP list as an extra layer. I would also create the Elastic IPs for both regions on day one.</p></div>

<h2>7. Numbers and facts to remember</h2>
<table>
  <tr><th style="width:42%">Item</th><th>Value (us-east-1, list price, unverified against the AWS page today)</th></tr>
  <tr><td>NAT Gateway</td><td>$0.045 per hour (about $33 a month) plus $0.045 per GB processed</td></tr>
  <tr><td>Public IPv4 address, including an Elastic IP in use</td><td>$0.005 per hour (about $3.65 a month)</td></tr>
  <tr><td>Added to the monthly bill</td><td>about $36 on top of about $120 today</td></tr>
  <tr><td>Jobs that call out</td><td>ANB cash deposit and withdrawals (every 30 minutes), APX sync (hourly)</td></tr>
  <tr><td>Where it is today</td><td>Fargate in public subnets with <code>AssignPublicIp: ENABLED</code>, in <code>infra/oms-stack.yml</code>; the ANB calls are simulated</td></tr>
</table>
<p class="small">Related documents: <code>AWS-Production-Issues-Interview-Guide.pdf</code> (incidents), <code>OMS-Disaster-Recovery-Plan.pdf</code> (second-region IP), <code>OMS-AWS-Monthly-Cost-Estimate.pdf</code> (the baseline bill). Regenerate with <code>python docs/src/gen_staticip.py</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Fixed IP for a third-party bank API')
NL = chr(10)
extra = ('  svg { width: 100%; height: auto; display: block; margin: 6px 0 10px; }' + NL
         + '  figure { margin: 0 0 8px; break-inside: avoid; } figcaption { font-size: 8.4pt; color: #5b6475; }' + NL
         + '  td, th { vertical-align: top; }' + NL
         + '  .story { margin: 0 0 8px; break-inside: avoid; } .story h3 { margin: 6px 0 2px; }' + NL)
open(os.path.join(HERE, 'static-ip-integration.html'), 'w', encoding='utf-8').write(head + extra + '</style>' + NL + '</head>' + NL + '<body>' + NL + BODY + NL + '</body></html>' + NL)
print('ok')
