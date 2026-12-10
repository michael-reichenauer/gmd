namespace gmd.Cui.Common;

// The layout of a UIChoice, a row of options of which one is picked, 'Colors: ◙ auto  □ dark  □ light
// □ 16': its text, which option a column is on and which one Space steps to. Index math with no view.
class ChoiceRow
{
    const string Picked = "◙";
    const string NotPicked = "□";
    const string Gap = "  ";

    readonly string label;
    readonly IReadOnlyList<string> options;

    public ChoiceRow(string label, IReadOnlyList<string> options)
    {
        this.label = label;
        this.options = options;
    }

    public int Width => Text(0).Length;

    // The index of the option to start on: the one named, or the first for a name that is none of
    // them, e.g. a setting typed into the config file by hand
    public int IndexOf(string option) => Math.Max(0, options.ToList().IndexOf(option));

    public string Text(int picked) =>
        $"{label} " + string.Join(Gap, options.Select((o, i) => $"{(i == picked ? Picked : NotPicked)} {o}"));

    // The option after the picked one, and the first after the last, which is what Space picks
    public int Next(int picked) => (picked + 1) % options.Count;

    // The option drawn at the column, its mark and the space after it included, or null for the
    // label and the gaps between the options
    public int? OptionAt(int x)
    {
        var start = label.Length + 1;
        for (var i = 0; i < options.Count; i++)
        {
            var end = start + 2 + options[i].Length;
            if (x >= start && x < end)
                return i;
            start = end + Gap.Length;
        }
        return null;
    }
}
