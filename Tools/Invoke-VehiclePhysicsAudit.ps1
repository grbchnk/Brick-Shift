param(
    [string] $OutputPath = (Join-Path $PSScriptRoot '../Logs/VehiclePhysicsAudit.json'),
    [string] $AuditScript = 'VehiclePhysicsAudit.cs'
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$descriptorPath = Join-Path $project 'Library/Pipeline/.unity-pipeline-port'
if (-not (Test-Path -LiteralPath $descriptorPath)) {
    throw 'Open the Brick Shift project in Unity and enter Play Mode.'
}
$editor = Get-Content -LiteralPath $descriptorPath -Raw | ConvertFrom-Json
$payload = @{
    command = 'eval_file'
    parameters = @{
        file = Join-Path $PSScriptRoot $AuditScript
        timeout = 120000
    }
} | ConvertTo-Json -Compress

$response = Invoke-RestMethod -Uri "http://127.0.0.1:$($editor.port)/api/exec" `
    -Headers @{ Authorization = 'Bearer ' + $editor.evalToken } `
    -Method Post -ContentType 'application/json' -Body $payload -TimeoutSec 135
$audit = $response.result
if (-not $response.success -or -not $audit.success) {
    $diagnostics = $audit.diagnostics | ForEach-Object { "$($_.id) at line $($_.line): $($_.message)" }
    $details = (@($response.errorDetails, $audit.errorDetails) + @($diagnostics)) -join "`n"
    throw "Unity vehicle audit failed. $details"
}
$rows = @($audit.result)
ConvertTo-Json -InputObject $rows -Depth 8 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Output "Wrote $($rows.Count) runs to $OutputPath"
