@echo off
rem Builds and runs both suites. Neither needs the game running:
rem   PoEChatMacro-macro-tests.exe   drives the real MainForm (macros, hotkeys),
rem                                  pointed at a window title that does not exist
rem                                  so it cannot type into whatever has focus.
rem   PoEChatMacro-invite-tests.exe  offline suites: log parsing, classifier, engine, wiring.
setlocal
rem Every source is named relative to the repository root, and the two csc
rem lines are built into a response file: spelled out in full they grew past
rem cmd.exe's 8191-character limit in a worktree with a long path, and cmd then
rem truncated the line, csc was handed a bare "^", the invite exe was never
rem built and the script exited 9009 with only the macro suite reported.
set ROOT=%~dp0..
pushd "%ROOT%"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set SRC="src\Theme.cs" "src\Controls.cs" "src\Program.cs"
set NEW="src\ChatLog.cs" "src\Classifier.cs" "src\InviteEngine.cs" "src\DecisionLog.cs" "src\Updater.cs" "src\Telegram.cs" "src\ScreenGrab.cs" "src\PartyPanel.cs" "src\Stencil.cs" "src\InviteBack.cs" "src\VocabEditor.cs" "src\WordTeach.cs" "src\Journal.cs" "src\Questions.cs" "src\GameText.cs" "src\GameEyes.cs" "src\Promote.cs" "src\InviteNotice.cs"
rem the redesign (docs/REDESIGN.md): its window shell, kit and pages
set NEW=%NEW% "src\Kit.cs" "src\Bands.cs" "src\FeedList.cs" "src\Shell.cs" "src\Page.Widgets.cs" "src\Page.Session.cs" "src\Page.Messages.cs" "src\Page.Settings.cs" "src\Page.SettingsMore.cs"
rem The evidence frames live outside git: the tests that need them skip
rem honestly when they are not there. Both paths can be set from outside,
rem which is how a second worktree of this repository points at the one
rem copy of the frames instead of silently skipping every frame test.
if not defined POE_MODEL set POE_MODEL=%~dp0..\model.bin
if not defined POE_FRAMES set POE_FRAMES=%~dp0..\..\poe-craft\ocr-handoff\frames

rem The overlay's own sources go on a line of their own: the long list above
rem is edited from two branches at once.
set NEW=%NEW% "src\ChatFeed.cs" "src\FeedFilter.cs"
set NEW=%NEW% "src\Taught.cs"
rem payment collection (docs/superpowers/specs/2026-12-23-payment-collection-design.md)
set NEW=%NEW% "src\Debtors.cs"
set NEW=%NEW% "src\OverlayModel.cs"
set NEW=%NEW% "src\OverlayWindow.cs" "src\OverlayShield.cs"
set NEW=%NEW% "src\Haggle.cs"
rem taking hagglers: the three settings rows of the Auto-invite section (same design, 6)
set SRC=%SRC% "src\Page.SettingsHaggle.cs"
rem payment collection (docs\superpowers\specs\2026-12-23-payment-collection-design.md)
set NEW=%NEW% "src\Ledger.cs"
rem stage 2: the program takes the trades (same design, section 11)
set NEW=%NEW% "src\Collector.cs"
rem the overlay over the game chat (docs\overlay\HANDOFF.md)
set NEW=%NEW% "src\OverlayHost.cs"
rem the active messages pinned to the top of the overlay
rem (docs\superpowers\specs\2026-12-23-active-messages-design.md)
set NEW=%NEW% "src\ActiveMessages.cs"
rem the other keyboard layout, read as a second candidate
rem (docs\superpowers\specs\2026-12-24-backlog-from-the-field.md, 4)
set NEW=%NEW% "src\Layout.cs"
rem the overlay's player list, beside the party (ONE-OVERLAY.md; payment design 9)
set NEW=%NEW% "src\PayPanelModel.cs" "src\PayList.cs"
rem the automatic party handover: the one sender (handover design v5, 10.1)
set NEW=%NEW% "src\ChatSender.cs"

