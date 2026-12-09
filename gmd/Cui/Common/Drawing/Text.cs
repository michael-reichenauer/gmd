namespace gmd.Cui.Common.Drawing;

record TextFragment(string Text, Common.Drawing.Color Color);

// An immutable text with fragments of multiple colors, e.g.
// Text text = Text.Red("Red text").Blue("Blue text"));
// Supports highlighting and subtext and drawing on a view
// Cooperates automatically with TextBuilder to seamlessly compose a text with multiple colors
//
// Its length, and the indexes of Subtext and Draw, are terminal columns (TextWidth), which is what a
// row is laid out in, not chars.
class Text
{
    readonly List<TextFragment> fragments;

    public Text()
        : this(new List<TextFragment>()) { }

    public Text(IEnumerable<TextFragment> fragments)
    {
        this.fragments = fragments.ToList();
        Length = this.fragments.Sum(f => TextWidth.Of(f.Text));
    }

    public static Text Empty => new Text();

    public int Length { get; private set; } = 0;
    public IReadOnlyList<TextFragment> Fragments => fragments;

    // Initial fragment of text with color, additional fragments will be added using TextBuilder
    public static TextBuilder Blue(string text) => new TextBuilder(Common.Drawing.Color.Blue, text);

    public static TextBuilder Green(string text) => new TextBuilder(Common.Drawing.Color.Green, text);

    public static TextBuilder Cyan(string text) => new TextBuilder(Common.Drawing.Color.Cyan, text);

    public static TextBuilder Yellow(string text) => new TextBuilder(Common.Drawing.Color.Yellow, text);

    public static TextBuilder Red(string text) => new TextBuilder(Common.Drawing.Color.Red, text);

    public static TextBuilder Magenta(string text) => new TextBuilder(Common.Drawing.Color.Magenta, text);

    public static TextBuilder Dark(string text) => new TextBuilder(Common.Drawing.Color.Dark, text);

    public static TextBuilder White(string text) => new TextBuilder(Common.Drawing.Color.White, text);

    public static TextBuilder Black(string text) => new TextBuilder(Common.Drawing.Color.Black, text);

    public static TextBuilder BrightBlue(string text) => new TextBuilder(Common.Drawing.Color.BrightBlue, text);

    public static TextBuilder BrightGreen(string text) => new TextBuilder(Common.Drawing.Color.BrightGreen, text);

    public static TextBuilder BrightCyan(string text) => new TextBuilder(Common.Drawing.Color.BrightCyan, text);

    public static TextBuilder BrightYellow(string text) => new TextBuilder(Common.Drawing.Color.BrightYellow, text);

    public static TextBuilder BrightRed(string text) => new TextBuilder(Common.Drawing.Color.BrightRed, text);

    public static TextBuilder BrightMagenta(string text) => new TextBuilder(Common.Drawing.Color.BrightMagenta, text);

    public static TextBuilder Color(Common.Drawing.Color color, string text) => new TextBuilder(color, text);

    public static TextBuilder GreenBg(string text) => new TextBuilder(Common.Drawing.Color.GreenBg, text);

    public static TextBuilder RedBg(string text) => new TextBuilder(Common.Drawing.Color.RedBg, text);

    public static TextBuilder Add(Text text)
    {
        var tb = new TextBuilder(text.Fragments);
        return tb;
    }

    public static TextBuilder Add(IEnumerable<Text> texts)
    {
        var tb = new TextBuilder();
        tb.Add(texts);
        return tb;
    }

    // Converter methods
    public TextBuilder ToTextBuilder() => new TextBuilder(fragments.ToList());

    public override string ToString() => string.Concat(fragments.Select(f => f.Text));

    public Text ToHighlight() => ToHighlight(Common.Drawing.Color.CursorBg);

    public Text ToSelect() => ToHighlight(Common.Drawing.Color.White);

