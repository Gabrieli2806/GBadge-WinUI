using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GBadge.Windows.Views;

/// <summary>
/// The editor: eight slots, the selected message's content and effect, a live
/// preview and the send button. Edits go straight into
/// <see cref="ProjectService.Current"/>; the slower follow-ups (thumbnails,
/// capacity, preview) are coalesced on a short timer so typing and drawing
/// stay smooth.
/// </summary>
public sealed partial class MessagesPage : Page
{
    private static readonly BadgeMode[] Modes =
    [
        BadgeMode.ScrollLeft, BadgeMode.ScrollRight, BadgeMode.ScrollUp, BadgeMode.ScrollDown,
        BadgeMode.Still, BadgeMode.Animation, BadgeMode.DropDown, BadgeMode.Curtain, BadgeMode.Laser,
    ];

    private static List<string>? _installedFonts;

    private readonly ObservableCollection<SlotItem> _slots = [];
    private readonly DrawingHistory _history = new();
    private readonly ClearedMessage _cleared = new();
    private readonly DispatcherQueueTimer _refreshTimer;
    private readonly List<int> _playlistSlots = [];
    private int _selected;

    // True until the constructor ends: sliders and selectors raise their change
    // events while the XAML loads (Minimum coerces Value), before the timer exists.
    private bool _loading = true;
    private bool _paused;
    private bool _restartPending;
    private bool _sending;

    /// <summary>The page, which is cached: the same one for the whole run.</summary>
    public static MessagesPage? Instance { get; private set; }

    public MessagesPage()
    {
        InitializeComponent();
        Instance = this;
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(45);
        _refreshTimer.IsRepeating = false;
        _refreshTimer.Tick += (_, _) => RefreshDerived();

        foreach (var mode in Modes)
            ModeCombo.Items.Add(new ComboBoxItem { Content = Loc.Get($"Mode{mode}"), Tag = mode });

        BuildIconGrid();
        BuildFontList();
        SetTips();
        SyncFlyout.Opening += SyncFlyout_Opening;

        for (int i = 0; i < BadgeProject.SlotCount; i++) _slots.Add(new SlotItem(i));
        SlotList.ItemsSource = _slots;

        Editor.StrokeStarted += PushUndo;
        Editor.PixelsChanged += () =>
        {
            Current.Drawing = Editor.Bitmap.ToBase64();
            Changed();
        };
        Preview.PlaylistPositionChanged += OnPlaylistPosition;
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);

        _loading = false;

