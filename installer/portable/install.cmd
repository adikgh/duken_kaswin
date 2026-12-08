@echo off
chcp 65001 >nul
rem Berik kassa: papkany %LOCALAPPDATA%\BerikDuken-ga koshirip, zhumys ustelinde belgishe zhasaidy (admin kerek emes)
set "DST=%LOCALAPPDATA%\BerikDuken"
taskkill /im BerikKassa.exe /f >nul 2>&1
taskkill /im BerikDuken.exe /f >nul 2>&1
if not exist "%DST%" mkdir "%DST%"
xcopy /e /y /q "%~dp0app\*" "%DST%\" >nul || (echo Koshiru satsiz boldy & pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -Command "$d=[Environment]::GetFolderPath('Desktop');Remove-Item ($d+'\Berik Kassa.lnk') -ErrorAction SilentlyContinue;$s=(New-Object -ComObject WScript.Shell).CreateShortcut($d+'\Berik Duken.lnk');$s.TargetPath='%DST%\BerikDuken.exe';$s.IconLocation='%DST%\BerikDuken.exe,0';$s.WorkingDirectory='%DST%';$s.Save()"
echo Berik Duken орнатылды. Жұмыс үстеліндегі "Berik Duken" белгішесін ашыңыз.
start "" "%DST%\BerikDuken.exe"
pause