    public Text ToHighlight(Common.Drawing.Color newBg)
    {
        var newText = new TextBuilder();

        // Replace all fragments with new background color,
        // and make sure foreground color is readable on new background
        foreach (var fragment in fragments)
        {
            if (fragment.Color == Common.Drawing.Color.Match || fragment.Color == Common.Drawing.Color.DiffMark)
            { // A search match stays marked on the row the cursor is put on to show it, as does a diff mark
                newText.Color(fragment.Color, fragment.Text);
                continue;
            }

            var fg = fragment.Color.Foreground;

            // The colors of code are for the background, and code selected is the selection's text
            if (newBg == Common.Drawing.Color.White && fg >= ColorName.CodeKeyword)
                fg = ColorName.Black;

            // Make sure foreground color is readable on new background
            if (fg == newBg && fg == Common.Drawing.Color.White)
            { // White or yellow on white is not readable
                fg = Common.Drawing.Color.Black;
            }
            else if (fg == newBg && fg == Common.Drawing.Color.Black)
            { // Black on black is not readable
                fg = Common.Drawing.Color.White;
            }
            else if (fg == Common.Drawing.Color.Dark && newBg == Common.Drawing.Color.CursorBg)
            { // Dark is too dim on the cursor's row: a lighter gray, which is still not the text's white
                fg = ColorName.OnCursorDim;
            }
            else if (fg == Common.Drawing.Color.Magenta && newBg == Common.Drawing.Color.CursorBg)
            { // The main branch's magenta is too dark on the cursor's tint, as is the blue below
                fg = ColorName.OnCursorMagenta;
            }
            else if (fg == Common.Drawing.Color.Blue && newBg == Common.Drawing.Color.CursorBg)
            {
                fg = ColorName.OnCursorBlue;
            }
            else if (fg == Common.Drawing.Color.Dark && newBg == Common.Drawing.Color.MarkBg)
            { // Dark is too dim on the marked row, which is to stand out, as on the cursor's
                fg = Common.Drawing.Color.White;
            }
            else if (fg == newBg)
            { // Same color as background, use white, since background is not white or yellow
                fg = Common.Drawing.Color.White;
            }

            var color = new Common.Drawing.Color(fg, newBg);
            newText.Color(color, fragment.Text);
        }

        return newText;
    }

    // Used to creates lines like e.g. '───', Stretches the first char to fill the width.
    public Text ToLine(int width)
    {
        if (!fragments.Any() || fragments[0].Text == "")
        {
            return this;
        }

        return new TextBuilder().Color(fragments[0].Color, new string(fragments[0].Text[0], width));
    }

    // The part of the text from column startIndex, length columns long, padded with spaces to that
    // length when isFillRest. A wide character cut by either end is spaces, see TextWidth.Slice.
    public Text Subtext(int startIndex, int length, bool isFillRest = false)
    {
        var newText = new TextBuilder();
        long end = (long)startIndex + length;
        int x = 0;
        foreach (var fragment in fragments)
        {
            if (x >= end)
                break;
            var width = TextWidth.Of(fragment.Text);
            if (x + width > startIndex)
            {
                var text = TextWidth.Slice(fragment.Text, x, startIndex, end);
                if (text != "")
                    newText.Color(fragment.Color, text);
            }
            x += width;
        }

        if (isFillRest && newText.Length < length)
        {
            newText.Black(new string(' ', length - newText.Length));
        }

        return newText;
    }

    // The text with each place the query is found in it marked in Color.Match, as RowSearch finds it,
    // from char index 'from' on, so that a line number gutter before it, which is not searched, is
    // not marked either. The marks go around the very chars that matched, whatever their colors were.
    // A list where every row matches marks them in a color of their own, which is quieter.
    public Text WithMatches(string query, int from = 0, Common.Drawing.Color? mark = null)
    {
        var ranges = RowSearch.MatchRanges(ToString(), query, from);
        if (ranges.Count == 0)
            return this;

        var newText = new TextBuilder();
        int start = 0; // Where the fragment starts in the whole text, as a char index
        foreach (var fragment in fragments)
        {
            var end = start + fragment.Text.Length;
            var at = start; // How far into the text the fragment has been added
            foreach (var (matchStart, matchEnd) in ranges.Where(r => r.End > start && r.Start < end))
            {
                var (markStart, markEnd) = (Math.Max(matchStart, at), Math.Min(matchEnd, end));
                if (markStart > at)
                    newText.Color(fragment.Color, fragment.Text[(at - start)..(markStart - start)]);
                newText.Color(
                    mark ?? Common.Drawing.Color.Match,
                    fragment.Text[(markStart - start)..(markEnd - start)]
                );
                at = markEnd;
            }
            if (at < end)
                newText.Color(fragment.Color, fragment.Text[(at - start)..]);
            start = end;
        }

        return newText;
    }

