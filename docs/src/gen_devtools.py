# Generates docs/src/aws-dev-tools.html (AWS developer tools: what they are, how this project uses them, where to download). Run: python docs/src/gen_devtools.py
import os

HERE = os.path.dirname(os.path.abspath(__file__))


def link(url, text=None):
    return f'<a href="{url}">{text or url}</a>'


TOOLS = [
    # name, what, use in this project, download, need
    ('AWS CLI v2',
     'Command-line client for every AWS service.',
     'Check the stack (<code>omsonaws</code>), read logs, look at queues and snapshots, and open the database tunnel through Session Manager. The release scripts in <code>infra/</code> call it.',
     link('https://awscli.amazonaws.com/AWSCLIV2.msi', 'AWSCLIV2.msi (Windows)') + '<br>' + link('https://aws.amazon.com/cli/', 'aws.amazon.com/cli'),
     'Yes. Already installed on this machine.'),
    ('Session Manager plugin',
     'Add-on for the AWS CLI that lets <code>aws ssm start-session</code> open a port-forwarding tunnel.',
     'The bastion tunnel to the database (<code>BastionPortForwardCommand</code>) for SSMS. Without it the command fails with "SessionManagerPlugin is not found".',
     link('https://s3.amazonaws.com/session-manager-downloads/plugin/latest/windows/SessionManagerPluginSetup.exe', 'SessionManagerPluginSetup.exe') + '<br>' + link('https://docs.aws.amazon.com/systems-manager/latest/userguide/session-manager-working-with-install-plugin.html', 'install guide'),
     'Yes, if you ever connect to the database from your laptop.'),
    ('.NET SDK',
     'Compiler and runtime for the solution (.NET 10).',
     'Builds <code>api/</code>, <code>jobs/</code> and <code>db/</code>; the base for the Lambda tools below.',
     link('https://dotnet.microsoft.com/download', 'dotnet.microsoft.com/download'),
     'Yes, to build and run the code.'),
    ('.NET Lambda tools<br><span class="small">(Amazon.Lambda.Tools)</span>',
     '.NET global tool that packages and deploys Lambda functions from the command line. Companion package <code>Amazon.Lambda.Templates</code> adds project templates.',
     'Packaging and deploying a single function by hand, or listing functions. The pipeline already packages and releases the Lambdas, so this is optional.',
     'NuGet, installed with the .NET SDK:<br><code>dotnet tool install -g Amazon.Lambda.Tools</code><br>' + link('https://www.nuget.org/packages/Amazon.Lambda.Tools', 'nuget.org/packages/Amazon.Lambda.Tools'),
     'No. Optional.'),
    ('AWS SAM CLI',
     'Serverless Application Model tool: build, test locally, deploy and tail logs for Lambda and API Gateway.',
     'Run a Lambda locally in a container and invoke it with a test event. The project is not written in SAM (it uses plain CloudFormation), so use it only for local testing.',
     link('https://github.com/aws/aws-sam-cli/releases/latest/download/AWS_SAM_CLI_64_PY3.msi', 'AWS_SAM_CLI_64_PY3.msi (Windows)') + '<br>' + link('https://docs.aws.amazon.com/serverless-application-model/latest/developerguide/install-sam-cli.html', 'install guide'),
     'No. Optional. Local invoke also needs Docker.'),
    ('AWS Toolkit',
     'IDE extension to browse AWS resources, invoke Lambdas, read logs and manage stacks without leaving the editor.',
     'Look at Lambda functions, log groups, queues and the CloudFormation stack from Visual Studio, VS Code or Rider.',
     'Visual Studio: "AWS Toolkit with Amazon Q" from the Extensions manager or ' + link('https://aws.amazon.com/visualstudio/', 'aws.amazon.com/visualstudio') + '<br>VS Code: "AWS Toolkit" in the Marketplace<br>JetBrains Rider: "AWS Toolkit" in the plugin marketplace',
     'No. Optional, a convenience.'),
    ('SQL Server Management Studio (SSMS)',
     'Microsoft\'s tool for querying SQL Server.',
     'Look at the data in the four databases through the bastion tunnel (server <code>localhost,14333</code>).',
     link('https://aka.ms/ssmsfullsetup', 'aka.ms/ssmsfullsetup') + '<br>' + link('https://learn.microsoft.com/sql/ssms/download-sql-server-management-studio-ssms', 'download page'),
     'Only for database work.'),
    ('GitHub CLI (gh)',
     'GitHub from the terminal: workflow runs, variables, pull requests.',
     'See the deploy workflow run and set the repository variables (<code>ALARM_EMAIL</code>, <code>WAF_MODE</code>, <code>BASTION_STATE</code>) without the web page.',
     link('https://cli.github.com/', 'cli.github.com'),
     'No. Optional. Not installed on this machine.'),
    ('cfn-lint',
     'Checks a CloudFormation template for errors and bad practice before you deploy.',
     'Validate <code>infra/oms-stack.yml</code> locally. It would have caught template mistakes before a deploy.',
     '<code>pip install cfn-lint</code><br>' + link('https://github.com/aws-cloudformation/cfn-lint', 'github.com/aws-cloudformation/cfn-lint'),
     'Recommended. Not installed on this machine.'),
]

