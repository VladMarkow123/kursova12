@echo off
chcp 65001 >nul
cd /d "%~dp0"
where git >nul 2>nul
if errorlevel 1 (
  echo Git ne vstanovleno. Zavantazhte: https://git-scm.com/download/win
  pause
  exit /b 1
)
if not exist ".git" (
  git init
)
git config user.email >nul 2>nul || git config user.email "vladmarkow123@users.noreply.github.com"
git config user.name >nul 2>nul || git config user.name "VladMarkow123"
echo === Dodayu fayly ===
git add -A
(
  echo Add coursework project Khronika 2.0
  echo.
  echo Co-Authored-By: Claude Sonnet 5.5 ^<noreply@anthropic.com^>
  echo Claude-Session: https://claude.ai/code/session_012gzxbAYzuDFhDu2TutTjsf
) > "%TEMP%\khr-commit-msg.txt"
git commit -F "%TEMP%\khr-commit-msg.txt"
echo.
echo === Vidpravlyayu na GitHub (mozhe vidkrytysya brauzer dlya vkhodu) ===
git push https://github.com/VladMarkow123/kursova12.git HEAD:main
if errorlevel 1 (
  echo.
  echo Pomylka vidpravky. Skryn tsyoho vikna nadishlit.
) else (
  echo.
  echo Hotovo: https://github.com/VladMarkow123/kursova12
)
pause
