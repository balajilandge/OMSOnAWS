# Rebuilds the documents in docs/ from their sources in docs/src (run after every change that affects them):
#   docs/deployment-architecture.png     <- docs/src/deployment-architecture.svg
#   docs/deployment-sequence.png         <- docs/src/deployment-sequence.svg
#   docs/aws-architecture-blocks.png     <- docs/src/aws-architecture-blocks.svg (python docs/src/gen_blocks.py)
#   docs/OMS-on-AWS-Summary.pdf          <- docs/src/summary.html   (embeds the diagram PNG)
#   docs/OMS-Use-Cases-and-Components.pdf <- docs/src/use-cases.html
#   docs/AWS-Services-Used-and-Reasons.pdf <- docs/src/aws-services.html
# Needs Microsoft Edge (or Chrome: set $env:OMS_BROWSER). Usage:  powershell -ExecutionPolicy Bypass -File docs/build-docs.ps1
$ErrorActionPreference = 'Stop'
$docs = $PSScriptRoot
$src = Join-Path $docs 'src'
$browser = if ($env:OMS_BROWSER) { $env:OMS_BROWSER } else { 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' }
function To-Url([string]$path) { 'file:///' + ((Resolve-Path $path).Path -replace '\\', '/') }

# 1. Diagram PNGs (1.5x for sharp text), via a wrapper page sized to each SVG.
# Edge logs harmless noise to stderr, so run it as a separate process and wait for it.
function Invoke-Browser([string[]]$arguments) {
    Start-Process -FilePath $browser -ArgumentList $arguments -Wait -WindowStyle Hidden
}
foreach ($pair in @(@('deployment-architecture.svg', 'deployment-architecture.png'), @('deployment-sequence.svg', 'deployment-sequence.png'), @('aws-architecture-blocks.svg', 'aws-architecture-blocks.png'), @('aws-architecture-overview.svg', 'aws-architecture-overview.png'))) {
    $svg = Join-Path $src $pair[0]
    $size = [regex]::Match((Get-Content $svg -Raw), 'viewBox="0 0 (\d+) (\d+)"')
    $w = $size.Groups[1].Value; $h = $size.Groups[2].Value
    $wrapper = Join-Path ([IO.Path]::GetTempPath()) 'oms-diagram.html'
    Set-Content $wrapper -Encoding utf8 -Value "<!doctype html><html><body style=`"margin:0;overflow:hidden;background:#fff`"><img src=`"$(To-Url $svg)`" width=`"$w`" height=`"$h`"></body></html>"
    Invoke-Browser @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1.5', "--window-size=$w,$h",
        "`"--screenshot=$(Join-Path $docs $pair[1])`"", (To-Url $wrapper))
}

# 2. PDFs (the summary embeds the PNG built above).
foreach ($pair in @(@('summary.html', 'OMS-on-AWS-Summary.pdf'), @('use-cases.html', 'OMS-Use-Cases-and-Components.pdf'), @('aws-services.html', 'AWS-Services-Used-and-Reasons.pdf'), @('database-deployment.html', 'OMS-Database-Deployment-and-Rollback.pdf'), @('app-rollback.html', 'OMS-Application-Rollback.pdf'), @('db-deploy-guide.html', 'OMS-Database-Deployment-Guide.pdf'), @('interview-incidents.html', 'AWS-Production-Issues-Interview-Guide.pdf'), @('rate-limiting.html', 'OMS-Rate-Limiting.pdf'), @('service-communication.html', 'OMS-Orders-Cash-Communication.pdf'), @('aws-cost-estimate.html', 'OMS-AWS-Monthly-Cost-Estimate.pdf'), @('disaster-recovery.html', 'OMS-Disaster-Recovery-Plan.pdf'), @('warm-standby-cost.html', 'OMS-Warm-Standby-Monthly-Cost.pdf'), @('cost-roadmap.html', 'OMS-Infrastructure-Cost-Roadmap.pdf'), @('static-ip-integration.html', 'Interview-Fixed-IP-for-Third-Party-Bank-API.pdf'), @('aws-dev-tools.html', 'AWS-Developer-Tools-and-Downloads.pdf'), @('tenant-onboarding.html', 'OMS-Adding-a-New-Tenant.pdf'))) {
    Invoke-Browser @('--headless=new', '--disable-gpu', '--no-pdf-header-footer', '--allow-file-access-from-files',
        "`"--print-to-pdf=$(Join-Path $docs $pair[1])`"", (To-Url (Join-Path $src $pair[0])))
}
Get-ChildItem $docs -File | Where-Object { $_.Extension -in '.png', '.pdf' } | Select-Object Name, Length, LastWriteTime
