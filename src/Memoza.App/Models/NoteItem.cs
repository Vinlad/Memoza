namespace Memoza.App.Models;

public sealed class NoteItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "1. Первый стикер Memoza\n2. Перезагрузка пережита";
    public bool AutoNumbering { get; set; } = true;
    public bool ShowCheckboxes { get; set; } = false;
    public List<int> CheckedLines { get; set; } = [];
    public bool IsPinned { get; set; }
    public string ThemeKey { get; set; } = "GraphiteCyan";

    public string FontFamily { get; set; } = "Segoe UI";
    public bool IsBold { get; set; }
    public string CustomTextColorHex { get; set; } = "#F8FAFC";
    public Dictionary<int, string> LineColors { get; set; } = [];

    public double Left { get; set; } = 160;
    public double Top { get; set; } = 160;
    public double Width { get; set; } = 290;
    public double Height { get; set; } = 220;

    public bool IsVisible { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
