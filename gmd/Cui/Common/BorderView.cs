using Terminal.Gui.ViewBase;

// What the features of the UI share, the bottom of gmd.Cui, which uses none of the namespaces
// beside it. Here is gmd's hold on Terminal.Gui: the application and its main loop (UI,
// MainLoopQueue), styled text and the colors (Text, Color), the scrollable list of rows nearly
// every view is drawn in (ContentView), the menus, and the dialogs with their inputs (UIDialog,
// ListDlg, MessageDlg). Here too are the status line and the key-hint line, the branch colors, the
// grammars that color code, and the spell checking of the text inputs.
//
// Index math and decisions are kept apart from the views as plain classes (ContentScroll, MenuRows,
// KeyHintLine and the like), so that they are tested without a terminal.
namespace gmd.Cui.Common;

// A rectangle drawn in one color, used to frame another view, e.g. a multi line text input. It is
// under the view it frames (UIDialog.AddBorderView), which Terminal.Gui draws first and keeps it off,
// and it keeps the views under it off its lines, e.g. the text a drop down list is opened over.
class BorderView : View
{
    readonly Color color;

    public BorderView(Color color)
    {
        CanFocus = false;
        this.color = color;
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        var (w, h) = (Viewport.Width, Viewport.Height);
        if (w < 2 || h < 2)
            return true;

        SetAttribute(color);
        AddStr(0, 0, "┌" + new string('─', w - 2) + "┐");
        for (int i = 1; i < h - 1; i++)
        {
            AddStr(0, i, "│");
            AddStr(w - 1, i, "│");
        }
        AddStr(0, h - 1, "└" + new string('─', w - 2) + "┘");
        return true;
    }
}
