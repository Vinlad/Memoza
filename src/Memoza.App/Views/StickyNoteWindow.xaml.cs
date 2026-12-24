using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Memoza.App.Models;
using Memoza.App.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Control = System.Windows.Controls.Control;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Path = System.Windows.Shapes.Path;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace Memoza.App.Views;

public partial class StickyNoteWindow : Window
{
    private static readonly Regex LeadingPrefixRegex =
        new(@"^\s*(?:[☐☑]\s*)?(?:\d+\.\s*)?", RegexOptions.Compiled);

    private static readonly string[] SelectionColors =
    [
        "#F8FAFC", "#DDD6FE", "#7DD3FC", "#6EE7B7", "#FDE68A", "#F472B6", "#181A20"
    ];

    private static readonly string[] FontChoices =
    [
        "Segoe UI", "Calibri", "Consolas", "Georgia", "Arial"
    ];

    private readonly NoteItem _note;
    private readonly Action<NoteItem, bool, bool> _onUpdated;
    private readonly Action _onDelete;
    private readonly DispatcherTimer _saveDebounceTimer;
    private readonly DispatcherTimer _copiedToastTimer;
    private readonly List<string> _lines = [];
    private readonly List<bool> _checked = [];
    private readonly Dictionary<int, string> _lineColors = [];

    private double _globalOpacity;
    private bool _editorDarkBackground;
    private bool _isEditing;
    private bool _isInitializing = true;
    private bool _pendingSizeChange;
    private bool _pendingCollision;
    private bool _hasSavedNormalSize;
    private bool _isRestoringSize;
    private double _savedNormalWidth;
    private double _savedNormalHeight;
    private int _pendingFocusLine = -1;
    private int _pendingFocusCaret = -1;
    private TextBox? _activeEditBox;
    private int _activeEditLineIndex = -1;

    private bool _dragCandidate;
    private bool _dragStarted;
    private Point _dragStartScreen;

    public StickyNoteWindow(
        NoteItem note,
        double globalOpacity,
        bool editorDarkBackground,
        Action<NoteItem, bool, bool> onUpdated,
        Action onDelete)
    {
        InitializeComponent();

        _note = note;
        _globalOpacity = globalOpacity;
        _editorDarkBackground = editorDarkBackground;
        _onUpdated = onUpdated;
        _onDelete = onDelete;

        Left = note.Left;
        Top = note.Top;
        Width = note.Width;
        Height = note.Height;
        _savedNormalWidth = note.Width;
        _savedNormalHeight = note.Height;

        LoadLinesFromModel();
        InitToolbarVectorIcons();
        BuildThemePalette();
        BuildFontChoices();
        BuildSelectionPalette();
        ApplyPinState();
        ApplyVisualState();
        RebuildLinesUI();
        UpdateToolbarButtons();

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _saveDebounceTimer.Tick += (_, _) => { _saveDebounceTimer.Stop(); PersistNow(); };

        _copiedToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _copiedToastTimer.Tick += (_, _) =>
        {
            _copiedToastTimer.Stop();
            HideCopiedBadge();
        };

        MouseEnter += (_, _) => CopyButton.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => { if (!_isEditing) CopyButton.Visibility = Visibility.Collapsed; };

        _isInitializing = false;
    }

    private void LoadLinesFromModel()
    {
        _lines.Clear();
        _checked.Clear();

        var rawLines = (_note.Text ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.None);
        if (rawLines.Length == 0) rawLines = [string.Empty];

        _lineColors.Clear();
        for (int i = 0; i < rawLines.Length; i++)
        {
            var clean = LeadingPrefixRegex.Replace(rawLines[i], string.Empty);
            _lines.Add(clean);
            _checked.Add(_note.CheckedLines.Contains(i));
            if (_note.LineColors.TryGetValue(i, out var hex) && !string.IsNullOrWhiteSpace(hex))
                _lineColors[i] = hex;
        }
    }

    private void SyncLinesToModel()
    {
        var activeNumber = 0;
        var textLines = new List<string>(_lines.Count);
        var checkedIndices = new List<int>();

        for (int i = 0; i < _lines.Count; i++)
        {
            var isDone = _checked[i];
            if (isDone)
            {
                checkedIndices.Add(i);
                var prefix = _note.ShowCheckboxes ? "☑ " : string.Empty;
                textLines.Add(prefix + _lines[i]);
            }
            else
            {
                activeNumber++;
                var prefix = (_note.ShowCheckboxes, _note.AutoNumbering) switch
                {
                    (true, true)  => $"☐ {activeNumber}. ",
                    (true, false) => "☐ ",
                    (false, true) => $"{activeNumber}. ",
                    _             => string.Empty
                };
                textLines.Add(prefix + _lines[i]);
            }
        }

        _note.Text = string.Join(Environment.NewLine, textLines);
        _note.CheckedLines = checkedIndices;
        _note.LineColors = new Dictionary<int, string>(_lineColors);
    }

