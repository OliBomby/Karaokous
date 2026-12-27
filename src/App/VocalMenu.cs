namespace Karaokous;

// Start sings all parts. A singer's name is a shortcut to just that part.
// Duets share one name row, while larger groups show every name at once.
internal sealed class VocalMenu(SongSelection selection, Action drawBackground)
{
    internal enum Result { Stay, Start, Cancel }

    readonly string[] names = PartNames(selection.Chart.Parts);
    int cursor;
    int duetPart;

    public SongSelection Selection => selection;
    public bool CanAutoStart { get; private set; } = true;
    public bool Duet => names.Length == 2;
    int Quit => Duet ? 2 : names.Length + 1;

    static string[] PartNames(Part[] parts)
    {
        var counts = parts.CountBy(part => part.Name).ToDictionary();
        return parts.Select((part, i) => counts[part.Name] == 1
            ? part.Name
            : $"{part.Name} (P{i + 1})").ToArray();
    }

    public Result HandleKey(Key key, double height)
    {
        switch (key)
        {
            case Key.Escape: return Result.Cancel;
            case Key.Enter: return Choose(cursor);

            case Key.Left or Key.Right:
                int direction = key == Key.Left ? -1 : 1;
                if (Duet)
                {
                    if (cursor == 1) duetPart = (duetPart + direction + names.Length) % names.Length;
                    cursor = 1;
                }
                else cursor = Math.Clamp(cursor + direction, 0, Quit);
                break;

            case Key.Up or Key.Down:
                MoveRow(key == Key.Up ? -1 : 1, height);
                break;
            default: return Result.Stay;
        }

        // Once the singer interacts, wait for a deliberate choice.
        CanAutoStart = false;
        return Result.Stay;
    }

    public void MoveRow(int direction, double height)
    {
        int columns = VoiceGrid.Fit(names.Length, height).Columns;
        if (direction > 0) cursor = cursor == 0 ? 1 : Math.Min(Quit, cursor + columns);
        else cursor = cursor == Quit ? Quit - 1 : Math.Max(0, cursor - columns);
        CanAutoStart = false;
    }

    public void DrawReady() => drawBackground();
    public int Cursor => cursor;
    public string[] Labels => Duet ? ["Start", names[duetPart], "Quit"] : names;
    public string Hint => cursor == 0 ? "Start performing"
        : cursor == Quit ? "Exit to song browser"
        : Duet ? "Change vocal track" : "Sing this part";

    public Result Choose(int index)
    {
        CanAutoStart = false;
        cursor = index;
        if (cursor == Quit) return Result.Cancel;
        if (cursor != 0) selection.PartIndex = Duet ? duetPart : cursor - 1;
        return Result.Start;
    }
}
