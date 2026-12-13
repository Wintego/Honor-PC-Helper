$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$output = Join-Path $root 'dist'
$project = Join-Path $root 'HonorPCHelper.csproj'
$version = ([xml](Get-Content -Raw $project)).Project.PropertyGroup.Version
if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -cne "v$version") {
    throw "Expected release tag v$version, got $env:GITHUB_REF_NAME"
}

dotnet test (Join-Path $root 'tests/Logic/Logic.csproj') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Logic tests failed ($LASTEXITCODE)" }

if ([System.Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
    $smoke = Join-Path $root 'tests/WindowsSmoke/WindowsSmoke.csproj'
    dotnet build $smoke -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Windows test build failed ($LASTEXITCODE)" }
    foreach ($culture in 'ru-RU', 'en-US', 'zh-CN') {
        dotnet run --project $smoke --no-build -c Release -- --no-capture $culture
        if ($LASTEXITCODE -ne 0) { throw "Windows UI checks failed for $culture ($LASTEXITCODE)" }
    }
}
else {
    Write-Host 'Cross-building for Windows. Run tests/WindowsSmoke on Windows for UI checks.'
}

dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:EnableWindowsTargeting=true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $output
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$exe = Join-Path $output 'HonorPCHelper.exe'
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash.ToLowerInvariant()
"$hash  HonorPCHelper.exe" | Set-Content -Encoding ASCII -Path "$exe.sha256"
if ([System.Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
    dotnet run --project $smoke --no-build -c Release -- --verify-package $exe
    if ($LASTEXITCODE -ne 0) { throw "Release asset validation failed ($LASTEXITCODE)" }
}
Write-Host "Built $exe (SHA-256 $hash)"
