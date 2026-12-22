@echo off
rem Elauncher short alias:  el --list | --find <text> | --launch <name> [--force] | --stop <name> | --status [--json]
"%~dp0..\Elauncher.exe" %* | findstr "^"
