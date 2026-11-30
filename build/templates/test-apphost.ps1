#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$SolutionDirectory,
    [Parameter(Mandatory)][string]$ProjectName,
    [ValidateSet('sqlserver', 'postgresql', 'mysql', 'oracle')][string]$Database = 'sqlserver',
    [bool]$Redis = $false,
    [bool]$Storage = $false
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$solutionRoot = (Resolve-Path -LiteralPath $SolutionDirectory).Path
$hostDirectory = Join-Path $solutionRoot "$ProjectName.AppHost"
$hostAssembly = Join-Path $hostDirectory "bin/Release/net10.0/$ProjectName.AppHost.dll"
$manifestPath = Join-Path $solutionRoot 'apphost-manifest.json'
$validationPassword = 'TemplateValidation-' + [guid]::NewGuid().ToString('N') + '!9'
$startInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
foreach ($argument in @($hostAssembly, '--publisher', 'manifest', '--output-path', $manifestPath)) {
    $startInfo.ArgumentList.Add($argument)
}
$startInfo.WorkingDirectory = $hostDirectory
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
$startInfo.Environment['Database__Password'] = $validationPassword
$hostProcess = [Diagnostics.Process]::Start($startInfo)
$standardOutput = $hostProcess.StandardOutput.ReadToEndAsync()
$standardError = $hostProcess.StandardError.ReadToEndAsync()
try {
    if (-not $hostProcess.WaitForExit(30000)) { throw 'AppHost manifest export timed out.' }
    if ($hostProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $manifestPath)) {
        throw "AppHost manifest export failed: $($standardOutput.GetAwaiter().GetResult()) $($standardError.GetAwaiter().GetResult())"
    }
    $manifestText = Get-Content -LiteralPath $manifestPath -Raw
    if ($manifestText.Contains($validationPassword)) { throw 'AppHost manifest contains a plaintext database password.' }
    $resources = ($manifestText | ConvertFrom-Json).resources
    $projects = @($resources.PSObject.Properties | Where-Object { $_.Value.type -eq 'project.v0' })
    if ($projects.Count -ne 1 -or $projects[0].Name -cne 'api') { throw 'AppHost must publish exactly one API project.' }
    $connection = $resources.api.env.PSObject.Properties | Where-Object { $_.Name -ieq 'ConnectionStrings__SampleConnection' }
    if (-not $connection -or $connection.Value -cne '{sampleconnection.connectionString}') {
        throw 'AppHost must supply the SampleConnection used by the API.'
    }
    $serverName = if ($Database -eq 'postgresql') { 'postgres' } else { $Database }
    if ($resources.PSObject.Properties[$serverName].Value.type -cne 'container.v0') { throw "AppHost must retain the managed $Database container." }
    $optionalResources = @('client', 'database-explorer', 'storage-explorer', 'e2e-tests', 'database-bootstrap')
    foreach ($name in $optionalResources) {
        if ($resources.PSObject.Properties.Name -icontains $name) { throw "Optional AppHost resource '$name' must remain disabled." }
    }
    foreach ($feature in @(@('RedisCacheConnection', $Redis), @('BlobStorageConnection', $Storage))) {
        $connectionName = 'ConnectionStrings__' + $feature[0]
        $present = @($resources.api.env.PSObject.Properties | Where-Object Name -IEQ $connectionName).Count -gt 0
        if ($present -ne $feature[1]) { throw "Unexpected API connection selection: $connectionName." }
    }
    if (($resources.PSObject.Properties.Name -icontains 'redis') -ne $Redis -or
        ($resources.PSObject.Properties.Name -icontains 'storage') -ne $Storage) { throw 'Unexpected Redis or storage resource selection.' }
    Write-Output "AppHost checks passed: $Database, one API, SampleConnection, Redis=$Redis, Storage=$Storage, no plaintext password."
} finally {
    if (-not $hostProcess.HasExited) { $hostProcess.Kill($true) }
    $hostProcess.WaitForExit()
    $hostProcess.Dispose()
}
