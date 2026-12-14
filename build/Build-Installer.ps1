<#
.SYNOPSIS
  Gera o instalador do FragBoost: testes, publish self-contained, assinatura opcional, Inno Setup,
  hash SHA-256 e verificação no Microsoft Defender.

.PARAMETER UpdateRepository
  Repositório "dono/nome" do GitHub de onde vêm as atualizações. Vazio = atualização não configurada.

.PARAMETER SkipTests
  Pula o dotnet test (use só para gerar de novo um instalador já testado).

.NOTES
  Assinatura: defina $env:FRAGBOOST_CERT_THUMBPRINT com a impressão digital (SHA-1) de um certificado de
  assinatura de código instalado no repositório "Pessoal" do usuário. Sem a variável, o instalador sai sem
  assinatura (o Windows SmartScreen avisa "editor desconhecido").
  Opcional: $env:FRAGBOOST_TIMESTAMP_URL (padrão http://timestamp.digicert.com).
#>
[CmdletBinding()]
param(
    [string]$UpdateRepository = '',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
# Pasta curta para o publish: o Inno Setup não lê caminhos com mais de 260 caracteres.
$publish = Join-Path ([IO.Path]::GetTempPath()) "FragBoost-publish-$PID"

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

function Find-Tool($name, [string[]]$candidates) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    return $null
}

# Versão: Directory.Build.props
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'Versão não encontrada em Directory.Build.props.' }
Write-Host "FragBoost $version"

if (-not $SkipTests) {
    Step 'Testes'
    dotnet test (Join-Path $root 'FragBoost.slnx') -c Release -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Os testes falharam: instalador não gerado.' }
}

Step 'Publish (self-contained, win-x64)'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src\FragBoost.App\FragBoost.App.csproj') -c Release -r win-x64 --self-contained true `
    -o $publish -nologo "-p:FragBoostUpdateRepository=$UpdateRepository"
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou.' }

Step 'Conferindo o PresentMon empacotado'
$pm = Get-ChildItem $publish -Recurse -Filter 'PresentMon-*.exe' | Select-Object -First 1
$expected = (Get-Content (Join-Path $root 'tools\presentmon\*.sha256') | Select-Object -First 1).Split(' ')[0].Trim().ToLowerInvariant()
$actual = (Get-FileHash $pm.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $expected) { throw "PresentMon com hash diferente do esperado: $actual" }
Write-Host "$($pm.Name): SHA-256 confere"

# Assinatura opcional
$thumb = $env:FRAGBOOST_CERT_THUMBPRINT
$signArgs = $null
if ($thumb) {
    Step 'Assinando os binários do FragBoost'
    $kits = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    $signtool = Find-Tool 'signtool.exe' @($kits.FullName)
    if (-not $signtool) { throw 'signtool.exe não encontrado (instale o Windows SDK).' }
    $timestamp = if ($env:FRAGBOOST_TIMESTAMP_URL) { $env:FRAGBOOST_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }
    $signArgs = "sign /sha1 $thumb /fd sha256 /tr $timestamp /td sha256"
    # Só os arquivos do próprio FragBoost; os do .NET e do PresentMon já vêm assinados pelos autores.
    $own = Get-ChildItem $publish -File | Where-Object { $_.Name -like 'FragBoost*.exe' -or $_.Name -like 'FragBoost*.dll' }
    foreach ($file in $own) {
        & $signtool sign /sha1 $thumb /fd sha256 /tr $timestamp /td sha256 $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Falha ao assinar $($file.Name)" }
    }
} else {
    Write-Host "`nSem FRAGBOOST_CERT_THUMBPRINT: instalador sem assinatura digital." -ForegroundColor Yellow
}

Step 'Inno Setup'
New-Item -ItemType Directory -Force $artifacts | Out-Null
$iscc = Find-Tool 'ISCC.exe' @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe")
if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install JRSoftware.InnoSetup' }
$isccArgs = @("/DAppVersion=$version", "/DPublishDir=$publish", "/DOutputDir=$artifacts", '/Q')
if ($signArgs) { $isccArgs += @('/DSIGN', "/Sfragboost=`"$signtool`" $signArgs `$f") }
& $iscc @isccArgs (Join-Path $root 'installer\FragBoost.iss')
$isccExit = $LASTEXITCODE
Remove-Item $publish -Recurse -Force
if ($isccExit -ne 0) { throw 'O Inno Setup falhou.' }

$setup = Join-Path $artifacts "FragBoost-Setup-$version.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash *$(Split-Path $setup -Leaf)" | Set-Content -Encoding ascii "$setup.sha256"

Step 'Microsoft Defender'
$mp = Find-Tool 'MpCmdRun.exe' @(
    (Get-ChildItem "$env:ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1).FullName,
    "$env:ProgramFiles\Windows Defender\MpCmdRun.exe")
if ($mp) {
    & $mp -Scan -ScanType 3 -File $setup -DisableRemediation
    switch ($LASTEXITCODE) {
        0 { Write-Host 'Defender: nenhuma ameaça encontrada.' -ForegroundColor Green }
        2 { throw 'Defender encontrou ameaça no instalador.' }
        default { Write-Warning "Defender terminou com código $LASTEXITCODE (verificação não concluída)." }
    }
} else {
    Write-Warning 'MpCmdRun.exe não encontrado: verificação do Defender não feita.'
}

$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "`nPronto: $setup ($size MB)`nSHA-256: $hash" -ForegroundColor Green
if (-not $thumb) { Write-Host 'Lembrete: sem assinatura, o SmartScreen mostra "editor desconhecido" na primeira execução.' -ForegroundColor Yellow }
