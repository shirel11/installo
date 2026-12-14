@echo off
rem Handler used by the shell sample. It records how it was called, then shows the log.
set "LOG=%TEMP%\installo-shell-demo.log"
echo %DATE% %TIME% args: %* >> "%LOG%"
echo Installo shell sample was started with: %*
echo (also written to %LOG%)
pause