    // The text with the spans of its code, from char index 'from', in their colors, where it is drawn
    // in the text's own color, on whatever background it has: not a gutter before it, nor text whose
    // color says what it is, e.g. a line not committed yet. Shared by the diff and the blame.
    public Text WithCode(int from, IReadOnlyList<CodeSpan> spans)
    {
        if (spans.Count == 0)
            return this;

        var colored = new TextBuilder();
        var start = 0; // Where the fragment starts in the whole text, as a char index
        foreach (var fragment in fragments)
        {
            var end = start + fragment.Text.Length;
            var at = start; // How far into the text the fragment has been added
            if (IsCodeText(fragment.Color))
            {
                foreach (var span in spans)
                {
                    var (spanStart, spanEnd) = (
                        Math.Max(from + span.Start, at),
                        Math.Min(from + span.Start + span.Length, end)
                    );
                    if (spanEnd <= spanStart)
                        continue;
                    if (spanStart > at)
                        colored.Color(fragment.Color, fragment.Text[(at - start)..(spanStart - start)]);
                    var color = new Common.Drawing.Color(span.Color, fragment.Color.Background);
                    colored.Color(color, fragment.Text[(spanStart - start)..(spanEnd - start)]);
                    at = spanEnd;
                }
            }
            if (at < end)
                colored.Color(fragment.Color, fragment.Text[(at - start)..]);
            start = end;
        }
        return colored;
    }

    // The text's own color, or a diff's changed word on its background
    static bool IsCodeText(Common.Drawing.Color color) =>
        color.Foreground is ColorName.White or ColorName.OnRemoved or ColorName.OnAdded;

    // Draws the text on the view, starting at x,y, from column startIndex, length columns long
    public void Draw(Terminal.Gui.ViewBase.View view, int x, int y, int startIndex = 0, int length = int.MaxValue)
    {
        view.Move(x, y);
        var shown = startIndex == 0 && length >= Length ? this : Subtext(startIndex, length);
        foreach (var fragment in shown.fragments)
        {
            view.SetAttribute(fragment.Color);
            view.AddStr(TextWidth.Drawn(fragment.Text));
        }
    }
}

// TextBuilder is a mutable version of Text, to make it easier to compose a text with multiple colors
class TextBuilder
{
    readonly List<TextFragment> fragments;

    public TextBuilder()
    {
        this.fragments = [];
    }

    public TextBuilder(Common.Drawing.Color color, string text)
    {
        this.fragments = [];
        this.Color(color, text);
    }

    public TextBuilder(IEnumerable<TextFragment> fragments)
    {
        this.fragments = fragments.ToList();
        Length = this.fragments.Sum(f => TextWidth.Of(f.Text));
    }

    public int Length { get; private set; } = 0;

    // Implicit conversion to Text
    public static implicit operator Text(TextBuilder textBuilder) => textBuilder.ToText();

    // ToTest and ToString
    public Text ToText() => new Text(fragments);

    public override string ToString() => string.Concat(fragments.Select(f => f.Text));

    // Methods to compose a text with multiple colors
    public TextBuilder Red(string text) => Add(Common.Drawing.Color.Red, text);

    public TextBuilder Blue(string text) => Add(Common.Drawing.Color.Blue, text);

    public TextBuilder White(string text) => Add(Common.Drawing.Color.White, text);

    public TextBuilder Magenta(string text) => Add(Common.Drawing.Color.Magenta, text);

    public TextBuilder BrightBlue(string text) => Add(Common.Drawing.Color.BrightBlue, text);

    public TextBuilder BrightCyan(string text) => Add(Common.Drawing.Color.BrightCyan, text);

    public TextBuilder BrightGreen(string text) => Add(Common.Drawing.Color.BrightGreen, text);

    public TextBuilder BrightMagenta(string text) => Add(Common.Drawing.Color.BrightMagenta, text);