rows = ''.join(f'<tr><td><b>{n}</b></td><td>{w}</td><td>{u}</td><td>{d}</td><td>{need}</td></tr>' for n, w, u, d, need in TOOLS)

BODY = f'''<div class="cover">
  <h1>AWS developer tools: what to install and how this project uses them</h1>
  <div class="sub">Download links, install commands and everyday commands for the AWS CLI, Session Manager plugin, .NET Lambda tools, SAM CLI, AWS Toolkit and the tools around them</div>
  <div class="meta">
    <div>Platform<b>Windows 11</b></div>
    <div>Region / stack<b>us-east-1 / omsonaws</b></div>
    <div>Required<b>AWS CLI, .NET SDK</b></div>
    <div>Everything else<b>optional</b></div>
  </div>
</div>

<div class="callout"><b>You do not need most of these to release the system.</b> Builds and releases run in GitHub Actions with CloudFormation (<code>infra/oms-stack.yml</code>, <code>infra/scripts/release.sh</code>) and sign in to AWS with OIDC, so no tool on your laptop is part of the pipeline. These tools are for looking at the system, debugging and one-off work. The links were written from memory of the official pages and have not been opened today; if one has moved, use the install guide link or the vendor's search page.</div>

<h2>1. At a glance</h2>
<table>
  <tr><th style="width:15%">Tool</th><th style="width:19%">What it is</th><th style="width:25%">Use in this project</th><th style="width:25%">Download</th><th>Need it?</th></tr>
  {rows}
</table>

<h2 class="pb">2. Install order that works</h2>
<ol>
  <li><b>.NET SDK</b> (for the code and the Lambda tools).</li>
  <li><b>AWS CLI v2</b>, then close and reopen the terminal so the <code>aws</code> command is found. Check with <code>aws --version</code>.</li>
  <li><b>Session Manager plugin</b>, if you will open the database tunnel. Check with <code>session-manager-plugin</code>; it prints a short message when installed.</li>
  <li><b>Sign in</b> (section 3) and run <code>aws sts get-caller-identity</code> to confirm which account you are in.</li>
  <li><b>Optional:</b> SAM CLI (also needs Docker Desktop for local invoke), .NET Lambda tools, AWS Toolkit, GitHub CLI, cfn-lint.</li>
</ol>
<h3>Install commands (PowerShell)</h3>
<table>
  <tr><th style="width:34%">Tool</th><th>Command</th></tr>
  <tr><td>.NET Lambda tools</td><td><code>dotnet tool install -g Amazon.Lambda.Tools</code></td></tr>
  <tr><td>Lambda project templates</td><td><code>dotnet new install Amazon.Lambda.Templates</code></td></tr>
  <tr><td>Update the Lambda tools</td><td><code>dotnet tool update -g Amazon.Lambda.Tools</code></td></tr>
  <tr><td>cfn-lint (needs Python)</td><td><code>pip install cfn-lint</code></td></tr>
  <tr><td>AWS CLI, SAM CLI, Session Manager plugin, SSMS, GitHub CLI</td><td>Run the installer from the download column (each is a normal Windows installer).</td></tr>
</table>

<h2>3. Signing in to AWS from the command line</h2>
<ul>
  <li><b>Interactive login:</b> <code>aws login</code> opens a browser and stores short-lived credentials. When a command says "Your session has expired", run it again.</li>
  <li><b>Identity Center (SSO):</b> <code>aws configure sso</code> once, then <code>aws sso login</code>. This is the better choice for the team and for production than using the root user.</li>
  <li><b>Never</b> create long-lived access keys for yourself or put keys in the repository. The pipeline uses OIDC and the role <code>GitHubActions-OMSOnAWS</code>.</li>
  <li><b>Region:</b> the system runs in <code>us-east-1</code>. Add <code>--region us-east-1</code> or set it with <code>aws configure set region us-east-1</code>.</li>
</ul>

<h2 class="pb">4. Everyday commands for this project</h2>
<h3>AWS CLI</h3>
<table>
  <tr><th style="width:44%">Command</th><th>What it does</th></tr>
  <tr><td><code>aws sts get-caller-identity</code></td><td>Shows which account and identity you are signed in as.</td></tr>
  <tr><td><code>aws cloudformation describe-stacks --stack-name omsonaws --query "Stacks[0].StackStatus"</code></td><td>Stack state (for example <code>CREATE_COMPLETE</code>, <code>UPDATE_ROLLBACK_COMPLETE</code>).</td></tr>
  <tr><td><code>aws cloudformation describe-stack-events --stack-name omsonaws --max-items 20</code></td><td>Latest events: the first failure explains a rollback.</td></tr>
  <tr><td><code>aws cloudformation describe-stacks --stack-name omsonaws --query "Stacks[0].Outputs"</code></td><td>Stack outputs: portal URLs, the bastion tunnel command, the Elastic IP once added.</td></tr>
  <tr><td><code>aws logs tail &lt;log-group-name&gt; --follow --since 15m</code></td><td>Live Lambda or job logs. List the groups with <code>aws logs describe-log-groups --query "logGroups[].logGroupName"</code>.</td></tr>
  <tr><td><code>aws sqs get-queue-attributes --queue-url &lt;url&gt; --attribute-names ApproximateNumberOfMessages</code></td><td>Messages waiting in a queue or dead-letter queue.</td></tr>
  <tr><td><code>aws rds describe-db-snapshots --query "DBSnapshots[].[DBSnapshotIdentifier,Status]"</code></td><td>Database snapshots (the pre-deploy snapshots, newest 3).</td></tr>
  <tr><td><code>aws ssm start-session --target &lt;bastion id&gt; --document-name AWS-StartPortForwardingSessionToRemoteHost --parameters host=&lt;db endpoint&gt;,portNumber=1433,localPortNumber=14333</code></td><td>Database tunnel for SSMS. The full command is the stack output <code>BastionPortForwardCommand</code>. Needs the Session Manager plugin and the bastion switched on.</td></tr>
  <tr><td><code>aws lambda invoke --function-name &lt;name&gt; out.json</code></td><td>Calls a function once and saves the response.</td></tr>
  <tr><td><code>aws cloudwatch describe-alarms --state-value ALARM</code></td><td>Alarms that are firing now.</td></tr>
</table>
<h3>.NET Lambda tools</h3>
<table>
  <tr><th style="width:44%">Command</th><th>What it does</th></tr>
  <tr><td><code>dotnet lambda list-functions</code></td><td>Lists Lambda functions in the current region.</td></tr>
  <tr><td><code>dotnet lambda package -o out.zip</code></td><td>Builds a deployment package from a Lambda project folder.</td></tr>
  <tr><td><code>dotnet lambda deploy-function &lt;name&gt;</code></td><td>Uploads and updates one function by hand. In this project the pipeline does this for every release, so a manual deploy is only for experiments in a test account.</td></tr>
  <tr><td><code>dotnet lambda invoke-function &lt;name&gt; --payload "{{}}"</code></td><td>Invokes a function and prints the result and the log.</td></tr>
</table>
<h3>SAM CLI</h3>
<table>
  <tr><th style="width:44%">Command</th><th>What it does</th></tr>
  <tr><td><code>sam local invoke &lt;Function&gt; -e event.json</code></td><td>Runs a function locally in a container with a test event. Needs Docker and a SAM or CloudFormation template that describes the function.</td></tr>
  <tr><td><code>sam logs --stack-name omsonaws --tail</code></td><td>Tails the logs of the functions in a deployed stack.</td></tr>
  <tr><td><code>sam validate --template infra/oms-stack.yml</code></td><td>Basic template check. For a deeper check use cfn-lint.</td></tr>
</table>
<h3>Others</h3>
<table>
  <tr><th style="width:44%">Command</th><th>What it does</th></tr>
  <tr><td><code>cfn-lint infra/oms-stack.yml</code></td><td>Lints the stack template before a push.</td></tr>
  <tr><td><code>gh run list --limit 5</code> / <code>gh run watch</code></td><td>Recent deploy workflow runs and live progress.</td></tr>
  <tr><td><code>gh variable set ALARM_EMAIL</code></td><td>Sets the repository variable the deploy now requires (it prompts for the value).</td></tr>
</table>

<h2>5. Which tool for which job</h2>
<table>
  <tr><th style="width:42%">Job</th><th>Use</th></tr>
  <tr><td>Release the system</td><td>Nothing local: push to <code>main</code> (GitHub Actions, OIDC, CloudFormation).</td></tr>
  <tr><td>Check what is deployed and why a deploy failed</td><td>AWS CLI (stack events, logs) or the AWS Toolkit.</td></tr>
  <tr><td>Look at database data</td><td>Session Manager plugin + AWS CLI tunnel + SSMS.</td></tr>
  <tr><td>Test one Lambda quickly in a test account</td><td>.NET Lambda tools (<code>invoke-function</code>) or <code>aws lambda invoke</code>.</td></tr>
  <tr><td>Run a Lambda on your laptop</td><td>SAM CLI with Docker (or run the API projects directly with <code>dotnet run</code>, as in local development).</td></tr>
  <tr><td>Check a template change before pushing</td><td>cfn-lint.</td></tr>
  <tr><td>Watch a deploy</td><td>GitHub CLI, or the Actions tab on GitHub.</td></tr>
</table>

<h2 class="pb">6. Common problems</h2>
<table>
  <tr><th style="width:34%">Message or symptom</th><th>Cause and fix</th></tr>
  <tr><td>"aws is not recognized"</td><td>The terminal was open during the install. Close it and open a new one.</td></tr>
  <tr><td>"Your session has expired. Please reauthenticate"</td><td>Run <code>aws login</code> (or <code>aws sso login</code>).</td></tr>
  <tr><td>"SessionManagerPlugin is not found"</td><td>Install the Session Manager plugin and reopen the terminal.</td></tr>
  <tr><td>Tunnel starts but SSMS cannot connect</td><td>The bastion is off (<code>BASTION_STATE=Disabled</code>), or you used the wrong local port. SSMS connects to <code>localhost,14333</code>.</td></tr>
  <tr><td>"Unable to locate credentials" or access denied</td><td>You are signed in to a different account or lack the permission. Run <code>aws sts get-caller-identity</code> and compare with the expected account.</td></tr>
  <tr><td><code>dotnet lambda</code> not found</td><td>The global tool folder is not on PATH. Reopen the terminal; the tool installs to <code>%USERPROFILE%\\.dotnet\\tools</code>.</td></tr>
  <tr><td><code>sam local invoke</code> fails to start</td><td>Docker Desktop is not running or not installed.</td></tr>
  <tr><td>Wrong region results</td><td>Add <code>--region us-east-1</code>.</td></tr>
</table>

<h2>7. Official documentation</h2>
<table>
  <tr><th style="width:34%">Topic</th><th>Link</th></tr>
  <tr><td>AWS CLI user guide</td><td>{link('https://docs.aws.amazon.com/cli/latest/userguide/getting-started-install.html')}</td></tr>
  <tr><td>Session Manager</td><td>{link('https://docs.aws.amazon.com/systems-manager/latest/userguide/session-manager.html')}</td></tr>
  <tr><td>AWS Lambda for .NET and the Lambda tools</td><td>{link('https://docs.aws.amazon.com/lambda/latest/dg/lambda-csharp.html')}</td></tr>
  <tr><td>AWS SAM</td><td>{link('https://docs.aws.amazon.com/serverless-application-model/latest/developerguide/what-is-sam.html')}</td></tr>
  <tr><td>AWS Toolkit for Visual Studio</td><td>{link('https://docs.aws.amazon.com/toolkit-for-visual-studio/latest/user-guide/welcome.html')}</td></tr>
  <tr><td>AWS CloudFormation</td><td>{link('https://docs.aws.amazon.com/cloudformation/')}</td></tr>
</table>
<p class="small">Related documents: <code>README.md</code> (database tunnel and release steps), <code>AWS-Services-Used-and-Reasons.pdf</code>. Regenerate with <code>python docs/src/gen_devtools.py</code>.</p>
'''

head = open(os.path.join(HERE, 'aws-services.html'), encoding='utf-8').read().split('</style>')[0].replace('AWS Services used and reasons', 'AWS developer tools')
NL = chr(10)
extra = ('  td, th { vertical-align: top; }' + NL + '  td code { word-break: break-word; }' + NL)
open(os.path.join(HERE, 'aws-dev-tools.html'), 'w', encoding='utf-8').write(head + extra + '</style>' + NL + '</head>' + NL + '<body>' + NL + BODY + NL + '</body></html>' + NL)
print('ok')
