// Styled text and the colors, the bottom of the UI, which uses nothing else of it: a row as
// fragments of text in a color each (Text), measured in terminal columns (TextWidth), the colors by
// name with the palettes they are drawn in (Color, ColorSchemes), where a search finds its text in
// a row (RowSearch), and the words of two lines compared (LineWords).
namespace gmd.Cui.Common.Drawing;

// Length chars of a line from Start, in a code color
readonly record struct CodeSpan(int Start, int Length, ColorName Color);
