Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
baseDir = fso.GetParentFolderName(WScript.ScriptFullName)
desktop = shell.SpecialFolders("Desktop")
lnkPath = desktop & "\HutchNetBoost.lnk"

Set sc = shell.CreateShortcut(lnkPath)
sc.TargetPath = "wscript.exe"
sc.Arguments = """" & baseDir & "\HutchNetBoost.vbs"""
sc.WorkingDirectory = baseDir
sc.IconLocation = baseDir & "\HutchNetBoost.ico, 0"
sc.Description = "HutchNetBoost PC v2.0 PRO - 4G Keep-Alive & Auto-Kick"
sc.Save

MsgBox "HutchNetBoost v2.0 PRO Desktop shortcut created! Double-click it to launch.", vbInformation, "HutchNetBoost PC v2.0 PRO"
