Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
baseDir = fso.GetParentFolderName(WScript.ScriptFullName)
psScript = baseDir & "\HutchNetBoost_PC.ps1"
vbsSelf = WScript.ScriptFullName
cmd = "powershell.exe -STA -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File """ & psScript & """ -LauncherPath """ & vbsSelf & """"
shell.Run cmd, 0, False