    private void InitToolbarVectorIcons()
    {
        ApplyToolbarButtonTemplate(ThemeToggleButton,
            CreateVectorIcon("M5 4.5h14v15H5z M8.5 9.5h7 M8.5 12.8h7 M8.5 16.1h4.5", 1.7, 17, 17));
        ApplyToolbarButtonTemplate(PinButton,
            CreatePinIcon());
        ApplyToolbarButtonTemplate(BoldButton,
            CreateVectorIcon("M7 5h6.5a3.2 3.2 0 0 1 0 6.4H7z M7 11.4h7.2a3.3 3.3 0 0 1 0 6.6H7z", 1.8, 16, 16));
        ApplyToolbarButtonTemplate(NumberingButton,
            CreateNumberedListIcon());
        ApplyToolbarButtonTemplate(CheckboxesButton,
            CreateVectorIcon("M4.5 4.5h15v15h-15z M8.2 12.2l2.6 2.6 5.2-5.6", 1.8, 17, 17));
        ApplyToolbarButtonTemplate(FontToggleButton,
            CreateVectorIcon("M5 6h14 M12 6v13", 1.9, 17, 17));

        // Rounded hover template for CopyButton and DeleteButton (removes sharp WPF blue hover rectangle)
        ApplyRoundedIconButtonTemplate(CopyButton, "#B58BEE", 8);
        ApplyRoundedIconButtonTemplate(DeleteButton, "#FDA4AF", 8);
    }

    private static UIElement CreatePinIcon()
    {
        // Clean minimal lock icon (unambiguous "fixed/locked position" semantics, crisp at any DPI)
        var g = new Grid { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        var body = new Border
        {
            Width = 11,
            Height = 8.5,
            CornerRadius = new CornerRadius(2),
            BorderBrush = BrushFromHex("#B58BEE"),
            BorderThickness = new Thickness(1.6),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 1.5)
        };
        var shackle = new Path
        {
            Data = Geometry.Parse("M 6,8.5 L 6,5.5 A 3,3 0 0 1 12,5.5 L 12,8.5"),
            Stroke = BrushFromHex("#B58BEE"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 18,
            Height = 18,
            Stretch = Stretch.None,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        g.Children.Add(shackle);
        g.Children.Add(body);
        return g;
    }

    private static UIElement CreateNumberedListIcon()
    {
        var canvas = new Canvas { Width = 19, Height = 18, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        var lavender = BrushFromHex("#B58BEE");
        var nums = new[] { "1", "2", "3" };
        var ys = new[] { -0.5, 5.8, 12.1 };
        for (int i = 0; i < 3; i++)
        {
            var tb = new TextBlock
            {
                Text = nums[i],
                Foreground = lavender,
                FontSize = 6.2,
                FontWeight = FontWeights.SemiBold,
                LineHeight = 6.2
            };
            Canvas.SetLeft(tb, 0.5);
            Canvas.SetTop(tb, ys[i]);
            canvas.Children.Add(tb);

            var line = new Border
            {
                Width = 9.5,
                Height = 1.5,
                CornerRadius = new CornerRadius(0.75),
                Background = lavender
            };
            Canvas.SetLeft(line, 7.5);
            Canvas.SetTop(line, ys[i] + 3.4);
            canvas.Children.Add(line);
        }
        return canvas;
    }

    private static void ApplyRoundedIconButtonTemplate(System.Windows.Controls.Button btn, string hoverHex, double cornerRadius)
    {
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "BtnBorder";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.PaddingProperty, new Thickness(3));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        border.AppendChild(cp);
        tpl.VisualTree = border;

        var hoverColor = (Color)ColorConverter.ConvertFromString(hoverHex);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(48, hoverColor.R, hoverColor.G, hoverColor.B)), "BtnBorder"));
        tpl.Triggers.Add(hover);

