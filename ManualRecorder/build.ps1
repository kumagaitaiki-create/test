$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

dotnet --info
dotnet restore .\ManualRecorder.sln
dotnet build .\ManualRecorder.sln --configuration Release --no-restore
dotnet test .\tests\ManualRecorder.Tests\ManualRecorder.Tests.csproj --configuration Release --no-build
dotnet test .\tests\ManualRecorder.Wpf.Tests\ManualRecorder.Wpf.Tests.csproj --configuration Release --no-build

$publish = Join-Path $PSScriptRoot "publish"
Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish .\src\ManualRecorder\ManualRecorder.csproj `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $publish `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None

$compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue
if (-not $compiler) {
    $known = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    $compiler = $known | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $compiler) {
    throw "Inno Setup 6 (ISCC.exe) が必要です。"
}
New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot "dist") -Force | Out-Null
if ($compiler -is [System.Management.Automation.ApplicationInfo]) {
    & $compiler.Source ".\installer\ManualRecorder.iss"
} else {
    & $compiler ".\installer\ManualRecorder.iss"
}
if ($LASTEXITCODE -ne 0) {
    throw "インストーラーの作成に失敗しました。"
}
Write-Host "生成物:"
Write-Host "  publish\ManualRecorder.exe"
Write-Host "  dist\ManualRecorder_Setup.exe"
