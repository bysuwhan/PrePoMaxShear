# Register only the fork's project extension for the current Windows user.
param([string]$Executable = "$PSScriptRoot\..\PrePoMax\bin\x64\Debug\PrePoMaxShear.exe")
$ErrorActionPreference = 'Stop'
$exe = (Get-Item -LiteralPath $Executable -ErrorAction Stop).FullName
if ([IO.Path]::GetFileName($exe) -ne 'PrePoMaxShear.exe') { throw 'Specify the PrePoMaxShear executable.' }
$classes = 'HKCU:\Software\Classes'
$id = 'PrePoMaxShear.Project'
$extension = "$classes\.pmxsh"
if (Test-Path -LiteralPath $extension) {
    $current = (Get-Item -LiteralPath $extension).GetValue('')
    if ($current -and $current -ne $id) { throw "The .pmxsh extension already belongs to $current." }
}
$entries = [ordered]@{
    "$classes\$id" = 'PrePoMaxShear Project'
    "$classes\$id\DefaultIcon" = '"{0}",0' -f $exe
    "$classes\$id\shell\open\command" = '"{0}" -f "%1"' -f $exe
    $extension = $id
}
foreach ($path in $entries.Keys) {
    if (!(Test-Path -LiteralPath $path)) { New-Item -Path $path -Force | Out-Null }
    Set-Item -LiteralPath $path -Value $entries[$path]
    if ((Get-Item -LiteralPath $path).GetValue('') -ne $entries[$path]) { throw "Registration failed for $path" }
}
Add-Type -Namespace PrePoMaxShear -Name Shell -MemberDefinition @'
    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr first, System.IntPtr second);
'@
[PrePoMaxShear.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
Write-Output "Registered .pmxsh for $exe"
