namespace NeonMon.UI;

// A menu that gives single keys their own action, which WinForms shortcuts do not allow without Ctrl, Alt or Shift.
internal sealed class KeyMenu(Func<Keys, bool> keyPressed) : ContextMenuStrip
{
    protected override bool ProcessCmdKey(ref Message message, Keys keyData) =>
        keyPressed(keyData) || base.ProcessCmdKey(ref message, keyData);
}