        Loaded += (_, _) =>
        {
            ProjectService.Instance.ProjectReplaced += OnProjectReplaced;
            BadgeConnectionService.Instance.TargetsChanged += UpdateDevice;
            ApplyLedColor();
            ProjectService.Instance.OpenRequested += OpenRequestedFile;
            LoadProject(keepSelection: true);
            UpdateDevice();
            if (ProjectService.Instance.TakeNewerNotice())
                ShowResult(InfoBarSeverity.Warning, Loc.Get("DesignNewer"), Loc.Get("DesignNewerTitle"));
            OpenWaiting();
        };
        Unloaded += (_, _) =>
        {
            ProjectService.Instance.ProjectReplaced -= OnProjectReplaced;
            ProjectService.Instance.OpenRequested -= OpenRequestedFile;
            BadgeConnectionService.Instance.TargetsChanged -= UpdateDevice;
        };
    }

    private static BadgeProject Project => ProjectService.Instance.Current;

    private BadgeMessage Current => Project.Messages[_selected];

    // ------------------------------------------------------------ setup

    private void SetTips()
    {
        Tip(PlayButton, "TipPlayPause");
        Tip(IconButton, "TipInsertIcon");
        Tip(PenTool, "TipPen");
        Tip(EraserTool, "TipEraser");
        Tip(UndoButton, "TipUndo");
        Tip(RedoButton, "TipRedo");
        Tip(ShiftLeftButton, "TipShiftLeft");
        Tip(ShiftRightButton, "TipShiftRight");
        Tip(ShiftUpButton, "TipShiftUp");
        Tip(ShiftDownButton, "TipShiftDown");
        Tip(InvertDrawingButton, "TipInvert");
        Tip(FlipButton, "TipFlip");
        Tip(ClearDrawingButton, "TipClear");
        Tip(DeviceChip, "TipDeviceChip");
    }

    private static void Tip(FrameworkElement element, string key)
    {
        var text = Loc.Get(key);
        ToolTipService.SetToolTip(element, text);
        AutomationProperties.SetName(element, text);
    }

    private void BuildIconGrid()
    {
        var color = LedPainter.ParseColor(SettingsService.Instance.Settings.LedColor);
        var items = new List<FrameworkElement>();
        foreach (var icon in BadgeIcons.All)
        {
            var tile = new Border
            {
                Background = new SolidColorBrush(LedPainter.PanelColor),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6),
                Tag = icon.Name,
                Child = new Image
                {
                    Source = LedPainter.Thumbnail(icon.Bitmap, color, icon.Bitmap.Width, 4),
                    Width = icon.Bitmap.Width * 3,
                    Height = BadgeBitmap.Rows * 3,
                },
            };
            ToolTipService.SetToolTip(tile, $":{icon.Name}:");
            AutomationProperties.SetName(tile, icon.Name);
            items.Add(tile);
        }
        IconGrid.ItemsSource = items;
    }

    private void BuildFontList()
    {
        FontCombo.Items.Add(new ComboBoxItem { Content = Loc.Get("FontBuiltIn"), Tag = BadgeMessage.BuiltInFont });
        if (_installedFonts is not null)
        {
            AddFonts(_installedFonts);
            return;
        }

        // Listing fonts takes a moment on machines with many installed; it is done once, off the UI thread.
        _ = Task.Run(() =>
        {
            try { return MessageRenderer.InstalledFonts().OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList(); }
            catch { return []; }
        }).ContinueWith(t => UiThread.Post(() =>
        {
            _installedFonts = t.Result;
            AddFonts(_installedFonts);
            if (!_loading) SelectFont(Current.Font);
        }), TaskScheduler.Default);
    }

    private void AddFonts(IEnumerable<string> fonts)
    {
        bool was = _loading;
        _loading = true;
        foreach (var f in fonts)
            FontCombo.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        _loading = was;
    }

    private void ApplyLedColor()
    {
        var color = LedPainter.ParseColor(SettingsService.Instance.Settings.LedColor);
        Preview.SetColor(color);
        Editor.SetColor(color);
        BuildIconGrid();
    }

    private void ApplyLayout(double width)
    {
        bool narrow = width < 920;
        Grid.SetColumn(EditorPanel, narrow ? 0 : 1);
        Grid.SetRow(EditorPanel, narrow ? 1 : 0);
        SlotsColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(300);
        EditorGrid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        EditorGrid.ColumnSpacing = narrow ? 0 : 16;
    }

    // ------------------------------------------------------------ project

    private void OnProjectReplaced() => LoadProject(keepSelection: false);

    private void LoadProject(bool keepSelection)
    {
        if (!keepSelection) _selected = 0;
        for (int i = 0; i < BadgeProject.SlotCount; i++) UpdateSlot(i);
        SlotList.SelectedIndex = _selected;
        ShowMessage(_selected);
        UpdateDesignName();
        RefreshDerived();
    }

    private void UpdateDesignName()
    {
        var service = ProjectService.Instance;
        DesignNameText.Text = service.IsDirty && service.FilePath is not null
            ? $"{service.DisplayName} ●"
            : service.DisplayName;
    }

    /// <summary>Puts the selected message into the controls.</summary>
    private void ShowMessage(int index)
    {
        _selected = Math.Clamp(index, 0, BadgeProject.SlotCount - 1);
        var m = Current;
        _loading = true;
        try
        {
            SlotTitle.Text = Loc.GetFormat("SlotTitle", _selected + 1);
            KindSelector.SelectedItem = m.Kind == ContentKind.Drawing ? DrawingKindItem : TextKindItem;
            MessageText.Text = m.Text;
            SelectFont(m.Font);
            FontSizeBox.Value = m.FontSize;
            OffsetBox.Value = m.VerticalOffset;
            SpacingBox.Value = m.LetterSpacing;
            BoldToggle.IsChecked = m.Bold;
            InvertToggle.IsChecked = m.Invert;
            ModeCombo.SelectedIndex = Array.IndexOf(Modes, m.Mode);
            SpeedSlider.Value = m.Speed;
            FlashToggle.IsOn = m.Flash;
            BorderToggle.IsOn = m.Border;
            _history.Show(m);
            ShowKindPanels();
        }
        finally
        {
            _loading = false;
        }
        _restartPending = true;
        RefreshDerived();
    }

    private void SelectFont(string font)
    {
        bool was = _loading;
        _loading = true;
        FontCombo.SelectedItem = FontCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == font)
            ?? FontCombo.Items[0];
        FontSizeBox.IsEnabled = font != BadgeMessage.BuiltInFont;
        _loading = was;
    }

    private void ShowKindPanels()
    {
        var m = Current;
        bool drawing = m.Kind == ContentKind.Drawing;
        TextPanel.Visibility = drawing ? Visibility.Collapsed : Visibility.Visible;
        DrawingPanel.Visibility = drawing ? Visibility.Visible : Visibility.Collapsed;
        if (drawing)
        {
            Editor.Bitmap = BadgeBitmap.FromBase64(m.Drawing);
            UpdateDrawingControls();
        }
    }

    private void UpdateDrawingControls()
    {
        bool was = _loading;
        _loading = true;
        WidthBox.Value = Editor.Bitmap.Width;
        _loading = was;

        bool animation = Current.Mode == BadgeMode.Animation;
        Editor.GuideEvery = animation ? BadgeMessage.AnimationFrameWidth : BadgeAnimation.ScreenWidth;
        int frames = (Editor.Bitmap.Width + BadgeMessage.AnimationFrameWidth - 1) / BadgeMessage.AnimationFrameWidth;
        DrawingHint.Text = animation
            ? Loc.GetFormat("DrawingHintAnimation", frames)
            : Loc.Get("DrawingHintScreen");
        UndoButton.IsEnabled = _history.CanUndo;
        RedoButton.IsEnabled = _history.CanRedo;
    }

    /// <summary>Records an edit; the follow-up work runs a moment later, once.</summary>
    private void Changed(bool restartPreview = false)
    {
        if (_loading) return;
        ProjectService.Instance.MarkChanged();
        _restartPending |= restartPreview;
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    private void RefreshDerived()
    {
        _refreshTimer.Stop();
        UpdateSlot(_selected);
        UpdateCapacity();
        UpdateEffectHint();
        UpdatePreview(_restartPending);
        _restartPending = false;
        UpdateDesignName();
        if (!_cleared.CanUndo(Project)) ClearedBar.IsOpen = false;
    }

    private void UpdateSlot(int index)
    {
        var m = Project.Messages[index];
        var item = _slots[index];
        var bitmap = m.HasContent ? MessageRenderer.Render(m) : BadgeBitmap.Empty;
        var color = LedPainter.ParseColor(SettingsService.Instance.Settings.LedColor);
        item.Thumbnail = LedPainter.Thumbnail(bitmap, color);
        item.Opacity = m.HasContent ? 1 : 0.55;
        item.Title = !m.HasContent
            ? Loc.Get("SlotEmpty")
            : m.Kind == ContentKind.Drawing
                ? Loc.GetFormat("SlotDrawing", bitmap.Width)
                : m.Text.ReplaceLineEndings(" ");
        var extras = (m.Flash ? " · " + Loc.Get("FlashShort") : "") + (m.Border ? " · " + Loc.Get("BorderShort") : "");
        item.Subtitle = Loc.GetFormat("SlotSubtitle", Loc.Get($"Mode{m.Mode}"), m.Speed) + extras;
    }

    private void UpdateCapacity()
    {
        try
        {
            // Measured against the badge sends go to; the HID kind when none is connected.
            var format = BadgeConnectionService.Instance.Selected?.Format ?? BadgeFormat.Wang;
            var composed = BadgeComposer.Compose(Project);
            double used = composed.Usage(format);
            CapacityBar.Value = Math.Min(1, used);
            CapacityBar.ShowError = !composed.FitsOn(format);
            CapacityText.Text = Loc.GetFormat("CapacityPercent", composed.MessageCount, (int)Math.Round(used * 100));
        }
        catch (Exception ex)
        {
            AppLog.Write($"Capacity: {ex.Message}");
        }
    }

    // ------------------------------------------------------------ preview

    private void UpdatePreview(bool restart)
    {
        if (PlayAllToggle.IsOn)
        {
            _playlistSlots.Clear();
            var items = new List<BadgeAnimation>();
            for (int i = 0; i < BadgeProject.SlotCount; i++)
            {
                if (!Project.Messages[i].HasContent) continue;
                _playlistSlots.Add(i);
                items.Add(BadgeAnimation.For(Project.Messages[i], PreviewFormat, PreviewSpeedFactor));
            }
            Preview.Play(new BadgePlaylist(items), restart);
        }
        else
        {
            ClearPlayingMarks();
            if (!Current.HasContent)
            {
                Preview.ShowStatic([]);
                return;
            }
            Preview.Play(BadgeAnimation.For(Current, PreviewFormat, PreviewSpeedFactor), restart);
        }
        if (_paused) Preview.Pause();
        PlayGlyph.Glyph = _paused ? "\uE768" : "\uE769";
    }

    /// <summary>The kind of badge the preview imitates: the one sends go to, else the common HID kind.</summary>
    private static BadgeFormat PreviewFormat => BadgeConnectionService.Instance.Selected?.Format ?? BadgeFormat.Wang;

    private static double PreviewSpeedFactor =>
        SettingsService.Instance.Settings.PreviewSpeed.GetValueOrDefault(PreviewFormat.ToString(), 1.0);

    private BadgeFormat? _previewFormat;

    private void OnPlaylistPosition(int position)
    {
        int slot = position >= 0 && position < _playlistSlots.Count ? _playlistSlots[position] : -1;
        for (int i = 0; i < _slots.Count; i++)
            _slots[i].PlayingVisibility = i == slot ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearPlayingMarks()
    {
        foreach (var s in _slots) s.PlayingVisibility = Visibility.Collapsed;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        if (_paused) Preview.Pause();
        else Preview.Resume();
        PlayGlyph.Glyph = _paused ? "\uE768" : "\uE769";
    }

    private void PlayAll_Toggled(object sender, RoutedEventArgs e)
    {
        _paused = false;
        UpdatePreview(restart: true);
    }

    // ------------------------------------------------------------ slots

    private void SlotList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SlotList.SelectedIndex < 0 || SlotList.SelectedIndex == _selected) return;
        ShowMessage(SlotList.SelectedIndex);
    }

    private int _menuSlot = -1;

    private void SlotMenu_Opening(object sender, object e) =>
        _menuSlot = (sender as MenuFlyout)?.Target is FrameworkElement { DataContext: SlotItem item } ? item.Index : -1;

    private int SlotOf(object sender) => _menuSlot;

    private void SlotMoveUp_Click(object sender, RoutedEventArgs e) => Swap(_menuSlot, _menuSlot - 1);

    private void SlotMoveDown_Click(object sender, RoutedEventArgs e) => Swap(_menuSlot, _menuSlot + 1);

    private void Swap(int a, int b)
    {
        if ((uint)a >= BadgeProject.SlotCount || (uint)b >= BadgeProject.SlotCount) return;
        (Project.Messages[a], Project.Messages[b]) = (Project.Messages[b], Project.Messages[a]);
        UpdateSlot(a);
        UpdateSlot(b);
        SelectSlot(b);
        Changed(restartPreview: true);
    }

    private void SlotDuplicate_Click(object sender, RoutedEventArgs e)
    {
        int from = SlotOf(sender);
        if (from < 0) return;
        int to = Enumerable.Range(from + 1, BadgeProject.SlotCount - from - 1).FirstOrDefault(i => !Project.Messages[i].HasContent, -1);
        if (to < 0) to = Enumerable.Range(0, from).FirstOrDefault(i => !Project.Messages[i].HasContent, -1);
        if (to < 0)
        {
            ShowResult(InfoBarSeverity.Warning, Loc.Get("NoFreeSlot"), null);
            return;
        }
        Project.Messages[to] = Project.Messages[from].Clone();
        UpdateSlot(to);
        SelectSlot(to);
        Changed();
    }

    private void SlotClear_Click(object sender, RoutedEventArgs e)
    {
        int index = SlotOf(sender);
        if (index < 0) return;
        if (Project.Messages[index].HasContent)
        {
            _cleared.Clear(Project, index);
            ClearedBar.Message = Loc.GetFormat("SlotCleared", index + 1);
            ClearedBar.IsOpen = true;
        }
        else
        {
            Project.Messages[index] = new BadgeMessage();
        }
        UpdateSlot(index);
        if (index == _selected) ShowMessage(index);
        Changed(restartPreview: true);
    }

    private void ClearedUndo_Click(object sender, RoutedEventArgs e)
    {
        ClearedBar.IsOpen = false;
        int index = _cleared.Undo(Project);
        if (index < 0) return;
        UpdateSlot(index);
        SelectSlot(index);
        Changed(restartPreview: true);
    }

    private void SelectSlot(int index)
    {
        _loading = true;
        SlotList.SelectedIndex = index;
        _loading = false;
        ShowMessage(index);
    }

    // ------------------------------------------------------------ text

    private void KindSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_loading) return;
        var kind = sender.SelectedItem == DrawingKindItem ? ContentKind.Drawing : ContentKind.Text;
        if (kind == Current.Kind) return;
        Current.Kind = kind;

        // A first switch to drawing starts from the text as it renders, ready to touch up.
        if (kind == ContentKind.Drawing && BadgeBitmap.FromBase64(Current.Drawing).Width == 0)
        {
            var seed = string.IsNullOrWhiteSpace(Current.Text)
                ? new BadgeBitmap(Current.Mode == BadgeMode.Animation ? BadgeMessage.AnimationFrameWidth : BadgeAnimation.ScreenWidth)
                : MessageRenderer.RenderText(Current.Text, Current.Font, Current.FontSize, Current.Bold, Current.LetterSpacing, Current.VerticalOffset);
            if (seed.Width < BadgeAnimation.ScreenWidth) seed.Resize(BadgeAnimation.ScreenWidth);
            Current.Drawing = seed.ToBase64();
        }
        ShowKindPanels();
        Changed(restartPreview: true);
    }

    private void MessageText_TextChanged(object sender, TextChangedEventArgs e)
    {
        // TextChanged is raised asynchronously, after ShowMessage has reset _loading: the text ShowMessage put
        // in must not count as an edit (it marked every opened design as changed and rewrote the autosave).
        if (_loading || MessageText.Text == Current.Text) return;
        Current.Text = MessageText.Text;
        Changed();
    }

    private void FontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || FontCombo.SelectedItem is not ComboBoxItem { Tag: string font }) return;
        Current.Font = font;
        FontSizeBox.IsEnabled = font != BadgeMessage.BuiltInFont;
        Changed();
    }

    private void TextOption_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        int value = (int)Math.Round(args.NewValue);
        if (sender == FontSizeBox) Current.FontSize = value;
        else if (sender == OffsetBox) Current.VerticalOffset = value;
        else if (sender == SpacingBox) Current.LetterSpacing = value;
        Changed();
    }

    private void TextOption_Click(object sender, RoutedEventArgs e)
    {
        Current.Bold = BoldToggle.IsChecked == true;
        Current.Invert = InvertToggle.IsChecked == true;
        Changed();
    }

    private void IconGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not FrameworkElement { Tag: string name }) return;
        int at = MessageText.SelectionStart;
        var token = $":{name}:";
        MessageText.Text = MessageText.Text.Insert(Math.Clamp(at, 0, MessageText.Text.Length), token);
        MessageText.SelectionStart = at + token.Length;
        IconFlyout.Hide();
        MessageText.Focus(FocusState.Programmatic);
    }

    // ------------------------------------------------------------ effect

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ModeCombo.SelectedItem is not ComboBoxItem { Tag: BadgeMode mode }) return;
        Current.Mode = mode;
        if (Current.Kind == ContentKind.Drawing) UpdateDrawingControls();
        Changed(restartPreview: true);
    }

    private void Speed_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        Current.Speed = (int)Math.Round(e.NewValue);
        Changed(restartPreview: true);
    }

    private void Effect_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Current.Flash = FlashToggle.IsOn;
        Current.Border = BorderToggle.IsOn;
        Changed();
    }

    // ------------------------------------------------------------ drawing

    private void PushUndo()
    {
        _history.Push(Current.Drawing);
        UndoButton.IsEnabled = true;
        RedoButton.IsEnabled = false;
    }

    /// <summary>Applies a whole-picture change with one undo step.</summary>
    private void EditDrawing(Action<BadgeBitmap> change)
    {
        PushUndo();
        var bitmap = Editor.Bitmap;
        change(bitmap);
        Editor.Refresh();
        Current.Drawing = bitmap.ToBase64();
        UpdateDrawingControls();
        Changed();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Current.Kind == ContentKind.Drawing && _history.CanUndo) ShowStep(_history.Undo(Current.Drawing));
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (Current.Kind == ContentKind.Drawing && _history.CanRedo) ShowStep(_history.Redo(Current.Drawing));
    }

    private void ShowStep(string? drawing)
    {
        Current.Drawing = drawing;
        Editor.Bitmap = BadgeBitmap.FromBase64(Current.Drawing);
        UpdateDrawingControls();
        Changed();
    }

    private void PenTool_Click(object sender, RoutedEventArgs e)
    {
        Editor.Tool = PixelTool.Pen;
        PenTool.IsChecked = true;
        EraserTool.IsChecked = false;
    }

    private void EraserTool_Click(object sender, RoutedEventArgs e)
    {
        Editor.Tool = PixelTool.Eraser;
        PenTool.IsChecked = false;
        EraserTool.IsChecked = true;
    }

    private void Shift_Click(object sender, RoutedEventArgs e)
    {
        var (dx, dy) = (sender as FrameworkElement)?.Tag switch
        {
            "left" => (-1, 0),
            "right" => (1, 0),
            "up" => (0, -1),
            _ => (0, 1),
        };
        EditDrawing(b => b.Shift(dx, dy));
    }

    private void InvertDrawing_Click(object sender, RoutedEventArgs e) => EditDrawing(b => b.Invert());

    private void Flip_Click(object sender, RoutedEventArgs e) => EditDrawing(b => b.FlipHorizontal());

    private void ClearDrawing_Click(object sender, RoutedEventArgs e) => EditDrawing(b => b.Clear());

    private void Width_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        int width = Math.Clamp((int)Math.Round(args.NewValue), 1, 1500);
        if (width == Editor.Bitmap.Width) return;
        EditDrawing(b => b.Resize(width));
    }

    /// <summary>Adds a 48-column animation frame, starting as a copy of the last one.</summary>
    private void AddFrame_Click(object sender, RoutedEventArgs e)
    {
        const int frame = BadgeMessage.AnimationFrameWidth;
        if (Current.Mode != BadgeMode.Animation)
        {
            Current.Mode = BadgeMode.Animation;
            _loading = true;
            ModeCombo.SelectedIndex = Array.IndexOf(Modes, BadgeMode.Animation);
            _loading = false;
        }
        EditDrawing(b =>
        {
            int whole = Math.Max(1, (b.Width + frame - 1) / frame) * frame;
            int lastStart = whole - frame;
            b.Resize(whole + frame);
            for (int x = 0; x < frame; x++) b.SetColumn(whole + x, b.Column(lastStart + x));
        });
        Changed(restartPreview: true);

        // Bring the new frame into view.
        EditorScroller.ChangeView(EditorScroller.ScrollableWidth + frame * PixelEditor.CellSize, null, null);
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        ImportFlyout.Hide();
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }) picker.FileTypeFilter.Add(ext);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var options = new ImportOptions((int)ThresholdSlider.Value, ImportInvertToggle.IsOn, DitherToggle.IsOn);
        IReadOnlyList<BadgeBitmap> frames;
        try
        {
            frames = await Task.Run(() => ImageImporter.Load(file.Path, options));
        }
        catch (Exception ex)
        {
            AppLog.Write($"Import failed: {ex.Message}");
            ShowResult(InfoBarSeverity.Error, Loc.Get("ImportFailed"), null);
            return;
        }

        PushUndo();
        var picture = frames.Count == 1 ? frames[0] : BadgeBitmap.Concat(frames, 0);
        if (picture.Width < BadgeAnimation.ScreenWidth && frames.Count == 1)
        {
            // Small pictures are centred on one screen rather than left in a corner.
            var centred = new BadgeBitmap(BadgeAnimation.ScreenWidth);
            int at = (BadgeAnimation.ScreenWidth - picture.Width) / 2;
            for (int x = 0; x < picture.Width; x++) centred.SetColumn(at + x, picture.Column(x));
            picture = centred;
        }

        Current.Kind = ContentKind.Drawing;
        Current.Drawing = picture.ToBase64();
        if (frames.Count > 1) Current.Mode = BadgeMode.Animation;
        else if (Current.Mode == BadgeMode.Animation) Current.Mode = BadgeMode.Still;
        ShowMessage(_selected);
        Changed(restartPreview: true);
    }

    // ------------------------------------------------------------ files

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardAsync()) return;
        ProjectService.Instance.New();
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardAsync()) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".gbadge");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        ShowOpenProblem(ProjectService.Instance.Open(file.Path), file.Name);
    }

    private void ShowOpenProblem(OpenResult result, string name)
    {
        if (result is OpenResult.Unreadable or OpenResult.Newer)
            ShowResult(InfoBarSeverity.Error, Loc.GetFormat(result == OpenResult.Newer ? "OpenNewer" : "OpenFailed", name), null);
    }

    private async void OpenWaiting()
    {
        await OfferRescuedAsync();
        OpenRequestedFile();
    }

    /// <summary>Offers the designs that earlier runs could not autosave. Not now: the next start asks again.</summary>
    private async Task OfferRescuedAsync()
    {
        foreach (var path in ProjectService.Instance.TakeRescued())
        {
            var answer = await Dialogs.ShowQueuedAsync(new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.Get("RescuedTitle"),
                Content = new TextBlock
                {
                    Text = Loc.GetFormat("RescuedBody", File.GetLastWriteTime(path).ToString("g")),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = Loc.Get("RescuedOpen"),
                SecondaryButtonText = Loc.Get("RescuedDelete"),
                CloseButtonText = Loc.Get("RescuedLater"),
                DefaultButton = ContentDialogButton.Primary,
            });
            if (answer == ContentDialogResult.Secondary)
            {
                ProjectService.Instance.DeleteRescued(path);
                continue;
            }
            // Only one can be open; the others wait for the next start.
            if (answer == ContentDialogResult.Primary && await ConfirmDiscardAsync())
                ShowOpenProblem(ProjectService.Instance.OpenRescued(path), Path.GetFileName(path));
            return;
        }
    }

    /// <summary>Opens the file Windows asked for with a double click, if one waits.</summary>
    private async void OpenRequestedFile()
    {
        if (ProjectService.Instance.TakeOpenRequest() is not { } path) return;
        ShowOpenProblem(await ProjectService.Instance.OpenAsync(path, ConfirmDiscardAsync), Path.GetFileName(path));
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync(forceDialog: false);

    private async void SaveAs_Click(object sender, RoutedEventArgs e) => await SaveAsync(forceDialog: true);

    private async Task<bool> SaveAsync(bool forceDialog)
    {
        var path = ProjectService.Instance.FilePath;
        if (forceDialog || path is null || !Directory.Exists(Path.GetDirectoryName(path)))
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = ProjectService.Instance.FilePath is null ? Loc.Get("DefaultFileName") : ProjectService.Instance.DisplayName,
                DefaultFileExtension = ".gbadge",
            };
            picker.FileTypeChoices.Add(Loc.Get("FileTypeName"), [".gbadge"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return false;
            path = file.Path;
        }

        var saved = ProjectService.Instance.SaveTo(path);
        if (saved != SaveResult.Saved)
        {
            ShowResult(InfoBarSeverity.Error, saved == SaveResult.Newer
                ? Loc.GetFormat("SaveNewer", Path.GetFileName(path))
                : Loc.Get("SaveFailed"), null);
            return false;
        }
        UpdateDesignName();
        ShowResult(InfoBarSeverity.Success, Loc.GetFormat("Saved", Path.GetFileName(path)), null, autoClose: true);
        return true;
    }

    private async void Example_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string key } || Examples.Create(key) is not { } example) return;
        if (!await ConfirmDiscardAsync()) return;
        ProjectService.Instance.New(example);
    }

    /// <summary>Asks before replacing a design that would be lost.</summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        var service = ProjectService.Instance;
        if (!service.NeedsConfirmation) return true;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("DiscardTitle"),
            Content = Loc.GetFormat("DiscardBody", service.DisplayName),
            PrimaryButtonText = Loc.Get("DiscardSave"),
            SecondaryButtonText = Loc.Get("DiscardDontSave"),
            CloseButtonText = Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        // Queued: a double-clicked file can arrive while another dialog is open (the notice about damaged data).
        var answer = await Dialogs.ShowQueuedAsync(dialog);
        return answer switch
        {
            ContentDialogResult.Primary => await SaveAsync(forceDialog: false),
            ContentDialogResult.Secondary => true,
            _ => false,
        };
    }

    // ------------------------------------------------------------ sending

    private void UpdateDevice()
    {
        var service = BadgeConnectionService.Instance;
        var target = service.Selected;
        DeviceText.Text = target is null ? Loc.Get("NoBadge")
            : target.Problem is not null ? Loc.Get("DeviceNeedsDriver")
            : !target.Seen ? Loc.GetFormat("DeviceBluetoothUnseen", target.Name)
            : target.Link == BadgeLink.Bluetooth ? Loc.GetFormat("DeviceBluetooth", target.Name)
            : Loc.GetFormat("DeviceUsb", target.Name);
        DeviceDot.Fill = Ui.Brush(target is null || target.Problem is not null || !target.Seen
            ? "SystemFillColorCautionBrush"
            : target.Link == BadgeLink.Bluetooth ? "AccentFillColorDefaultBrush" : "SystemFillColorSuccessBrush");
        SendButton.IsEnabled = !_sending && !service.IsBusy;
        UpdateCapacity();
        UpdateEffectHint();

        // Another kind of badge plays differently: the preview follows it.
        if (_previewFormat != PreviewFormat)
        {
            _previewFormat = PreviewFormat;
            UpdatePreview(restart: true);
        }
    }

    // ------------------------------------------------------------ sync with the badge

    private void SyncFlyout_Opening(object? sender, object e)
    {
        var target = BadgeConnectionService.Instance.Selected;
        SyncBadgeText.Text = target is null
            ? Loc.Get("SyncNoBadge")
            : Loc.GetFormat("SyncBadge", target.Name, Loc.Get($"Format{PreviewFormat}"));
        _loading = true;
        SyncSlider.Value = Math.Round(PreviewSpeedFactor * 100);
        _loading = false;
    }

    private void SyncSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Instance.Settings.PreviewSpeed[PreviewFormat.ToString()] = e.NewValue / 100.0;
        SettingsService.Instance.Save();
        UpdatePreview(restart: false);
    }

    private void SyncReset_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.Instance.Settings.PreviewSpeed.Remove(PreviewFormat.ToString());
        SettingsService.Instance.Save();
        _loading = true;
        SyncSlider.Value = 100;
        _loading = false;
        UpdatePreview(restart: true);
    }

    private void SyncSend_Click(object sender, RoutedEventArgs e) => Send_Click(SendButton, e);

    /// <summary>Says which of the selected message's settings the connected badge does not have.</summary>
    private void UpdateEffectHint()
    {
        var target = BadgeConnectionService.Instance.Selected;
        if (target is null)
        {
            EffectHint.IsOpen = false;
            return;
        }
        var format = target.Format;
        var notes = new List<string>();
        if (!BadgeCapabilities.SupportsMode(format, Current.Mode))
            notes.Add(Loc.GetFormat("HintModeMissing", Loc.Get($"Mode{Current.Mode}"), Loc.Get($"Mode{BadgeCapabilities.Fallback(format)}")));
        if (Current.Border && !BadgeCapabilities.SupportsBorder(format))
            notes.Add(Loc.Get("HintBorderMissing"));
        EffectHint.Message = string.Join(" ", notes);
        EffectHint.IsOpen = notes.Count > 0;
    }

    private void DeviceChip_Click(object sender, RoutedEventArgs e) => MainPage.Current?.SelectNavTag("device");

    private void Troubleshoot_Click(object sender, RoutedEventArgs e)
    {
        ResultBar.IsOpen = false;
        MainPage.Current?.SelectNavTag("device");
    }

    private void SendAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Send_Click(SendButton, new RoutedEventArgs());
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_sending) return;
        if (BadgeConnectionService.Instance.IsBusy)
        {
            // An agent's send, or a driver change: the shortcut and the Sync button get here with Send disabled.
            ShowResult(InfoBarSeverity.Informational, BadgeConnectionService.Instance.BusyText, null, autoClose: true);
            return;
        }
        var composed = BadgeComposer.Compose(Project);
        if (composed.MessageCount == 0)
        {
            ShowResult(InfoBarSeverity.Warning, Loc.Get("NothingToSend"), null);
            return;
        }

        var target = BadgeConnectionService.Instance.Selected;
        if (target is null)
        {
            ShowResult(InfoBarSeverity.Warning, Loc.Get("ErrorNoBadge"), Loc.Get("ErrorNoBadgeTitle"), troubleshoot: true);
            return;
        }
        if (!composed.FitsOn(target.Format))
        {
            ShowResult(InfoBarSeverity.Error, Loc.Get(BadgeComposer.TooLargeKey(target.Format)), null);
            return;
        }

        _sending = true;
        SendButton.IsEnabled = false;
        ResultBar.IsOpen = false;
        try
        {
            await Sending.RunAsync(target.Duration(composed.Slots), (progress, cancel) =>
                BadgeConnectionService.Instance.SendAsync(composed.Slots, Project.Brightness, progress, cancel));

            // The badge starts playing the moment the last packet lands: so does the preview.
            _paused = false;
            UpdatePreview(restart: true);
            ShowResult(InfoBarSeverity.Success,
                Loc.GetFormat("SentBody", composed.MessageCount, target.Name), Loc.Get("SentTitle"), autoClose: true);
        }
        catch (BadgeException ex)
        {
            ShowResult(InfoBarSeverity.Error, ex.Message, Loc.Get("SendFailedTitle"), troubleshoot: true);
        }
        catch (OperationCanceledException)
        {
            ShowResult(InfoBarSeverity.Informational, Loc.Get("SendCancelled"), null, autoClose: true);
        }
        finally
        {
            _sending = false;
            SendButton.IsEnabled = !BadgeConnectionService.Instance.IsBusy;
        }
    }

    private DispatcherQueueTimer? _resultTimer;

    private void ShowResult(InfoBarSeverity severity, string message, string? title, bool troubleshoot = false, bool autoClose = false)
    {
        ResultBar.Severity = severity;
        ResultBar.Title = title ?? "";
        ResultBar.Message = message;
        ResultAction.Visibility = troubleshoot ? Visibility.Visible : Visibility.Collapsed;
        ResultBar.IsOpen = true;

        _resultTimer?.Stop();
        if (!autoClose) return;
        _resultTimer = DispatcherQueue.CreateTimer();
        _resultTimer.Interval = TimeSpan.FromSeconds(4);
        _resultTimer.IsRepeating = false;
        _resultTimer.Tick += (_, _) => ResultBar.IsOpen = false;
        _resultTimer.Start();
    }
}
