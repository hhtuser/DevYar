@echo off
rem Builds DevYar with the C# compiler that ships with Windows. No SDK or download needed.
rem   build.bat        build DevYar.exe
rem   build.bat test   build and run the tests
rem   build.bat setup  build dist\DevYar-Setup.exe from what is installed here (PHP 8.5; other branches: build.bat setup 8.4 8.5)
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "REFS=/r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll"

if /I "%~1"=="test" goto test

set "WPF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF"
"%CSC%" /nologo /codepage:65001 /target:winexe /win32icon:src\Ui\app.ico /out:DevYar.exe %REFS% /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xaml.dll /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\WindowsBase.dll" /resource:src\Ui\Main.xaml,DevYar.Main.xaml src\Core\*.cs src\Ui\*.cs src\Version.cs src\Program.cs || exit /b 1
if /I not "%~1"=="setup" exit /b 0

if not exist tmp mkdir tmp
if not exist dist mkdir dist
set "BRANCHES=8.5"
if not "%~2"=="" set "BRANCHES=%~2 %~3 %~4"
start "" /wait DevYar.exe pack tmp\payload.zip %BRANCHES% || (echo Packing failed, see logs\devyar.log & exit /b 1)
"%CSC%" /nologo /codepage:65001 /target:winexe /win32icon:src\Ui\app.ico /out:dist\DevYar-Setup.exe %REFS% /r:System.Windows.Forms.dll /r:System.Xaml.dll /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\WindowsBase.dll" /resource:tmp\payload.zip,payload.zip src\Core\*.cs src\Ui\FolderPicker.cs src\Setup\Setup.cs src\Version.cs || exit /b 1
del tmp\payload.zip
echo dist\DevYar-Setup.exe is ready.
exit /b 0

:test
if not exist tmp mkdir tmp
"%CSC%" /nologo /codepage:65001 /out:tmp\tests.exe %REFS% src\Core\*.cs tests\Tests.cs || exit /b 1
if not defined DEVYAR_PHP for /d %%d in (bin\php\*) do set "DEVYAR_PHP=%~dp0%%d"
tmp\tests.exe
exit /b %ERRORLEVEL%
