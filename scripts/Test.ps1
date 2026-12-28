# All checks of the program. They run in parts, several at once; every part has its own process, folder for files and log.
#   scripts/Test.ps1                 the usual set: before every commit and release
#   scripts/Test.ps1 -Long           the slow set: former versions of the program, hundreds of saves, large vaults, speed
#   scripts/Test.ps1 -Only поиск     only the groups with this word in the name, or the parts: -Only "ui themes"
#   scripts/Test.ps1 -Prepare        only makes the storage code of former versions, which some checks need (-Long does it too)
#   -Parallel 1                      one part after another
#   -Processors 4                    on fewer processors, for example as many as a server of GitHub has
# Shown is only how far it is; everything else is in the logs: .artifacts/test-run/<time>/<part>.log.
# At the end every check the runners know of has to be in the log of exactly one part.
param([switch]$Long, [string]$Only = '', [switch]$Prepare, [int]$Parallel = 0, [int]$Processors = 0)

. "$PSScriptRoot/TestOutput.ps1"
if ($progressHidden) { throw 'Тесты не запущены: их ход не виден пользователю.' }
. "$PSScriptRoot/Environment.ps1"
. "$PSScriptRoot/Progress.ps1"

# ----- What there is -----

# Into how many parts the numbered runners are divided. The parts of the window tests have names and come from the runner itself.
$coreParts = 2; $fileParts = 8; $longParts = 8
$core = 'tests/EasyPassVault.Tests/bin/Debug/net10.0-windows/EasyPassVault.Tests.dll'
$files = 'tests/EasyPassVault.FileTests/bin/Debug/net10.0-windows/EasyPassVault.FileTests.dll'
$ui = 'tests/EasyPassVault.UiTests/bin/Debug/net10.0-windows/EasyPassVault.UiTests.dll'
# How large the vaults are for the times and the memory: entries/megabytes of attachments. Each in a process of its own.
$speeds = '100/0', '1000/0', '3000/0', '300/100'
# The names on the screen. A new part of the window tests that is not here yet gets into the last group.
$groups = [ordered]@{
    'Ядро хранилища' = 'core *'
    'Файлы, сбои, обновление' = 'files *'
    'Окно: первый запуск, общий проход' = 'ui main', 'ui start'
    'Окно: сохранение и копии' = 'ui saving', 'ui past-files', 'ui changes', 'ui label', 'ui restore'
    'Окно: поиск' = 'ui search', 'ui search-former'
    'Окно: история' = 'ui history', 'ui versions'
    'Окно: папки и корзина' = 'ui folders', 'ui basket'
    'Окно: коды для входа' = 'ui codes', 'ui otp-import'
    'Окно: пароли и автозакрытие' = 'ui passwords', 'ui autoclose'
    'Окно: настройки и размер' = 'ui settings', 'ui size'
    'Окно: обновление и форматы' = 'ui update', 'ui formats'
    'Окно: языки, темы, шрифты' = 'ui l10n', 'ui themes', 'ui fonts', 'ui popups'
    'Окно: правка и отмена' = 'ui undo', 'ui fixes'
    'Окно: несколько разделов вместе' = 'ui joint', 'ui seams', 'ui seams-old'
    'Долгие: прежние версии, много сохранений' = 'long [0-9]*'
    'Долгие: большие хранилища (без соседей)' = 'long alone'
    'Замеры скорости (без соседей)' = 'speed *'
    'Окно: остальное' = '*'
}

function New-Part([string]$name, [string]$runner, [string[]]$arguments, [int]$checks) {
    $group = $null
    foreach ($key in $groups.Keys) { if (@($groups[$key] | Where-Object { $name -like $_ }).Count -gt 0) { $group = $key; break } }
    [pscustomobject]@{ Name = $name; Group = $group; Set = $name.Split(' ')[0]; Runner = $runner; Arguments = $arguments; Count = $checks; Alone = $group -like '*без соседей*'
        State = 'ждёт'; Process = $null; Log = ''; Errors = ''; Files = ''; Clock = $null; Began = 0.0; Ended = 0.0; ExitCode = -1; Passed = @(); Skipped = @(); Seen = 0; Before = $null }
}

function Get-Checks([string]$runner, [string[]]$more = @()) {
    $names = @(& $dotnetExe $runner @more --list | Where-Object { $_ -like 'CHECK *' } | ForEach-Object { $_.Substring(6) })
    if ($LASTEXITCODE -ne 0 -or $names.Count -eq 0) { throw "Не удалось получить список проверок: $runner" }
    if (@($names | Sort-Object -Unique).Count -ne $names.Count) { throw "Две проверки с одним названием: $runner" }
    $names
}

