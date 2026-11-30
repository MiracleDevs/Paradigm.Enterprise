#requires -Version 7.0
param([Parameter(Mandatory)][string]$SolutionDirectory, [Parameter(Mandatory)][string]$ProjectName)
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
    if ($resources.sqlserver.type -cne 'container.v0') { throw 'AppHost must retain the managed SQL Server container.' }
    $optionalResources = @('client', 'redis', 'storage', 'BlobStorageConnection', 'database-explorer', 'storage-explorer', 'e2e-tests', 'database-bootstrap')
    foreach ($name in $optionalResources) {
        if ($resources.PSObject.Properties.Name -icontains $name) { throw "Optional AppHost resource '$name' must remain disabled." }
    }
    Write-Output 'AppHost checks passed: one API, managed SQL Server, SampleConnection injection, optional resources disabled, no plaintext password.'
} finally {
    if (-not $hostProcess.HasExited) { $hostProcess.Kill($true) }
    $hostProcess.WaitForExit()
    $hostProcess.Dispose()
}
