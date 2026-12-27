Option Explicit
Dim files, shell, folder, config, candidate, command, result
On Error Resume Next
Set files = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
folder = files.GetParentFolderName(WScript.ScriptFullName)
shell.CurrentDirectory = folder
If Err.Number <> 0 Then WScript.Quit 1
If Not files.FileExists(".\hidstatus.exe") Then WScript.Quit 2

config = ""
If WScript.Arguments.Count = 0 Then
    For Each candidate In Array("bridge.yaml", "bridge.yml", "bridge.json")
        If files.FileExists(candidate) Then
            If config <> "" Then WScript.Quit 3
            config = candidate
        End If
    Next
ElseIf WScript.Arguments.Count = 2 Then
    If WScript.Arguments(0) <> "--config" Then WScript.Quit 3
    config = WScript.Arguments(1)
    ' Shell.Run expands percent variables. Never reinterpret caller-supplied paths.
    If InStr(config, "%") Or InStr(config, """") Then WScript.Quit 3
    If Not files.FileExists(config) Then WScript.Quit 3
End If
If Err.Number <> 0 Or config = "" Then WScript.Quit 3

command = """.\hidstatus.exe"" serve --wait-for-address --watchdog --config """ & config & """"
result = shell.Run(command, 0, True)
If Err.Number <> 0 Then WScript.Quit 1
WScript.Quit result
