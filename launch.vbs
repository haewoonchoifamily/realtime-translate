' PPT Subtitle launcher - starts the app without a console window
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
sh.CurrentDirectory = dir
nodeExe = "node"
If fso.FileExists(dir & "\node.exe") Then nodeExe = """" & dir & "\node.exe"""
sh.Run nodeExe & " """ & dir & "\server.js""", 0, False
