namespace Memoza.App.Models;

public sealed record ThemePreset(
    string Key,
    string DisplayName,
    string BackgroundHex,
    string BorderHex,
    string TextHex);

public static class ThemeCatalog
{
    public static readonly IReadOnlyList<ThemePreset> All =
    [
        new("GraphiteCyan",  "Graphite Cyan",  "#202D38", "#54C8E8", "#F1F7FA"),
        new("LavenderNight", "Lavender Night", "#292337", "#B58BEE", "#F5F0FF"),
        new("ForestMint",    "Forest Mint",    "#1F302B", "#68C9A5", "#EAF8F1"),
        new("AmberSand",     "Amber Sand",     "#3A2D20", "#E3A84B", "#FFF3D8"),
        new("RoseGraphite",  "Rose Graphite",  "#382630", "#E78BAF", "#FFF0F5"),
        new("OceanBlue",     "Ocean Blue",     "#1D2D40", "#5CA8E8", "#EDF6FF"),
        new("Burgundy",      "Burgundy",       "#3A2029", "#D9788D", "#FFECEF"),
        new("CleanSilver",   "Clean Silver",   "#E7EAF0", "#7D91B8", "#252B38"),
        new("WarmPaper",     "Warm Paper",     "#F2E8D5", "#C59A58", "#3D3428"),
        new("NeonLime",      "Neon Lime",      "#29313B", "#B4D96B", "#F3F7E9"),
    ];

    public static ThemePreset GetByKey(string? key)
        => All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
