@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo ==========================================
echo   TamgaApp - GitHub'a gonderiliyor...
echo ==========================================
where git >nul 2>nul
if errorlevel 1 (
  echo HATA: git bulunamadi. Git for Windows kurulu olmali.
  pause
  exit /b 1
)
git add -A
git reset -q -- GitHubaGonder.bat
git commit -m "feat(bolunmus): bolunmus sevkiyat planlama, plana gore barkod dogrulama ve kilitler" -m "Siparisler birden fazla sevkiyata bolunup planlanabiliyor; okutma plana gore yapiliyor, bolunmus siparisler normal ekrandan sevk edilemiyor." -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>" -m "Claude-Session: https://claude.ai/code/session_011AYaHYwHQeu4pypkCeCaVM"
if errorlevel 1 (
  echo.
  echo Commit yapilamadi ^(degisiklik yok veya hata var^). Yukaridaki mesaji Claude'a gonder.
  pause
  exit /b 1
)
git pull --rebase --autostash
if errorlevel 1 (
  echo.
  echo HATA: GitHub'daki degisikliklerle birlestirilemedi. Bu pencerenin ekran goruntusunu Claude'a gonder.
  pause
  exit /b 1
)
git push
if errorlevel 1 (
  echo.
  echo HATA: Push basarisiz. Bu pencerenin ekran goruntusunu Claude'a gonder.
  pause
  exit /b 1
)
echo.
echo ==========================================
echo   TAMAM! Degisiklikler GitHub'a gonderildi.
echo ==========================================
pause
(goto) 2>nul & del "%~f0"
