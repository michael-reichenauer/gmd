using gmd.Cui.Common.Drawing;
using Terminal.Gui.ViewBase;

// What the features of the UI share, the bottom of gmd.Cui, which uses none of the namespaces
// beside it. Here is gmd's hold on Terminal.Gui, the toolkit: the application and its main loop (UI,
// MainLoopQueue), the menus, the dialogs with their inputs (UIDialog, ListDlg, MessageDlg), the
// status line and the key-hint line, and the spell checking of the text inputs. They use one
// another in a circle, UI showing a message box, which runs through UI, and a dialog's inputs
// opening a menu, a dialog too, so they are one namespace.
//
// The rest is in the namespaces below this one, which use one another one way only: Domain and
// Browse, which alone know the repo, use the toolkit, and it uses Content, Code and Drawing.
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
