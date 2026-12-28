# Whoever is at the computer must see how far the tests are. They run only where that is shown: in a console, in a background
# task of Claude Code (its output is a file "tasks\<id>.output") and on GitHub. Not with the output in a file or a pipe.
$progressHidden = $false
if (!$env:GITHUB_ACTIONS) {
    Add-Type -Namespace EasyPassVault -Name Output -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int which);
[DllImport("kernel32.dll")] public static extern int GetFileType(System.IntPtr handle);
[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetFinalPathNameByHandle(System.IntPtr handle, System.Text.StringBuilder path, int size, int flags);
'@
    $output = [EasyPassVault.Output]::GetStdHandle(-11)
    $kind = [EasyPassVault.Output]::GetFileType($output) # 1: a file, 2: a console, 3: a pipe.
    $path = [Text.StringBuilder]::new(1024)
    if ($kind -eq 1) { [void][EasyPassVault.Output]::GetFinalPathNameByHandle($output, $path, 1024, 0) }
    if ($kind -ne 2 -and $path.ToString() -notmatch '\\tasks\\[^\\]+\.output$') {
        [Console]::Error.WriteLine('Тесты не запущены: их ход не виден пользователю. / Tests not started: their progress is hidden. Run scripts/Test.ps1 with Bash run_in_background, without > and |.')
        $progressHidden = $true # "exit" here would leave only this file.
    }
}
