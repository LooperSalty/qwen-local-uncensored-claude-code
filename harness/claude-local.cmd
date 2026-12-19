@echo off
rem Lance Claude Code sur le proxy local (chemin relatif au script)
python -I "%~dp0portable\ccl.py" run %*
