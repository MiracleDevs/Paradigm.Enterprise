#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$TemplatePackage,
    [Parameter(Mandatory)][string]$NuGetConfig,
    [Parameter(Mandatory)][string]$PackageCache,
    [string]$WorkDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repositoryRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
if (-not $WorkDirectory) { $WorkDirectory = Join-Path $repositoryRoot "artifacts/template-options-tests/$([guid]::NewGuid().ToString('N'))" }
$workRoot = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($WorkDirectory)).FullName
$hive = Join-Path $workRoot 'hive'
$configuration = (Resolve-Path -LiteralPath $NuGetConfig).Path
$package = (Resolve-Path -LiteralPath $TemplatePackage).Path
$cache = [IO.Path]::GetFullPath($PackageCache)
function Invoke-DotNet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') failed: $LASTEXITCODE." }
}
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
function Read-EntryJson($Archive, [string]$Name) {
    $reader = [IO.StreamReader]::new($Archive.GetEntry($Name).Open())
    try { return $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
}
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $metadata = Read-EntryJson $archive 'content/.template.config/template.json'
    $ide = Read-EntryJson $archive 'content/.template.config/ide.host.json'
    $cli = Read-EntryJson $archive 'content/.template.config/dotnetcli.host.json'
    $parameters = @($metadata.symbols.PSObject.Properties | Where-Object { $_.Value.type -eq 'parameter' })
    foreach ($parameter in $parameters) {
        $visible = @($ide.symbolInfo | Where-Object { $_.id -ceq $parameter.Name -and $_.isVisible })
        Assert-True ($visible.Count -eq 1 -and $visible[0].name.text -ceq $parameter.Value.displayName) "Visual Studio must expose the same parameter: $($parameter.Name)."
        Assert-True ($null -ne $cli.symbolInfo.PSObject.Properties[$parameter.Name]) "CLI alias missing: $($parameter.Name)."
    }
    Assert-True ($parameters.Count -eq 7) 'Expected database and six feature options in both hosts.'
} finally { $archive.Dispose() }
Write-Output 'PASS: packaged Visual Studio and CLI metadata expose the same database and feature options.'
Invoke-DotNet @('new', '--debug:custom-hive', $hive, 'install', $package)
$scenarios = @()
foreach ($engine in @('sqlserver', 'postgresql', 'mysql', 'oracle')) {
    $scenarios += @{ Engine=$engine; Name="$engine-minimal"; Aspire=$false; Redis=$false; Storage=$false; Docs=$false; Generator=$false; Insights=$false }
    $scenarios += @{ Engine=$engine; Name="$engine-aspire"; Aspire=$true; Redis=$false; Storage=$false; Docs=$true; Generator=$true; Insights=$true }
}
$scenarios += @{ Engine='postgresql'; Name='redis-storage'; Aspire=$false; Redis=$true; Storage=$true; Docs=$false; Generator=$true; Insights=$false }
$scenarios += @{ Engine='mysql'; Name='redis-only'; Aspire=$false; Redis=$true; Storage=$false; Docs=$true; Generator=$false; Insights=$false }
$scenarios += @{ Engine='oracle'; Name='storage-only'; Aspire=$false; Redis=$false; Storage=$true; Docs=$false; Generator=$false; Insights=$false }
foreach ($scenario in $scenarios) {
    $root = Join-Path $workRoot $scenario.Name
    $name = 'WizardValidation.Application'
    $includeAspire = $scenario.Aspire -or $scenario.Redis -or $scenario.Storage
    $arguments = @('new', '--debug:custom-hive', $hive, 'paradigm-webapi', '--name', $name, '--output', $root, '--database', $scenario.Engine)
    foreach ($pair in @(@('aspire','Aspire'), @('redis','Redis'), @('storage','Storage'), @('api-docs','Docs'), @('code-generator','Generator'), @('application-insights','Insights'))) {
        $arguments += @("--$($pair[0])", $scenario[$pair[1]].ToString().ToLowerInvariant())
    }
    $preview = & dotnet @($arguments + '--dry-run')
    if ($LASTEXITCODE -ne 0) { throw "Template preview failed: $preview" }
    Assert-True (-not (Test-Path -LiteralPath $root)) 'Template preview must not write the output directory.'
    Invoke-DotNet $arguments
    [xml]$solution = Get-Content -LiteralPath (Join-Path $root "$name.slnx") -Raw
    $projects = @($solution.SelectNodes('//Project') | ForEach-Object { $_.GetAttribute('Path') })
    Assert-True ($projects.Count -eq (6 + [int]$includeAspire + [int]$scenario.Generator)) 'Unexpected generated project count.'
    foreach ($project in $projects) { Assert-True (Test-Path -LiteralPath (Join-Path $root $project)) "Missing project: $project." }
    Assert-True ((Test-Path -LiteralPath (Join-Path $root "$name.AppHost")) -eq $includeAspire) 'Incorrect AppHost file selection.'
    Assert-True ((Test-Path -LiteralPath (Join-Path $root 'aspire.config.json')) -eq $includeAspire) 'Incorrect Aspire configuration selection.'
    Assert-True ((Test-Path -LiteralPath (Join-Path $root "$name.CodeGenerator")) -eq $scenario.Generator) 'Incorrect code-generator file selection.'
    [xml]$dataProject = Get-Content -LiteralPath (Join-Path $root "$name.Data/$name.Data.csproj") -Raw
    $adapter = switch ($scenario.Engine) { 'sqlserver' {'SqlServer'} 'postgresql' {'PostgreSql'} 'mysql' {'MySql'} 'oracle' {'Oracle'} }
    $dataReferences = $dataProject.SelectNodes('//PackageReference')
    Assert-True ($dataReferences.Count -eq 1 -and $dataReferences[0].GetAttribute('Include') -ceq "Paradigm.Enterprise.Data.$adapter") 'Incorrect database adapter selection.'
    [xml]$apiProject = Get-Content -LiteralPath (Join-Path $root "$name.WebApi/$name.WebApi.csproj") -Raw
    $launchSettings = Get-Content -LiteralPath (Join-Path $root "$name.WebApi/Properties/launchSettings.json") -Raw | ConvertFrom-Json
    Assert-True ($launchSettings.profiles.https.launchBrowser -eq $scenario.Docs) 'Browser launch must follow API documentation selection.'
    Assert-True (($null -ne $apiProject.SelectSingleNode('//PackageReference[@Include="Scalar.AspNetCore"]')) -eq $scenario.Docs) 'Incorrect API documentation package selection.'
    Assert-True (($null -ne $apiProject.SelectSingleNode('//PackageReference[@Include="Microsoft.ApplicationInsights.AspNetCore"]')) -eq $scenario.Insights) 'Incorrect telemetry package selection.'
    if ($scenario.Engine -ne 'sqlserver') {
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $root "$name.WebApi/Exceptions/Handlers/ForeignKeyExceptionMatcher.cs"))) 'SQL Server sample exception matchers must not leak to other engines.'
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $root "$name.CodeGenerator/Generators/StoredProcedureMapperGenerator.cs"))) 'SQL Server sample mapper generator must not leak to other engines.'
    }
    Invoke-DotNet @('restore', (Join-Path $root "$name.slnx"), '--configfile', $configuration, '--packages', $cache, '--disable-parallel', '--disable-build-servers', '--verbosity', 'quiet')
    Invoke-DotNet @('build', (Join-Path $root "$name.slnx"), '--configuration', 'Release', '--no-restore', '--disable-build-servers', '--maxcpucount:1', '--warnaserror', '--verbosity', 'quiet')
    if ($includeAspire) {
        & (Join-Path $PSScriptRoot '../test-apphost.ps1') -SolutionDirectory $root -ProjectName $name -Database $scenario.Engine -Redis $scenario.Redis -Storage $scenario.Storage
    }
    if ($scenario.Name -in @('sqlserver-aspire','redis-storage')) {
        & (Join-Path $PSScriptRoot '../test-host.ps1') -SolutionDirectory $root -ProjectName $name -ApiDocs $scenario.Docs
    }
    Write-Output "PASS: $($scenario.Name) file selection, package selection, build and resource manifest."
}
Write-Output "Template option matrix passed: $($scenarios.Count) combinations. Artifacts: $workRoot"