    public TextBuilder BrightRed(string text) => Add(Common.Drawing.Color.BrightRed, text);

    public TextBuilder BrightYellow(string text) => Add(Common.Drawing.Color.BrightYellow, text);

    public TextBuilder Cyan(string text) => Add(Common.Drawing.Color.Cyan, text);

    public TextBuilder Dark(string text) => Add(Common.Drawing.Color.Dark, text);

    public TextBuilder Green(string text) => Add(Common.Drawing.Color.Green, text);

    public TextBuilder Yellow(string text) => Add(Common.Drawing.Color.Yellow, text);

    public TextBuilder Black(string text) => Add(Common.Drawing.Color.Black, text);

    public TextBuilder Color(Common.Drawing.Color color, string text) => Add(color, text);

    public TextBuilder GreenBg(string text) => Add(Common.Drawing.Color.GreenBg, text);

    public TextBuilder RedBg(string text) => Add(Common.Drawing.Color.RedBg, text);

    public TextBuilder Add(Text text)
    {
        text.Fragments.ForEach(f => Add(f.Color, f.Text));
        return this;
    }

    public TextBuilder Add(IEnumerable<Text> texts)
    {
        texts.ForEach(t => Add(t));
        return this;
    }

    TextBuilder Add(Common.Drawing.Color color, string text)
    {
        Length += TextWidth.Of(text);
        if (!fragments.Any())
        { // First fragment
            fragments.Add(new TextFragment(text, color));
            return this;
        }

        var f = fragments[^1];
        if (f.Color != color)
        { // Color differs from previous fragment, add new fragment with new color
            fragments.Add(new TextFragment(text, color));
            return this;
        }

        // Same color as previous fragment, append text to previous fragment to avoid too many fragments
        fragments[^1] = f with { Text = f.Text + text };
        return this;
    }

    public TextBuilder Highlight() => Highlight(Common.Drawing.Color.CursorBg);

    public Text Select() => Highlight(Common.Drawing.Color.White);

    public TextBuilder Highlight(Common.Drawing.Color newBg)
    {
        // Replace all fragments with new background color,
        // and make sure foreground color is readable on new background
        for (int i = 0; i < fragments.Count; i++)
        {
            var fragment = fragments[i];
            if (fragment.Color == Common.Drawing.Color.Match || fragment.Color == Common.Drawing.Color.DiffMark)
                continue; // A search match and a diff mark stay marked, as in Text.ToHighlight
            var fg = fragment.Color.Foreground;

            // The colors of code are for the background, and code selected is the selection's text
            if (newBg == Common.Drawing.Color.White && fg >= ColorName.CodeKeyword)
                fg = ColorName.Black;

            // Make sure foreground color is readable on new background
            if (fg == newBg && fg == Common.Drawing.Color.White)
            { // White or yellow on white is not readable
                fg = Common.Drawing.Color.Black;
            }
            else if (fg == newBg && fg == Common.Drawing.Color.Black)
            { // Black on black is not readable
                fg = Common.Drawing.Color.White;
            }
            else if (fg == Common.Drawing.Color.Dark && newBg == Common.Drawing.Color.CursorBg)
            { // Dark is too dim on the cursor's row: a lighter gray, which is still not the text's white
                fg = ColorName.OnCursorDim;
            }
            else if (fg == Common.Drawing.Color.Magenta && newBg == Common.Drawing.Color.CursorBg)
            { // The main branch's magenta is too dark on the cursor's tint, as is the blue below
                fg = ColorName.OnCursorMagenta;
            }
            else if (fg == Common.Drawing.Color.Blue && newBg == Common.Drawing.Color.CursorBg)
            {
                fg = ColorName.OnCursorBlue;
            }
            else if (fg == Common.Drawing.Color.Dark && newBg == Common.Drawing.Color.MarkBg)
            { // Dark is too dim on the marked row, which is to stand out, as on the cursor's
                fg = Common.Drawing.Color.White;
            }
            else if (fg == newBg)
            { // Same color as background, use white, since background is not white or yellow
                fg = Common.Drawing.Color.White;
            }

            var color = new Common.Drawing.Color(fg, newBg);
            fragments[i] = fragment with { Color = color };
        }

        return this;
    }
}