        btn.Template = tpl;
    }

    private static void ApplyToolbarButtonTemplate(System.Windows.Controls.Button btn, UIElement icon)
    {
        btn.Content = icon;
        var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "BtnBorder";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        border.AppendChild(cp);
        tpl.VisualTree = border;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(42, 181, 139, 238)), "BtnBorder"));
        tpl.Triggers.Add(hover);

        btn.Template = tpl;
    }

    private static Path CreateVectorIcon(string data, double thickness, double width, double height)
        => new()
        {
            Data = Geometry.Parse(data),
            Stroke = BrushFromHex("#B58BEE"),
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = width,
            Height = height,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

    private void ApplyPinState()
    {
        ResizeMode = _note.IsPinned ? ResizeMode.NoResize : ResizeMode.CanResizeWithGrip;
        TopDragBar.Cursor = (!_isEditing && !_note.IsPinned) ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
        ViewScrollViewer.Cursor = _isEditing ? System.Windows.Input.Cursors.IBeam : (_note.IsPinned ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll);
    }

    private void BuildThemePalette()
    {
        ThemePalettePanel.Children.Clear();
        foreach (var preset in ThemeCatalog.All)
        {
            var isSelected = string.Equals(preset.Key, _note.ThemeKey, StringComparison.OrdinalIgnoreCase);
            var bgBrush = BrushFromHex(preset.BackgroundHex);
            var borderBrush = BrushFromHex(preset.BorderHex);
            var textBrush = BrushFromHex(preset.TextHex);

            var card = new Border
            {
                Width = 96,
                Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(9),
                Background = bgBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(isSelected ? 2.2 : 1.2),
                Padding = new Thickness(6, 4, 6, 5),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = preset.DisplayName
            };

            var stack = new StackPanel();
            var topRow = new DockPanel();
            if (isSelected)
            {
                var check = new TextBlock
                {
                    Text = "✓",
                    Foreground = borderBrush,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(2, 0, 0, 0)
                };
                DockPanel.SetDock(check, Dock.Right);
                topRow.Children.Add(check);
            }
            topRow.Children.Add(new TextBlock
            {
                Text = "Пример",
                Foreground = textBrush,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            });

            stack.Children.Add(topRow);
            stack.Children.Add(new TextBlock
            {
                Text = preset.DisplayName,
                Foreground = textBrush,
                FontSize = 9,
                Opacity = 0.82,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            });

            card.Child = stack;
            card.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _note.ThemeKey = preset.Key;
                _note.CustomTextColorHex = preset.TextHex;
                BuildThemePalette();
                ApplyVisualState();
                RebuildLinesUI();
                ScheduleSave(false, false);
            };

            ThemePalettePanel.Children.Add(card);
        }
    }

    private void BuildFontChoices()
    {
        FontChoicesPanel.Children.Clear();
        foreach (var fontName in FontChoices)
        {
            var active = string.Equals(fontName, _note.FontFamily, StringComparison.OrdinalIgnoreCase);
            var btn = new System.Windows.Controls.Button
            {
                Content = fontName,
                FontFamily = new System.Windows.Media.FontFamily(fontName),
                Style = (Style)FindResource("Dark3DButtonStyle"),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 5, 4),
                BorderBrush = active ? Brushes.White : BrushFromHex(ThemeCatalog.GetByKey(_note.ThemeKey).BorderHex)
            };
            btn.Click += (_, _) =>
            {
                _note.FontFamily = fontName;
                RebuildLinesUI();
                BuildFontChoices();
                ScheduleSave(false, false);
            };
            FontChoicesPanel.Children.Add(btn);
        }
    }

    private void BuildSelectionPalette()
    {
        SelectionColorCirclesPanel.Children.Clear();
        foreach (var hex in SelectionColors)
        {
            var circle = new System.Windows.Controls.Button
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = hex,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetValue(Border.BackgroundProperty, BrushFromHex(hex));
            border.SetValue(Border.BorderBrushProperty, Brushes.White);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            template.VisualTree = border;
            circle.Template = template;

            circle.Click += (_, _) =>
            {
                if (_activeEditLineIndex >= 0 && _activeEditLineIndex < _lines.Count)
                {
                    _lineColors[_activeEditLineIndex] = hex;
                    SyncLinesToModel();
                    _pendingFocusLine = _activeEditLineIndex;
                    _pendingFocusCaret = _activeEditBox?.CaretIndex ?? 0;
                    RebuildLinesUI();
                    ScheduleSave(false, false);
                }
                SelectionPalettePopup.Visibility = Visibility.Collapsed;
            };

            SelectionColorCirclesPanel.Children.Add(circle);
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
        => DesktopZOrderHelper.ApplyDesktopLayer(this);

    public void ApplyGlobalOpacity(double opacity)
    {
        _globalOpacity = opacity;
        ApplyVisualState();
    }

    public void RefreshThemeFromModel()
    {
        var preset = ThemeCatalog.GetByKey(_note.ThemeKey);
        _note.CustomTextColorHex = preset.TextHex;
        BuildThemePalette();
        ApplyVisualState();
        RebuildLinesUI();
    }

    public void ApplyEditorBackgroundPreference(bool darkBackground)
    {
        _editorDarkBackground = darkBackground;
        if (_isEditing)
        {
            ApplyVisualState();
            RebuildLinesUI();
        }
    }

    public void AnimateToPosition(double targetLeft, double targetTop)
    {
        var dur = TimeSpan.FromMilliseconds(160);
        BeginAnimation(LeftProperty, new DoubleAnimation(targetLeft, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(TopProperty, new DoubleAnimation(targetTop, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private static bool IsDescendantOf(DependencyObject? child, DependencyObject? target)
    {
        while (child is not null)
        {
            if (child == target) return true;
            child = VisualTreeHelper.GetParent(child);
        }
        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void DragZone_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isEditing && e.OriginalSource is DependencyObject src)
        {
            if (FontPopupPanel.Visibility == Visibility.Visible &&
                !IsDescendantOf(src, FontPopupPanel) &&
                !IsDescendantOf(src, FontToggleButton))
            {
                FontPopupPanel.Visibility = Visibility.Collapsed;
            }
            if (ThemePopupPanel.Visibility == Visibility.Visible &&
                !IsDescendantOf(src, ThemePopupPanel) &&
                !IsDescendantOf(src, ThemeToggleButton))
            {
                ThemePopupPanel.Visibility = Visibility.Collapsed;
            }
        }
        if (_isEditing || e.ChangedButton != MouseButton.Left) return;
        if (e.OriginalSource is DependencyObject dep &&
            (FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(dep) is not null || FindAncestor<CheckBox>(dep) is not null))
            return;

        if (e.ClickCount == 2)
        {
            _dragCandidate = false;
            _dragStarted = false;
            EnterEditMode();
            e.Handled = true;
            return;
        }

        if (_note.IsPinned) return;

        _dragCandidate = true;
        _dragStarted = false;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
    }

    private void DragZone_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isEditing || _note.IsPinned || !_dragCandidate || _dragStarted || e.LeftButton != MouseButtonState.Pressed) return;

        var currentScreen = PointToScreen(e.GetPosition(this));
        if (Math.Abs(currentScreen.X - _dragStartScreen.X) > 5 || Math.Abs(currentScreen.Y - _dragStartScreen.Y) > 5)
        {
            _dragStarted = true;
            _dragCandidate = false;
            DragMove();
            _note.Left = Left;
            _note.Top = Top;
            ScheduleSave(sizeChanged: false, resolveCollision: true);
        }
    }

    private void DragZone_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = false;
        _dragStarted = false;
    }

    public void EnterEditMode()
    {
        if (_isEditing) return;
        _isEditing = true;

        if (!_hasSavedNormalSize)
        {
            _savedNormalWidth = Math.Max(MinWidth, _note.Width > 0 ? _note.Width : (ActualWidth > 0 ? ActualWidth : Width));
            _savedNormalHeight = Math.Max(MinHeight, _note.Height > 0 ? _note.Height : (ActualHeight > 0 ? ActualHeight : Height));
            _hasSavedNormalSize = true;
        }

        _isRestoringSize = true;
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        Width = _savedNormalWidth + 40;
        Height = _savedNormalHeight + 65;
        _isRestoringSize = false;

        EditorToolbar.Visibility = Visibility.Visible;
        CopyButton.Visibility = Visibility.Visible;
        ThemePopupPanel.Visibility = Visibility.Collapsed;
        FontPopupPanel.Visibility = Visibility.Collapsed;
        DeleteButton.Visibility = Visibility.Visible;

        BuildThemePalette();
        BuildFontChoices();
        UpdateToolbarButtons();
        ApplyVisualState();

        _pendingFocusLine = Math.Max(0, _lines.Count - 1);
        _pendingFocusCaret = _lines[_pendingFocusLine].Length;
        RebuildLinesUI();
        Activate();
    }

    private void ExitEditMode()
    {
        if (!_isEditing) return;
        _isEditing = false;
        _activeEditBox = null;
        SelectionPalettePopup.Visibility = Visibility.Collapsed;
        ThemePopupPanel.Visibility = Visibility.Collapsed;
        FontPopupPanel.Visibility = Visibility.Collapsed;

        EditorToolbar.Visibility = Visibility.Collapsed;
        CopyButton.Visibility = IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.Visibility = Visibility.Collapsed;

        if (_hasSavedNormalSize)
        {
            var targetW = Math.Max(MinWidth, _savedNormalWidth);
            var targetH = Math.Max(MinHeight, _savedNormalHeight);
            _hasSavedNormalSize = false;

            _isRestoringSize = true;
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);
            Width = targetW;
            Height = targetH;
            _note.Width = targetW;
            _note.Height = targetH;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                Width = targetW;
                Height = targetH;
                _isRestoringSize = false;
            }));
        }
        ApplyPinState();

        SyncLinesToModel();
        ApplyVisualState();
        RebuildLinesUI();
        PersistNow();
        DesktopZOrderHelper.SendToBottom(this);
    }


    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        FontPopupPanel.Visibility = Visibility.Collapsed;
        ThemePopupPanel.Visibility = ThemePopupPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void FontToggle_Click(object sender, RoutedEventArgs e)
    {
        ThemePopupPanel.Visibility = Visibility.Collapsed;
        BuildFontChoices();
        FontPopupPanel.Visibility = FontPopupPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_isEditing) ExitEditMode();
        else DesktopZOrderHelper.SendToBottom(this);
    }

    private void ApplyVisualState()
    {
        var theme = ThemeCatalog.GetByKey(_note.ThemeKey);
        var accentColor = (Color)ColorConverter.ConvertFromString(theme.BorderHex);
        var accentBrush = new SolidColorBrush(accentColor);

        RootBorder.BorderBrush = accentBrush;
        StyleGlowEffect.Color = accentColor;
        StyleGlowEffect.Opacity = _isEditing ? 0.36 : 0.24;

        ToolbarBorder.BorderBrush = accentBrush;
        ThemePopupPanel.BorderBrush = accentBrush;
        FontPopupPanel.BorderBrush = accentBrush;
        SelectionPalettePopup.BorderBrush = accentBrush;
        ThemeToggleButton.BorderBrush = accentBrush;
        PinButton.BorderBrush = accentBrush;
        BoldButton.BorderBrush = accentBrush;
        NumberingButton.BorderBrush = accentBrush;
        CheckboxesButton.BorderBrush = accentBrush;
        FontToggleButton.BorderBrush = accentBrush;

        if (_isEditing)
        {
            TextAreaBorder.BorderBrush = accentBrush;
            TextAreaBorder.BorderThickness = new Thickness(1.2);
            TextAreaBorder.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
        }
        else
        {
            TextAreaBorder.BorderThickness = new Thickness(0);
            TextAreaBorder.Background = Brushes.Transparent;
        }

        byte alpha = _isEditing ? (byte)255 : (byte)Math.Round(Math.Clamp(_globalOpacity, 0.2, 1.0) * 255);
        var bgColor = _isEditing
            ? (Color)ColorConverter.ConvertFromString(_editorDarkBackground ? "#181A22" : "#FFFFFF")
            : (Color)ColorConverter.ConvertFromString(theme.BackgroundHex);
        bgColor.A = alpha;
        RootBorder.Background = new SolidColorBrush(bgColor);
    }

    private Brush GetCurrentTextBrush(ThemePreset theme)
    {
        var fgHex = _isEditing && !_editorDarkBackground
            ? "#181A20"
            : (string.IsNullOrWhiteSpace(_note.CustomTextColorHex) ? theme.TextHex : _note.CustomTextColorHex);
        return BrushFromHex(fgHex);
    }

    private static Style CreateNoteCheckBoxStyle(Brush accentBrush, Brush bgFillBrush, Brush checkBrush)
    {
        var style = new Style(typeof(CheckBox));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 18.0));
        style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 18.0));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
        style.Setters.Add(new Setter(Control.TemplateProperty, BuildCheckBoxTemplate(accentBrush, bgFillBrush, checkBrush)));
        return style;
    }

    private static ControlTemplate BuildCheckBoxTemplate(Brush accentBrush, Brush bgFillBrush, Brush checkBrush)
    {
        var template = new ControlTemplate(typeof(CheckBox));

        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Box";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.BorderBrushProperty, accentBrush);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1.4));
        border.SetValue(Border.BackgroundProperty, bgFillBrush);

        var mark = new FrameworkElementFactory(typeof(Path));
        mark.Name = "CheckMark";
        mark.SetValue(Shape.StrokeProperty, checkBrush);
        mark.SetValue(Shape.StrokeThicknessProperty, 2.0);
        mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        mark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        mark.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        mark.SetValue(Path.DataProperty, Geometry.Parse("M 2.5,6.5 L 5.8,9.8 L 11.5,3.2"));

        border.AppendChild(mark);
        template.VisualTree = border;

        var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
        template.Triggers.Add(checkedTrigger);

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2.0), "Box"));
        template.Triggers.Add(hoverTrigger);

        return template;
    }

    private void RebuildLinesUI(int animateLineIndex = -1)
    {
        ViewLinesPanel.Children.Clear();
        if (_lines.Count == 0)
        {
            _lines.Add(string.Empty);
            _checked.Add(false);
        }

        var theme = ThemeCatalog.GetByKey(_note.ThemeKey);
        var accentBrush = BrushFromHex(theme.BorderHex);
        var bgSolidBrush = _isEditing
            ? BrushFromHex(_editorDarkBackground ? "#181A22" : "#FFFFFF")
            : BrushFromHex(theme.BackgroundHex);
        var baseFg = GetCurrentTextBrush(theme);
        var font = new System.Windows.Media.FontFamily(_note.FontFamily);
        var weight = _note.IsBold ? FontWeights.Bold : FontWeights.Normal;

        int activeNum = 0;

        for (int i = 0; i < _lines.Count; i++)
        {
            int lineIndex = i;
            bool isChecked = _checked[i];
            int displayNumber = isChecked ? 0 : ++activeNum;

            var row = new DockPanel
            {
                Margin = new Thickness(0, 1.8, 0, 1.8),
                Background = Brushes.Transparent,
                RenderTransform = new TranslateTransform(0, 0)
            };

            if (_note.ShowCheckboxes)
            {
                var cb = new CheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    Style = CreateNoteCheckBoxStyle(accentBrush, bgSolidBrush, accentBrush)
                };
                cb.Checked += (_, _) => ToggleLineChecked(lineIndex, true);
                cb.Unchecked += (_, _) => ToggleLineChecked(lineIndex, false);
                DockPanel.SetDock(cb, Dock.Left);
                row.Children.Add(cb);
            }

            if (isChecked)
            {
                var delLineBtn = new System.Windows.Controls.Button
                {
                    Content = "✕",
                    ToolTip = "Удалить пункт",
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = BrushFromHex("#FDA4AF"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Width = 22,
                    Height = 22,
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                ApplyRoundedIconButtonTemplate(delLineBtn, "#FDA4AF", 7);
                delLineBtn.Click += (_, _) => DeleteLineAt(lineIndex);
                DockPanel.SetDock(delLineBtn, Dock.Right);
                row.Children.Add(delLineBtn);
            }

            if (!isChecked && _note.AutoNumbering)
            {
                var numTb = new TextBlock
                {
                    Text = $"{displayNumber}. ",
                    Foreground = ResolveLineBrush(lineIndex, baseFg, theme),
                    FontFamily = font,
                    FontWeight = weight,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(numTb, Dock.Left);
                row.Children.Add(numTb);
            }

            if (_isEditing)
            {
                var tb = new TextBox
                {
                    Text = _lines[lineIndex],
                    Foreground = ResolveLineBrush(lineIndex, baseFg, theme),
                    CaretBrush = ResolveLineBrush(lineIndex, baseFg, theme),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    FontFamily = font,
                    FontWeight = weight,
                    FontSize = 13.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextDecorations = isChecked ? TextDecorations.Strikethrough : null,
                    Opacity = isChecked ? 0.62 : 1.0,
                    Padding = new Thickness(0)
                };

                tb.GotFocus += (_, _) => { _activeEditBox = tb; _activeEditLineIndex = lineIndex; };
                tb.SelectionChanged += (_, _) =>
                {
                    _activeEditBox = tb;
                    _activeEditLineIndex = lineIndex;
                    SelectionPalettePopup.Visibility = tb.SelectionLength > 0
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                };
                tb.TextChanged += (_, _) =>
                {
                    _lines[lineIndex] = tb.Text;
                    SyncLinesToModel();
                    ScheduleSave(false, false);
                };
                tb.PreviewKeyDown += (s, e) => HandleLineKeyDown(lineIndex, tb, e);

                row.Children.Add(tb);

                if (lineIndex == _pendingFocusLine)
                {
                    var caretTarget = Math.Clamp(_pendingFocusCaret, 0, tb.Text.Length);
                    _pendingFocusLine = -1;
                    _pendingFocusCaret = -1;
                    tb.Loaded += (_, _) =>
                    {
                        tb.Focus();
                        tb.CaretIndex = caretTarget;
                        _activeEditBox = tb;
                    };
                }
            }
            else
            {
                var tb = new TextBlock
                {
                    Text = _lines[lineIndex],
                    Foreground = ResolveLineBrush(lineIndex, baseFg, theme),
                    FontFamily = font,
                    FontWeight = weight,
                    FontSize = 13.5,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextDecorations = isChecked ? TextDecorations.Strikethrough : null,
                    Opacity = isChecked ? 0.62 : 1.0
                };
                row.Children.Add(tb);
            }

            if (lineIndex == animateLineIndex)
            {
                var slide = new DoubleAnimation(isChecked ? -14 : 14, 0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                ((TranslateTransform)row.RenderTransform).BeginAnimation(TranslateTransform.YProperty, slide);

                var fade = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(220));
                row.BeginAnimation(OpacityProperty, fade);
            }

            ViewLinesPanel.Children.Add(row);
        }
    }

    private void HandleLineKeyDown(int lineIndex, TextBox tb, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var caret = Math.Clamp(tb.CaretIndex, 0, tb.Text.Length);
            var before = tb.Text[..caret];
            var after = tb.Text[caret..];
            _lines[lineIndex] = before;

            int insertIdx = Math.Min(lineIndex + 1, _lines.Count);
            _lines.Insert(insertIdx, after);
            _checked.Insert(insertIdx, false);

            SyncLinesToModel();
            _pendingFocusLine = insertIdx;
            _pendingFocusCaret = 0;
            RebuildLinesUI();
            ScheduleSave(false, false);
        }
        else if (e.Key == Key.Back && tb.CaretIndex == 0 && tb.SelectionLength == 0 && lineIndex > 0)
        {
            e.Handled = true;
            var currentText = tb.Text;
            var prevIndex = lineIndex - 1;
            var prevLen = _lines[prevIndex].Length;
            _lines[prevIndex] += currentText;
            _lines.RemoveAt(lineIndex);
            _checked.RemoveAt(lineIndex);

            SyncLinesToModel();
            _pendingFocusLine = prevIndex;
            _pendingFocusCaret = prevLen;
            RebuildLinesUI();
            ScheduleSave(false, false);
        }
        else if (e.Key == Key.Up && lineIndex > 0)
        {
            e.Handled = true;
            _pendingFocusLine = lineIndex - 1;
            _pendingFocusCaret = Math.Min(tb.CaretIndex, _lines[lineIndex - 1].Length);
            RebuildLinesUI();
        }
        else if (e.Key == Key.Down && lineIndex < _lines.Count - 1)
        {
            e.Handled = true;
            _pendingFocusLine = lineIndex + 1;
            _pendingFocusCaret = Math.Min(tb.CaretIndex, _lines[lineIndex + 1].Length);
            RebuildLinesUI();
        }
    }

    private void ToggleLineChecked(int lineIndex, bool isChecked)
    {
        if (lineIndex < 0 || lineIndex >= _lines.Count) return;

        var text = _lines[lineIndex];
        _lines.RemoveAt(lineIndex);
        _checked.RemoveAt(lineIndex);

        int newIndex;
        if (isChecked)
        {
            _lines.Add(text);
            _checked.Add(true);
            newIndex = _lines.Count - 1;
        }
        else
        {
            _lines.Insert(0, text);
            _checked.Insert(0, false);
            newIndex = 0;
        }

        SyncLinesToModel();
        RebuildLinesUI(animateLineIndex: newIndex);
        ScheduleSave(false, false);
    }

    private void DeleteLineAt(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= _lines.Count) return;

        _lines.RemoveAt(lineIndex);
        _checked.RemoveAt(lineIndex);

        if (_lines.Count == 0)
        {
            _lines.Add(string.Empty);
            _checked.Add(false);
        }

        SyncLinesToModel();
        RebuildLinesUI();
        ScheduleSave(false, false);
    }

    private void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        _note.IsPinned = !_note.IsPinned;
        ApplyPinState();
        UpdateToolbarButtons();
        if (!_note.IsPinned && _isEditing && _hasSavedNormalSize)
        {
            Width = _savedNormalWidth + 40;
            Height = _savedNormalHeight + 65;
        }
        ScheduleSave(false, false);
    }

    private void NumberingToggle_Click(object sender, RoutedEventArgs e)
    {
        _note.AutoNumbering = !_note.AutoNumbering;
        UpdateToolbarButtons();
        SyncLinesToModel();
        RebuildLinesUI();
        ScheduleSave(false, false);
    }

    private void CheckboxesToggle_Click(object sender, RoutedEventArgs e)
    {
        _note.ShowCheckboxes = !_note.ShowCheckboxes;
        UpdateToolbarButtons();
        SyncLinesToModel();
        RebuildLinesUI();
        ScheduleSave(false, false);
    }

    private void UpdateToolbarButtons()
    {
        PinButton.Opacity = _note.IsPinned ? 1.0 : 0.72;
        PinButton.Background = _note.IsPinned ? new SolidColorBrush(Color.FromArgb(65, 181, 139, 238)) : Brushes.Transparent;
        PinButton.ToolTip = _note.IsPinned ? "Открепить позицию и размер" : "Закрепить позицию и размер";

        BoldButton.Opacity = _note.IsBold ? 1.0 : 0.72;
        BoldButton.Background = _note.IsBold ? new SolidColorBrush(Color.FromArgb(65, 181, 139, 238)) : Brushes.Transparent;

        NumberingButton.Opacity = _note.AutoNumbering ? 1.0 : 0.72;
        NumberingButton.Background = _note.AutoNumbering ? new SolidColorBrush(Color.FromArgb(65, 181, 139, 238)) : Brushes.Transparent;

        CheckboxesButton.Opacity = _note.ShowCheckboxes ? 1.0 : 0.72;
        CheckboxesButton.Background = _note.ShowCheckboxes ? new SolidColorBrush(Color.FromArgb(65, 181, 139, 238)) : Brushes.Transparent;
    }

    private void BoldToggle_Click(object sender, RoutedEventArgs e)
    {
        _note.IsBold = !_note.IsBold;
        RebuildLinesUI();
        ScheduleSave(false, false);
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        SyncLinesToModel();
        if (!string.IsNullOrWhiteSpace(_note.Text))
        {
            Clipboard.SetText(_note.Text);
            ShowCopiedBadge();
        }
    }

    private void ShowCopiedBadge()
    {
        CopiedBadge.Visibility = Visibility.Visible;
        var fadeIn = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160));
        CopiedBadge.BeginAnimation(OpacityProperty, fadeIn);
        _copiedToastTimer.Stop();
        _copiedToastTimer.Start();
    }

    private void HideCopiedBadge()
    {
        var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220));
        fadeOut.Completed += (_, _) =>
        {
            if (CopiedBadge.Opacity <= 0.05)
                CopiedBadge.Visibility = Visibility.Collapsed;
        };
        CopiedBadge.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e) => _onDelete();

    private void Window_LocationChanged(object sender, EventArgs e)
    {
        if (_isInitializing) return;
        _note.Left = Left;
        _note.Top = Top;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isInitializing || _isEditing || _isRestoringSize || _hasSavedNormalSize || _note.IsPinned) return;
        _note.Width = Width;
        _note.Height = Height;
        _savedNormalWidth = Width;
        _savedNormalHeight = Height;
        ScheduleSave(sizeChanged: true, resolveCollision: false);
    }

    private void ScheduleSave(bool sizeChanged, bool resolveCollision)
    {
        _pendingSizeChange = _pendingSizeChange || sizeChanged;
        _pendingCollision = _pendingCollision || resolveCollision;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void PersistNow()
    {
        var sizeChanged = _pendingSizeChange;
        var resolveCollision = _pendingCollision;
        _pendingSizeChange = false;
        _pendingCollision = false;
        _onUpdated(_note, sizeChanged, resolveCollision);
    }

    private Brush ResolveLineBrush(int lineIndex, Brush fallback, ThemePreset theme)
    {
        var hex = _lineColors.TryGetValue(lineIndex, out var custom) && !string.IsNullOrWhiteSpace(custom)
            ? custom
            : theme.TextHex;

        var color = (Color)ColorConverter.ConvertFromString(hex);
        if (_isEditing)
        {
            var bgHex = _editorDarkBackground ? "#181A22" : "#FFFFFF";
            var bgColor = (Color)ColorConverter.ConvertFromString(bgHex);
            if (IsDarkColor(bgColor) && IsDarkColor(color))
                color = (Color)ColorConverter.ConvertFromString("#F1F7FA");
            else if (!IsDarkColor(bgColor) && !IsDarkColor(color))
                color = (Color)ColorConverter.ConvertFromString("#252B38");
        }
        return new SolidColorBrush(color);
    }

    private static bool IsDarkColor(Color c)
        => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 128;

    private static Brush BrushFromHex(string hex)
        => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
}