# The runner itself knows how many checks are in a part: that is asked, not guessed.
function Get-Count([string]$runner, [string[]]$arguments) {
    $answer = @(& $dotnetExe $runner --count @arguments | Where-Object { $_ -match '^COUNT \d+$' })
    if ($LASTEXITCODE -ne 0 -or $answer.Count -ne 1) { throw "Не удалось узнать число проверок: $runner $arguments" }
    [int]$answer[0].Substring(6)
}

# The storage code of former versions out of the tags and of published programs. The working folder and the branch are not touched.
function Initialize-FormerVersions {
    $cores = Join-Path $projectRoot '.artifacts/old-cores'
    $env:NUGET_PACKAGES = Join-Path $projectRoot '.nuget/packages'
    $tags = [ordered]@{ 'build-1.1' = '0.10'; 'build-2.1' = '0.18' }
    foreach ($tag in (git tag --list 'v*')) { $numbers = $tag.TrimStart('v').Split('.'); $tags[$tag] = '{0}.{1:D2}' -f [int]$numbers[0], [int]$numbers[1] }
    foreach ($tag in $tags.Keys) {
        $target = Join-Path $cores $tags[$tag]
        if (Test-Path -LiteralPath (Join-Path $target 'EasyPassVault.Core.dll')) { continue }
        Write-Host "Готовлю прежнюю версию $($tags[$tag])"
        $source = Join-Path $projectRoot ".artifacts/old-source/$tag"
        New-Item -ItemType Directory -Path $source -Force | Out-Null
        git archive --format=tar -o "$source.tar" $tag src/EasyPassVault.Core vendor global.json NuGet.Config Directory.Build.props
        if ($LASTEXITCODE -ne 0) { throw "Не удалось распаковать $tag." }
        tar -xf "$source.tar" -C $source
        if ($LASTEXITCODE -ne 0) { throw "Не удалось распаковать $tag." }
        & $dotnetExe build "$source/src/EasyPassVault.Core/EasyPassVault.Core.csproj" -m:1 -v:q -nologo '-clp:ErrorsOnly;NoSummary' -p:NoWarn=SYSLIB0006 -p:RestoreConfigFile="$projectRoot/NuGet.Config" -p:RestorePackagesPath="$env:NUGET_PACKAGES"
        if ($LASTEXITCODE -ne 0) { throw "Хранилище версии $tag не собирается." }
        $built = Get-ChildItem -LiteralPath "$source/src/EasyPassVault.Core/bin/Debug" -Recurse -Filter EasyPassVault.Core.dll | Where-Object { $_.Directory.Name -like 'net10.0-windows*' } | Select-Object -First 1
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Copy-Item -LiteralPath $built.FullName, (Join-Path $built.DirectoryName 'KeePassLib.Standard.dll') -Destination $target
        Remove-Item -LiteralPath $source, "$source.tar" -Recurse -Force
    }
    if (Test-Path -LiteralPath .artifacts/old-source) { Remove-Item -LiteralPath .artifacts/old-source -Recurse -Force }
    # Versions of which only the published EXE is left. The storage part is taken out of the file, the EXE is not started.
    foreach ($published in Get-ChildItem -Path .artifacts -Directory -Filter 'portable-*') {
        $exe = Join-Path $published.FullName 'win-x64/easy-pass-vault.exe'
        $target = Join-Path $cores $published.Name.Substring('portable-'.Length)
        if (!(Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath (Join-Path $target 'EasyPassVault.Core.dll'))) { continue }
        & $dotnetExe $files --extract $exe $target | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Не удалось прочитать $exe." }
    }
}

# ----- One part -----

function Start-Part($part) {
    $file = Join-Path $folder ($part.Name -replace '[^A-Za-z0-9.-]', '-')
    $part.Log = "$file.log"; $part.Errors = "$file.err"; $part.Files = "$file.files"
    New-Item -ItemType Directory -Path "$($part.Files)/tmp" -Force | Out-Null
    $before = $env:TEMP
    try {
        $env:EPV_TEST_FOLDER = $part.Files
        $env:TEMP = $env:TMP = "$($part.Files)/tmp"
        $part.Process = Start-Process -FilePath $dotnetExe -ArgumentList (@($part.Runner) + $part.Arguments) -NoNewWindow -PassThru -RedirectStandardOutput $part.Log -RedirectStandardError $part.Errors
        $null = $part.Process.Handle # Without it PowerShell forgets the exit code.
    } finally { $env:TEMP = $env:TMP = $before; Remove-Item Env:EPV_TEST_FOLDER }
    $part.Began = $total.Elapsed.TotalSeconds
    $part.State = 'идёт'
}

