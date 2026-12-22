@echo off
rem Compile-only check for the redesign sprint: the app and both test suites.
rem NOTHING IS RUN - running the suites takes focus, F8/F9 and the clipboard (see docs/REDESIGN.md section 16).
rem Sources are every src\*.cs of THIS tree, so a new file is picked up without editing a list.
rem Usage:  cmd /c tools\build.cmd        (from the poe-chat-macro folder of any worktree)
setlocal enabledelayedexpansion
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set ROOT=%~dp0..
set T=%ROOT%\tests
set OUT=%TEMP%\poe-build-%RANDOM%%RANDOM%
mkdir "%OUT%" >nul 2>&1
set REFS=-r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Runtime.Serialization.dll -r:System.ServiceModel.Web.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll
set SRC=
for %%f in ("%ROOT%\src\*.cs") do set SRC=!SRC! "%%f"

echo --- app
"%CSC%" -nologo -warnaserror- -target:winexe -platform:x64 -out:"%OUT%\PoEChatMacro.exe" -win32manifest:"%ROOT%\src\app.manifest" %REFS% !SRC!
if errorlevel 1 (echo BUILD FAILED: app & exit /b 1)

echo --- macro suite (compile only)
"%CSC%" -nologo -target:exe -platform:x64 -main:MacroTests -out:"%OUT%\macro-tests.exe" %REFS% !SRC! "%T%\MacroTests.cs"
if errorlevel 1 (echo BUILD FAILED: macro suite & exit /b 1)

echo --- invite suite (compile only)
set TESTS=
rem every tests\*.cs except MacroTests.cs belongs to the invite suite, so a new test file is picked up too
for %%f in ("%T%\*.cs") do if /i not "%%~nxf"=="MacroTests.cs" set TESTS=!TESTS! "%%f"
"%CSC%" -nologo -target:exe -platform:x64 -main:PoeChatMacro.TestMain -out:"%OUT%\invite-tests.exe" %REFS% !SRC! !TESTS!
if errorlevel 1 (echo BUILD FAILED: invite suite & exit /b 1)

echo BUILD OK  %OUT%
rd /s /q "%OUT%" >nul 2>&1
exit /b 0
