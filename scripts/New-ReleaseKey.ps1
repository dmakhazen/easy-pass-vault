# Создаёт ключ, которым подписываются версии программы, и записывает его открытую часть в программу.
# Запускается один раз. Папка и пароль спрашиваются в окне; пароль нигде не сохраняется.
# -Check: ничего не создаёт, а проверяет, что ключ в указанной папке (например, копия на флешке) и пароль подходят.
param([switch]$Check)

. "$PSScriptRoot/Environment.ps1"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Push-Location $projectRoot
try {
    $signer = 'tools/ReleaseSigner/ReleaseSigner.csproj'
    & $dotnetExe restore $signer --configfile NuGet.Config --locked-mode -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось подготовить программу подписи.' }
    & $dotnetExe build $signer --no-restore -m:1 -v:q -nologo -clp:NoSummary
    if ($LASTEXITCODE -ne 0) { throw 'Программа подписи не собралась.' }
    $command = if ($Check) { 'check-key' } else { 'new-key' }
    & $dotnetExe tools/ReleaseSigner/bin/Debug/net10.0-windows/ReleaseSigner.dll $command $projectRoot
    if ($LASTEXITCODE -ne 0) { exit 1 } # The reason is written above.
} finally { Pop-Location }
