@echo off
chcp 65001 >nul
cd /d "Y:\PixelAdventureTown"

echo ============================================================
echo   Push to GitHub  origin / main     (git commit f7fdccea)
echo ============================================================
echo.

echo [1/3] SSH standard  (github.com:22) ...
git push origin main
if %errorlevel%==0 goto OK

echo.
echo [2/3] SSH backup  (ssh.github.com:443) ...
git -c core.sshCommand="ssh -p 443 -o HostName=ssh.github.com -o StrictHostKeyChecking=accept-new" push origin main
if %errorlevel%==0 goto OK

echo.
echo [3/3] HTTPS  (ask GitHub username + Personal Access Token) ...
git -c credential.helper=manager push https://github.com/fbi02042026/-game.git main
if %errorlevel%==0 goto OK

echo.
echo ############################################################
echo  All 3 channels failed.
echo  Please turn ON your proxy / VPN, then double-click this file again.
echo  (commit is safe in local main; only the push is pending)
echo ############################################################
goto END

:OK
echo.
echo  >>> SUCCESS! Pushed to origin/main <<<

:END
echo.
echo Press any key to close ...
pause >nul