function Read-Log($part) {
    # The part is still writing into it.
    try {
        $stream = [IO.File]::Open($part.Log, 'Open', 'Read', 'ReadWrite, Delete')
        try { $lines = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8).ReadToEnd() -split "`r?`n" } finally { $stream.Dispose() }
    } catch [IO.IOException] { return }
    $part.Passed = @($lines | ForEach-Object { if ($_ -match '^PASS (.+) \([\d.,]+ s\)$') { $Matches[1] } })
    $part.Skipped = @($lines | ForEach-Object { if ($_ -match '^SKIP (.+)$') { $Matches[1] } })
}

function Complete-Part($part) {
    $part.Process.WaitForExit()
    $part.Ended = $total.Elapsed.TotalSeconds
    $part.ExitCode = $part.Process.ExitCode
    [IO.File]::AppendAllText($part.Log, [IO.File]::ReadAllText($part.Errors))
    Remove-Item -LiteralPath $part.Errors
    Read-Log $part
    $part.State = if ($part.ExitCode -eq 0) { 'готово' } else { 'упало' }
    # What the checks have written is only needed after a failure. Something may still hold a file for a moment; then the folder stays.
    if ($part.ExitCode -eq 0) { try { Remove-Item -LiteralPath $part.Files -Recurse -Force -ErrorAction Stop } catch { } }
}

# ----- What is shown -----

function Format-Time([double]$seconds) { $all = [int][Math]::Round($seconds); if ($all -ge 3600) { '{0}:{1:00}:{2:00}' -f [Math]::Floor($all / 3600), ([Math]::Floor($all / 60) % 60), ($all % 60) } else { '{0}:{1:00}' -f [Math]::Floor($all / 60), ($all % 60) } }

# What is left by the times of the last such run: together with the same number of neighbours, but never less than the longest part.
function Get-Forecast {
    $rest = 0.0; $longest = 0.0; $single = 0.0
    foreach ($part in $parts) {
        if ($part.Ended -gt 0) { continue }
        if ($null -eq $part.Before) { return $null }
        $left = $part.Before; if ($part.Process) { $left = [Math]::Max(0, $left - ($total.Elapsed.TotalSeconds - $part.Began)) }
        if ($part.Alone) { $single += $left } else { $rest += $left; $longest = [Math]::Max($longest, $left) }
    }
    [Math]::Max($longest, $rest / $together) + $single
}

function Get-Lines {
    $done = ($parts | ForEach-Object { $_.Passed.Count } | Measure-Object -Sum).Sum
    $all = ($parts | Measure-Object Count -Sum).Sum
    $filled = [int][Math]::Floor(30 * $done / $all)
    $title = if ($Long) { 'Долгий набор' } else { 'Обычный набор' }
    if ($Only) { $title += ", только «$Only»" }
    "$title. Процессоров: $processorCount, сразу частей: до $most"
    '[{0}{1}] {2,3} %  сделано {3} из {4}, осталось {5}' -f ('#' * $filled), ('-' * (30 - $filled)), [int][Math]::Floor(100 * $done / $all), $done, $all, ($all - $done)
    $forecast = Get-Forecast
    "Прошло $(Format-Time $total.Elapsed.TotalSeconds)" + $(if (@($parts | Where-Object { $_.Ended -eq 0 }).Count -eq 0) { '' } elseif ($null -eq $forecast) { ', прогноза нет: такого прогона ещё не было' } else { ", осталось примерно $(Format-Time $forecast)" })
    foreach ($group in $groups.Keys) {
        $own = @($parts | Where-Object { $_.Group -eq $group })
        if ($own.Count -eq 0) { continue }
        $state = if (@($own | Where-Object { $_.State -eq 'упало' }).Count -gt 0) { 'упало' } elseif (@($own | Where-Object { $_.State -ne 'готово' }).Count -eq 0) { 'готово' } elseif (@($own | Where-Object { $_.State -ne 'ждёт' }).Count -gt 0) { 'идёт' } else { 'ждёт' }
        $begun = @($own | Where-Object { $_.State -ne 'ждёт' })
        $time = ''
        if ($begun.Count -gt 0) {
            $end = if (@($own | Where-Object { $_.Ended -eq 0 }).Count -gt 0) { $total.Elapsed.TotalSeconds } else { ($own | Measure-Object Ended -Maximum).Maximum }
            $time = Format-Time ($end - ($begun | Measure-Object Began -Minimum).Minimum)
        }
        '  {0,-6}  {1,-41} {2,3} из {3,-3} {4,7}' -f $state, $group, ($own | ForEach-Object { $_.Passed.Count } | Measure-Object -Sum).Sum, ($own | Measure-Object Count -Sum).Sum, $time
    }
}

