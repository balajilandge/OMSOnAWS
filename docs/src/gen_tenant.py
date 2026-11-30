# Generates docs/src/tenant-onboarding.html (how to add a tenant: configuration only). Run: python docs/src/gen_tenant.py
import os

HERE = os.path.dirname(os.path.abspath(__file__))

BODY = '''<div class="cover">
  <h1>Adding a new tenant to OMSOnAWS</h1>
  <div class="sub">A tenant is now a configuration change: one entry in <code>tenants.json</code>, a regenerated stack template and a push</div>
  <div class="meta">
    <div>Tenants today<b>ALC, ARC</b></div>
    <div>Code changes needed<b>None</b></div>
    <div>Extra monthly cost<b>about $0.40 + usage</b></div>
    <div>Database changes<b>None</b></div>
  </div>
</div>

<div class="callout"><b>Short answer: yes, a new tenant needs no code change.</b> The tenant list lives in one file, <code>api/Oms.Core/Tenancy/tenants.json</code>. The services read it (it is built into <code>Oms.Core</code>), and <code>infra/gen_stack.py</code> and <code>infra/scripts/release.sh</code> read the same file. You edit the file, regenerate the stack template, and push. The deploy then builds every service again (the list is part of each package), creates the new portals and seeds the admin and funds. The database needs no schema change because every row already carries a tenant id.</div>

<h2>1. How a tenant works in this system</h2>
<ul>
  <li><b>One stack, one database server, shared tables.</b> Every tenant-owned row has a <code>TenantId</code> column (NVARCHAR(8)), stamped on save and filtered on read by the EF Core base context. There is no database per tenant.</li>
  <li><b>The URL decides the tenant.</b> Each tenant has its own three CloudFront distributions (onboarding, customer, back office). Each adds the header <code>X-Oms-Tenant: CODE</code> to every API call and overwrites any value the browser sends.</li>
  <li><b>One web build serves all tenants.</b> The portals read <code>/config.json</code>; the distribution rewrites it to <code>config.&lt;tenant&gt;.json</code>, which the release script writes from <code>tenants.json</code> (name and accent colour).</li>
  <li><b>Jobs, saga, DB deploy and health checks loop over <code>Tenants.All</code></b>, so a new tenant is included as soon as it is in the file.</li>
  <li><b>Shared:</b> the Lambdas, API Gateway, WAF, RDS, queues, alarms and rate-limit values. <b>Per tenant:</b> 3 distributions, 1 CloudFront function, 1 admin secret, 1 X-Ray group, the admin user and the funds.</li>
</ul>

<h2>2. The tenants.json entry</h2>
<p>One object per tenant in <code>api/Oms.Core/Tenancy/tenants.json</code>:</p>
<table>
  <tr><th style="width:22%">Field</th><th style="width:20%">Example</th><th>Notes</th></tr>
  <tr><td><code>code</code></td><td><code>GCC</code></td><td>2 to 8 upper-case letters or digits, starting with a letter (the column is NVARCHAR(8)). Unique. It becomes the resource names (<code>GccOnboardingDistribution</code>) and the <code>X-Oms-Tenant</code> value. Never change it after go-live.</td></tr>
  <tr><td><code>name</code></td><td>Gulf Capital</td><td>Shown in page titles and SMS texts.</td></tr>
  <tr><td><code>accent</code></td><td><code>#7c3aed</code></td><td>Branding colour (hex).</td></tr>
  <tr><td><code>smsSenderId</code></td><td>GulfCap</td><td>Optional; "OMS" if missing. A real sender ID must be registered with the SMS provider.</td></tr>
  <tr><td><code>mfaRequired</code></td><td><code>true</code></td><td>Keep <code>true</code>. <code>false</code> only for a throwaway test tenant.</td></tr>
  <tr><td><code>adminEmail</code></td><td>admin@gcc.local</td><td>First back-office login. The password is generated into Secrets Manager.</td></tr>
  <tr><td><code>adminPhone</code></td><td>+966500000301</td><td>Mobile number for the SMS sign-in code. Without it the admin cannot sign in.</td></tr>
  <tr><td><code>funds</code></td><td>list</td><td>Starting funds: <code>code</code>, <code>name</code>, <code>category</code>, <code>nav</code>, <code>minInvestment</code>. Added by the DB deploy when missing; existing funds are not changed. Later changes to NAV or details are made in the back office.</td></tr>
</table>
<p>The services check the file at start-up and fail fast if a code is invalid or duplicated.</p>

<h2 class="pb">3. Steps</h2>
<table>
  <tr><th style="width:5%">#</th><th style="width:26%">Step</th><th>What to do</th></tr>
  <tr><td>1</td><td><b>Edit the file</b></td><td>Add the tenant object to <code>tenants.json</code>.</td></tr>
  <tr><td>2</td><td><b>Regenerate the stack</b></td><td><code>python infra/gen_stack.py infra/oms-stack.yml</code>. Check the diff: it must only <b>add</b> resources (3 distributions, 1 function, 1 secret, 1 X-Ray group, bucket-policy entries, outputs). If any ALC or ARC resource changes, stop.</td></tr>
  <tr><td>3</td><td><b>Build</b></td><td><code>dotnet build OmsOnAws.sln</code> (optional; the pipeline does it).</td></tr>
  <tr><td>4</td><td><b>Push to main</b></td><td>Commit <code>tenants.json</code> and <code>oms-stack.yml</code>. The pipeline first checks that the template matches the file (it fails with the command to run if not), then builds, snapshots the database, runs db-deploy (creates the admin and funds), updates the stack (new distributions take 5 to 10 minutes), publishes <code>config.&lt;tenant&gt;.json</code> and smoke-tests every tenant.</td></tr>
  <tr><td>5</td><td><b>Hand over</b></td><td>The run summary lists the URLs and the admin secret name. Read the password from Secrets Manager <code>omsonaws/backoffice-admin-&lt;code&gt;</code>, sign in to the new back office, change the password, and test an onboarding, a deposit and an order. Send the URLs and login to the client over a secure channel.</td></tr>
  <tr><td>6</td><td><b>Optional: local development</b></td><td>Add the tenant to <code>web/public/config.json</code> so <code>?tenant=GCC</code> works on a laptop. Not used on AWS.</td></tr>
</table>

<h2 class="pb">4. Worked example: adding "Gulf Capital" (GCC)</h2>
<p><b>1. Add the entry</b> to the end of the array in <code>api/Oms.Core/Tenancy/tenants.json</code> (a comma after the previous tenant's closing brace):</p>
<pre>{
  "code": "GCC",
  "name": "Gulf Capital",
  "accent": "#7c3aed",
  "smsSenderId": "GulfCap",
  "mfaRequired": true,
  "adminEmail": "admin@gcc.local",
  "adminPhone": "+966500000301",
  "funds": [
    { "code": "GCEQ", "name": "Gulf Equity Fund", "category": "Equity", "nav": 10.0000, "minInvestment": 1000 },
    { "code": "GCMU", "name": "Gulf Murabaha Fund", "category": "Money Market", "nav": 10.0000, "minInvestment": 500 }
  ]
}</pre>
<p><b>2. Regenerate and check</b> (from the repository root, PowerShell):</p>
<pre>python infra/gen_stack.py infra/oms-stack.yml
git diff --stat infra/oms-stack.yml
git diff infra/oms-stack.yml | Select-String '^-[^-]'    # expect no output: nothing removed or changed</pre>
<p><b>3. Commit and push</b> both files to <code>main</code>:</p>
<pre>git add api/Oms.Core/Tenancy/tenants.json infra/oms-stack.yml
git commit -m "Add tenant GCC (Gulf Capital)"
git push origin main</pre>
<p><b>4. After the workflow finishes</b>, the run summary lists these (the host names are CloudFront names):</p>
<table>
  <tr><th style="width:34%">Item</th><th>Where</th></tr>
  <tr><td>Onboarding, customer and back-office URLs for GCC</td><td>Run summary table, one row per tenant</td></tr>
  <tr><td>Admin login <code>admin@gcc.local</code></td><td>Run summary; password in Secrets Manager <code>omsonaws/backoffice-admin-gcc</code></td></tr>
  <tr><td>Read the password</td><td><code>aws secretsmanager get-secret-value --secret-id omsonaws/backoffice-admin-gcc --query SecretString --output text</code></td></tr>
</table>
<p>Fund codes must be unique within the tenant. The smoke test also fails if one tenant's fund code appears for another, so do not reuse a fund code across tenants.</p>

<h3>If something goes wrong</h3>
<table>
  <tr><th style="width:38%">Symptom</th><th>Cause and fix</th></tr>
  <tr><td>Workflow fails: "infra/oms-stack.yml is out of date"</td><td>You changed <code>tenants.json</code> without regenerating. Run step 2 and push again.</td></tr>
  <tr><td>Services fail at start-up: "tenant code ... must be 2 to 8 upper-case letters or digits" or "duplicate tenant code"</td><td>Fix the code in <code>tenants.json</code>. This is caught on the first start, so check the db-deploy log in the workflow.</td></tr>
  <tr><td>JSON error when building</td><td>A missing comma or bracket in <code>tenants.json</code>. Validate it in the editor before committing.</td></tr>
  <tr><td>Admin cannot sign in ("no mobile number")</td><td><code>adminPhone</code> is empty or not in international format. Fix it and release again; db-deploy gives an existing admin the number when it has none.</td></tr>
  <tr><td>New portal shows no name or colour</td><td>The web publish step did not write <code>config.&lt;tenant&gt;.json</code>; check the publish-web step log and run the workflow again.</td></tr>
  <tr><td>Smoke test: "fund ... missing" for the new tenant</td><td>The db-deploy step did not finish or the fund list is empty in the file. Check the db-deploy log lines "Reference data GCC".</td></tr>
  <tr><td>ALC or ARC resources show as replaced in the stack events</td><td>Stop and roll back. Their names must not change; the generator keeps them, so this means <code>gen_stack.py</code> was edited.</td></tr>
  <tr><td>Stack update fails on CloudFront</td><td>Account limits or a name clash. Read the first failed event in the workflow log; the stack rolls back by itself and the other tenants are unaffected.</td></tr>
</table>

<h2>5. Checks after the release</h2>
<table>
  <tr><th style="width:42%">Check</th><th>Expected</th></tr>
  <tr><td>Smoke test in the workflow</td><td>Passes for every tenant: portals, config, health, and each tenant sees exactly its own funds (the codes listed in <code>tenants.json</code>) and none of the others'.</td></tr>
  <tr><td><code>https://&lt;back office&gt;/api/auth/health</code></td><td>The <code>tenants</code> list contains the new code.</td></tr>
  <tr><td>ALC and ARC portals</td><td>Unchanged; still show only their own funds.</td></tr>
  <tr><td>Admin sign-in</td><td>SMS code arrives (test mode: shown in the response and the back-office SMS log).</td></tr>
  <tr><td>Job runs in the new back office</td><td>ANB and APX jobs show a run for the new tenant within the hour.</td></tr>
  <tr><td>Alarms</td><td>None firing.</td></tr>
</table>

<h2 class="pb">6. What changed to make this configuration only</h2>
<table>
  <tr><th style="width:30%">Place</th><th>Before</th><th>Now</th></tr>
  <tr><td><code>Tenancy.cs</code></td><td>Tenant list written in C#.</td><td>Loads <code>tenants.json</code> (embedded resource).</td></tr>
  <tr><td><code>OrdersReferenceData</code></td><td>Funds written in C#.</td><td>Funds from <code>tenants.json</code>.</td></tr>
  <tr><td>db-deploy <code>appsettings.json</code></td><td>Admin email and phone per tenant.</td><td>From <code>tenants.json</code> (the password still comes from Secrets Manager).</td></tr>
  <tr><td><code>Sms.cs</code></td><td>Sender IDs in a switch.</td><td>From <code>tenants.json</code>.</td></tr>
  <tr><td><code>gen_stack.py</code></td><td>Tenant list, X-Ray groups by hand, and "Arc" naming for every non-ALC tenant (a third tenant would have collided).</td><td>Reads <code>tenants.json</code>; X-Ray groups and resource names are generated from the code. ALC and ARC names are unchanged, so their resources are not replaced (the regenerated template was identical to the committed one).</td></tr>
  <tr><td><code>release.sh</code></td><td>Tenant list, names, colours, fund-prefix check and admin text by hand.</td><td>Reads <code>tenants.json</code>; the smoke test checks each tenant's own fund codes.</td></tr>
  <tr><td>Deploy workflow</td><td>No check.</td><td>Fails if <code>oms-stack.yml</code> is out of date with <code>tenants.json</code>.</td></tr>
</table>

<h2>7. Limits and risks</h2>
<table>
  <tr><th style="width:30%">Item</th><th>Detail</th></tr>
  <tr><td>Every service is redeployed</td><td>The list is built into each package, so a new tenant is a full release, not only the new resources. Existing tenants see no change.</td></tr>
  <tr><td>Funds are seeded, not managed</td><td>The file adds missing funds on each release. There is still no "create fund" screen or API in the back office (funds can be edited, not created). Adding a fund later means adding it to the file and releasing.</td></tr>
  <tr><td>The generator needs Python</td><td>Regenerating the template needs Python 3 on the machine that edits the file. The pipeline needs it too (it is on the GitHub runners).</td></tr>
  <tr><td>Shared database size</td><td>All tenants share four databases. Express allows 10 GB each; every tenant brings the limit closer (Orders was estimated to reach it around month 17 with two tenants). Plan a larger edition or PostgreSQL before adding several tenants.</td></tr>
  <tr><td>Shared capacity</td><td>db.t3.micro, Lambda concurrency and the WAF rules are shared. A burst from one tenant can slow the others.</td></tr>
  <tr><td>Cost</td><td>About $0.40 a month for the admin secret; distributions and X-Ray groups cost nothing to hold. Usage (requests, SMS, job time per tenant) is on top.</td></tr>
  <tr><td>Bank credentials</td><td>The ANB and APX jobs are simulated. When real credentials are added, decide whether each tenant has its own and where they are kept; there is no per-tenant credential store yet.</td></tr>
  <tr><td>Custom domains and branding</td><td>Only a name and an accent colour per tenant. A logo, a domain and Arabic templates are not built.</td></tr>
  <tr><td>Removing a tenant</td><td>Remove it from the file and regenerate; the distributions are deleted. Its rows stay in the databases until purged by hand. Keep the data for the legal retention period.</td></tr>
  <tr><td>Not yet tested end to end</td><td>The generator output for a trial third tenant was checked (only additions, no duplicate names), the solution builds and the file loads. A real deploy with a third tenant has not been run.</td></tr>
</table>

<p class="small">Related documents: <code>README.md</code> (tenants and URLs), <code>OMS-Use-Cases-and-Components.pdf</code> (UC-21), <code>OMS-Rate-Limiting.pdf</code>. Regenerate with <code>python docs/src/gen_tenant.py</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'Adding a new tenant')
NL = chr(10)
extra = ('  pre { background: #f1f5f9; border: 1px solid #cbd5e1; border-radius: 4px; padding: 8px 10px; font-size: 8.5pt; white-space: pre-wrap; word-break: break-word; }' + NL + '  td, th { vertical-align: top; }' + NL + '  td code { word-break: break-word; }' + NL)
open(os.path.join(HERE, 'tenant-onboarding.html'), 'w', encoding='utf-8').write(head + extra + '</style>' + NL + '</head>' + NL + '<body>' + NL + BODY + NL + '</body></html>' + NL)
print('ok')
