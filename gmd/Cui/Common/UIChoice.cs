using gmd.Cui.Common.Drawing;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace gmd.Cui.Common;

// A setting that is one of a few options, all on one row with the picked one marked as a ticked
// check box is, 'Colors: ◙ auto  □ dark  □ light  □ 16'. Space on it picks the next option, the first
// after the last, and a click on an option picks that one. It has no use for the arrow keys, so they
// move on to the row above or below as they do on a check box, which a drop-down list did not: it
// opened as the row was reached and kept the arrows for itself.
class UIChoice : View
{
    readonly IReadOnlyList<string> options;
    readonly ChoiceRow row;
    int picked;

    public UIChoice(string label, IReadOnlyList<string> options, string option)
    {
        this.options = options;
        row = new ChoiceRow(label, options);
        picked = row.IndexOf(option);
        CanFocus = true;
        Height = 1;
        Width = row.Width;
        this.WithScheme(() => ColorSchemes.CheckBox);
    }

    // The option picked
    public string Option => options[picked];

    protected override bool OnDrawingContent(DrawContext? context)
    {
        SetAttributeForRole(
            !Enabled ? VisualRole.Disabled
            : HasFocus ? VisualRole.Focus
            : VisualRole.Normal
        );
        AddStr(0, 0, row.Text(picked));
        return true;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key != Key.Space)
            return false;
        Pick(row.Next(picked));
        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
            return false;
        if (!HasFocus)
            SetFocus();
        if (mouse.Position is { } position && row.OptionAt(position.X) is int option)
            Pick(option);
        return true;
    }

    void Pick(int option)
    {
        if (picked == option)
            return;
        picked = option;
        SetNeedsDraw();
    }
}
