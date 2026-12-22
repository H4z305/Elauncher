@echo off
rem Emily Launcher command line:  el --list | --find <text> | --launch <name> [--force] | --stop <name> | --status  [--json]
rem (piping through findstr makes cmd wait for the GUI-subsystem exe and keeps its output)
"%~dp0..\EmilyLauncher.exe" %* | findstr "^"