rem the handover cores (docs\superpowers\specs: design v5), not wired
set NEW=%NEW% "src\PartyNotices.cs"
rem carried over by the merge
set NEW=%NEW% "src\HandoverRun.cs"
rem carried over by the merge
set NEW=%NEW% "src\PartyRows.cs"
rem taking the trades: the amount, read from the item's own text, not from pixels
rem (docs\superpowers\specs\2026-12-23-payment-collection-design.md, 11)
set NEW=%NEW% "src\TradeItem.cs" "src\TradeLive.cs"
rem carried over by the merge
set NEW=%NEW% "src\TradeSight.cs"
rem MainForm's parts that tools\split moved out of Program.cs, right after it
rem and in the order README's build line has them: csc runs a partial class's
rem field initializers file by file, in the order the files are given.
rem the two pastes and the window key (docs\superpowers\specs\2026-12-24-backlog-from-the-field.md)
set SRC=%SRC% "src\Pastes.cs"
set SRC=%SRC% "src\Page.SettingsPastes.cs"
set SRC=%SRC% "src\MainForm.Collect.cs" "src\MainForm.Handover.cs" "src\MainForm.LogEngine.cs" "src\MainForm.ScreenParty.cs" "src\MainForm.Sender.cs" "src\MainForm.Settings.cs" "src\MainForm.Telegram.cs" "src\MainForm.Typing.cs"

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
set RSP1=%TEMP%\pcm-macro-%RANDOM%.rsp
> "%RSP1%" echo -nologo -target:exe -platform:x64 -main:MacroTests -out:"%OUT1%" %REFS%
>> "%RSP1%" echo %SRC% %NEW% "tests\MacroTests.cs"
"%CSC%" @"%RSP1%"
if errorlevel 1 (del "%RSP1%" 2>nul & popd & exit /b 1)
del "%RSP1%" 2>nul

set OUT2=%TEMP%\PoEChatMacro-invite-tests-%RANDOM%.exe
set RSP2=%TEMP%\pcm-invite-%RANDOM%.rsp
> "%RSP2%" echo -nologo -target:exe -platform:x64 -main:PoeChatMacro.TestMain -out:"%OUT2%" %REFS%
>> "%RSP2%" echo %SRC% %NEW%
>> "%RSP2%" echo "tests\TestKit.cs" "tests\TestMain.cs" "tests\ChatLogTests.cs" "tests\ClassifierTests.cs" "tests\ModelClassifierTests.cs" "tests\EngineTests.cs" "tests\WiringTests.cs" "tests\SeamTests.cs" "tests\ChatFeedTests.cs" "tests\OverlayFeedTests.cs" "tests\TaughtTests.cs" "tests\OverlayModelTests.cs" "tests\OverlayWindowTests.cs" "tests\OverlayHostTests.cs" "tests\UpdaterTests.cs" "tests\VocabTests.cs" "tests\TelegramTests.cs" "tests\PartyPanelTests.cs" "tests\PayPanelTests.cs" "tests\ThemeTests.cs" "tests\StencilTests.cs" "tests\InviteBackTests.cs" "tests\ControlsTests.cs" "tests\JournalTests.cs" "tests\QuestionsTests.cs" "tests\DebtorsTests.cs" "tests\GameEyesTests.cs" "tests\PromoteTests.cs" "tests\InviteNoticeTests.cs" "tests\FeedTests.cs" "tests\HaggleTests.cs" "tests\LedgerTests.cs" "tests\PartyNoticesTests.cs" "tests\E2EInviteScenarios.cs" "tests\E2EPartyScenarios.cs" "tests\E2ETelegramScenarios.cs" "tests\E2EScreenScenarios.cs" "tests\E2ESettingsScenarios.cs" "tests\E2EInviteScenarios2.cs" "tests\E2ELogScenarios.cs" "tests\E2ETelegramScenarios2.cs" "tests\E2EGatewayScenarios.cs" "tests\E2ESenderScenarios.cs" "tests\E2EWidgetScenarios.cs" "tests\ChatSenderTests.cs" "tests\HandoverRunTests.cs" "tests\PartyRowsTests.cs" "tests\E2EHandoverScenarios.cs" "tests\CollectorTests.cs" "tests\TradeSightTests.cs" "tests\E2EHarness.cs" "tests\E2EScenarios.cs"
rem Each new suite goes on a LINE OF ITS OWN in the response file, not appended
rem to the one above: three worktrees add suites to this script at the same time.
>>"%RSP2%" echo "tests\TradeItemTests.cs"
>>"%RSP2%" echo "tests\HaggleWiringTests.cs"
>>"%RSP2%" echo "tests\WidgetsPageTests.cs"
>>"%RSP2%" echo "tests\ActiveMessagesTests.cs"
>>"%RSP2%" echo "tests\CollectLedgerWiringTests.cs"
>>"%RSP2%" echo "tests\LayoutTests.cs"
>>"%RSP2%" echo "tests\PasteWiringTests.cs"
>>"%RSP2%" echo "tests\E2EPasteScenarios.cs"
"%CSC%" @"%RSP2%"
if errorlevel 1 (del "%RSP2%" 2>nul & popd & exit /b 1)
del "%RSP2%" 2>nul

echo --- macro suite
"%OUT1%"
set RC1=%errorlevel%
echo --- invite suite
"%OUT2%"
set RC2=%errorlevel%
popd
if not "%RC1%"=="0" exit /b %RC1%
exit /b %RC2%
