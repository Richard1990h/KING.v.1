@echo off
echo ========================================
echo   AI Code Generator - Full Stack Start
echo ========================================
echo.

:: MySQL Config (XAMPP defaults)
set MYSQL_HOST=localhost
set MYSQL_PORT=3306
set MYSQL_USER=root
set MYSQL_PASSWORD=
set MYSQL_DATABASE=codegen_db

:: LLM Config
set EMERGENT_LLM_KEY=sk-emergent-343B9A4Ba92A24bDa0
set OLLAMA_URL=http://localhost:11434
set OLLAMA_MODEL=codellama

echo [1/3] Checking MySQL...
mysql -u root -e "SELECT 1" >nul 2>&1
if %ERRORLEVEL% NEQ 0 (
    echo WARNING: MySQL not running! Start XAMPP MySQL first.
    echo The app will use in-memory storage as fallback.
    pause
)

:: Start Frontend in new window
echo [2/3] Starting Frontend (React)...
cd /d "%~dp0..\frontend"
start "Frontend - React" cmd /c "yarn start"

:: Wait for frontend to initialize
timeout /t 3 /nobreak > nul

:: Start Backend
echo [3/3] Starting Backend (C# .NET)...
cd /d "%~dp0"
dotnet run -c Release

pause
