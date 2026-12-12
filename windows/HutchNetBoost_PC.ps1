param(
    [string]$LauncherPath = ""
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$csPath = Join-Path $PSScriptRoot "HutchNetBoost_PC.cs"
$csharp = [System.IO.File]::ReadAllText($csPath, [System.Text.Encoding]::UTF8)

Add-Type -TypeDefinition $csharp -ReferencedAssemblies System.Windows.Forms, System.Drawing
[HutchNetBoostPC.Program]::Run($LauncherPath)
