# The slow checks before a release. The same as scripts/Test.ps1 -Long; -Prepare only makes the storage code of former versions.
param([switch]$Prepare)
& "$PSScriptRoot/Test.ps1" -Long -Prepare:$Prepare
