# Выпускает версию программы с этого компьютера: сборка, тесты, подпись, проверка подписи, отправка на GitHub.
# Номер версии берётся из <Version> в EasyPassVault.App.csproj, список изменений — из release-notes.json,
# текст страницы выпуска — из docs/releases/{версия}.md.
# До вопроса «Опубликовать?» на GitHub ничего не отправляется. -Prepare: всё то же самое, но без отправки.
# Вход в GitHub: аккаунт dmakhazen, сохранённый в Git для Windows. Он нужен только командам gh и git и нигде не записывается.
param([switch]$Prepare)

. "$PSScriptRoot/Environment.ps1"
. "$PSScriptRoot/Progress.ps1"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$repository = 'dmakhazen/easy-pass-vault'
$account = 'dmakhazen'
$signerDll = 'tools/ReleaseSigner/bin/Debug/net10.0-windows/ReleaseSigner.dll'

function Assert-Ok([string]$Message) { if ($LASTEXITCODE -ne 0) { throw $Message } }
$all = if ($Prepare) { 5 } else { 6 }
$step = 0
function Get-Title([string]$Text) { $script:step++; "[$script:step из $all] $Text" }
function Write-Need([string]$Text) { Write-Host "`n>>> НУЖНЫ ВЫ: $Text" -ForegroundColor Yellow }

# Токен видят только эти две команды: тестам, сборке и программе подписи он не передаётся.
$token = ''
function Invoke-WithLogin([scriptblock]$Command) {
    if (!$token) { throw 'Нет входа в GitHub.' }
    $env:GH_TOKEN = $token; $env:GH_SPINNER_DISABLED = '1'
    try { & $Command } finally { Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue }
}
function Invoke-Gh { $words = $args; Invoke-WithLogin { & gh @words } }
# git спрашивает вход у gh, а не у Windows: там может быть несколько аккаунтов GitHub.
function Invoke-Git {
    $words = @('-c', 'credential.helper=', '-c', 'credential.helper=!gh auth git-credential') + $args
    Invoke-WithLogin { & git @words }
}

# Спрашивает у Git для Windows сохранённый вход. Окна входа не открываются, ответ на экран не выводится.
function Read-GitToken {
    $start = New-Object Diagnostics.ProcessStartInfo 'git', 'credential fill'
    $start.UseShellExecute = $false; $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    $start.EnvironmentVariables['GCM_INTERACTIVE'] = 'never'; $start.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    # Иначе Windows ставит перед запросом метку UTF-8, и git его не понимает.
    $before = [Console]::InputEncoding
    [Console]::InputEncoding = New-Object Text.UTF8Encoding $false
    try { $process = [Diagnostics.Process]::Start($start) } finally { [Console]::InputEncoding = $before }
    $errors = $process.StandardError.ReadToEndAsync()
    $question = [Text.Encoding]::ASCII.GetBytes("protocol=https`nhost=github.com`nusername=$account`n`n")
    $process.StandardInput.BaseStream.Write($question, 0, $question.Length); $process.StandardInput.Close()
    $answer = $process.StandardOutput.ReadToEnd(); $process.WaitForExit()
    if ($process.ExitCode -eq 0 -and $answer -match '(?m)^password=([A-Za-z0-9_]{20,})\r?$') { $Matches[1] } else { '' }
}

# Выпуски этой версии на GitHub вместе с черновиками. gh сам не проверяет, что черновик уже есть, и создаёт второй с тем же тегом.
function Get-SameReleases {
    $lines = (Invoke-Gh api "repos/$repository/releases" --paginate --jq '.[] | [.id, .draft, .tag_name] | @tsv' | Out-String) -split "`r?`n"
    Assert-Ok 'Не удалось прочитать выпуски на GitHub.'
    foreach ($line in $lines) { $id, $draft, $name = $line -split "`t"; if ($name -eq $tag) { [pscustomobject]@{ Id = $id; Draft = $draft -eq 'true' } } }
}

