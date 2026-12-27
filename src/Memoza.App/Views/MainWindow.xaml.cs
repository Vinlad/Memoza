using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Memoza.App.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace Memoza.App.Views;

public partial class MainWindow : Window
{
    private readonly App _app;
    private readonly AppState _state;
    private bool _isLoading;

    public MainWindow(App app, AppState state)
    {
        InitializeComponent();
Loaded += (_, _) =>
        {
            CheckUpdateButton.ApplyTemplate();
            if (CheckUpdateButton.Template?.FindName("AppVersionText", CheckUpdateButton) is System.Windows.Controls.TextBlock versionBlock)
            {
                versionBlock.Text = $"v{Memoza.App.Services.UpdateService.GetCurrentVersionString()}";
            }
        };

        _app = app;
        _state = state;

        BuildDefaultThemePalette();
        RefreshAll();
        OpacitySlider.ValueChanged += OpacitySlider_ValueChanged;
    }

    private void BuildDefaultThemePalette()
    {
        DefaultThemePalettePanel.Children.Clear();
        foreach (var preset in ThemeCatalog.All)
        {
            var btn = new System.Windows.Controls.Button
            {
                Width = 34,
                Height = 34,
                Margin = new Thickness(0, 0, 8, 8),
                ToolTip = preset.DisplayName,
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = preset.Key
            };

            var grad = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(preset.BorderHex),
                (Color)ColorConverter.ConvertFromString(preset.BackgroundHex),
                45);

            var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
            borderFactory.SetValue(Border.BackgroundProperty, grad);
            borderFactory.SetValue(Border.BorderBrushProperty, Brushes.White);
            borderFactory.SetValue(Border.BorderThicknessProperty,
                string.Equals(preset.Key, _state.DefaultThemeKey, StringComparison.OrdinalIgnoreCase)
                    ? new Thickness(2.5)
                    : new Thickness(1));
            template.VisualTree = borderFactory;

            btn.Template = template;
            btn.Click += (_, _) =>
            {
                _app.ApplyDefaultThemeToAll(preset.Key);
                BuildDefaultThemePalette();
            };

            DefaultThemePalettePanel.Children.Add(btn);
        }
    }

    public void RefreshAll()
    {
        _isLoading = true;

        OpacitySlider.Value = _state.Opacity;
        OpacityValueText.Text = $"{Math.Round(_state.Opacity * 100)}%";
        DarkEditorCheckBox.IsChecked = _state.EditorDarkBackground;
        StartupCheckBox.IsChecked = _state.StartWithWindows;
        ToggleVisibilityButton.Content = _state.AllNotesHidden ? "Показать все" : "Скрыть все";
        LastSizeText.Text = $"Размер новых стикеров: {Math.Round(_state.LastNoteWidth)} × {Math.Round(_state.LastNoteHeight)} px";

        BuildDefaultThemePalette();
        RefreshNotesListOnly();
        _isLoading = false;
    }

    public void RefreshNotesListOnly()
    {
        NotesMetaText.Text = $"Всего: {_state.Notes.Count}";
        NotesCardsPanel.Children.Clear();

        foreach (var note in _state.Notes)
        {
            var theme = ThemeCatalog.GetByKey(note.ThemeKey);
            var title = (note.Text ?? "")
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(title)) title = "Без заголовка";

            var card = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = BrushFromHex(theme.BackgroundHex),
                BorderBrush = BrushFromHex(theme.BorderHex),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 10),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 14,
                    ShadowDepth = 0,
                    Color = (Color)ColorConverter.ConvertFromString(theme.BorderHex),
                    Opacity = 0.25
                }
            };

            var dock = new DockPanel();

            var openBtn = new System.Windows.Controls.Button
            {
                Content = "Открыть",
                Style = (Style)FindResource("Dark3DButtonStyle"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(8, 0, 0, 0)
            };
            openBtn.Click += (_, _) => _app.FocusOrOpenNote(note);
            DockPanel.SetDock(openBtn, Dock.Right);
            dock.Children.Add(openBtn);

            var delBtn = new System.Windows.Controls.Button
            {
                Content = "✕",
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = BrushFromHex("#FDA4AF"),
                FontWeight = FontWeights.Bold,
                Width = 26,
                Height = 26,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            {
                var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
                var bdr = new FrameworkElementFactory(typeof(Border));
                bdr.Name = "DelBdr";
                bdr.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
                bdr.SetValue(Border.BackgroundProperty, Brushes.Transparent);
                var cp = new FrameworkElementFactory(typeof(ContentPresenter));
                cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
                cp.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
                bdr.AppendChild(cp);
                tpl.VisualTree = bdr;
                var h = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
                h.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(48, 253, 164, 175)), "DelBdr"));
                tpl.Triggers.Add(h);
                delBtn.Template = tpl;
            }
            delBtn.Click += (_, _) => _app.DeleteNote(note);
            DockPanel.SetDock(delBtn, Dock.Right);
            dock.Children.Add(delBtn);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = BrushFromHex(theme.TextHex),
                FontWeight = FontWeights.SemiBold,
                FontSize = 14.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock
            {
                Text = theme.DisplayName,
                Foreground = BrushFromHex(theme.TextHex),
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0)
            });

            dock.Children.Add(stack);
            card.Child = dock;
            NotesCardsPanel.Children.Add(card);
        }
    }

    private void NavSection_Changed(object sender, RoutedEventArgs e)
    {
        if (NotesSectionGrid is null || SettingsSectionGrid is null) return;
        NotesSectionGrid.Visibility = NavNotesRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionGrid.Visibility = NavSettingsRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CreateNote_Click(object sender, RoutedEventArgs e)
        => _app.CreateAndShowNote();

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || !IsLoaded || OpacityValueText is null) return;
        OpacityValueText.Text = $"{Math.Round(e.NewValue * 100)}%";
        _app.ApplyOpacityToAll(e.NewValue);
    }

    private void DarkEditorCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _app.ApplyEditorThemeToAll(DarkEditorCheckBox.IsChecked == true);
    }

    private void StartupCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _app.SetStartWithWindows(StartupCheckBox.IsChecked == true);
    }

    private void ToggleVisibility_Click(object sender, RoutedEventArgs e)
        => _app.ToggleAllNotesVisibility();

    private void MinimizeToTray_Click(object sender, RoutedEventArgs e) => Hide();

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_app.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private string? _pendingUpdateUrl;

    public void ApplyUpdateResult(Memoza.App.Services.UpdateCheckResult result)
    {
        if (UpdateStatusTitle is null || UpdateStatusSubtitle is null) return;
        if (result.IsUpdateAvailable)
        {
            _pendingUpdateUrl = result.DownloadUrl ?? result.ReleasePageUrl;
            UpdateStatusTitle.Text = $"Доступно обновление v{result.LatestVersion}";
            UpdateStatusSubtitle.Text = $"Текущая версия: v{result.CurrentVersion}";
            InstallUpdateButton.Visibility = Visibility.Visible;
        }
        else
        {
            _pendingUpdateUrl = null;
            UpdateStatusTitle.Text = "Всё готово к работе";
            UpdateStatusSubtitle.Text = $"{result.StatusMessage} • v{result.CurrentVersion}";
            InstallUpdateButton.Visibility = Visibility.Collapsed;
        }
    }

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        var button = sender as System.Windows.Controls.Button;
        var prevContent = button?.Content;

        if (button is not null)
        {
            button.IsEnabled = false;
            button.Content = "Проверяю...";
        }

        UpdateStatusTitle.Text = "Проверка обновлений…";
        UpdateStatusSubtitle.Text = "Запрос к GitHub Releases (Vinlad/Memoza)";

        try
        {
            var res = await _app.CheckForUpdatesNowAsync(manual: true);
            ApplyUpdateResult(res);
        }
        catch (Exception ex)
        {
            UpdateStatusTitle.Text = "Ошибка проверки";
            UpdateStatusSubtitle.Text = ex.Message;
        }
        finally
        {
            if (button is not null)
            {
                button.Content = prevContent;
                button.IsEnabled = true;
            }
        }
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_pendingUpdateUrl)) return;
        InstallUpdateButton.IsEnabled = false;
        UpdateStatusTitle.Text = "Загрузка обновления…";
        var progress = new Progress<int>(pct =>
        {
            UpdateStatusSubtitle.Text = $"Скачано: {pct}%";
        });
        var ok = await _app.DownloadAndInstallUpdateAsync(_pendingUpdateUrl, progress);
        if (!ok)
        {
            UpdateStatusTitle.Text = "Не удалось скачать обновление";
            UpdateStatusSubtitle.Text = "Попробуйте ещё раз позже";
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private static Brush BrushFromHex(string hex)
        => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
}

