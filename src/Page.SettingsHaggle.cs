// Settings -> Auto-invite: the three numbers that decide whether somebody who offers less than the
// asking price is invited anyway (payment-collection design, section 6 "Taking hagglers").
//
// A file of its own because Page.SettingsMore.cs - which owns the Auto-invite section - is being
// written in another window. BuildSettingsInvite calls BuildHaggleRows(s, ref y) and that is the
// whole seam; the one line is written out in this feature's report.
//
// Grammar is the section's own (docs/REDESIGN.md section 8): a Dim Medium caption on the left, the
// field at the right edge, one 28 px row every Kit.ListPitch. Every handler writes the mirror field
// and then SyncEngineConfig(), so the running engine takes the change at once - these numbers are
// read by InviteEngine through InviteConfig, and an engine still holding the old config would go on
// haggling by the old rule for the rest of the round.

using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // Builds the three rows at y and leaves y on the row after them.
        private void BuildHaggleRows(Panel s, ref int y)
        {
            int right = Kit.SectionW;

            Label head = Kit.Head(s, "Taking hagglers", 0, y);
            Kit.Help(s, head,
                "Кто-то пишет «возьму за 3 д», а ты просишь 4. Скидка = твоя цена минус его цена.\r\n\r\n"
                + "Если скидка не больше разрешённой И набор идёт дольше указанных минут - "
                + "программа зовёт его в пати ПО ЕГО ЦЕНЕ, и именно эта цена попадает в его строку "
                + "в списке игроков и в сбор оплаты.\r\n\r\n"
                + "Если набор идёт меньше этого времени - зовёт с указанным шансом. Кубик бросается "
                + "ОДИН раз на игрока за набор: повторное сообщение не перебрасывает его. Когда время "
                + "вышло, проигравший кубик будет позван на следующем же своём сообщении.\r\n\r\n"
                + "Скидка больше разрешённой - как и раньше: показываем тебе, в пати никого не зовём.",
                470);
            y += Kit.HeadStep;

            Kit.Caption(s, "Allowed discount", 0, y);
            numHaggleDiscount = Kit.Numeric(s, right - Kit.FieldW, y, Kit.FieldW,
                InviteConfig.HaggleDiscountMin, InviteConfig.HaggleDiscountMax, 1);
            numHaggleDiscount.Value = haggleDiscountDiv;
            numHaggleDiscount.ValueChanged += delegate
            {
                if (numHaggleDiscount.Value == haggleDiscountDiv) return;
                haggleDiscountDiv = numHaggleDiscount.Value;
                SyncEngineConfig();
            };
            Kit.Unit(s, "div", right - Kit.FieldW - Kit.Gap8 - Kit.TextW("div", Theme.FontBodyMedium), y);
            y += Kit.ListPitch;

            Kit.Caption(s, "Take hagglers after", 0, y);
            numHaggleWait = Kit.Numeric(s, right - Kit.FieldW, y, Kit.FieldW,
                1, (int)InviteConfig.HaggleAfterMinutesMax, 1);
            numHaggleWait.Value = WholeMinutes(haggleAfterMinutes);
            numHaggleWait.ValueChanged += delegate
            {
                if (numHaggleWait.Value == WholeMinutes(haggleAfterMinutes)) return;
                haggleAfterMinutes = numHaggleWait.Value;
                SyncEngineConfig();
            };
            Kit.Unit(s, "min", right - Kit.FieldW - Kit.Gap8 - Kit.TextW("min", Theme.FontBodyMedium), y);
            y += Kit.ListPitch;

            Kit.Caption(s, "Chance before that", 0, y);
            numHaggleChance = Kit.Numeric(s, right - Kit.FieldW, y, Kit.FieldW,
                InviteConfig.HaggleChanceMin, InviteConfig.HaggleChanceMax, 5);
            numHaggleChance.Value = haggleChancePercent;
            numHaggleChance.ValueChanged += delegate
            {
                if (numHaggleChance.Value == haggleChancePercent) return;
                haggleChancePercent = numHaggleChance.Value;
                SyncEngineConfig();
            };
            Kit.Unit(s, "%", right - Kit.FieldW - Kit.Gap8 - Kit.TextW("%", Theme.FontBodyMedium), y);
            y += Kit.ListPitch;
        }

        // The box counts whole minutes; the setting is a double so a future half-minute costs no
        // profile migration. Never below the box's own floor, so loading a profile cannot throw.
        private static int WholeMinutes(double minutes)
        {
            int v = (int)System.Math.Round(minutes);
            if (v < 1) v = 1;
            return v > (int)InviteConfig.HaggleAfterMinutesMax
                ? (int)InviteConfig.HaggleAfterMinutesMax : v;
        }
    }
}