Push-Location $projectRoot
try {
    # 1. То, без чего начинать нет смысла.
    Start-Clock (Get-Title $(if ($Prepare) { 'Проверяю проект' } else { 'Проверяю проект и доступ к GitHub' }))
    $versionText = (Select-Xml -Path src/EasyPassVault.App/EasyPassVault.App.csproj -XPath '//Version').Node.InnerText
    if ($versionText -notmatch '^\d+\.\d+\.\d+$') { throw "Неверный номер версии в EasyPassVault.App.csproj: $versionText" }
    $parsed = [version]$versionText
    $display = '{0}.{1:D2}' -f $parsed.Major, $parsed.Minor
    $tag = "v$versionText"
    if (!(Get-Content -Raw -LiteralPath src/EasyPassVault.Core/Update/update-public-key.txt)) { throw 'В программе нет открытого ключа. Сначала запустите scripts/New-ReleaseKey.ps1' }
    $notes = "docs/releases/$versionText.md"
    if (!(Test-Path -LiteralPath $notes) -or [string]::IsNullOrWhiteSpace((Get-Content -Raw -Encoding UTF8 -LiteralPath $notes))) { throw "Нет текста для страницы выпуска. Напишите его в файле $notes" }
    $commit = (& git rev-parse HEAD | Out-String).Trim()
    Assert-Ok 'Не удалось прочитать Git.'
    $branch = (& git rev-parse --abbrev-ref HEAD | Out-String).Trim()
    if ($branch -ne 'master') { throw "Выпуск делается из ветки master, а сейчас открыта $branch." }
    # Исходный код на GitHub должен быть ровно тем, из которого собрана программа (GPL 3).
    $changed = (& git status --porcelain | Out-String).Trim()
    if ($changed) { throw "В проекте есть изменения без коммита. Сначала закоммитьте их:`n$changed" }
    if (!$Prepare) {
        if ((& git config --get remote.origin.url | Out-String).Trim() -notmatch "github\.com[:/]$repository(\.git)?$") { throw "Адрес origin в Git — не $repository." }
        if (!(Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Нет программы GitHub CLI (gh).' }
        $token = Read-GitToken
        if (!$token) { throw "В Git для Windows нет сохранённого входа $account. Войдите: git credential-manager github login --username $account" }
        $who = (Invoke-Gh api -i user | Out-String)
        Assert-Ok "GitHub не принимает сохранённый вход $account. Войдите заново: git credential-manager github login --username $account"
        if ($who -notmatch ('"login":\s*"' + $account + '"')) { throw "Сохранённый вход принадлежит не $account. Ничего не отправлено." }
        # Права входа. У fine-grained токена этой строки нет, его право проверяет проба ниже.
        if ($who -match '(?im)^X-Oauth-Scopes:[ \t]*(\S[^\r\n]*)') {
            $rights = $Matches[1].Trim() -split ',\s*'
            foreach ($right in 'repo', 'workflow') { if ($rights -notcontains $right) { throw "Входу $account не хватает права «$right». Ничего не отправлено." } }
        }
        $tags = (Invoke-Gh api "repos/$repository/git/matching-refs/tags/v" --paginate --jq '.[].ref' | Out-String) -split "`r?`n" | Where-Object { $_ -match '^refs/tags/v\d+\.\d+\.\d+$' }
        Assert-Ok 'Не удалось прочитать список выпусков на GitHub.'
        foreach ($name in $tags) { if ([version]$name.Substring('refs/tags/v'.Length) -ge $parsed) { throw "На GitHub уже есть $($name.Substring('refs/tags/'.Length)). Номер новой версии должен быть больше, а сейчас $versionText." } }
        $same = @(Get-SameReleases)
        if (@($same | Where-Object { !$_.Draft }).Count -gt 0) { throw "Версия $versionText на GitHub уже опубликована." }
        if ($same.Count -gt 0) { throw "На GitHub остался черновик версии $versionText от прошлой попытки. Удалите его на https://github.com/$repository/releases и запустите выпуск ещё раз." }
        # Иначе отправка кода не удалась бы только в самом конце.
        $there = ((Invoke-Git ls-remote origin refs/heads/master | Out-String).Trim() -split '\s+')[0]
        Assert-Ok 'Не удалось прочитать ветку master на GitHub.'
        & git merge-base --is-ancestor $there $commit
        Assert-Ok 'В ветке master на GitHub есть коммиты, которых нет на этом компьютере. Сначала получите их: git pull'
        # Проба: проверяет право отправить код, но ничего не отправляет.
        Invoke-Git push --dry-run --quiet origin "${commit}:refs/heads/master"
        Assert-Ok 'GitHub не разрешает отправить код с этим входом. Ничего не отправлено.'
    }

    Stop-Clock

    # 2. Сборка с нуля и все тесты.
    Start-Clock (Get-Title 'Готовлю пакеты')
    foreach ($project in 'src/EasyPassVault.App/EasyPassVault.App.csproj', 'tests/EasyPassVault.Tests/EasyPassVault.Tests.csproj', 'tests/EasyPassVault.UiTests/EasyPassVault.UiTests.csproj',
        'tests/EasyPassVault.FileTests/EasyPassVault.FileTests.csproj', 'tools/ReleaseSigner/ReleaseSigner.csproj') {
        & $dotnetExe restore $project --configfile NuGet.Config --locked-mode -v:q | Set-Variable output
        if ($LASTEXITCODE -ne 0) { Stop-ClockFailed; $output | Write-Host }
        Assert-Ok "Не удалось получить пакеты: $project"
    }
    Stop-Clock
    Write-Host (Get-Title 'Проверяю программу, это несколько минут')
    # Test.ps1 останавливает выпуск ошибкой. Кроме того, он записывает, что прошёл весь обычный набор: без этой записи выпуска нет.
    $passed = Join-Path $projectRoot '.artifacts/test-run/passed.txt'
    if (Test-Path -LiteralPath $passed) { Remove-Item -LiteralPath $passed }
    & "$PSScriptRoot/Test.ps1"
    if (!(Test-Path -LiteralPath $passed)) { throw 'Тесты не прошли или не запускались. Версия не выпущена.' }
    Start-Clock (Get-Title 'Собираю EXE')
    & $dotnetExe build tools/ReleaseSigner/ReleaseSigner.csproj --no-restore -m:1 -v:q -nologo -clp:NoSummary | Set-Variable output
    if ($LASTEXITCODE -ne 0) { Stop-ClockFailed; $output | Write-Host }
    Assert-Ok 'Программа подписи не собралась.'

    $work = Join-Path $projectRoot (".artifacts/release/$tag-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    $published = Join-Path $work 'win-x64'
    $assets = Join-Path $work 'assets'
    New-Item -ItemType Directory -Path $published, $assets -Force | Out-Null
    # Пути этого компьютера не попадают в программу.
    $env:PathMap = "$projectRoot=/_/"
    $output = @()
    try { & "$PSScriptRoot/Publish.ps1" -OutputDirectory $published | Tee-Object -Variable output | Out-Null } catch { Stop-ClockFailed; $output | Write-Host; throw } finally { Remove-Item Env:PathMap }
    $exe = Join-Path $published 'easy-pass-vault.exe'
    $startup = Start-Process -FilePath $exe -ArgumentList '--verify-startup' -WindowStyle Hidden -Wait -PassThru
    if ($startup.ExitCode -ne 0) { throw 'Собранная программа не запускается.' }

    Stop-Clock

    # 3. Подпись и та же проверка, которую делает программа перед обновлением.
    Write-Host (Get-Title "Подписываю версию $display")
    & $dotnetExe $signerDll sign $projectRoot $published $assets $versionText
    Assert-Ok 'Версия не подписана. На GitHub ничего не отправлено.'
    & $dotnetExe $signerDll verify $projectRoot $assets $versionText
    Assert-Ok 'Подпись не прошла проверку. На GitHub ничего не отправлено.'
    if ((& git rev-parse HEAD | Out-String).Trim() -ne $commit -or (& git status --porcelain | Out-String).Trim()) { throw 'Пока шла сборка, проект изменился. Запустите выпуск ещё раз.' }
    if ($Prepare) { Write-Host "`nВерсия $display готова и лежит здесь: $assets`nНа GitHub ничего не отправлено." -ForegroundColor Green; return }

    # 4. Отправка. Сначала черновик: его видит только автор.
    Write-Host "`nВерсия $display готова. После публикации её увидят все, и программы предложат обновиться."
    Write-Need "чтобы опубликовать, введите номер версии $display и нажмите Enter"
    if ((Read-Host 'Номер версии').Trim() -ne $display) { Write-Host "Не опубликовано. Готовые файлы: $assets"; return }
    Start-Clock (Get-Title 'Публикую на GitHub')
    # Ровно проверенный коммит, даже если за время вопроса в master появился новый.
    Invoke-Git push --quiet origin "${commit}:refs/heads/master"
    Assert-Ok 'Не удалось отправить код на GitHub. Версия не опубликована.'
    if (((Invoke-Git ls-remote origin refs/heads/master | Out-String).Trim() -split '\s+')[0] -ne $commit) { throw 'На GitHub в master не тот коммит, из которого собрана программа. Версия не опубликована.' }
    if (@(Get-SameReleases).Count -gt 0) { throw "Пока шла сборка, на GitHub появился выпуск версии $versionText. Проверьте https://github.com/$repository/releases" }
    $files = 'easy-pass-vault-win-x64.zip', 'easy-pass-vault-update.json', 'easy-pass-vault-update.sig' | ForEach-Object { Join-Path $assets $_ }
    Invoke-Gh release create $tag @files --repo $repository --target $commit --title "easy-pass-vault $display - Windows x64" --notes-file $notes --draft | Out-Null
    Assert-Ok 'Не удалось создать черновик выпуска или загрузить в него файлы. Версия не опубликована. Удалите черновик на странице выпусков и запустите выпуск ещё раз.'
    # Новый черновик может появиться в списке GitHub не сразу. Не появился совсем — остановит следующая команда: ей нечего будет скачать.
    for ($try = 1; $try -le 10; $try++) {
        $count = @(Get-SameReleases).Count
        if ($count -gt 1) { throw "На GitHub больше одного черновика этой версии. Версия не опубликована, проверьте https://github.com/$repository/releases" }
        if ($count -eq 1) { break }
        Start-Sleep -Seconds 3
    }
    $back = Join-Path $work 'downloaded'
    Invoke-Gh release download $tag --repo $repository --dir $back
    Assert-Ok "Не удалось скачать черновик для проверки. Версия не опубликована, черновик остался на https://github.com/$repository/releases"
    & $dotnetExe $signerDll verify $projectRoot $back $versionText | Out-Null
    Assert-Ok "Файлы на GitHub не прошли проверку. Версия не опубликована, удалите черновик на https://github.com/$repository/releases"
    Invoke-Gh release edit $tag --repo $repository --draft=false --latest | Out-Null
    Assert-Ok "Черновик проверен, но не опубликовался. Опубликуйте его на https://github.com/$repository/releases"
    # Программы узнают о новой версии по метке Latest, а исходный код ищут по тегу.
    for ($try = 1; ; $try++) {
        $latest = (Invoke-Gh api "repos/$repository/releases/latest" --jq '.tag_name' | Out-String).Trim()
        $tagged = (Invoke-Gh api "repos/$repository/commits/$tag" --jq '.sha' | Out-String).Trim()
        if ($latest -eq $tag -and $tagged -eq $commit) { break }
        if ($try -eq 5) { throw "Версия опубликована, но метка Latest стоит у «$latest», а тег $tag указывает на «$tagged» вместо $commit. Проверьте https://github.com/$repository/releases" }
        Start-Sleep -Seconds 3
    }
    Stop-Clock
    Write-Host "`nВерсия $display опубликована: https://github.com/$repository/releases/tag/$tag" -ForegroundColor Green
} catch {
    Stop-ClockFailed
    Write-Host "`nОШИБКА: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "$($_.InvocationInfo.ScriptName):$($_.InvocationInfo.ScriptLineNumber)" -ForegroundColor DarkGray
    exit 1
} finally { $token = $null; Pop-Location }
