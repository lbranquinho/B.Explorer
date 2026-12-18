@echo off
rem B.Explorer - compila com o csc.exe do .NET Framework 4.8 que ja vem no Windows.
rem   build.cmd        compila bin\B.Explorer.exe
rem   build.cmd test   compila e roda bin\B.Explorer.Tests.exe
rem   build.cmd dev    compila bin\B.Explorer.Dev.exe (com /define:DEV)
rem   build.cmd bench  compila bin\B.Explorer.Bench.exe
rem   build.cmd setup  compila bin\B.Explorer.exe e o instalador bin\B.Explorer.Setup.exe (com o programa dentro)
rem   build.cmd check  so compila (Core sem WinForms + testes, e a interface), sem rodar nada; usado pelo hook do Claude Code
setlocal EnableDelayedExpansion
cd /d "%~dp0"
rem um alvo digitado errado nao pode virar o build padrao sem aviso
if "%~1"=="" goto :alvo_ok
for %%A in (test dev bench setup check) do if /i "%~1"=="%%A" goto :alvo_ok
echo ERRO: alvo desconhecido "%~1". Alvos validos: test, dev, bench, setup, check ^(ou nenhum, para bin\B.Explorer.exe^).
exit /b 2
:alvo_ok
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set CSC=%FW%\csc.exe
if not exist bin mkdir bin

set REFS=/r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:"%FW%\System.Web.Extensions.dll" /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll
set OPTS=/nologo /platform:x64 /optimize+ /debug- /unsafe /nowarn:1591,0649,0169,0414 /utf8output /codepage:65001
rem sem WinForms nem Drawing: o compilador garante que o Core nao depende da interface
rem a fonte da interface (Inter, licenca SIL OFL em assets\fonts\Inter-OFL.txt) vai dentro do exe
set FONTS=/resource:assets\fonts\Inter-Regular.ttf,Inter-Regular.ttf /resource:assets\fonts\Inter-SemiBold.ttf,Inter-SemiBold.ttf
set CORE_REFS=/r:System.dll /r:System.Core.dll /r:System.Data.dll /r:"%FW%\System.Web.Extensions.dll" /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll

if /i "%1"=="test" goto :test
if /i "%1"=="dev" goto :dev
if /i "%1"=="bench" goto :check
rem nao roda os testes (eles mexem na Lixeira real): so confere que tudo compila
"%CSC%" %OPTS% %CORE_REFS% /target:exe /out:bin\B.Explorer.Check.exe /win32manifest:app.manifest /recurse:src\Core\*.cs /recurse:tests\*.cs
if errorlevel 1 exit /b 1
"%CSC%" %OPTS% %REFS% /define:DEV /target:winexe /out:bin\B.Explorer.Check.Ui.exe /win32manifest:app.manifest %FONTS% /recurse:src\*.cs
if errorlevel 1 exit /b 1
echo OK: tudo compila
exit /b 0

:bench
if /i "%1"=="check" goto :check
set SETUP=0
if /i "%1"=="setup" set SETUP=1

"%CSC%" %OPTS% %REFS% /target:winexe /out:bin\B.Explorer.exe /win32manifest:app.manifest /win32icon:assets\b-explorer.ico /resource:assets\b-explorer.ico,b-explorer.ico %FONTS% /recurse:src\*.cs
if errorlevel 1 exit /b 1
echo OK: bin\B.Explorer.exe
if "%SETUP%"=="0" exit /b 0
"%CSC%" %OPTS% %REFS% /target:winexe /out:bin\B.Explorer.Setup.exe /win32manifest:app.manifest /win32icon:assets\b-explorer.ico /resource:bin\B.Explorer.exe,B.Explorer.exe /recurse:src\Core\*.cs src\App\AssemblyInfo.cs /recurse:tools\setup\*.cs
if errorlevel 1 exit /b 1
echo OK: bin\B.Explorer.Setup.exe
exit /b 0

:dev
"%CSC%" %OPTS% %REFS% /define:DEV /target:winexe /out:bin\B.Explorer.Dev.exe /win32manifest:app.manifest /win32icon:assets\b-explorer.ico /resource:assets\b-explorer.ico,b-explorer.ico %FONTS% /recurse:src\*.cs
if errorlevel 1 exit /b 1
echo OK: bin\B.Explorer.Dev.exe
exit /b 0

:test
"%CSC%" %OPTS% %CORE_REFS% /target:exe /out:bin\B.Explorer.Tests.exe /win32manifest:app.manifest /recurse:src\Core\*.cs /recurse:tests\*.cs
if errorlevel 1 exit /b 1
bin\B.Explorer.Tests.exe %2 %3 %4
exit /b %errorlevel%

:bench
if not exist bench\Bench.cs (
  echo ERRO: bench\Bench.cs nao existe ainda ^(chega na Tarefa 15^).
  exit /b 1
)
"%CSC%" %OPTS% %CORE_REFS% /target:exe /out:bin\B.Explorer.Bench.exe /recurse:src\Core\*.cs /recurse:bench\*.cs
if errorlevel 1 exit /b 1
echo OK: bin\B.Explorer.Bench.exe
exit /b 0
