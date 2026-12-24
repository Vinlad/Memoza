using System.IO;
using System.Text.Json;
using Memoza.App.Models;

namespace Memoza.App.Services;

public sealed class NoteStorageService
{
    private readonly string _dataDirectory;
    private readonly string _stateFilePath;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true
    };

    public NoteStorageService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _dataDirectory = Path.Combine(localAppData, "Memoza", "data");
        _stateFilePath = Path.Combine(_dataDirectory, "state.json");

        TryMigrateLegacyState();
    }

    private void TryMigrateLegacyState()
    {
        try
        {
            if (File.Exists(_stateFilePath)) return;
            var legacyPath = Path.Combine(AppContext.BaseDirectory, "data", "state.json");
            if (File.Exists(legacyPath))
            {
                Directory.CreateDirectory(_dataDirectory);
                File.Copy(legacyPath, _stateFilePath, overwrite: false);
            }
        }
        catch { }
    }

    public AppState LoadOrCreate()
    {
        Directory.CreateDirectory(_dataDirectory);

        if (!File.Exists(_stateFilePath))
        {
            var initial = new AppState { Notes = [new NoteItem()] };
            SaveAtomic(initial);
            return initial;
        }

        try
        {
            var json = File.ReadAllText(_stateFilePath);
            var state = JsonSerializer.Deserialize<AppState>(json, _jsonOptions);
            if (state is null)
                return new AppState { Notes = [new NoteItem()] };

            if (state.Notes.Count == 0)
                state.Notes.Add(new NoteItem
                {
                    Width = state.LastNoteWidth,
                    Height = state.LastNoteHeight,
                    ThemeKey = state.DefaultThemeKey,
                    CustomTextColorHex = ThemeCatalog.GetByKey(state.DefaultThemeKey).TextHex
                });

            return state;
        }
        catch
        {
            var backupPath = Path.Combine(_dataDirectory, $"state.corrupt.{DateTime.Now:yyyyMMdd_HHmmss}.json");
            File.Copy(_stateFilePath, backupPath, overwrite: true);
            var fallback = new AppState { Notes = [new NoteItem()] };
            SaveAtomic(fallback);
            return fallback;
        }
    }

    public void SaveAtomic(AppState state)
    {
        Directory.CreateDirectory(_dataDirectory);
        var tempPath = _stateFilePath + ".tmp";
        var json = JsonSerializer.Serialize(state, _jsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _stateFilePath, overwrite: true);
    }
}
