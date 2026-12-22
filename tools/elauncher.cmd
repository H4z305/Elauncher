@echo off
rem Elauncher command line:  elauncher --list | --find <text> | --launch <name> [--force] | --stop <name> | --status [--json]
"%~dp0..\Elauncher.exe" %* | findstr "^"
