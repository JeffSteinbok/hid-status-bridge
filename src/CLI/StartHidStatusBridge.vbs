Option Explicit
Dim files, shell, folder, config, candidate, command, result
On Error Resume Next
Set files = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
folder = files.GetParentFolderName(WScript.ScriptFullName)
shell.CurrentDirectory = folder
If Err.Number <> 0 Then WScript.Quit 1
If Not files.FileExists(".\hidstatus.exe") Then WScript.Quit 2

' Use only fixed relative names. Run expands percent variables in command strings.
config = ""
For Each candidate In Array("bridge.yaml", "bridge.yml", "bridge.json")
    If files.FileExists(candidate) Then
        If config <> "" Then WScript.Quit 3
        config = candidate
    End If
Next
If Err.Number <> 0 Or config = "" Then WScript.Quit 3

command = """.\hidstatus.exe"" serve --wait-for-address --config """ & config & """"
result = shell.Run(command, 0, True)
If Err.Number <> 0 Then WScript.Quit 1
WScript.Quit result
