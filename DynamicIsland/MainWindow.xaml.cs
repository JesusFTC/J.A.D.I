using System.IO;
using System.Net.Http;
﻿using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    enum Mode { Idle, Media, Audio }
    enum Tab { Now, Mixer, Settings, Timer, Shelf, Tools }

    const double WinW = 720;
    const double CalendarW = 185; // columna del calendario en la página Música
    const double ExpandedW = 460;
    const double NotchHidden = 40;   // parte de la isla que queda oculta sobre el borde en estilo Notch
    const double MixerColW = 62;

    // Resortes: tamaño con un pelín de rebote, el resto críticamente amortiguado
    readonly Spring _w = new(40, 260, 24);
    readonly Spring _h = new(12, 260, 24);
    readonly Spring _r = new(6, 260, 32);
    readonly Spring _e = new(0, 260, 32, 0.002);
    readonly Spring _y = new(8, 220, 30);   // borde superior visible
    readonly Spring _x = new(0, 220, 30);   // parte oculta (Notch)
    readonly Spring _n = new(0, 260, 32, 0.002); // notificación visible

    readonly MediaService _media;
    readonly AudioService _audio = new();
    readonly NotificationService _notify;
    readonly Queue<IslandNotification> _notifQueue = new();
    DateTime _notifUntil;
    IslandNotification? _currentNotif;
    readonly DispatcherTimer _tick;
    readonly DispatcherTimer _hoverTimer;
    readonly Border[] _bars;
    readonly double[] _barH = { 3, 3, 3, 3 };
    readonly double[] _barFreq = { 7.1, 9.3, 5.7, 8.2 };
    readonly double[] _barPhase = { 0, 1.7, 3.1, 4.4 };
    readonly SolidColorBrush _accentBrush = new(Colors.White);
    readonly RectangleGeometry _clip = new();
    readonly DateTime _startedAt = DateTime.Now;
    readonly Dictionary<uint, MixerRow> _rows = new();
    readonly Dictionary<uint, (string name, ImageSource? icon)> _meta = new();

    static readonly Geometry PlayGeo = Geometry.Parse("M1,0 L13,7 L1,14 Z");
    static readonly Geometry PauseGeo = Geometry.Parse("M0,0 H4 V14 H0 Z M9,0 H13 V14 H9 Z");
    static readonly Brush TabOnBg = Frozen(new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)));
    static readonly Brush TabOnFg = Brushes.White;
    static readonly Brush TabOffFg = Frozen(new SolidColorBrush(Color.FromArgb(0xA6, 255, 255, 255)));

    Mode _mode = Mode.Idle;
    Tab _tab = Tab.Now;
    bool _hover, _hoverWanted, _rendering, _barsSettled = true, _hudActive, _uiUpdating;
    DateTime _peekUntil, _hudUntil, _suppressHudUntil, _lastLoud = DateTime.MinValue, _mixerRefreshedAt;
    TimeSpan _lastFrame;
    double _level, _compactH = 32, _skipDt;
    float _peak, _lastVol = -1;
    bool _lastMuted;
    MixerRow? _masterRow;
    IntPtr _hwnd;
    bool _fsHidden;

    // Velocidad de red, descargas, recordatorios, nota y uso del PC
    readonly NetSpeed _net = new();
    readonly Downloads _downloads = new();
    readonly SystemStats _stats = new();
    List<Reminder> _reminders = Reminders.Load();
    DateTime _secondAt, _netShowUntil;
    int _netHeavy;
    bool _netShown, _netUp, _netDl;
    string? _dlPath;
    int _toolsSub; // 0 nota, 1 recordatorios, 2 sistema
    bool _kbOn;
    DispatcherTimer? _noteTimer;
    (TextBlock value, Border fill)[]? _statRows;
    int _fsCounter;
    DateTime _batteryAt;
    // Aviso compacto (HUD): volumen, brillo o carga
    enum HudKind { Volume, Brightness, Charge, Caps, Mic }
    HudKind _hudKind = HudKind.Volume;
    double _hudValue;
    // Micrófono / cámara
    bool _micOn, _camOn;
    DateTime _privacyAt;
    // Brillo
    readonly Brightness _brightness = new();
    MixerRow? _brightRow;
    DateTime _suppressBrightHudUntil;
    // Timer
    TimeSpan _timerSet = TimeSpan.FromMinutes(25), _timerLeft = TimeSpan.FromMinutes(25);
    DateTime? _timerEnd;
    // Bandeja
    bool _draggingOut;
    // Bluetooth, atajo, concentración, Bloq Mayús, portapapeles
    readonly BluetoothAudio _bt;
    readonly ClipboardHistory _clipboard = new();
    bool _shelfClip, _caps;
    int _focusMissed;
    bool _focusManual;
    bool FocusActive => _focusManual || (Settings.FocusMode && _timerEnd != null);
    const int HotkeyId = 0x4A41; // "JA"
    const int MicHotkeyId = 0x4A42;
    // Clima, capturas, micrófono, lanzador
    DateTime _weatherAt;
    bool _shelfApps, _micMuted, _shotDrag;
    string? _shotPath;
    MixerRow? _micRow;
    // Ecualizador
    bool _eqView;
    string? _eqDevice;
    DateTime _eqCheckedAt;
    readonly Slider[] _eqSliders = new Slider[3];
    readonly TextBlock[] _eqValues = new TextBlock[3];
    System.Windows.Threading.DispatcherTimer? _eqTimer;
    TextBlock? _eqEntryGlyph;
    Point? _notifDown;
    bool _batteryShown;
    double _glowR, _glowG, _glowB, _glowOpacity = 0.4;

    bool IsNotch => Settings.Style == Settings.Notch;
    bool IsMinimal => Settings.Style == Settings.Minimal;
    /// <summary>Vista Minimal: solo portada, título, barra y controles (estilo iPhone).</summary>
    bool MinimalNow => IsMinimal && _tab == Tab.Now && _mode == Mode.Media;
    Border[] _minBars = Array.Empty<Border>();

    public MainWindow()
    {
        Settings.Load();
        InitializeComponent();
        Resources["AccentBrush"] = new SolidColorBrush(Colors.White);

        _bars = new[] { Bar0, Bar1, Bar2, Bar3 };
        _minBars = new[] { MinBar0, MinBar1, MinBar2, MinBar3 };
        foreach (var b in _bars) b.Background = _accentBrush;
        ProgressFill.Background = _accentBrush;
        ContentRoot.Clip = _clip;
        PlayIcon.Data = MinPlayIcon.Data = PlayGeo;

        // Arrancar ya en la posición del estilo elegido
        _y.Value = _y.Target = IsNotch ? 0 : 8;
        _x.Value = _x.Target = IsNotch ? NotchHidden : 0;

        _media = new MediaService(Dispatcher);
        _media.StateChanged += OnMediaState;
        _media.TrackChanged += OnTrackChanged;
        _media.ArtChanged += OnArtChanged;

        _notify = new NotificationService(Dispatcher);
        _bt = new BluetoothAudio(Dispatcher);
        _bt.Connected += OnBluetoothConnected;
        _clipboard.Changed += () => { if (_tab == Tab.Shelf && _shelfClip) RefreshShelf(); };
        _brightness.Changed += v => Dispatcher.InvokeAsync(() => OnBrightnessChanged(v));
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.StatusChange) Dispatcher.InvokeAsync(() => UpdateBattery(DateTime.Now));
        };
        _notify.Received += OnNotification;

        _tick = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(66) };
        _tick.Tick += OnTick;

        _hoverTimer = new DispatcherTimer();
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            // No cerrar mientras se arrastra un slider
            if (!_hoverWanted && Island.IsMouseCaptureWithin) { _hoverTimer.Start(); return; }
            if (_hover == _hoverWanted) return;
            _hover = _hoverWanted;
            if (!_hover)
            {
                SaveNote();
                if (_kbOn) AllowKeyboard(false);
            }
            UpdateTargets();
        };

        SourceInitialized += (_, _) => MakeToolWindow();
        Loaded += async (_, _) =>
        {
            PositionWindow();
            AutoStart.EnsureOnFirstRun();
            BuildContextMenu();
            RefreshSettingsUi();
            SetTab(Tab.Now, animate: false);
            ApplyMode();
            UpdateTargets();
            _tick.Start();
            _notify.Start();
            TimerPlayIcon.Data = PlayGeo;
            UpdateTimerUi();
            RefreshShelf();
            _ = AutoCheckUpdatesAsync();
            _bt.Start();
            _clipboard.Enabled = Settings.ClipHistory;
            _clipboard.Attach(_hwnd);
            RegisterIslandHotkey();
            _caps = CapsOn;
            _clipboard.Screenshot += OnScreenshot;
            BuildAccentPanel();
            ApplyAccent();
            WeatherBox.Text = Settings.WeatherCity;
            _ = RefreshWeatherAsync();
            CleanupShots();
            BuildEq();
            if (Settings.EqOn) ApplyEq();
            NotifyView.PreviewMouseLeftButtonDown += (_, e) => { _notifDown = e.GetPosition(NotifyView); _shotDrag = false; };
            NotifyView.MouseMove += NotifyView_MouseMove;
            WeatherBox.PreviewMouseLeftButtonDown += (_, _) => AllowKeyboard(true);
            NoteBox.PreviewMouseLeftButtonDown += (_, _) => { if (!_kbOn) AllowKeyboard(true, NoteBox); };
            RemindBox.PreviewMouseLeftButtonDown += (_, _) => { if (!_kbOn) AllowKeyboard(true, RemindBox); };
            NoteBox.KeyDown += (_, e) => { if (e.Key == Key.Escape) { SaveNote(); AllowKeyboard(false); } };
            LoadNote();
            if (Settings.NightMode) SetNight(true, save: false);
            BuildStats();
            _downloads.Completed += path => Dispatcher.InvokeAsync(() => OnDownloadDone(path));
            Deactivated += (_, _) => { if (WeatherBox.IsKeyboardFocusWithin) ApplyWeatherCity(); };
            try { await _media.StartAsync(); }
            catch (Exception ex) { Log.Write(ex); }
        };
        Closed += (_, _) => { _audio.Dispose(); _notify.Dispose(); _brightness.Dispose(); _bt.Dispose(); _clipboard.Detach(); _downloads.Dispose(); SaveNote(); _night?.Close(); UnregisterHotKey(_hwnd, HotkeyId); UnregisterHotKey(_hwnd, MicHotkeyId); };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow);
    }

    static Brush Frozen(SolidColorBrush b) { b.Freeze(); return b; }

    // ======================= Ventana =======================

    void PositionWindow()
    {
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = 0;
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    void MakeToolWindow()
    {
        // Sin Alt+Tab y sin robar el foco al hacer clic
        const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        var hwnd = _hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    MenuItem? _focusMenu;

    void BuildContextMenu()
    {
        var menu = new ContextMenu();
        var settings = new MenuItem { Header = "Ajustes" };
        settings.Click += (_, _) => { _hover = _hoverWanted = true; SetTab(Tab.Settings); UpdateTargets(); };
        var exit = new MenuItem { Header = "Salir" };
        exit.Click += (_, _) => Application.Current.Shutdown();
        var mixer = new MenuItem { Header = "Mezclador" };
        mixer.Click += (_, _) => { _hover = _hoverWanted = true; SetTab(Tab.Mixer); UpdateTargets(); };
        _focusMenu = new MenuItem { Header = "Concentración", IsCheckable = true };
        _focusMenu.Click += (_, _) => SetFocus(_focusMenu.IsChecked);
        menu.Items.Add(_focusMenu);
        var night = new MenuItem { Header = "Modo noche" };
        night.Click += (_, _) => ToggleNight();
        menu.Opened += (_, _) => night.IsChecked = _night != null;
        menu.Items.Add(night);
        menu.Items.Add(mixer);
        menu.Items.Add(settings);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);
        Island.ContextMenu = menu;
    }

    // ======================= Estado =======================

    Mode ComputeMode()
    {
        if (_media.HasMedia) return Mode.Media;
        if ((DateTime.Now - _lastLoud).TotalSeconds < 2.0) return Mode.Audio;
        return Mode.Idle;
    }

    void SetMode(Mode m)
    {
        if (m == _mode) return;
        _mode = m;
        ApplyMode();
        UpdateTargets();
    }

    void ApplyMode()
    {
        bool idle = _mode == Mode.Idle;
        MediaPanel.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        ClockPanel.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;

        if (_mode == Mode.Audio)
        {
            TitleText.Text = "Reproduciendo audio";
            ArtistText.Text = "Sonido del sistema";
            AlbumText.Visibility = Visibility.Collapsed;
            ControlsPanel.Visibility = Visibility.Collapsed;
            VolumePanel.HorizontalAlignment = HorizontalAlignment.Left;
            VolumePanel.Width = 220;
            ProgressRow.Visibility = Visibility.Collapsed;
            AppBadge.Visibility = Visibility.Collapsed;
            AppBadgeIcon.Visibility = Visibility.Collapsed;
            AppNameText.Text = "";
            BigGlyph.Text = CompactGlyph.Text = "\uE767";
            SetArt(null);
        }
        else if (_mode == Mode.Media)
        {
            ControlsPanel.Visibility = Visibility.Visible;
            VolumePanel.HorizontalAlignment = HorizontalAlignment.Right;
            VolumePanel.Width = 118;
            ProgressRow.Visibility = Visibility.Visible;
            AppBadge.Visibility = Visibility.Visible;
            BigGlyph.Text = CompactGlyph.Text = "\uE8D6";
            RefreshMediaTexts();
            SetArt(_media.Art);
        }
        UpdateClock();
        ApplyMinimal();
    }

    void ApplyMinimal()
    {
        bool min = MinimalNow;
        MinimalPanel.Visibility = min ? Visibility.Visible : Visibility.Collapsed;
        if (min)
        {
            MediaPanel.Visibility = Visibility.Collapsed;
            ProgressRow.Visibility = Visibility.Collapsed;
        }
        else if (_mode != Mode.Idle)
        {
            MediaPanel.Visibility = Visibility.Visible;
            if (_mode == Mode.Media) ProgressRow.Visibility = Visibility.Visible;
        }
        // Sin pestañas en la vista Minimal (el menú del clic derecho lleva a Mezclador/Ajustes)
        bool header = !min;
        HeaderBar.Visibility = header ? Visibility.Visible : Visibility.Collapsed;
        HeaderRow.Height = new GridLength(header ? 42 : 0);
        RefreshCalendar();
        // En Minimal con música, el calendario se alinea con la portada
        CalendarPanel.Margin = new Thickness(0, min ? 14 : 4, 18, 0);
        UpdateProgress();
    }

    (double w, double h) ExpandedSize() => MinimalNow ? (420 + CalendarW, 180) : _tab switch
    {
        Tab.Mixer => (ExpandedW, 238),
        Tab.Timer => (ExpandedW, 240),
        Tab.Shelf => (ExpandedW, 196),
        Tab.Tools => (ExpandedW, 262),
        Tab.Settings => (ExpandedW, 574),
        _ => _mode switch
        {
            Mode.Media => (ExpandedW + CalendarW, 196),
            Mode.Audio => (ExpandedW + CalendarW, 196),
            _ => (ExpandedW + CalendarW, 196),
        },
    };

    void UpdateTargets()
    {
        var now = DateTime.Now;
        bool notif = now < _notifUntil;
        bool expanded = !notif && (_hover || now < _peekUntil);
        bool hud = !expanded && !notif && now < _hudUntil;
        bool notch = IsNotch;

        (double w, double h) compact = hud
            ? (notch ? 300 : 280, notch ? 34 : 36)
            : (_mode, notch) switch
            {
                (Mode.Idle, false) => (IdleExtra(130), 32),
                (Mode.Idle, true) => (IdleExtra(190), 32),
                (Mode.Audio, false) => (210, 36),
                (Mode.Audio, true) => (240, 34),
                (_, false) => (250, 36),
                (_, true) => (280, 34),
            };
        _compactH = compact.h;

        double w, h, r;
        if (expanded)
        {
            (w, h) = ExpandedSize();
            r = notch ? 26 : 32;
            ExpandedView.Height = h;
            ExpandedView.Width = w;
        }
        else if (notif)
        {
            (w, h) = (notch ? 420 : 400, 80);
            r = notch ? 24 : 32;
        }
        else
        {
            (w, h) = compact;
            r = notch ? 12 : h / 2;
        }

        _w.Target = w;
        _h.Target = h;
        _r.Target = r;
        _e.Target = expanded ? 1 : 0;
        _n.Target = notif ? 1 : 0;
        _y.Target = notch ? 0 : 8;
        _x.Target = notch ? NotchHidden : 0;
        ApplyTuck(expanded, notif, hud);

        _hudActive = hud;
        VolumeHud.Visibility = hud ? Visibility.Visible : Visibility.Collapsed;
        CompactMedia.Visibility = !hud && _mode != Mode.Idle ? Visibility.Visible : Visibility.Collapsed;
        CompactClock.Visibility = !hud && _mode == Mode.Idle ? Visibility.Visible : Visibility.Collapsed;
        _batteryShown = !hud && Battery.Has;
        CompactBattery.Visibility = _batteryShown ? Visibility.Visible : Visibility.Collapsed;
        // Batería a la derecha (en lugar del ecualizador con música); en reposo, la hora pasa a la izquierda
        bool center = !hud && CenterItems > 0;
        CompactCenter.Visibility = center ? Visibility.Visible : Visibility.Collapsed;
        bool idleBattery = _mode == Mode.Idle && (_batteryShown || center);
        CompactClock.HorizontalAlignment = idleBattery ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        CompactClock.Margin = new Thickness(idleBattery ? 16 : 0, 0, 0, 0);
        CompactBattery.HorizontalAlignment = HorizontalAlignment.Right;
        CompactBattery.Margin = new Thickness(0, 0, 14, 0);
        CompactBars.Visibility = _batteryShown ? Visibility.Collapsed : Visibility.Visible;
        EnsureRendering();
    }

    bool TimerActive => _timerEnd != null || _timerLeft != _timerSet;

    /// <summary>Elementos en el centro de la píldora: cuenta atrás, micro, cámara.</summary>
    int CenterItems => (_focusManual ? 1 : 0) + (TimerActive ? 1 : 0) + (_micOn ? 1 : 0) + (_camOn ? 1 : 0) + (_netShown ? 1 : 0);

    /// <summary>Ancho de la píldora en reposo según lo que muestre (hora, batería, timer, puntos).</summary>
    double IdleExtra(double baseW)
    {
        double w = baseW;
        bool center = CenterItems > 0;
        if (Battery.Has || center) w += 20;
        if (Battery.Has) w += 20;
        if (TimerActive) w += 62;
        if (_micOn) w += 14;
        if (_camOn) w += 14;
        if (_netShown) w += 72 + (_netUp ? 76 : 0) + (_netDl ? 52 : 0);
        return w;
    }

    // ======================= Pestañas =======================

    void SetTab(Tab tab, bool animate = true)
    {
        bool changed = tab != _tab;
        _tab = tab;
        NowPage.Visibility = tab == Tab.Now ? Visibility.Visible : Visibility.Collapsed;
        MixerPage.Visibility = tab == Tab.Mixer ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tab == Tab.Settings ? Visibility.Visible : Visibility.Collapsed;
        TimerPage.Visibility = tab == Tab.Timer ? Visibility.Visible : Visibility.Collapsed;
        ShelfPage.Visibility = tab == Tab.Shelf ? Visibility.Visible : Visibility.Collapsed;
        ToolsPage.Visibility = tab == Tab.Tools ? Visibility.Visible : Visibility.Collapsed;

        StyleTab(TabNowButton, tab == Tab.Now);
        StyleTab(TabMixerButton, tab == Tab.Mixer);
        StyleTab(TabSettingsButton, tab == Tab.Settings);
        StyleTab(TabTimerButton, tab == Tab.Timer);
        StyleTab(TabShelfButton, tab == Tab.Shelf);
        StyleTab(TabToolsButton, tab == Tab.Tools);
        if (tab == Tab.Tools) RefreshTools();
        if (tab == Tab.Shelf) RefreshShelf();
        if (tab == Tab.Timer) UpdateTimerUi();

        if (tab == Tab.Mixer) RefreshMixer();
        if (tab == Tab.Settings) RefreshSettingsUi();
        ApplyMinimal();
        if (tab == Tab.Now) { UpdateProgress(); UpdateClock(); }

        if (changed && animate)
        {
            FrameworkElement page = tab switch { Tab.Mixer => MixerPage, Tab.Settings => SettingsPage, Tab.Timer => TimerPage, Tab.Shelf => ShelfPage, Tab.Tools => ToolsPage, _ => NowPage };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() });
        }
        if (changed) UpdateTargets();
    }

    static void StyleTab(Button b, bool on)
    {
        b.Background = on ? TabOnBg : Brushes.Transparent;
        b.Foreground = on ? TabOnFg : TabOffFg;
    }

    void TabNow_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Now);
    void TabMixer_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Mixer);
    void TabTimer_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Timer);
    void TabShelf_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Shelf);
    void TabTools_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Tools);
    void TabSettings_Click(object sender, RoutedEventArgs e) => SetTab(_tab == Tab.Settings ? Tab.Now : Tab.Settings);

    // ======================= Medios =======================

    void OnMediaState()
    {
        SetMode(ComputeMode());
        if (_mode == Mode.Media) RefreshMediaTexts();
        EnsureRendering();
    }

    void OnTrackChanged()
    {
        // "Asomarse" unos segundos al cambiar de canción
        if ((DateTime.Now - _startedAt).TotalSeconds < 3 || _hover || _fsHidden || _tucked) return;
        SetTab(Tab.Now, animate: false);
        _peekUntil = DateTime.Now.AddSeconds(3.2);
        UpdateTargets();
    }

    void OnArtChanged()
    {
        if (_mode == Mode.Media) SetArt(_media.Art);
        ApplyAccent();
        EnsureRendering();
    }

    Color? CustomAccent => Settings.Accent.Length == 7 ? ColorUtil.Hex(Settings.Accent) : null;

    void ApplyAccent()
    {
        var target = CustomAccent ?? (_media.Art != null ? _media.Accent : Colors.White);
        MinProgressFill.Background = CustomAccent is Color ca ? new SolidColorBrush(ca) : new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255));
        var timer = new SolidColorBrush(CustomAccent ?? ColorUtil.Hex("#FF9F0A"));
        TimerCompactGlyph.Foreground = TimerCompactText.Foreground = timer;
        UpdateTimerUi();
        _accentBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(target, TimeSpan.FromMilliseconds(500)) { EasingFunction = new CubicEase() });
        // Los sliders usan el recurso (WPF lo congela), así que se reemplaza en vez de animarlo
        Resources["AccentBrush"] = new SolidColorBrush(target);
    }

    static readonly string[] AccentChoices = { "", "#FFFFFF", "#0A84FF", "#64D2FF", "#30D158", "#FF9F0A", "#FF375F", "#BF5AF2" };

    void BuildAccentPanel()
    {
        AccentPanel.Children.Clear();
        foreach (var hex in AccentChoices)
        {
            bool sel = Settings.Accent == hex;
            Brush fill = hex.Length == 0
                ? new LinearGradientBrush(ColorUtil.Hex("#FF375F"), ColorUtil.Hex("#0A84FF"), 45)
                : new SolidColorBrush(ColorUtil.Hex(hex));
            var dot = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = fill,
                BorderBrush = sel ? Brushes.White : Brushes.Transparent, BorderThickness = new Thickness(2),
                Margin = new Thickness(5, 0, 0, 0), Cursor = Cursors.Hand,
                ToolTip = hex.Length == 0 ? "Automático (color de la portada)" : null,
            };
            dot.MouseLeftButtonUp += (_, _) =>
            {
                Settings.Accent = hex;
                Settings.Save();
                BuildAccentPanel();
                ApplyAccent();
            };
            AccentPanel.Children.Add(dot);
        }
    }

    void SetArt(BitmapSource? art)
    {
        if (art == null)
        {
            BigArt.Background = null;
            CompactArt.Background = null;
            MinArt.Background = null;
            return;
        }
        BigArt.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        CompactArt.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        MinArt.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase() };
        BigArt.BeginAnimation(OpacityProperty, fade);
        CompactArt.BeginAnimation(OpacityProperty, fade);
        MinArt.BeginAnimation(OpacityProperty, fade);
    }

    void RefreshMediaTexts()
    {
        TitleText.Text = _media.Title;
        ArtistText.Text = _media.Artist;
        AlbumText.Text = _media.Album;
        AlbumText.Visibility = string.IsNullOrWhiteSpace(_media.Album) ? Visibility.Collapsed : Visibility.Visible;
        PlayIcon.Data = MinPlayIcon.Data = _media.IsPlaying ? PauseGeo : PlayGeo;
        PrevButton.IsEnabled = MinPrevButton.IsEnabled = _media.CanPrev;
        NextButton.IsEnabled = MinNextButton.IsEnabled = _media.CanNext;
        ProgressTrack.IsHitTestVisible = MinProgressTrack.IsHitTestVisible = _media.CanSeek;
        MinTitle.Text = _media.Title;
        MinArtist.Text = _media.Artist;
        UpdateShuffleRepeat();

        var (name, color, glyph) = AppInfo(_media.AppId);
        AppNameText.Text = name;
        AppBadge.Background = new SolidColorBrush(color);
        AppBadgeGlyph.Text = glyph;
        // Icono real de la app que suena (Spotify, Brave...); si no se encuentra, el glifo de color
        var icon = AppIcons.Get(_media.AppId);
        AppBadgeIcon.Source = MinBadgeIcon.Source = icon;
        MinBadgeIcon.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
        AppBadgeIcon.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
        AppBadge.Visibility = icon != null ? Visibility.Collapsed : Visibility.Visible;
    }

    static (string name, Color color, string glyph) AppInfo(string aumid)
    {
        var id = aumid.ToLowerInvariant();
        if (id.Contains("spotify")) return ("Spotify", ColorUtil.Hex("#1DB954"), "\uE8D6");
        if (id.Contains("chrome")) return ("Chrome", ColorUtil.Hex("#4285F4"), "\uE774");
        if (id.Contains("msedge")) return ("Edge", ColorUtil.Hex("#0F7BD8"), "\uE774");
        if (id.Contains("firefox")) return ("Firefox", ColorUtil.Hex("#FF7139"), "\uE774");
        if (id.Contains("opera")) return ("Opera", ColorUtil.Hex("#FF1B2D"), "\uE774");
        if (id.Contains("brave")) return ("Brave", ColorUtil.Hex("#FB542B"), "\uE774");
        if (id.Contains("zune")) return ("Multimedia", ColorUtil.Hex("#E81123"), "\uE8B2");
        if (id.Contains("applemusic") || id.Contains("itunes")) return ("Apple Music", ColorUtil.Hex("#FA2D48"), "\uE8D6");
        if (id.Contains("vlc")) return ("VLC", ColorUtil.Hex("#FF8800"), "\uE8B2");
        if (id.Contains("discord")) return ("Discord", ColorUtil.Hex("#5865F2"), "\uE8BD");

        var name = aumid;
        int bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length > 12) name = name[..12];
        return (name, ColorUtil.Hex("#3A3A3C"), "\uE8D6");
    }

    // ======================= Volumen =======================

    static string VolGlyph(double v, bool muted) =>
        muted || v <= 0.001 ? "\uE74F" : v < 0.34 ? "\uE993" : v < 0.67 ? "\uE994" : "\uE995";

    IEnumerable<Slider> MasterSliders()
    {
        yield return MediaVolume;
        yield return IdleVolume;
        if (_masterRow != null) yield return _masterRow.Slider;
    }

    void SyncMaster(float v, bool muted)
    {
        _uiUpdating = true;
        try
        {
            foreach (var s in MasterSliders())
                if (!s.IsMouseCaptureWithin) s.Value = v;
            var g = VolGlyph(v, muted);
            MuteGlyph.Text = IdleMuteGlyph.Text = g;
            if (_masterRow != null)
            {
                _masterRow.MuteGlyph.Text = g;
                _masterRow.Percent.Text = $"{Math.Round(v * 100)}";
            }
        }
        finally { _uiUpdating = false; }
    }

    void CheckVolume(DateTime now)
    {
        float v = _audio.MasterVolume;
        if (v < 0) return;
        bool m = _audio.Muted;
        bool first = _lastVol < 0;
        bool changed = !first && (Math.Abs(v - _lastVol) > 0.003f || m != _lastMuted);
        _lastVol = v;
        _lastMuted = m;

        if (first || changed) SyncMaster(v, m);
        // Aviso de volumen al cambiarlo con el teclado o desde Windows
        if (changed && now > _suppressHudUntil && _e.Target == 0 && !_fsHidden)
        {
            _hudKind = HudKind.Volume;
            _hudUntil = now.AddSeconds(1.8);
            UpdateTargets();
        }
        if (_hudActive && _hudKind == HudKind.Volume)
        {
            SetHudLabelMode(false);
            HudGlyph.Text = VolGlyph(v, m);
            HudGlyph.Foreground = HudFill.Background = Brushes.White;
            HudFill.Width = (m ? 0 : v) * HudTrack.ActualWidth;
            HudText.Text = m ? "" : $"{Math.Round(v * 100)}";
        }
        else if (_hudActive) RefreshHud();
    }

    void SetMasterFromUi(double value)
    {
        var v = (float)value;
        _suppressHudUntil = DateTime.Now.AddSeconds(1.5);
        _audio.MasterVolume = v;
        if (_audio.Muted && v > 0) _audio.Muted = false;
        _lastVol = v;
        _lastMuted = _audio.Muted;
        SyncMaster(v, _lastMuted);
    }

    void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_uiUpdating || !IsLoaded) return;
        SetMasterFromUi(e.NewValue);
    }

    void Mute_Click(object sender, RoutedEventArgs e) => ToggleMasterMute();

    void ToggleMasterMute()
    {
        _suppressHudUntil = DateTime.Now.AddSeconds(1.5);
        _audio.Muted = !_audio.Muted;
        _lastMuted = _audio.Muted;
        SyncMaster(_audio.MasterVolume, _lastMuted);
    }

    void Slider_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Slider s) return;
        s.Value = Math.Clamp(s.Value + Math.Sign(e.Delta) * 0.04, 0, 1);
        e.Handled = true;
    }

    // ======================= Mezclador =======================

    sealed class MixerRow
    {
        public required Grid Root;
        public required Slider Slider;
        public required Border Peak;
        public required TextBlock Name;
        public required TextBlock Percent;
        public required TextBlock MuteGlyph;
        public List<AudioSessionControl> Sessions = new();
    }

    MixerRow CreateRow(string name, ImageSource? icon, string glyph, bool master, Action<double>? custom = null)
    {
        // Columna vertical por app, como el mezclador clásico de Windows
        var icons = (FontFamily)FindResource("Icons");
        var root = new Grid { Width = MixerColW, Margin = new Thickness(1, 0, 1, 0) };
        for (int i = 0; i < 5; i++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);

        FrameworkElement iconEl = icon != null
            ? new Image { Source = icon, Width = 24, Height = 24 }
            : new TextBlock { Text = glyph, FontFamily = icons, FontSize = 18, Foreground = Brushes.White, Height = 24 };
        iconEl.HorizontalAlignment = HorizontalAlignment.Center;
        iconEl.Margin = new Thickness(0, 6, 0, 0);
        iconEl.ToolTip = name;
        root.Children.Add(iconEl);

        var nameTb = new TextBlock
        {
            Text = name, FontSize = 10.5, FontWeight = master ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(2, 4, 2, 6), ToolTip = name,
        };
        Grid.SetRow(nameTb, 1);
        root.Children.Add(nameTb);

        var center = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(center, 2);
        var slider = new Slider
        {
            Style = (Style)FindResource("IslandSliderV"), Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var peak = new Border
        {
            Width = 2, Height = 0, CornerRadius = new CornerRadius(1),
            Background = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -6, 8), IsHitTestVisible = false,
        };
        center.Children.Add(slider);
        center.Children.Add(peak);
        root.Children.Add(center);

        var percent = new TextBlock
        {
            FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
        };
        Grid.SetRow(percent, 3);
        root.Children.Add(percent);

        var muteGlyph = new TextBlock { Text = "\uE995", FontFamily = icons, FontSize = 14, Foreground = Brushes.White };
        var mute = new Button
        {
            Style = (Style)FindResource("CtrlButton"), Width = 30, Height = 30, Content = muteGlyph,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetRow(mute, 4);
        root.Children.Add(mute);

        var row = new MixerRow { Root = root, Slider = slider, Peak = peak, Name = nameTb, Percent = percent, MuteGlyph = muteGlyph };

        if (custom != null)
        {
            mute.Visibility = Visibility.Hidden;
            peak.Visibility = Visibility.Collapsed;
            slider.ValueChanged += (_, e) =>
            {
                if (_uiUpdating) return;
                row.Percent.Text = $"{Math.Round(e.NewValue * 100)}";
                custom(e.NewValue);
            };
            slider.PreviewMouseWheel += Slider_Wheel;
        }
        else if (master)
        {
            slider.ValueChanged += MasterSlider_ValueChanged;
            slider.PreviewMouseWheel += Slider_Wheel;
            mute.Click += Mute_Click;
        }
        else
        {
            slider.ValueChanged += (_, e) =>
            {
                if (_uiUpdating) return;
                foreach (var s in row.Sessions)
                    try { s.SimpleAudioVolume.Volume = (float)e.NewValue; } catch { }
                row.Percent.Text = $"{Math.Round(e.NewValue * 100)}";
                row.MuteGlyph.Text = VolGlyph(e.NewValue, false);
            };
            mute.Click += (_, _) =>
            {
                try
                {
                    bool m = !row.Sessions[0].SimpleAudioVolume.Mute;
                    foreach (var s in row.Sessions) s.SimpleAudioVolume.Mute = m;
                    UpdateMixerValues();
                }
                catch { }
            };
        }
        return row;
    }

    // ======================= Ecualizador =======================

    static readonly (string name, int bass, int mid, int treble)[] EqPresetList =
    {
        ("Plano", 0, 0, 0), ("Más bajos", 6, 0, 1), ("Voz clara", -2, 4, 2), ("Agudos", 0, 1, 5), ("Fiesta", 5, -1, 4),
    };

    FrameworkElement CreateEqEntry()
    {
        var icons = (FontFamily)FindResource("Icons");
        _eqEntryGlyph = new TextBlock { Text = "\uE9E9", FontFamily = icons, FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_eqEntryGlyph);
        stack.Children.Add(new TextBlock
        {
            Text = "Ecualizador", FontSize = 10.5, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
        });
        var button = new Button
        {
            Style = (Style)FindResource("CtrlButton"), Width = MixerColW + 4, Margin = new Thickness(2, 10, 0, 10),
            Content = stack, ToolTip = "Bajos, medios y agudos (Equalizer APO)",
        };
        button.Click += (_, _) => ShowEq(true);
        UpdateEqEntry();
        return button;
    }

    void UpdateEqEntry()
    {
        if (_eqEntryGlyph != null)
            _eqEntryGlyph.Foreground = Settings.EqOn ? (Brush)Resources["AccentBrush"] : Brushes.White;
    }

    void ShowEq(bool on)
    {
        if (on) EqualizerApo.ForgetActive(); // por si lo acabas de activar en el configurador
        _eqView = on;
        EqPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var rest = on ? Visibility.Hidden : Visibility.Visible;
        MasterHost.Visibility = MixerScroll.Visibility = rest;
        foreach (var child in MixerPage.Children.OfType<Border>()) if (child != MasterHost) child.Visibility = rest;
        if (on) RefreshEqUi();
    }

    void EqBack_Click(object sender, RoutedEventArgs e) => ShowEq(false);

    void BuildEq()
    {
        string[] names = { "Bajos", "Medios", "Agudos" };
        EqSliders.Children.Clear();
        for (int i = 0; i < 3; i++)
        {
            int band = i;
            var col = new Grid { Width = 62 };
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var value = new TextBlock
            {
                FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 6), Cursor = Cursors.Hand, ToolTip = "Doble clic: volver a 0",
            };
            var slider = new Slider
            {
                Style = (Style)FindResource("IslandSliderV"), Orientation = Orientation.Vertical,
                Minimum = -12, Maximum = 12, SmallChange = 1, LargeChange = 3,
                IsSnapToTickEnabled = true, TickFrequency = 1, HorizontalAlignment = HorizontalAlignment.Center,
            };
            slider.ValueChanged += (_, e) =>
            {
                _eqValues[band].Text = FmtDb((int)e.NewValue);
                if (_uiUpdating) return;
                SetBand(band, (int)Math.Round(e.NewValue));
            };
            slider.PreviewMouseWheel += (_, e) => { slider.Value += e.Delta > 0 ? 1 : -1; e.Handled = true; };
            value.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) slider.Value = 0; };
            var label = new TextBlock
            {
                Text = names[i], FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 4),
                Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
            };
            Grid.SetRow(slider, 1);
            Grid.SetRow(label, 2);
            col.Children.Add(value);
            col.Children.Add(slider);
            col.Children.Add(label);
            _eqSliders[i] = slider;
            _eqValues[i] = value;
            EqSliders.Children.Add(col);
        }

        EqPresets.Children.Clear();
        foreach (var p in EqPresetList)
        {
            var b = new Button { Style = (Style)FindResource("TabButton"), Content = p.name, Height = 24, FontSize = 11.5, Margin = new Thickness(2, 0, 2, 4) };
            b.Click += (_, _) =>
            {
                Settings.EqBass = p.bass; Settings.EqMid = p.mid; Settings.EqTreble = p.treble;
                Settings.EqOn = true;
                RefreshEqUi();
                QueueEq();
            };
            EqPresets.Children.Add(b);
        }
    }

    static string FmtDb(int v) => v > 0 ? $"+{v} dB" : $"{v} dB";

    void SetBand(int band, int v)
    {
        if (band == 0) Settings.EqBass = v; else if (band == 1) Settings.EqMid = v; else Settings.EqTreble = v;
        if (!Settings.EqOn) { Settings.EqOn = true; RefreshEqUi(); }
        else HighlightPreset();
        QueueEq();
    }

    void HighlightPreset()
    {
        for (int i = 0; i < EqPresetList.Length; i++)
        {
            var p = EqPresetList[i];
            StyleTab((Button)EqPresets.Children[i], Settings.EqOn && p.bass == Settings.EqBass && p.mid == Settings.EqMid && p.treble == Settings.EqTreble);
        }
    }

    void RefreshEqUi()
    {
        bool installed = EqualizerApo.Installed;
        _uiUpdating = true;
        try
        {
            _eqSliders[0].Value = Settings.EqBass;
            _eqSliders[1].Value = Settings.EqMid;
            _eqSliders[2].Value = Settings.EqTreble;
            for (int i = 0; i < 3; i++) _eqValues[i].Text = FmtDb((int)_eqSliders[i].Value);
            EqToggle.IsChecked = Settings.EqOn && installed;
        }
        finally { _uiUpdating = false; }
        EqToggle.IsEnabled = installed;
        EqSliders.IsEnabled = EqPresets.IsEnabled = installed;
        EqSliders.Opacity = installed && Settings.EqOn ? 1 : 0.45;
        EqConfigButton.Content = installed ? "Dispositivos" : "Descargar";
        EqConfigButton.ToolTip = installed ? "Abrir el configurador de Equalizer APO" : "Descargar Equalizer APO (gratis)";
        if (!installed)
            EqStatus.Text = "Necesita Equalizer APO (gratis). Instálalo y elige tus auriculares o altavoces en su configurador.";
        else if (EqStatus.Tag as string is { } error)
            EqStatus.Text = error;
        else if (!EqualizerApo.ActiveOn(EqualizerApo.GuidOf(_audio.DeviceId)))
            EqStatus.Text = $"Equalizer APO no está activado en {_audio.DeviceName}: ábrelo en Dispositivos, márcalo y reinicia el PC.";
        else
            EqStatus.Text = (Settings.EqOn ? $"Activo en {_audio.DeviceName}" : "Apagado")
                + (EqualizerApo.HasGlobalSettings() ? ". Ojo: otros ajustes de tu Equalizer APO también se aplican a esta salida." : "");
        HighlightPreset();
        UpdateEqEntry();
    }

    void EqToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.EqOn = EqToggle.IsChecked == true;
        RefreshEqUi();
        QueueEq();
    }

    void EqConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var target = EqualizerApo.Configurator ?? "https://sourceforge.net/projects/equalizerapo/";
            AllowSetForegroundWindow(-1);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    /// <summary>Guardar y aplicar con un pequeño retraso, para no reescribir el archivo en cada paso de la barra.</summary>
    void QueueEq()
    {
        Settings.Save();
        _eqTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(250),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => { _eqTimer!.Stop(); ApplyEq(); }, Dispatcher);
        _eqTimer.Stop();
        _eqTimer.Start();
    }

    async void ApplyEq()
    {
        if (!EqualizerApo.Installed) return;
        var device = EqualizerApo.GuidOf(_audio.DeviceId);
        try
        {
            await EqualizerApo.ApplyAsync(Settings.EqOn, Settings.EqBass, Settings.EqMid, Settings.EqTreble, device);
            _eqDevice = device;
            EqStatus.Tag = null;
        }
        catch (Exception ex)
        {
            Log.Write("Ecualizador: " + ex.Message);
            EqStatus.Tag = ex is UnauthorizedAccessException
                ? "Windows no deja escribir en la carpeta de Equalizer APO" : "No se pudo aplicar el ecualizador";
        }
        if (_eqView) RefreshEqUi(); else UpdateEqEntry();
    }

    void RefreshMixer()
    {
        _mixerRefreshedAt = DateTime.Now;

        if (_masterRow == null)
        {
            _masterRow = CreateRow(_audio.DeviceName, null, "\uE767", true);
            if (_brightness.Supported)
            {
                // Brillo de la pantalla junto al volumen general (solo portátiles)
                _brightRow = CreateRow("Brillo", null, "\uE706", false, v =>
                {
                    _suppressBrightHudUntil = DateTime.Now.AddSeconds(1.5);
                    _brightness.Set((int)Math.Round(v * 100));
                });
                SyncBrightness(_brightness.Value);
            }
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(_masterRow.Root);
            if (_brightRow != null) both.Children.Add(_brightRow.Root);
            if (_audio.HasMic)
            {
                // Micrófono: nivel de entrada y silenciar para todo el sistema
                _micRow = CreateRow(_audio.MicName, null, "\uE720", false, v => _audio.MicVolume = (float)v);
                var micMute = _micRow.Root.Children.OfType<Button>().First();
                micMute.Visibility = Visibility.Visible;
                micMute.ToolTip = "Silenciar micrófono (Ctrl + Alt + M)";
                micMute.Click += (_, _) => ToggleMicMute();
                both.Children.Add(_micRow.Root);
                SyncMic();
            }
            both.Children.Add(CreateEqEntry());
            MasterHost.Child = both;
            SyncMaster(Math.Max(0, _audio.MasterVolume), _audio.Muted);
        }
        else _masterRow.Name.Text = _audio.DeviceName;

        var groups = new Dictionary<uint, List<AudioSessionControl>>();
        foreach (var s in _audio.GetSessions())
        {
            uint pid;
            try { pid = s.IsSystemSoundsSession ? 0 : s.GetProcessID; }
            catch { continue; }
            if (pid != 0 && pid == (uint)Environment.ProcessId) continue;
            if (!groups.TryGetValue(pid, out var list)) groups[pid] = list = new();
            list.Add(s);
        }

        foreach (var pid in _rows.Keys.Where(k => !groups.ContainsKey(k)).ToList())
        {
            MixerList.Children.Remove(_rows[pid].Root);
            _rows.Remove(pid);
        }

        foreach (var (pid, list) in groups)
        {
            if (!_rows.TryGetValue(pid, out var row))
            {
                var (name, icon) = Describe(pid, list[0]);
                row = CreateRow(name, icon, pid == 0 ? "\uE7F5" : "\uE8D6", false);
                _rows[pid] = row;
                MixerList.Children.Add(row.Root);
            }
            row.Sessions = list;
        }

        // Sonidos del sistema siempre al final
        if (_rows.TryGetValue(0, out var sys) && MixerList.Children.IndexOf(sys.Root) != MixerList.Children.Count - 1)
        {
            MixerList.Children.Remove(sys.Root);
            MixerList.Children.Add(sys.Root);
        }

        UpdateMixerValues();
        if (_tab == Tab.Mixer && _e.Target > 0)
        {
            var (_, h) = ExpandedSize();
            if (Math.Abs(h - _h.Target) > 0.5) UpdateTargets();
        }
    }

    void MixerScroll_Wheel(object sender, MouseWheelEventArgs e)
    {
        MixerScroll.ScrollToHorizontalOffset(MixerScroll.HorizontalOffset - e.Delta * 0.5);
        e.Handled = true;
    }

    (string name, ImageSource? icon) Describe(uint pid, AudioSessionControl s)
    {
        if (pid == 0) return ("Sonidos del sistema", null);
        if (_meta.TryGetValue(pid, out var m)) return m;
        string? display = null;
        try { display = s.DisplayName; } catch { }
        return _meta[pid] = ProcessInfo.Describe(pid, display);
    }

    void UpdateMixerValues()
    {
        _uiUpdating = true;
        try
        {
            if (_masterRow != null)
            {
                float pk = _audio.Peak();
                _masterRow.Peak.Height = Math.Max(0, _masterRow.Slider.ActualHeight - 16) * pk;
            }
            foreach (var row in _rows.Values)
            {
                try
                {
                    var sv = row.Sessions[0].SimpleAudioVolume;
                    float v = sv.Volume;
                    bool m = sv.Mute;
                    float pk = 0;
                    foreach (var s in row.Sessions)
                        pk = Math.Max(pk, s.AudioMeterInformation.MasterPeakValue);
                    if (!row.Slider.IsMouseCaptureWithin) row.Slider.Value = v;
                    row.MuteGlyph.Text = VolGlyph(v, m);
                    row.Percent.Text = $"{Math.Round(v * 100)}";
                    row.Peak.Height = Math.Max(0, row.Slider.ActualHeight - 16) * pk * (m ? 0 : 1);
                }
                catch { }
            }
        }
        finally { _uiUpdating = false; }
    }

    // ======================= Ajustes =======================

    void RefreshSettingsUi()
    {
        _uiUpdating = true;
        try
        {
            bool notch = IsNotch, min = IsMinimal;
            StyleTab(StyleAuroraButton, !notch && !min);
            StyleTab(StyleNotchButton, notch);
            StyleTab(StyleMinimalButton, min);
            StyleDesc.Text = notch
                ? "Notch: pegada al borde superior de la pantalla, como el notch de un Mac."
                : min ? "Minimal: sin pestañas ni brillo, solo portada, canción y controles, como en el iPhone."
                : "Aurora: isla flotante con un brillo suave del color de la portada.";
            GlowSlider.Value = Settings.Glow / 100.0;
            GlowText.Text = Settings.Glow == 0 ? "No" : $"{Settings.Glow}%";
            AutoStartToggle.IsChecked = AutoStart.IsEnabled;
            FullscreenToggle.IsChecked = Settings.HideFullscreen;
            MaximizedToggle.IsChecked = Settings.HideMaximized;
            NotificationsToggle.IsChecked = Settings.Notifications;
            FocusToggle.IsChecked = Settings.FocusMode;
            ClipToggle.IsChecked = Settings.ClipHistory;
            ScreenshotToggle.IsChecked = Settings.ScreenshotNotice;
            VersionText.Text = _hotkeyName != null ? $"J.A.D.I v{Updater.Current} · {_hotkeyName} abre la isla" : $"J.A.D.I v{Updater.Current}";
            if (_update == null && !_updating && UpdateText.Text.Length == 0) UpdateText.Text = "Busca la última versión en GitHub";
        }
        finally { _uiUpdating = false; }
    }

    void SetStyle(string style)
    {
        Settings.Style = style;
        Settings.Save();
        RefreshSettingsUi();
        ApplyMinimal();
        EnsureRendering();
        UpdateTargets();
    }

    void StyleAurora_Click(object sender, RoutedEventArgs e) => SetStyle(Settings.Aurora);
    void StyleNotch_Click(object sender, RoutedEventArgs e) => SetStyle(Settings.Notch);
    void StyleMinimal_Click(object sender, RoutedEventArgs e) => SetStyle(Settings.Minimal);

    void GlowSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_uiUpdating || !IsLoaded) return;
        Settings.Glow = (int)Math.Round(e.NewValue * 100);
        GlowText.Text = Settings.Glow == 0 ? "No" : $"{Settings.Glow}%";
        Settings.Save();
        EnsureRendering();
    }

    void AutoStartToggle_Click(object sender, RoutedEventArgs e)
    {
        try { AutoStart.Set(AutoStartToggle.IsChecked == true); }
        catch (Exception ex) { Log.Write(ex); }
        AutoStartToggle.IsChecked = AutoStart.IsEnabled;
    }

    void FullscreenToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.HideFullscreen = FullscreenToggle.IsChecked == true;
        Settings.Save();
    }

    void FocusToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.FocusMode = FocusToggle.IsChecked == true;
        Settings.Save();
        UpdateTimerUi();
    }

    void ScreenshotToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.ScreenshotNotice = ScreenshotToggle.IsChecked == true;
        Settings.Save();
    }

    // ======================= Clima =======================

    async Task RefreshWeatherAsync()
    {
        _weatherAt = DateTime.Now;
        if (Settings.WeatherCity.Length == 0) { WeatherText.Visibility = Visibility.Collapsed; return; }
        try
        {
            var now = await Weather.CurrentAsync(Settings.WeatherLat, Settings.WeatherLon);
            if (now == null) return;
            var (symbol, text) = Weather.Describe(now.Code, now.IsDay);
            WeatherText.Text = $"{symbol} {Math.Round(now.Temp)}°";
            WeatherText.ToolTip = $"{text} · {Settings.WeatherCity}";
            WeatherText.Visibility = Visibility.Visible;
            WeatherStatus.Text = $"{text}, {Math.Round(now.Temp)}° en {Settings.WeatherCity}";
        }
        catch (Exception ex)
        {
            _weatherAt = DateTime.Now.AddMinutes(-25); // reintentar en 5 min
            Log.Write("Clima: " + ex.Message);
        }
    }

    bool _weatherBusy;

    async void ApplyWeatherCity()
    {
        if (_weatherBusy) return;
        _weatherBusy = true;
        try { await ApplyWeatherCityCore(); }
        finally { _weatherBusy = false; }
    }

    async Task ApplyWeatherCityCore()
    {
        AllowKeyboard(false);
        var city = WeatherBox.Text.Trim();
        if (city == Settings.WeatherCity && (city.Length == 0 || WeatherText.Visibility == Visibility.Visible)) return;
        if (city.Length == 0)
        {
            Settings.WeatherCity = "";
            Settings.Save();
            WeatherText.Visibility = Visibility.Collapsed;
            WeatherStatus.Text = "Escribe tu ciudad y pulsa Enter";
            return;
        }
        WeatherStatus.Text = "Buscando…";
        try
        {
            var place = await Weather.FindAsync(city);
            if (place == null) { WeatherStatus.Text = "No encontré esa ciudad"; return; }
            Settings.WeatherCity = place.Name;
            Settings.WeatherLat = place.Lat;
            Settings.WeatherLon = place.Lon;
            Settings.Save();
            WeatherBox.Text = place.Name;
            await RefreshWeatherAsync();
        }
        catch (Exception ex)
        {
            Log.Write("Clima: " + ex.Message);
            WeatherStatus.Text = "Sin conexión, inténtalo de nuevo";
        }
    }

    void WeatherBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyWeatherCity(); e.Handled = true; }
        else if (e.Key == Key.Escape) { WeatherBox.Text = Settings.WeatherCity; AllowKeyboard(false); e.Handled = true; }
    }

    void WeatherBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => ApplyWeatherCity();

    /// <summary>La isla normalmente no toma el teclado; se permite solo mientras escribes la ciudad.</summary>
    void AllowKeyboard(bool on, Control? target = null)
    {
        const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000;
        _kbOn = on;
        int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE);
        if (on) { Activate(); (target ?? WeatherBox).Focus(); }
        else if (Keyboard.FocusedElement is TextBox) Keyboard.ClearFocus();
    }

    // ======================= Capturas de pantalla =======================

    static string ShotsDir => Path.Combine(Path.GetTempPath(), "JADI", "Capturas");

    static void CleanupShots()
    {
        try
        {
            if (!Directory.Exists(ShotsDir)) return;
            foreach (var f in Directory.GetFiles(ShotsDir, "*.png"))
                if (File.GetCreationTime(f) < DateTime.Now.AddDays(-2)) File.Delete(f);
        }
        catch { }
    }

    void OnScreenshot(BitmapSource shot)
    {
        if (!Settings.ScreenshotNotice || _fsHidden) return;
        try
        {
            Directory.CreateDirectory(ShotsDir);
            var path = Path.Combine(ShotsDir, $"Captura {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            using (var fs = File.Create(path))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(shot));
                enc.Save(fs);
            }
            _shotPath = path;
            var n = new IslandNotification("jadi.shot", "Captura de pantalla",
                $"{shot.PixelWidth}×{shot.PixelHeight} · clic para abrirla o arrástrala a un chat", null, shot, null);
            _notifQueue.Clear();
            ShowNotification(n);
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    void NotifyView_MouseMove(object sender, MouseEventArgs e)
    {
        if (_notifDown == null || e.LeftButton != MouseButtonState.Pressed) return;
        if (_currentNotif?.AppId != "jadi.shot" || _shotPath == null || !File.Exists(_shotPath)) return;
        var d = e.GetPosition(NotifyView) - _notifDown.Value;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _notifDown = null;
        _shotDrag = true;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { _shotPath });
            if (_currentNotif.Image != null) data.SetImage(_currentNotif.Image);
            DragDrop.DoDragDrop(NotifyView, data, DragDropEffects.Copy);
        }
        catch (Exception ex) { Log.Write(ex); }
        finally { _draggingOut = false; }
        _notifUntil = DateTime.Now;
        CheckNotification(DateTime.Now);
    }

    void ClipToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.ClipHistory = ClipToggle.IsChecked == true;
        Settings.Save();
        _clipboard.Enabled = Settings.ClipHistory;
        if (!Settings.ClipHistory) _clipboard.Clear();
    }

    void NotificationsToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.Notifications = NotificationsToggle.IsChecked == true;
        Settings.Save();
    }

    // ======================= Actualizaciones =======================

    Updater.Release? _update;
    bool _updating;

    /// <summary>Al arrancar y cada 6 horas: si hay versión nueva, punto azul en el engranaje.</summary>
    async Task AutoCheckUpdatesAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        while (true)
        {
            if (_update == null && !_updating)
            {
                try
                {
                    var r = await Updater.CheckAsync();
                    if (r != null) ShowUpdateAvailable(r);
                }
                catch (Exception ex) { Log.Write("Comprobación de actualizaciones: " + ex.Message); }
            }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    void ShowUpdateAvailable(Updater.Release r)
    {
        _update = r;
        if (Updater.IsDevBuild)
        {
            // Copia compilada desde el código: se actualiza con git, no desde GitHub
            UpdateText.Text = $"{r.Tag} publicada · esta copia es de desarrollo";
            UpdateButton.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateText.Text = $"Nueva versión {r.Tag} disponible";
        UpdateButton.Content = "Instalar";
        UpdateDot.Visibility = UpdateDot2.Visibility = Visibility.Visible;
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        _updating = true;
        UpdateButton.IsEnabled = false;
        try
        {
            if (_update == null)
            {
                UpdateText.Text = "Buscando…";
                _update = await Updater.CheckAsync();
                if (_update == null)
                {
                    UpdateText.Text = $"Estás al día (v{Updater.Current})";
                    return;
                }
                ShowUpdateAvailable(_update);
                return;
            }

            if (Updater.IsDevBuild)
            {
                UpdateText.Text = "Versión de desarrollo: actualiza con git";
                return;
            }
            UpdateText.Text = "Descargando… 0%";
            var progress = new Progress<double>(p => UpdateText.Text = $"Descargando… {p:P0}");
            await Updater.InstallAsync(_update, progress);
            UpdateText.Text = "Reiniciando…";
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            UpdateText.Text = ex is HttpRequestException ? "No se pudo conectar con GitHub" : "No se pudo actualizar";
        }
        finally
        {
            _updating = false;
            UpdateButton.IsEnabled = true;
        }
    }

    // ======================= Avisos compactos (brillo / carga) =======================

    void ShowHud(HudKind kind, double value)
    {
        if (_fsHidden || _e.Target > 0) return;
        _hudKind = kind;
        _hudValue = value;
        _hudUntil = DateTime.Now.AddSeconds(kind == HudKind.Charge ? 2.8 : 1.8);
        UpdateTargets();
        RefreshHud();
    }

    void SetHudLabelMode(bool label)
    {
        HudLabel.Visibility = label ? Visibility.Visible : Visibility.Collapsed;
        HudTrack.Visibility = HudText.Visibility = label ? Visibility.Collapsed : Visibility.Visible;
    }

    void RefreshHud()
    {
        var green = new SolidColorBrush(ColorUtil.Hex("#34C759"));
        SetHudLabelMode(_hudKind is HudKind.Caps or HudKind.Mic);
        switch (_hudKind)
        {
            case HudKind.Mic:
                bool muted = _hudValue > 0.5;
                HudGlyph.Text = muted ? "\uEC54" : "\uE720";
                HudGlyph.Foreground = muted ? new SolidColorBrush(ColorUtil.Hex("#FF453A")) : Brushes.White;
                HudLabel.Text = muted ? "Micrófono silenciado" : "Micrófono activado";
                HudLabel.Foreground = muted ? new SolidColorBrush(ColorUtil.Hex("#FF453A")) : Brushes.White;
                return;
            case HudKind.Caps:
                bool caps = _hudValue > 0.5;
                HudGlyph.Text = "\uE74A";
                HudGlyph.Foreground = caps ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255));
                HudLabel.Text = caps ? "Mayúsculas activadas" : "Mayúsculas desactivadas";
                HudLabel.Foreground = caps ? Brushes.White : new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255));
                return;
            case HudKind.Brightness:
                HudGlyph.Text = "\uE706";
                HudGlyph.Foreground = HudFill.Background = Brushes.White;
                HudText.Text = $"{Math.Round(_hudValue * 100)}";
                break;
            case HudKind.Charge:
                HudGlyph.Text = "\uE945";
                HudGlyph.Foreground = HudFill.Background = green;
                HudText.Text = $"{Math.Round(_hudValue * 100)}%";
                break;
        }
        HudFill.Width = Math.Clamp(_hudValue, 0, 1) * HudTrack.ActualWidth;
    }

    // ======================= Brillo =======================

    void OnBrightnessChanged(int v)
    {
        SyncBrightness(v);
        if (DateTime.Now > _suppressBrightHudUntil) ShowHud(HudKind.Brightness, v / 100.0);
    }

    void SyncBrightness(int v)
    {
        if (_brightRow == null) return;
        _uiUpdating = true;
        try
        {
            _brightRow.Slider.Value = v / 100.0;
            _brightRow.Percent.Text = $"{v}";
        }
        finally { _uiUpdating = false; }
    }

    // ======================= Micrófono / cámara =======================

    void CheckPrivacy(DateTime now)
    {
        _privacyAt = now;
        bool mic = _audio.MicInUse() || Privacy.MicInUse(), cam = Privacy.CameraInUse();
        bool muted = _audio.MicMuted;
        if (muted != _micMuted) { _micMuted = muted; SyncMic(); }
        if (mic == _micOn && cam == _camOn) return;
        _micOn = mic;
        _camOn = cam;
        MicDot.Visibility = mic ? Visibility.Visible : Visibility.Collapsed;
        CamDot.Visibility = cam ? Visibility.Visible : Visibility.Collapsed;
        UpdateCenterMargins();
        UpdateTargets();
    }

    void ToggleMicMute()
    {
        if (!_audio.HasMic) return;
        _audio.MicMuted = !_audio.MicMuted;
        _micMuted = _audio.MicMuted;
        SyncMic();
        ShowHud(HudKind.Mic, _micMuted ? 1 : 0);
    }

    void SyncMic()
    {
        MicDot.Fill = new SolidColorBrush(ColorUtil.Hex(_micMuted ? "#FF453A" : "#FF9F0A"));
        MicDot.ToolTip = _micMuted ? "Micrófono silenciado" : "Micrófono en uso";
        if (_micRow == null) return;
        _uiUpdating = true;
        try
        {
            var v = _audio.MicVolume;
            _micRow.Slider.Value = v;
            _micRow.Percent.Text = $"{Math.Round(v * 100)}";
            _micRow.MuteGlyph.Text = _micMuted ? "\uEC54" : "\uE720";
            _micRow.MuteGlyph.Foreground = _micMuted ? new SolidColorBrush(ColorUtil.Hex("#FF453A")) : Brushes.White;
        }
        finally { _uiUpdating = false; }
    }

    void UpdateCenterMargins()
    {
        // Sin separación delante del primer elemento visible
        TimerCompact.Margin = new Thickness(_focusManual ? 7 : 0, 0, 0, 0);
        MicDot.Margin = new Thickness(TimerActive ? 8 : _focusManual ? 7 : 0, 0, 0, 0);
        CamDot.Margin = new Thickness(TimerActive || _micOn || _focusManual ? 6 : 0, 0, 0, 0);
    }

    // ======================= Timer =======================

    TimeSpan TimerRemaining
    {
        get
        {
            if (_timerEnd == null) return _timerLeft;
            var left = _timerEnd.Value - DateTime.Now;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    static string FmtTimer(TimeSpan t)
    {
        var s = (int)Math.Ceiling(t.TotalSeconds);
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
    }

    void UpdateTimerUi()
    {
        var left = TimerRemaining;
        SetTimerBig(left);
        TimerCompactText.Text = FmtTimer(left);
        TimerPlayIcon.Data = _timerEnd != null ? PauseGeo : PlayGeo;
        TimerCompact.Visibility = TimerActive ? Visibility.Visible : Visibility.Collapsed;
        TimerFocusText.Visibility = FocusActive ? Visibility.Visible : Visibility.Collapsed;
        TimerFocusText.Text = _focusManual ? "Concentración activada: las notificaciones esperan"
            : "Concentración: las notificaciones esperan a que termine";
        var fg = _timerEnd != null ? new SolidColorBrush(CustomAccent ?? ColorUtil.Hex("#FF9F0A")) : Brushes.White;
        TimerMinText.Foreground = TimerSecText.Foreground = TimerColon.Foreground = fg;
        UpdateCenterMargins();
    }

    void TickTimer(DateTime now)
    {
        if (_timerEnd == null) return;
        if (now >= _timerEnd.Value)
        {
            _timerEnd = null;
            _timerLeft = _timerSet;
            UpdateTimerUi();
            UpdateTargets();
            System.Media.SystemSounds.Exclamation.Play();
            var body = $"Temporizador de {FmtTimer(_timerSet)}";
            if (!_focusManual)
            {
                if (_focusMissed > 0) body += $" · {_focusMissed} {(_focusMissed == 1 ? "notificación" : "notificaciones")} mientras tanto";
                _focusMissed = 0;
            }
            var alert = new IslandNotification("jadi.timer", "¡Se acabó el tiempo!", body, null, null, null);
            if (DateTime.Now < _notifUntil) _notifQueue.Enqueue(alert);
            else ShowNotification(alert);
            return;
        }
        // Solo redibujar si cambia el segundo mostrado
        var text = FmtTimer(TimerRemaining);
        if (text != TimerCompactText.Text) { TimerCompactText.Text = text; SetTimerBig(TimerRemaining); }
    }

    /// <summary>Al pausar o reiniciar: resumen de lo que llegó durante la concentración.</summary>
    void FlushFocusSummary()
    {
        if (_focusManual || _focusMissed == 0) return;
        int n = _focusMissed;
        _focusMissed = 0;
        var summary = new IslandNotification("jadi.focus", "Mientras te concentrabas",
            n == 1 ? "Llegó 1 notificación · está en el centro de notificaciones"
                : $"Llegaron {n} notificaciones · están en el centro de notificaciones", null, null, null);
        if (DateTime.Now < _notifUntil) _notifQueue.Enqueue(summary);
        else ShowNotification(summary);
    }

    /// <summary>Concentración manual: sin notificaciones hasta que la quites, con o sin timer.</summary>
    void SetFocus(bool on)
    {
        if (on == _focusManual) return;
        _focusManual = on;
        // Al quitarla se muestra el resumen, salvo que el timer siga concentrado
        if (!on && !(_timerEnd != null && Settings.FocusMode)) FlushFocusSummary();
        FocusGlyph.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        FocusButtonGlyph.Foreground = on ? new SolidColorBrush(ColorUtil.Hex("#8E8CFF")) : Brushes.White;
        FocusButton.Background = on ? new SolidColorBrush(Color.FromArgb(0x33, 0x8E, 0x8C, 0xFF)) : null;
        FocusButton.ToolTip = on ? "Dejar de concentrarse" : "Concentrarse: silenciar notificaciones";
        if (_focusMenu != null) _focusMenu.IsChecked = on;
        UpdateTimerUi();
        UpdateCenterMargins();
        UpdateTargets();
    }

    void Focus_Click(object sender, RoutedEventArgs e) => SetFocus(!_focusManual);

    void TimerStart_Click(object sender, RoutedEventArgs e)
    {
        if (_timerEnd != null)
        {
            _timerLeft = TimerRemaining;   // pausa
            _timerEnd = null;
            FlushFocusSummary();
        }
        else
        {
            if (_timerLeft <= TimeSpan.Zero) _timerLeft = _timerSet;
            _timerEnd = DateTime.Now + _timerLeft;
        }
        UpdateTimerUi();
        UpdateTargets();
    }

    void TimerReset_Click(object sender, RoutedEventArgs e)
    {
        _timerEnd = null;
        FlushFocusSummary();
        _timerLeft = _timerSet;
        UpdateTimerUi();
        UpdateTargets();
    }

    void SetTimer(TimeSpan set)
    {
        bool running = _timerEnd != null;
        _timerSet = _timerLeft = set;
        if (running) _timerEnd = DateTime.Now + set;
        UpdateTimerUi();
        UpdateTargets();
    }

    void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string t } && int.TryParse(t, out var min)) SetTimer(TimeSpan.FromMinutes(min));
    }

    /// <summary>Pantalla grande: minutos totales y segundos por separado.</summary>
    void SetTimerBig(TimeSpan t)
    {
        var s = (int)Math.Ceiling(t.TotalSeconds);
        TimerMinText.Text = $"{s / 60:00}";
        TimerSecText.Text = $"{s % 60:00}";
    }

    void TimerPlus_Click(object sender, RoutedEventArgs e) => AdjustTimer(TimeSpan.FromMinutes(1));
    void TimerMinus_Click(object sender, RoutedEventArgs e) => AdjustTimer(TimeSpan.FromMinutes(-1));

    void TimerMin_Wheel(object sender, MouseWheelEventArgs e)
    {
        AdjustTimer(TimeSpan.FromMinutes(e.Delta > 0 ? 1 : -1));
        e.Handled = true;
    }

    void TimerSec_Wheel(object sender, MouseWheelEventArgs e)
    {
        AdjustTimer(TimeSpan.FromSeconds(e.Delta > 0 ? 5 : -5));
        e.Handled = true;
    }

    void AdjustTimer(TimeSpan delta)
    {
        // Redondear a segundos enteros para que los pasos de 5 s queden limpios
        var left = TimeSpan.FromSeconds(Math.Ceiling(TimerRemaining.TotalSeconds)) + delta;
        if (left < TimeSpan.FromSeconds(5) || left > TimeSpan.FromHours(10)) return;
        if (_timerEnd != null)
        {
            _timerEnd = _timerEnd.Value + delta;
        }
        else
        {
            // Sin empezar: cambia la duración; en pausa: solo lo que queda
            if (_timerLeft == _timerSet) _timerSet = left;
            _timerLeft = left;
        }
        UpdateTimerUi();
        UpdateTargets();
    }

    // ======================= Bandeja de archivos =======================

    void ShelfFiles_Click(object sender, RoutedEventArgs e) { _shelfClip = _shelfApps = false; RefreshShelf(); }
    void ShelfClip_Click(object sender, RoutedEventArgs e) { _shelfClip = true; _shelfApps = false; RefreshShelf(); }
    void ShelfApps_Click(object sender, RoutedEventArgs e) { _shelfApps = true; _shelfClip = false; RefreshShelf(); }

    void RefreshApps()
    {
        ShelfEmpty.Visibility = ClipEmpty.Visibility = ClipScroll.Visibility = Visibility.Collapsed;
        ShelfList.Children.Clear();
        foreach (var path in Settings.Launcher) ShelfList.Children.Add(CreateAppTile(path));
        bool empty = Settings.Launcher.Count == 0;
        ClipEmpty.Text = "Arrastra aquí apps o accesos directos\n(del escritorio o del menú Inicio)";
        ClipEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ShelfScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ShelfHint.Text = empty ? "" : "Clic para abrir";
    }

    FrameworkElement CreateAppTile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path.TrimEnd('\\'));
        if (name.Length == 0) name = path;
        var tile = new Grid { Width = 70, Margin = new Thickness(2, 0, 2, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = name };
        var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var icon = AppIcons.ForFile(path);
        var iconBox = new Border
        {
            Width = 50, Height = 50, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)),
            Child = icon != null
                ? new Image { Source = icon, Width = 34, Height = 34 }
                : new TextBlock { Text = "\uE8FC", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 22, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        stack.Children.Add(iconBox);
        stack.Children.Add(new TextBlock
        {
            Text = name, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)),
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 6, 2, 0),
        });
        tile.Children.Add(stack);

        var remove = new Button
        {
            Style = (Style)FindResource("CtrlButton"), Width = 20, Height = 20, ToolTip = "Quitar",
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
            Content = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 9, Foreground = Brushes.White },
        };
        remove.Click += (_, _) => { Settings.Launcher.Remove(path); Settings.Save(); RefreshShelf(); };
        tile.Children.Add(remove);
        tile.MouseEnter += (_, _) => { remove.Opacity = 1; iconBox.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)); };
        tile.MouseLeave += (_, _) => { remove.Opacity = 0; iconBox.Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)); };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, remove)) return;
            try
            {
                AllowSetForegroundWindow(-1);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                _hoverWanted = false;
                _hoverTimer.Interval = TimeSpan.FromMilliseconds(150);
                _hoverTimer.Stop(); _hoverTimer.Start();
            }
            catch (Exception ex) { Log.Write(ex); ShelfHint.Text = "No se pudo abrir"; }
        };
        return tile;
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var x = d; x != null; x = VisualTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }

    void ClipScroll_Wheel(object sender, MouseWheelEventArgs e)
    {
        ClipScroll.ScrollToHorizontalOffset(ClipScroll.HorizontalOffset - e.Delta / 2.0);
        e.Handled = true;
    }

    void RefreshShelf()
    {
        StyleTab(ShelfFilesButton, !_shelfClip && !_shelfApps);
        StyleTab(ShelfClipButton, _shelfClip);
        StyleTab(ShelfAppsButton, _shelfApps);
        if (_shelfApps) { RefreshApps(); return; }
        if (_shelfClip)
        {
            ShelfEmpty.Visibility = ShelfScroll.Visibility = Visibility.Collapsed;
            RefreshClip();
            return;
        }
        ClipEmpty.Visibility = ClipScroll.Visibility = Visibility.Collapsed;

        // Quitar los que ya no existen (movidos o borrados)
        int before = Settings.Shelf.Count;
        Settings.Shelf.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f));
        if (Settings.Shelf.Count != before) Settings.Save();

        ShelfList.Children.Clear();
        foreach (var path in Settings.Shelf) ShelfList.Children.Add(CreateShelfTile(path));
        bool empty = Settings.Shelf.Count == 0;
        ShelfEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ShelfScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ShelfHint.Text = empty ? "Se quedan aquí hasta que los saques" : "Arrastra fuera o doble clic";
    }

    FrameworkElement CreateShelfTile(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (name.Length == 0) name = path;
        var tile = new Grid { Width = 78, Margin = new Thickness(2, 0, 2, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = path };
        var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var icon = AppIcons.ForFile(path);
        stack.Children.Add(icon != null
            ? new Image { Source = icon, Width = 40, Height = 40 }
            : new TextBlock { Text = "\uE8A5", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 30, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock
        {
            Text = name, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 28, Margin = new Thickness(2, 5, 2, 0),
        });
        tile.Children.Add(stack);

        var remove = new Button
        {
            Style = (Style)FindResource("CtrlButton"), Width = 20, Height = 20, ToolTip = "Quitar de la bandeja",
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
            Content = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 9, Foreground = Brushes.White },
        };
        remove.Click += (_, _) => { Settings.Shelf.Remove(path); Settings.Save(); RefreshShelf(); };
        tile.Children.Add(remove);
        tile.MouseEnter += (_, _) => remove.Opacity = 1;
        tile.MouseLeave += (_, _) => remove.Opacity = 0;

        Point? down = null;
        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write(ex); }
                e.Handled = true;
                return;
            }
            down = e.GetPosition(tile);
        };
        tile.PreviewMouseLeftButtonUp += (_, _) => down = null;
        tile.MouseMove += (_, e) =>
        {
            if (down == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(tile) - down.Value;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            down = null;
            // Arrastrar el archivo fuera de la isla (copiar o mover a donde se suelte)
            _draggingOut = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            catch (Exception ex) { Log.Write(ex); }
            finally { _draggingOut = false; }
            RefreshShelf();
        };
        return tile;
    }

    void RefreshClip()
    {
        ClipList.Children.Clear();
        foreach (var item in _clipboard.Items) ClipList.Children.Add(CreateClipCard(item));
        bool empty = _clipboard.Items.Count == 0;
        ClipEmpty.Text = !Settings.ClipHistory ? "El historial está desactivado en Ajustes"
            : "Lo que copies aparecerá aquí\n(solo en memoria, no se guarda)";
        ClipEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClipScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        ShelfHint.Text = empty ? "" : "Clic para copiar · arrastra para pegar";
    }

    FrameworkElement CreateClipCard(ClipItem item)
    {
        var card = new Border
        {
            Width = 140, Height = 92, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)), Cursor = Cursors.Hand,
            ClipToBounds = true,
        };
        if (item.Image != null)
        {
            card.Background = new ImageBrush(item.Image) { Stretch = Stretch.UniformToFill };
            card.ToolTip = "Imagen";
        }
        else
        {
            var text = item.Text!.Trim();
            card.Child = new TextBlock
            {
                Text = text.Length > 300 ? text[..300] : text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 8, 10, 8),
                Foreground = new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)),
            };
            card.ToolTip = text.Length > 600 ? text[..600] + "…" : text;
        }

        Point? down = null;
        card.MouseLeftButtonDown += (_, e) => down = e.GetPosition(card);
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (down == null) return;
            down = null;
            _clipboard.CopyBack(item);
            ShelfHint.Text = "Copiado ✓";
        };
        card.MouseMove += (_, e) =>
        {
            if (down == null || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(card) - down.Value;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            down = null;
            _draggingOut = true;
            try
            {
                var data = new DataObject();
                if (item.Text != null) data.SetText(item.Text);
                else data.SetImage(item.Image!);
                DragDrop.DoDragDrop(card, data, DragDropEffects.Copy);
            }
            catch (Exception ex) { Log.Write(ex); }
            finally { _draggingOut = false; }
        };
        return card;
    }

    void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfClip) { _clipboard.Clear(); return; }
        if (_shelfApps) { Settings.Launcher.Clear(); Settings.Save(); RefreshShelf(); return; }
        Settings.Shelf.Clear();
        Settings.Save();
        RefreshShelf();
    }

    void ShelfScroll_Wheel(object sender, MouseWheelEventArgs e)
    {
        ShelfScroll.ScrollToHorizontalOffset(ShelfScroll.HorizontalOffset - e.Delta / 2.0);
        e.Handled = true;
    }

    static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    void Island_DragEnter(object sender, DragEventArgs e)
    {
        if (_draggingOut || !HasFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        _hoverWanted = true;
        if (!_hover)
        {
            _hover = true;
            SetTab(Tab.Shelf, animate: false);
            UpdateTargets();
        }
        else if (_tab != Tab.Shelf) SetTab(Tab.Shelf);
    }

    void Island_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_draggingOut && HasFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Island_DragLeave(object sender, DragEventArgs e)
    {
        if (_draggingOut || _edgeOpen) return;
        _hoverWanted = false;
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(600);
        _hoverTimer.Stop(); _hoverTimer.Start();
    }

    void Island_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_draggingOut || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        if (_shelfApps)
        {
            foreach (var f in files)
                if (!Settings.Launcher.Contains(f, StringComparer.OrdinalIgnoreCase) && Settings.Launcher.Count < 12) Settings.Launcher.Add(f);
            Settings.Save();
            _hoverWanted = true;
            RefreshShelf();
            return;
        }
        if (_shelfClip) { _shelfClip = false; }
        foreach (var f in files)
            if (!Settings.Shelf.Contains(f, StringComparer.OrdinalIgnoreCase)) Settings.Shelf.Add(f);
        Settings.Save();
        _hoverWanted = true;
        RefreshShelf();
    }

    // ======================= Auriculares Bluetooth =======================

    void OnBluetoothConnected(string name, int? battery)
    {
        if (_fsHidden) return;
        var body = battery != null ? $"Conectado · {battery}% de batería" : "Conectado";
        var n = new IslandNotification("jadi.bt", name, body, null, null, null);
        if (DateTime.Now < _notifUntil) _notifQueue.Enqueue(n);
        else ShowNotification(n);
    }

    // ======================= Atajo de teclado =======================

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);

    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000, VK_SPACE = 0x20;
    string? _hotkeyName;
    const int WM_HOTKEY = 0x0312;

    static bool CapsOn => (GetKeyState(0x14) & 1) != 0;

    void RegisterIslandHotkey()
    {
        HwndSource.FromHwnd(_hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && w.ToInt32() == HotkeyId) { ToggleFromHotkey(); handled = true; }
            if (msg == WM_HOTKEY && w.ToInt32() == MicHotkeyId) { ToggleMicMute(); handled = true; }
            return IntPtr.Zero;
        });
        // El primero libre (otras apps pueden tener ya alguno)
        var options = new (uint mods, uint vk, string name)[]
        {
            (MOD_CONTROL | MOD_ALT, 0x4A, "Ctrl + Alt + J"),
            (MOD_CONTROL | MOD_ALT, 0x49, "Ctrl + Alt + I"),
            (MOD_CONTROL | MOD_SHIFT, VK_SPACE, "Ctrl + Mayús + Espacio"),
        };
        foreach (var (mods, vk, name) in options)
        {
            if (RegisterHotKey(_hwnd, HotkeyId, mods | MOD_NOREPEAT, vk)) { _hotkeyName = name; break; }
        }
        if (_hotkeyName == null) Log.Write("No se pudo registrar ningún atajo de teclado");
        if (!RegisterHotKey(_hwnd, MicHotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x4D))
            Log.Write("No se pudo registrar Ctrl + Alt + M");
        RefreshSettingsUi();
    }

    /// <summary>Ctrl + Alt + Espacio: abrir o cerrar la isla sin el ratón.</summary>
    void ToggleFromHotkey()
    {
        if (_fsHidden) return;
        bool open = !_hover;
        _hover = _hoverWanted = open;
        if (open) { _notifUntil = default; SetTab(Tab.Now, animate: false); }
        UpdateTargets();
    }

    // ======================= Notificaciones =======================

    void OnNotification(IslandNotification n)
    {
        if (!Settings.Notifications || _fsHidden) return;
        // Modo concentración: con el timer en marcha, solo se cuentan
        if (FocusActive && !n.AppId.StartsWith("jadi.")) { _focusMissed++; return; }
        if (DateTime.Now < _notifUntil)
        {
            if (_notifQueue.Count < 3) _notifQueue.Enqueue(n);
            return;
        }
        ShowNotification(n);
    }

    void ShowNotification(IslandNotification n)
    {
        _currentNotif = n;
        var (name, color, glyph) = NotifyAppInfo(n.AppId, n.Attribution);
        var appBrush = new SolidColorBrush(color);
        NotifyApp.Text = name;
        NotifyTitle.Text = n.Title;
        NotifyBody.Text = n.Body;
        NotifyBody.Visibility = n.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotifyIconBg.Background = appBrush;
        NotifyGlyph.Text = glyph;
        NotifyBadgeGlyph.Text = glyph;
        NotifyBadge.Background = appBrush;
        var appIcon = AppIcons.Get(n.AppId);
        bool web = n.Attribution != null; // notificación de un sitio: el icono sería el del navegador
        NotifyAppIcon.Source = NotifyBadgeIcon.Source = appIcon;
        if (n.Image != null)
        {
            // Foto del remitente + icono de la app en la esquina
            NotifyAvatar.Background = new ImageBrush(n.Image) { Stretch = Stretch.UniformToFill };
            NotifyAvatar.CornerRadius = new CornerRadius(n.AppId == "jadi.shot" ? 8 : 24);
            NotifyIconBg.Visibility = Visibility.Visible;
            NotifyAppIcon.Visibility = Visibility.Collapsed;
            bool realBadge = appIcon != null && !web;
            NotifyBadgeIcon.Visibility = realBadge ? Visibility.Visible : Visibility.Collapsed;
            NotifyBadge.Visibility = realBadge ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            // Sin foto: icono real de la app en grande (o el glifo de color si no hay icono)
            NotifyAvatar.Background = null;
            NotifyBadge.Visibility = NotifyBadgeIcon.Visibility = Visibility.Collapsed;
            bool real = appIcon != null && !web;
            NotifyAppIcon.Visibility = real ? Visibility.Visible : Visibility.Collapsed;
            NotifyIconBg.Visibility = real ? Visibility.Collapsed : Visibility.Visible;
        }

        _notifUntil = DateTime.Now.AddSeconds(5);
        _peekUntil = default;
        UpdateTargets();
    }

    void CheckNotification(DateTime now)
    {
        if (_notifUntil == default) return;
        // Mientras el ratón está encima, no desaparece
        if (_hoverWanted && now < _notifUntil) _notifUntil = Max(_notifUntil, now.AddSeconds(1.5));
        if (now < _notifUntil) return;
        _notifUntil = default;
        if (_notifQueue.Count > 0) ShowNotification(_notifQueue.Dequeue());
        else UpdateTargets();
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    void NotifyView_Click(object sender, MouseButtonEventArgs e)
    {
        // Clic = abrir la app de la notificación y cerrarla
        if (_shotDrag) { _shotDrag = false; return; }
        if (_currentNotif?.AppId == "jadi.shot" && _shotPath != null)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_shotPath) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write(ex); }
        }
        else if (_currentNotif?.AppId == "jadi.dl" && _dlPath != null)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_dlPath}\""); }
            catch (Exception ex) { Log.Write(ex); }
        }
        else if (_currentNotif?.AppId == "jadi.reminder") { }
        else if (_currentNotif != null) OpenNotification(_currentNotif);
        _notifUntil = DateTime.Now;
        CheckNotification(DateTime.Now);
    }

    static readonly string[] BlockedSchemes =
        { "file", "javascript", "vbscript", "data", "ms-msdt", "search-ms", "search", "ms-officecmd", "ms-cxh", "ms-cxh-full" };

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    static void OpenNotification(IslandNotification n)
    {
        if (n.AppId.StartsWith("jadi.")) return; // avisos propios de la isla
        try
        {
            AllowSetForegroundWindow(-1); // la app que se abra puede pasar al frente

            // 1) Enlace directo que trae la notificación (whatsapp://, discord://, https://...)
            if (n.ProtocolLaunch is { Length: > 0 } link &&
                Uri.TryCreate(link, UriKind.Absolute, out var uri) &&
                !BlockedSchemes.Contains(uri.Scheme.ToLowerInvariant()))
            {
                Shell(uri.AbsoluteUri);
                return;
            }

            // 2) Notificación web (Instagram en el navegador...): abrir el sitio
            var site = n.Attribution?.Trim().ToLowerInvariant();
            if (site != null && System.Text.RegularExpressions.Regex.IsMatch(site, @"^[a-z0-9-]+(\.[a-z0-9-]+)+$"))
            {
                Shell("https://" + site);
                return;
            }

            // 3) Abrir / traer al frente la app por su identificador de Windows (AUMID)
            if (n.AppId.Length > 0 && !n.AppId.Contains('"'))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"shell:AppsFolder\\{n.AppId}\"",
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    static void Shell(string target) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });

    static (string name, Color color, string glyph) NotifyAppInfo(string appId, string? attribution)
    {
        var id = appId.ToLowerInvariant();
        var site = (attribution ?? "").ToLowerInvariant();
        string chat = "\uE8BD", web = "\uE774", bell = "\uEA8F";

        if (id == "jadi.timer") return ("Timer", ColorUtil.Hex("#FF9F0A"), "\uE916");
        if (id == "jadi.bt") return ("Bluetooth", ColorUtil.Hex("#0A84FF"), "\uE7F6");
        if (id == "jadi.shot") return ("Captura", ColorUtil.Hex("#636366"), "\uE722");
        if (id == "jadi.dl") return ("Descargas", ColorUtil.Hex("#0A84FF"), "\uE896");
        if (id == "jadi.reminder") return ("Recordatorio", ColorUtil.Hex("#FF9F0A"), "\uE823");
        if (id == "jadi.focus") return ("Concentración", ColorUtil.Hex("#5E5CE6"), "\uE708");
        if (id.Contains("whatsapp") || site.Contains("whatsapp")) return ("WhatsApp", ColorUtil.Hex("#25D366"), chat);
        if (id.Contains("instagram") || site.Contains("instagram")) return ("Instagram", ColorUtil.Hex("#E1306C"), "\uE722");
        if (id.Contains("discord") || site.Contains("discord")) return ("Discord", ColorUtil.Hex("#5865F2"), chat);
        if (id.Contains("telegram") || site.Contains("telegram")) return ("Telegram", ColorUtil.Hex("#2AABEE"), chat);
        if (id.Contains("messenger") || site.Contains("messenger") || site.Contains("facebook")) return ("Messenger", ColorUtil.Hex("#0084FF"), chat);
        if (id.Contains("teams") || site.Contains("teams")) return ("Teams", ColorUtil.Hex("#5B5FC7"), chat);
        if (id.Contains("outlook") || id.Contains("mail") || site.Contains("mail")) return ("Correo", ColorUtil.Hex("#0F6CBD"), "\uE715");
        if (id.Contains("spotify")) return ("Spotify", ColorUtil.Hex("#1DB954"), "\uE8D6");
        if (id.Contains("steam")) return ("Steam", ColorUtil.Hex("#1B2838"), bell);

        string? browser = id.Contains("brave") ? "Brave" : id.Contains("chrome") ? "Chrome"
            : id.Contains("msedge") || id.Contains("microsoftedge") ? "Edge" : id.Contains("firefox") ? "Firefox"
            : id.Contains("opera") ? "Opera" : null;
        if (browser != null)
            return (attribution != null ? $"{attribution} · {browser}" : browser, ColorUtil.Hex("#3A3A3C"), web);

        // Nombre legible a partir del id: "5319275A.WhatsAppDesktop_xxx!App" -> "WhatsAppDesktop"
        var name = appId;
        // Ids que son rutas: "{GUID}\\...\\powershell.exe" -> "powershell"
        if (name.Contains('\\') || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return (System.IO.Path.GetFileNameWithoutExtension(name), ColorUtil.Hex("#3A3A3C"), bell);
        int bang = name.IndexOf('!');
        if (bang > 0) name = name[..bang];
        int us = name.IndexOf('_');
        if (us > 0) name = name[..us];
        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1) name = name[(dot + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return (name, ColorUtil.Hex("#3A3A3C"), bell);
    }

    // ======================= Pantalla completa =======================

    void CheckFullscreen()
    {
        if (++_fsCounter % 4 != 0 || _hwnd == IntPtr.Zero) return; // ~4 veces por segundo
        bool fs = Settings.HideFullscreen && Fullscreen.IsActive(_hwnd);
        if (fs == _fsHidden) return;
        _fsHidden = fs;

        if (fs)
        {
            _hover = _hoverWanted = false;
            _peekUntil = _hudUntil = _notifUntil = default;
            _notifQueue.Clear();
            UpdateTargets();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) => { if (_fsHidden) Visibility = Visibility.Hidden; };
            BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            Visibility = Visibility.Visible;
            Topmost = false; Topmost = true;
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() });
            EnsureRendering();
        }
    }

    void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // ======================= Interacción =======================

    void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _hoverWanted = true;
        if (_edgeOpen) return;
        // Una pausa, para que no se abra solo por pasar por encima
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(300);
        _hoverTimer.Stop(); _hoverTimer.Start();
    }

    void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_edgeOpen) return;
        _hoverWanted = false;
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(420);
        _hoverTimer.Stop(); _hoverTimer.Start();
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        // Respuesta inmediata; el sistema lo confirmará después
        PlayIcon.Data = MinPlayIcon.Data = PlayIcon.Data == PauseGeo ? PlayGeo : PauseGeo;
        _media.TogglePlayPause();
    }

    void Prev_Click(object sender, RoutedEventArgs e) => _media.Previous();

    void UpdateShuffleRepeat(bool? shuffle = null, Windows.Media.MediaPlaybackAutoRepeatMode? repeat = null)
    {
        bool sh = shuffle ?? _media.Shuffle;
        var rp = repeat ?? _media.Repeat;
        var on = Brushes.White;
        var off = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255));
        ShuffleGlyph.Foreground = MinShuffleGlyph.Foreground = sh ? on : off;
        RepeatGlyph.Foreground = MinRepeatGlyph.Foreground = rp != Windows.Media.MediaPlaybackAutoRepeatMode.None ? on : off;
        RepeatGlyph.Text = MinRepeatGlyph.Text = rp == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "\uE8ED" : "\uE8EE";
        RepeatButton.ToolTip = MinRepeatButton.ToolTip = rp switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.List => "Repetir: lista",
            Windows.Media.MediaPlaybackAutoRepeatMode.Track => "Repetir: canción",
            _ => "Repetir: no",
        };
        ShuffleButton.Visibility = MinShuffleButton.Visibility = _media.CanShuffle ? Visibility.Visible : Visibility.Collapsed;
        RepeatButton.Visibility = MinRepeatButton.Visibility = _media.CanRepeat ? Visibility.Visible : Visibility.Collapsed;
    }

    void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        UpdateShuffleRepeat(shuffle: !_media.Shuffle); // respuesta inmediata
        _media.ToggleShuffle();
    }

    void Repeat_Click(object sender, RoutedEventArgs e)
    {
        var next = _media.Repeat switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.None => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
            _ => Windows.Media.MediaPlaybackAutoRepeatMode.None,
        };
        UpdateShuffleRepeat(repeat: next);
        _media.CycleRepeat();
    }
    void Next_Click(object sender, RoutedEventArgs e) => _media.Next();

    void ProgressTrack_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ProgressTrack.ActualWidth <= 0) return;
        _media.Seek(e.GetPosition(ProgressTrack).X / ProgressTrack.ActualWidth);
        UpdateProgress();
    }

    DateTime _calDate;

    /// <summary>Mes actual en una cuadrícula pequeña (lunes primero), con hoy marcado.</summary>
    void RefreshCalendar()
    {
        var today = DateTime.Today;
        if (today == _calDate && CalGrid.Children.Count > 0) return;
        _calDate = today;

        var culture = CultureInfo.CurrentCulture;
        var month = culture.DateTimeFormat.GetMonthName(today.Month);
        CalMonth.Text = month.Length > 0 ? char.ToUpper(month[0]) + month[1..] : month;
        CalYear.Text = " " + today.Year;

        CalGrid.Children.Clear();
        var dim = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255));
        foreach (var d in new[] { "L", "M", "X", "J", "V", "S", "D" })
            CalGrid.Children.Add(new TextBlock
            {
                Text = d, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = dim,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3),
            });

        var first = new DateTime(today.Year, today.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7; // lunes = 0
        for (int i = 0; i < offset; i++) CalGrid.Children.Add(new Border());
        int days = DateTime.DaysInMonth(today.Year, today.Month);
        for (int day = 1; day <= days; day++)
        {
            bool isToday = day == today.Day;
            var date = new DateTime(today.Year, today.Month, day);
            bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            CalGrid.Children.Add(new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = isToday ? Brushes.White : Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = day.ToString(), FontSize = 10.5,
                    FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = isToday ? Brushes.Black : weekend ? dim : new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }
    }

    void MinSettings_Click(object sender, RoutedEventArgs e) => SetTab(Tab.Settings);

    void MinProgressTrack_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (MinProgressTrack.ActualWidth <= 0) return;
        _media.Seek(e.GetPosition(MinProgressTrack).X / MinProgressTrack.ActualWidth);
        UpdateProgress();
    }

    // ======================= Bucle =======================

    void OnTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        if (!_rendering)
        {
            _peak = _audio.Peak();
            if (_peak > 0.015f) _lastLoud = now;
        }
        CheckFullscreen();
        CheckTuck(now);
        if ((now - _batteryAt).TotalSeconds >= 15) UpdateBattery(now);
        SetMode(ComputeMode());

        if (_peekUntil != default && now >= _peekUntil)
        {
            _peekUntil = default;
            UpdateTargets();
        }

        if (_tab == Tab.Now) RefreshCalendar();
        if ((now - _privacyAt).TotalSeconds >= 2) CheckPrivacy(now);
        if (Settings.WeatherCity.Length > 0 && (now - _weatherAt).TotalMinutes >= 30) _ = RefreshWeatherAsync();
        if (Settings.EqOn && (now - _eqCheckedAt).TotalSeconds >= 5)
        {
            // Si cambias de auriculares a altavoces, el ecualizador se mueve a la nueva salida
            _eqCheckedAt = now;
            // y si el Editor de Equalizer APO quitó nuestra línea al guardar, se vuelve a poner
            if (EqualizerApo.GuidOf(_audio.DeviceId) != _eqDevice || !EqualizerApo.IncludePresent()) ApplyEq();
        }
        TickTimer(now);
        if ((now - _secondAt).TotalSeconds >= 1) { _secondAt = now; EverySecond(now); }
        bool caps = CapsOn;
        if (caps != _caps) { _caps = caps; ShowHud(HudKind.Caps, caps ? 1 : 0); }
        CheckNotification(now);
        CheckVolume(now);
        if (_hudUntil != default && now >= _hudUntil)
        {
            _hudUntil = default;
            UpdateTargets();
        }

        UpdateClock();
        if (_e.Target > 0)
        {
            if (_tab == Tab.Now) UpdateProgress();
            if (_tab == Tab.Mixer)
            {
                if ((now - _mixerRefreshedAt).TotalSeconds > 1) RefreshMixer();
                else UpdateMixerValues();
            }
        }
        EnsureRendering();
    }

    void UpdateProgress()
    {
        if (_mode != Mode.Media) return;
        var dur = _media.Duration;
        var pos = _media.Position;
        bool has = dur.TotalSeconds >= 1;
        if (MinimalNow)
        {
            MinProgressRow.Visibility = has ? Visibility.Visible : Visibility.Hidden;
            if (!has) return;
            MinProgressFill.Width = Math.Max(4, MinProgressTrack.ActualWidth * (pos.TotalSeconds / dur.TotalSeconds));
            MinPosText.Text = Fmt(pos);
            MinDurText.Text = "-" + Fmt(dur - pos);
            return;
        }
        ProgressRow.Visibility = has ? Visibility.Visible : Visibility.Hidden;
        if (!has) return;
        ProgressFill.Width = Math.Max(5, ProgressTrack.ActualWidth * (pos.TotalSeconds / dur.TotalSeconds));
        PosText.Text = Fmt(pos);
        DurText.Text = "-" + Fmt(dur - pos);
    }

    static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void UpdateClock()
    {
        if (_mode != Mode.Idle) return;
        var now = DateTime.Now;
        var time = now.ToString("HH:mm");
        CompactClock.Text = time;
        ClockText.Text = time;
        var date = now.ToString("dddd, d 'de' MMMM", CultureInfo.CurrentCulture);
        DateText.Text = date.Length > 0 ? char.ToUpper(date[0]) + date[1..] : date;
    }

    void UpdateBattery(DateTime now)
    {
        _batteryAt = now;
        bool had = Battery.Has, wasCharging = Battery.Charging;
        Battery.Refresh();
        if (Battery.Has != had) UpdateTargets();
        if (!Battery.Has) return;
        // Al enchufar el cargador: aviso con el porcentaje y un rayo verde
        if (had && !wasCharging && Battery.Charging) ShowHud(HudKind.Charge, Battery.Percent / 100.0);

        int pct = Battery.Percent;
        BatteryText.Text = $"{pct}%";
        int level = Math.Clamp((int)Math.Round(pct / 10.0), 0, 10);
        BatteryGlyph.Text = level == 10 ? "\uE83F" : ((char)(0xE850 + level)).ToString();
        var color = Battery.Charging ? ColorUtil.Hex("#34C759")
            : pct <= 20 ? ColorUtil.Hex("#FF453A") : Color.FromArgb(0x99, 255, 255, 255);
        var brush = new SolidColorBrush(color);
        BatteryGlyph.Foreground = brush;
        BatteryText.Foreground = Battery.Charging || pct <= 20 ? brush : new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255));
        BatteryBolt.Visibility = Battery.Charging ? Visibility.Visible : Visibility.Collapsed;
    }

    bool BarsActive => !_away && _mode != Mode.Idle && (IsPlayingNow || !_barsSettled);
    bool IsPlayingNow => _mode == Mode.Audio || (_mode == Mode.Media && _media.IsPlaying);

    bool ColorGlow => !IsMinimal && _mode == Mode.Media && _media.IsPlaying && _media.Art != null && Settings.Glow > 0;
    Color GlowTargetColor => ColorGlow ? _media.Accent : Colors.Black;
    double GlowTargetOpacity => ColorGlow ? 0.08 + 0.5 * Settings.Glow / 100.0 : (IsNotch ? 0.3 : 0.4);

    bool GlowSettled =>
        Math.Abs(_glowOpacity - GlowTargetOpacity) < 0.005 &&
        Math.Abs(_glowR - GlowTargetColor.R) + Math.Abs(_glowG - GlowTargetColor.G) + Math.Abs(_glowB - GlowTargetColor.B) < 1.5;

    bool SpringsSettled => _w.Settled && _h.Settled && _r.Settled && _e.Settled && _y.Settled && _x.Settled && _n.Settled;
    bool NeedFrames => !SpringsSettled || BarsActive || !GlowSettled;

    void EnsureRendering()
    {
        if (_rendering || !NeedFrames || _fsHidden) return;
        _rendering = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var rt = ((RenderingEventArgs)e).RenderingTime;
        if (rt == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : (rt - _lastFrame).TotalSeconds;
        _lastFrame = rt;
        dt = Math.Clamp(dt, 0.001, 1 / 20.0);

        // Si solo se mueve el ecualizador, basta con ~30 fps (menos CPU/GPU)
        if (SpringsSettled && GlowSettled)
        {
            _skipDt += dt;
            if (_skipDt < 1 / 32.0) return;
            dt = Math.Min(_skipDt, 1 / 20.0);
        }
        _skipDt = 0;

        _w.Step(dt); _h.Step(dt); _r.Step(dt); _e.Step(dt); _y.Step(dt); _x.Step(dt); _n.Step(dt);
        ApplyLayout();
        UpdateBars(dt);
        UpdateGlow(dt);

        // Al terminar de cerrarse, volver a la pestaña Música
        if (_e.Target == 0 && _e.Value < 0.05 && _tab != Tab.Now) SetTab(Tab.Now, animate: false);

        if (!NeedFrames || (_fsHidden && Visibility != Visibility.Visible))
        {
            CompositionTarget.Rendering -= OnFrame;
            _rendering = false;
        }
    }

    void ApplyLayout()
    {
        double w = Math.Max(20, _w.Value);
        double h = Math.Max(10, _h.Value);
        double x = Math.Max(0, _x.Value);
        double total = h + x;
        double r = Math.Clamp(_r.Value, 0, total / 2);
        double e = Math.Clamp(_e.Value, 0, 1);

        Island.Width = w;
        Island.Height = total;
        Canvas.SetLeft(Island, (WinW - w) / 2);
        Canvas.SetTop(Island, _y.Value - x);
        var cr = new CornerRadius(r);
        IslandBg.CornerRadius = cr;
        IslandStroke.CornerRadius = cr;
        _clip.Rect = new Rect(0, 0, w, total);
        _clip.RadiusX = r;
        _clip.RadiusY = r;

        // Compacta: se desvanece rápido y sus elementos se separan hacia los lados al crecer
        double nv = Math.Clamp(_n.Value, 0, 1);
        double co = Math.Clamp(1 - Math.Max(e, nv) * 2.6, 0, 1);
        Canvas.SetTop(CompactView, x);
        CompactView.Width = w;
        CompactView.Height = Math.Min(h, _compactH);
        CompactView.Opacity = co;
        CompactView.Visibility = co < 0.01 ? Visibility.Hidden : Visibility.Visible;

        // Expandida: aparece cuando ya hay espacio, con una ligera escala
        double eo = Math.Clamp((e - 0.3) / 0.7, 0, 1);
        Canvas.SetLeft(ExpandedView, (w - ExpandedView.Width) / 2);
        Canvas.SetTop(ExpandedView, x);
        ExpandedView.Opacity = eo;
        ExpandedScale.ScaleX = ExpandedScale.ScaleY = 0.9 + 0.1 * e;
        ExpandedView.Visibility = eo < 0.01 ? Visibility.Hidden : Visibility.Visible;

        // Notificación
        double no = Math.Clamp((nv - 0.3) / 0.7, 0, 1);
        Canvas.SetLeft(NotifyView, (w - NotifyView.Width) / 2);
        Canvas.SetTop(NotifyView, x);
        NotifyView.Opacity = no;
        NotifyScale.ScaleX = NotifyScale.ScaleY = 0.9 + 0.1 * nv;
        NotifyView.Visibility = no < 0.01 ? Visibility.Hidden : Visibility.Visible;
    }

    void UpdateBars(double dt)
    {
        bool playing = IsPlayingNow;
        if (playing || !_barsSettled)
        {
            _peak = _audio.Peak();
            if (_peak > 0.015f) _lastLoud = DateTime.Now;
        }

        double raw = playing ? Math.Clamp(Math.Sqrt(_peak) * 1.25, 0, 1) : 0;
        if (playing && _peak < 0.002) raw = 0.25; // sonando pero el medidor no da señal (silencio/mute)
        _level += (raw - _level) * (1 - Math.Exp(-dt * 12));

        double t = (DateTime.Now - _startedAt).TotalSeconds;
        bool settled = true;
        for (int i = 0; i < 4; i++)
        {
            double wobble = 0.5 + 0.5 * Math.Abs(Math.Sin(t * _barFreq[i] + _barPhase[i]));
            double target = playing ? Math.Max(4, 3 + 14 * _level * wobble) : 3;
            _barH[i] += (target - _barH[i]) * (1 - Math.Exp(-dt * 22));
            if (Math.Abs(_barH[i] - 3) > 0.1) settled = false;
            _bars[i].Height = _barH[i];
            _minBars[i].Height = _barH[i];
        }
        _barsSettled = !playing && settled;
    }

    void UpdateGlow(double dt)
    {
        if (GlowSettled && Glow.Opacity == _glowOpacity) return; // no tocar el efecto si no cambia
        double k = 1 - Math.Exp(-dt * 5);
        var target = GlowTargetColor;
        _glowR += (target.R - _glowR) * k;
        _glowG += (target.G - _glowG) * k;
        _glowB += (target.B - _glowB) * k;
        _glowOpacity += (GlowTargetOpacity - _glowOpacity) * k;
        if (GlowSettled) { _glowR = target.R; _glowG = target.G; _glowB = target.B; _glowOpacity = GlowTargetOpacity; }
        Glow.Color = Color.FromRgb((byte)Math.Round(_glowR), (byte)Math.Round(_glowG), (byte)Math.Round(_glowB));
        Glow.Opacity = _glowOpacity;
        Glow.BlurRadius = ColorGlow ? 14 + 18 * Settings.Glow / 100.0 : 24;
    }
}
