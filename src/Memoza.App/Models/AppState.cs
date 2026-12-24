namespace Memoza.App.Models;

public sealed class AppState
{
    public double LastNoteWidth { get; set; } = 290;
    public double LastNoteHeight { get; set; } = 220;
    public double Opacity { get; set; } = 0.45;
    public string DefaultThemeKey { get; set; } = "GraphiteCyan";
    public bool EditorDarkBackground { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool AllNotesHidden { get; set; }
    public DateTime? LastUpdateCheckUtc { get; set; }

    public List<NoteItem> Notes { get; set; } = [];
}