# There is one table, and it changes in place: in a terminal and in a background task of Claude Code.
# Elsewhere (GitHub) nothing can be written over: there every group is told once, when it has ended.
function Show-Progress([bool]$news) {
    $lines = @(Get-Lines)
    if ($inPlace) {
        if ($script:shown -gt 0) { [Console]::SetCursorPosition(0, [Math]::Max(0, [Console]::CursorTop - $script:shown)) }
        foreach ($line in $lines) {
            $color = if ($line -like '  упало*') { 'Red' } elseif ($line -like '  готово*') { 'Green' } elseif ($line -like '  ждёт*') { 'DarkGray' } else { [Console]::ForegroundColor }
            # The rest of the row is cleared by where the cursor is: in some fonts of the console a Cyrillic letter takes two places.
            Write-Host $line -ForegroundColor $color -NoNewline
            Write-Host (' ' * [Math]::Max(0, [Console]::WindowWidth - 1 - [Console]::CursorLeft))
        }
        $script:shown = $lines.Count
        return
    }
    if ($taskOutput) {
        # The output of a background task is a file: the table in it is replaced. What is printed later goes after it.
        if ($script:tableStart -lt 0) { $script:tableStart = $taskOutput.Seek(0, 'End') }
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($lines -join "`n") + "`n")
        [void]$taskOutput.Seek($script:tableStart, 'Begin')
        $taskOutput.Write($bytes, 0, $bytes.Length)
        $taskOutput.SetLength($script:tableStart + $bytes.Length)
        $taskOutput.Flush()
        return
    }
    if ($script:told.Count -eq 0) {
        $forecast = Get-Forecast
        Write-Host ("$($lines[0].Split('.')[0]): проверок $(($parts | Measure-Object Count -Sum).Sum), групп $($lines.Count - 3)." + $(if ($null -ne $forecast) { " Займёт примерно $(Format-Time $forecast)." }))
        $script:told['начало'] = $true
    }
    foreach ($line in $lines | Select-Object -Skip 3 | Where-Object { $_ -match '^  (готово|упало) ' }) {
        $group = $line.Substring(10, 41).Trim()
        if ($script:told[$group] -or @($parts | Where-Object { $_.Group -eq $group -and $_.Ended -eq 0 }).Count -gt 0) { continue }
        $script:told[$group] = $true
        Write-Host ('  {0,2} из {1}  {2,-6}  {3}' -f ($script:told.Count - 1), ($lines.Count - 3), $line.Substring(2, 6).Trim(), $group)
    }
}

function Get-GroupStates { ($groups.Keys | ForEach-Object { $key = $_; $own = @($parts | Where-Object { $_.Group -eq $key }); [int]($own.Count -gt 0 -and @($own | Where-Object { $_.Ended -eq 0 }).Count -eq 0) }) -join '' }

# ----- The run -----

