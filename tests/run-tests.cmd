@echo off
rem Builds and runs both suites. Neither needs the game running:
rem   PoEChatMacro-macro-tests.exe   drives the real MainForm (macros, hotkeys),
rem                                  pointed at a window title that does not exist
rem                                  so it cannot type into whatever has focus.
rem   PoEChatMacro-invite-tests.exe  offline suites: log parsing, classifier, engine, wiring.
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set SRC="%~dp0..\src\Theme.cs" "%~dp0..\src\Controls.cs" "%~dp0..\src\Program.cs"
set NEW="%~dp0..\src\ChatLog.cs" "%~dp0..\src\Classifier.cs" "%~dp0..\src\InviteEngine.cs" "%~dp0..\src\DecisionLog.cs" "%~dp0..\src\Updater.cs" "%~dp0..\src\Telegram.cs" "%~dp0..\src\ScreenGrab.cs" "%~dp0..\src\PartyPanel.cs" "%~dp0..\src\Stencil.cs" "%~dp0..\src\InviteBack.cs" "%~dp0..\src\VocabEditor.cs" "%~dp0..\src\Journal.cs" "%~dp0..\src\Questions.cs" "%~dp0..\src\GameText.cs" "%~dp0..\src\GameEyes.cs" "%~dp0..\src\Promote.cs" "%~dp0..\src\InviteNotice.cs"
rem the redesign (docs/REDESIGN.md): its window shell, kit and pages
set NEW=%NEW% "%~dp0..\src\Kit.cs" "%~dp0..\src\Bands.cs" "%~dp0..\src\FeedList.cs" "%~dp0..\src\Shell.cs" "%~dp0..\src\Page.Session.cs" "%~dp0..\src\Page.Messages.cs" "%~dp0..\src\Page.Settings.cs" "%~dp0..\src\Page.SettingsMore.cs"
rem The evidence frames live outside git: the tests that need them skip
rem honestly when they are not there. Both paths can be set from outside,
rem which is how a second worktree of this repository points at the one
rem copy of the frames instead of silently skipping every frame test.
if not defined POE_MODEL set POE_MODEL=%~dp0..\model.bin
if not defined POE_FRAMES set POE_FRAMES=%~dp0..\..\poe-craft\ocr-handoff\frames

rem The overlay's own sources go on a line of their own: the long list above
rem is edited from two branches at once.
set NEW=%NEW% "%~dp0..\src\ChatFeed.cs"
set NEW=%NEW% "%~dp0..\src\Taught.cs"
rem payment collection (docs/superpowers/specs/2026-12-23-payment-collection-design.md)
set NEW=%NEW% "%~dp0..\src\Debtors.cs"
set NEW=%NEW% "%~dp0..\src\OverlayModel.cs"
set NEW=%NEW% "%~dp0..\src\OverlayWindow.cs" "%~dp0..\src\OverlayShield.cs"
set NEW=%NEW% "%~dp0..\src\Haggle.cs"
rem payment collection (docs\superpowers\specs\2026-12-23-payment-collection-design.md)
set NEW=%NEW% "%~dp0..\src\Ledger.cs"
rem the payment panel (docs\superpowers\specs\2026-12-23-payment-collection-design.md, 9)
set NEW=%NEW% "%~dp0..\src\PayPanelModel.cs" "%~dp0..\src\PayPanel.cs"

rem MainForm's parts that tools\split moved out of Program.cs, right after it
rem and in the order README's build line has them: csc runs a partial class's
rem field initializers file by file, in the order the files are given.
set SRC=%SRC% "%~dp0..\src\MainForm.LogEngine.cs" "%~dp0..\src\MainForm.ScreenParty.cs" "%~dp0..\src\MainForm.Settings.cs" "%~dp0..\src\MainForm.Telegram.cs" "%~dp0..\src\MainForm.Typing.cs"

set REFS=-r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Runtime.Serialization.dll -r:System.ServiceModel.Web.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll

rem The program's sources go to csc in a RESPONSE FILE, not on the command line.
rem cmd truncates one command at 8191 characters AFTER it expands the variables,
rem and in a git worktree %~dp0 is 88 characters: the invite suite's line reached
rem 8729 and was cut, csc was handed the bare "^" of a continued line (error
rem CS2001: Source file '^' could not be found), the suite was never built, and
rem the run still reported exit 0 with the macro suite alone (measured
rem 2026-12-23). The list below stays as it is - only where it is handed over
rem changed - so the build has ~5 KB of room again however deep the tree sits.
set RSP=%TEMP%\PoEChatMacro-sources-%RANDOM%.rsp
>"%RSP%" echo %SRC% %NEW%

set OUT1=%TEMP%\PoEChatMacro-macro-tests-%RANDOM%.exe
"%CSC%" -nologo -target:exe -platform:x64 -main:MacroTests -out:"%OUT1%" %REFS% @"%RSP%" "%~dp0MacroTests.cs"
if errorlevel 1 exit /b 1

set OUT2=%TEMP%\PoEChatMacro-invite-tests-%RANDOM%.exe
"%CSC%" -nologo -target:exe -platform:x64 -main:PoeChatMacro.TestMain -out:"%OUT2%" %REFS% @"%RSP%" ^
  "%~dp0TestKit.cs" "%~dp0TestMain.cs" "%~dp0ChatLogTests.cs" "%~dp0ClassifierTests.cs" ^
  "%~dp0ModelClassifierTests.cs" "%~dp0EngineTests.cs" "%~dp0WiringTests.cs" ^
  "%~dp0SeamTests.cs" "%~dp0ChatFeedTests.cs" "%~dp0OverlayFeedTests.cs" "%~dp0TaughtTests.cs" "%~dp0OverlayModelTests.cs" "%~dp0OverlayWindowTests.cs" ^
  "%~dp0UpdaterTests.cs" "%~dp0VocabTests.cs" "%~dp0TelegramTests.cs" "%~dp0PartyPanelTests.cs" ^
  "%~dp0PayPanelTests.cs" "%~dp0ThemeTests.cs" "%~dp0StencilTests.cs" "%~dp0InviteBackTests.cs" ^
  "%~dp0ControlsTests.cs" "%~dp0JournalTests.cs" "%~dp0QuestionsTests.cs" ^
  "%~dp0DebtorsTests.cs" ^
  "%~dp0GameEyesTests.cs" "%~dp0PromoteTests.cs" "%~dp0InviteNoticeTests.cs" ^
  "%~dp0FeedTests.cs" "%~dp0HaggleTests.cs" "%~dp0LedgerTests.cs" ^
  "%~dp0E2ETelegramScenarios.cs" ^
  "%~dp0E2EHarness.cs" "%~dp0E2EScenarios.cs"
if errorlevel 1 exit /b 1
del "%RSP%" 2>nul

echo --- macro suite
"%OUT1%"
set RC1=%errorlevel%
echo --- invite suite
"%OUT2%"
set RC2=%errorlevel%
if not "%RC1%"=="0" exit /b %RC1%
exit /b %RC2%
