using System;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // Single entry point for the offline suites. STA because the wiring suite
    // builds a real MainForm, which needs it for the clipboard send path.
    internal static class TestMain
    {
        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();

            ChatLogTests.RunAll();
            ChatFeedTests.RunAll();
            ClassifierTests.RunAll();
            LayoutTests.RunAll();
            ModelClassifierTests.RunAll();
            EngineTests.RunAll();
            WiringTests.RunAll();
            OverlayFeedTests.RunAll();
            TaughtTests.RunAll();
            OverlayModelTests.RunAll();
            OverlayWindowTests.RunAll();
            OverlayHostTests.RunAll();
            ActiveMessagesTests.RunAll();
            UpdaterTests.RunAll();
            VocabTests.RunAll();
            TelegramTests.RunAll();
            PartyPanelTests.RunAll();
            PayPanelTests.RunAll();
            ThemeTests.RunAll();
            StencilTests.RunAll();
            InviteBackTests.RunAll();
            SeamTests.RunAll();
            ControlsTests.RunAll();
            JournalTests.RunAll();
            DebtorsTests.RunAll();
            QuestionsTests.RunAll();
            GameEyesTests.RunAll();
            PartyRowsTests.RunAll();
            TradeSightTests.RunAll();
            PromoteTests.RunAll();
            InviteNoticeTests.RunAll();
            PartyNoticesTests.RunAll();
            FeedTests.RunAll();
            HaggleTests.RunAll();
            HaggleWiringTests.RunAll();
            LedgerTests.RunAll();
            CollectLedgerWiringTests.RunAll();
            PasteWiringTests.RunAll();
            ChatSenderTests.RunAll();
            HandoverRunTests.RunAll();
            E2EScenarios.RunAll();
            E2EInviteScenarios.RunAll();
            E2EPartyScenarios.RunAll();
            E2ETelegramScenarios.RunAll();
            E2EScreenScenarios.RunAll();
            E2ESettingsScenarios.RunAll();
            E2EInviteScenarios2.RunAll();
            E2ELogScenarios.RunAll();
            E2ETelegramScenarios2.RunAll();
            E2EGatewayScenarios.RunAll();
            E2ESenderScenarios.RunAll();
            E2EHandoverScenarios.RunAll();
            E2EWidgetScenarios.RunAll();
            E2EPasteScenarios.RunAll();
            WidgetsPageTests.RunAll();

            Console.WriteLine();
            Console.WriteLine(TestKit.Fails == 0
                ? "ALL TESTS PASSED"
                : TestKit.Fails + " TEST(S) FAILED");
            return TestKit.Fails == 0 ? 0 : 1;
        }
    }
}