$total = [Diagnostics.Stopwatch]::StartNew()
$encoding = [Console]::OutputEncoding
$parts = @(); $shown = 0; $told = @{}; $tableStart = -1
Push-Location $projectRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $mask = [long][Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity
    $allowed = @(0..62 | Where-Object { $mask -band ([long]1 -shl $_) })
    if ($Processors -gt 0 -and $Processors -lt $allowed.Count) {
        $allowed = @($allowed | Select-Object -Last $Processors); $mask = [long]0; foreach ($one in $allowed) { $mask = $mask -bor ([long]1 -shl $one) }
        [Diagnostics.Process]::GetCurrentProcess().ProcessorAffinity = [IntPtr]$mask
    }
    $processorCount = $allowed.Count
    # Most parts work on one processor and wait now and then; the key derivation takes two for a moment.
    $most = if ($Parallel -gt 0) { $Parallel } else { [Math]::Max([Math]::Min($processorCount, 4), [Math]::Floor($processorCount / 1.6)) }

    Start-Clock 'Собираю программу и тесты'
    # Debug builds with the optimizer: the key derivation (Argon2id) is C# code and takes three times as long without it. The files are the same.
    # Not incremental: a build from before may be without the optimizer, and MSBuild does not notice that.
    $build = & $dotnetExe build EasyPassVault.slnx --no-restore --no-incremental -m:1 -v:q -nologo -clp:ErrorsOnly -p:Optimize=true
    if ($LASTEXITCODE -ne 0) { Stop-ClockFailed; $build | Write-Host; throw 'Программа или тесты не собрались.' }
    Stop-Clock
    if ($Long -or $Prepare) { Initialize-FormerVersions }
    if ($Prepare) { Write-Host 'Прежние версии готовы: .artifacts/old-cores'; return }

    # What there is to check, asked before anything runs.
    $expected = @()
    if ($Long) {
        $checks = Get-Checks $files @('--long'); $expected += $checks | ForEach-Object { "long: $_" }
        foreach ($n in @(1..$longParts | ForEach-Object { "$_/$longParts" }) + 'alone') { $parts += New-Part "long $n" $files @('--long', '--part', $n) (Get-Count $files @('--long', '--part', $n)) }
        foreach ($speed in $speeds) { $expected += "speed: speed $speed"; $parts += New-Part "speed $speed" $files @('--perf', $speed) 1 }
    } else {
        foreach ($set in @{ Name = 'core'; Runner = $core; Count = $coreParts }, @{ Name = 'files'; Runner = $files; Count = $fileParts }, @{ Name = 'ui'; Runner = $ui; Count = 0 }) {
            $checks = Get-Checks $set.Runner; $expected += $checks | ForEach-Object { "$($set.Name): $_" }
            if ($set.Count -eq 0) { $parts += $checks | ForEach-Object { New-Part "ui $_" $ui @('--part', $_) 1 }; continue }
            foreach ($n in 1..$set.Count) { $part = '--part', "$n/$($set.Count)"; $parts += New-Part "$($set.Name) $n/$($set.Count)" $set.Runner $part (Get-Count $set.Runner $part) }
        }
    }
    if ($Only) {
        $parts = @($parts | Where-Object { $_.Name -like "*$Only*" -or $_.Group -like "*$Only*" })
        if ($parts.Count -eq 0) { throw "Нет группы со словом «$Only». Группы: $($groups.Keys -join '; ')" }
    }

    $runs = Join-Path $projectRoot '.artifacts/test-run'
    $folder = Join-Path $runs ('{0:yyyyMMdd-HHmmss}-{1}' -f (Get-Date), $PID)
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    # The times of the last whole run on as many processors.
    $kind = '{0}-{1}' -f $(if ($Long) { 'long' } else { 'usual' }), $processorCount
    $timesFile = Join-Path $runs "times-$kind.json"
    $together = $most
    if (Test-Path -LiteralPath $timesFile) {
        $times = Get-Content -Raw -LiteralPath $timesFile -Encoding UTF8 | ConvertFrom-Json
        foreach ($part in $parts) { $time = $times.parts.PSObject.Properties[$part.Name]; if ($time) { $part.Before = [double]$time.Value } }
        $together = [Math]::Min([Math]::Max(1.0, [double]$times.together), $parts.Count)
    }
    $rows = @($parts | ForEach-Object { $_.Group } | Sort-Object -Unique).Count + 3
    $inPlace = $false
    if (![Console]::IsOutputRedirected -and !$env:CI) { try { $inPlace = [Console]::WindowWidth -ge 80 -and [Console]::WindowHeight -gt $rows + 1 } catch { } }

    $taskOutput = $null
    if ($path -and $path.ToString() -match '\\tasks\\[^\\]+\.output$') {
        $taskOutput = [IO.FileStream]::new([Microsoft.Win32.SafeHandles.SafeFileHandle]::new($output, $false), [IO.FileAccess]::Write)
    }

    # The longest first, as they were the last time; a part nobody knows yet at the very beginning.
    $waiting = [Collections.Generic.List[object]]::new()
    $parts | Sort-Object { $_.Alone }, { if ($null -eq $_.Before) { -1e9 } else { -$_.Before } }, { [Array]::IndexOf($parts, $_) } | ForEach-Object { $waiting.Add($_) }
    $running = [Collections.Generic.List[object]]::new()
    $begun = $total.Elapsed.TotalSeconds; $states = Get-GroupStates; $drawn = -1.0
    while ($waiting.Count + $running.Count -gt 0) {
        foreach ($part in @($running | Where-Object { $_.Process.HasExited })) { [void]$running.Remove($part); Complete-Part $part }
        while ($waiting.Count -gt 0 -and $running.Count -lt $most -and ($running.Count -eq 0 -or !$waiting[0].Alone -and !$running[0].Alone)) { $running.Add($waiting[0]); Start-Part $waiting[0]; $waiting.RemoveAt(0) }
        $now = Get-GroupStates
        if ($now -ne $states -or $total.Elapsed.TotalSeconds - $drawn -ge 1) {
            foreach ($part in $running) { Read-Log $part }
            Show-Progress ($now -ne $states)
            $states = $now; $drawn = $total.Elapsed.TotalSeconds
        }
        Start-Sleep -Milliseconds 200
    }
    if ($inPlace -or $taskOutput) { Show-Progress $true }
    $spent = $total.Elapsed.TotalSeconds

    # ----- The end -----

    Write-Host ''
    $skipped = @($parts | ForEach-Object { $_.Skipped } | Sort-Object -Unique)
    if ($skipped.Count -gt 0) { Write-Host 'Пропущено на этом компьютере:'; $skipped | ForEach-Object { Write-Host "  пропущено: $_" } }
    if (@($skipped | Where-Object { $_ -like '*old-cores*' }).Count -gt 0) { Write-Host '  Прежние версии готовит команда scripts/Test.ps1 -Prepare' }
    $passed = @($parts | ForEach-Object { $set = $_.Set; $_.Passed | ForEach-Object { "${set}: $_" } })
    $failed = @($parts | Where-Object { $_.ExitCode -ne 0 })
    if ($failed.Count -gt 0) {
        foreach ($part in $failed) {
            $why = Get-Content -LiteralPath $part.Log -Encoding UTF8 | Where-Object { $_ -like 'FAIL*' } | Select-Object -First 1
            if (!$why) { $why = "без объяснения, код выхода $($part.ExitCode)" }
            Write-Host "Упало: $($part.Group), часть $($part.Name)" -ForegroundColor Red
            Write-Host "  $($why.Substring(0, [Math]::Min(300, $why.Length)))"
            Write-Host "  журнал: $($part.Log)"
        }
        throw "Тесты не прошли: частей упало $($failed.Count) из $($parts.Count), проверок прошло $($passed.Count)."
    }
    # Nothing may be left out or run twice, also when a runner gets a new part or a new check.
    if (!$Only) {
        $different = @(Compare-Object -ReferenceObject $expected -DifferenceObject $passed)
        if ($different.Count -gt 0) {
            throw 'Части вместе — не весь набор: ' + (($different | ForEach-Object { if ($_.SideIndicator -eq '<=') { "не запущена «$($_.InputObject)»" } else { "лишняя или запущена дважды «$($_.InputObject)»" } }) -join '; ')
        }
        $seconds = [ordered]@{}; foreach ($part in $parts) { $seconds[$part.Name] = [Math]::Round($part.Ended - $part.Began, 1) }
        $shared = @($parts | Where-Object { !$_.Alone }); $wall = ($shared | Measure-Object Ended -Maximum).Maximum - $begun
        @{ together = [Math]::Round(($shared | ForEach-Object { $_.Ended - $_.Began } | Measure-Object -Sum).Sum / $wall, 2); parts = $seconds } | ConvertTo-Json | Out-File -LiteralPath $timesFile -Encoding utf8
    }
    # scripts/Release.ps1 goes on only when the whole usual set has passed.
    if (!$Only -and !$Long) { [IO.File]::WriteAllText((Join-Path $runs 'passed.txt'), $folder) }
    Write-Host ('Готово: прошли все проверки, {0}. Время {1}.' -f $passed.Count, (Format-Time $spent)) -ForegroundColor Green
    Write-Host "Журналы: $folder"
} finally {
    # After Ctrl+C or an error: only the processes started here, with their children.
    foreach ($part in $parts) { if ($part.Process -and !$part.Process.HasExited) { & taskkill.exe /PID $part.Process.Id /T /F | Out-Null } }
    [Console]::OutputEncoding = $encoding
    Pop-Location
}
