using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DynamicIsland;

/// <summary>Velocidad de red, descargas, nota rápida, recordatorios, uso del PC y luz nocturna.</summary>
public partial class MainWindow
{
    void EverySecond(DateTime now)
    {
        // --- Red y descargas: solo se enseña con tráfico de verdad ---
        _net.Sample();
        var dl = _downloads.Poll();
        _netHeavy = _net.Down >= 1_500_000 || _net.Up >= 1_500_000 ? _netHeavy + 1 : 0;
        if (dl != null || _netHeavy >= 3) _netShowUntil = now.AddSeconds(4);
        bool show = now < _netShowUntil;
        bool up = show && _net.Up >= 300_000;
        bool hasDl = show && dl != null;
        NetDownText.Text = NetSpeed.Format(_net.Down) + (dl is { } d ? " · " + Downloads.FormatSize(d.Bytes) : "");
        NetUpText.Text = NetSpeed.Format(_net.Up);
        NetUpGlyph.Visibility = NetUpText.Visibility = up ? Visibility.Visible : Visibility.Collapsed;
        NetPanel.ToolTip = dl is { } d2 ? (d2.Count > 1 ? $"{d2.Count} descargas · {d2.Name}" : $"Descargando {d2.Name}") : "Velocidad de internet";
        NetPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SetDownloadBar(dl != null);
        if (show != _netShown || up != _netUp || hasDl != _netDl)
        {
            _netShown = show; _netUp = up; _netDl = hasDl;
            UpdateTargets();
        }

        // --- Recordatorios ---
        if (!_fsHidden && _reminders.Count > 0 && _reminders[0].When <= now)
        {
            var due = _reminders.Where(r => r.When <= now).ToList();
            _reminders.RemoveAll(r => r.When <= now);
            Reminders.Save(_reminders);
            System.Media.SystemSounds.Exclamation.Play();
            foreach (var r in due) Push(new IslandNotification("jadi.reminder", r.Text, $"Para las {r.When:HH:mm}", null, null, null));
            RefreshReminders();
        }

        if (_e.Target > 0 && _tab == Tab.Tools)
        {
            if (_toolsSub == 1) RefreshReminders();
            if (_toolsSub == 2) UpdateStats();
        }
    }

    void Push(IslandNotification n)
    {
        if (DateTime.Now < _notifUntil) _notifQueue.Enqueue(n);
        else ShowNotification(n);
    }

    bool _dlBarOn;

    void SetDownloadBar(bool on)
    {
        if (on == _dlBarOn) return;
        _dlBarOn = on;
        DownloadBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        DownloadShift.BeginAnimation(TranslateTransform.XProperty, on
            ? new DoubleAnimation(-46, 280, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }
            : null);
    }

    void OnDownloadDone(string path)
    {
        if (_fsHidden) return;
        _dlPath = path;
        long size = 0;
        try { size = new FileInfo(path).Length; } catch { }
        Push(new IslandNotification("jadi.dl", "Descarga completada", $"{Path.GetFileName(path)} · {Downloads.FormatSize(size)} · clic para verla", null, null, null));
    }

    // ======================= Pestaña Más =======================

    void RefreshTools()
    {
        NotePanel.Visibility = _toolsSub == 0 ? Visibility.Visible : Visibility.Collapsed;
        RemindPanel.Visibility = _toolsSub == 1 ? Visibility.Visible : Visibility.Collapsed;
        StatsPanel.Visibility = _toolsSub == 2 ? Visibility.Visible : Visibility.Collapsed;
        StyleTab(ToolsNoteButton, _toolsSub == 0);
        StyleTab(ToolsRemindButton, _toolsSub == 1);
        StyleTab(ToolsStatsButton, _toolsSub == 2);
        if (_toolsSub == 1) RefreshReminders();
        if (_toolsSub == 2) { _stats.Sample(); UpdateStats(); }
        RefreshNight();
    }

    void ToolsNote_Click(object sender, RoutedEventArgs e) { _toolsSub = 0; RefreshTools(); }
    void ToolsRemind_Click(object sender, RoutedEventArgs e) { _toolsSub = 1; RefreshTools(); }
    void ToolsStats_Click(object sender, RoutedEventArgs e) { _toolsSub = 2; RefreshTools(); }

    // --- Nota ---

    static string NotePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JADI", "nota.txt");
    bool _noteDirty;

    void LoadNote()
    {
        try { if (File.Exists(NotePath)) NoteBox.Text = File.ReadAllText(NotePath); }
        catch (Exception ex) { Log.Write("Nota: " + ex.Message); }
        _noteDirty = false;
        NoteHint.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NoteHint.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteDirty = true;
        _noteTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => SaveNote(), Dispatcher);
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    void SaveNote()
    {
        _noteTimer?.Stop();
        if (!_noteDirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NotePath)!);
            File.WriteAllText(NotePath, NoteBox.Text);
            _noteDirty = false;
        }
        catch (Exception ex) { Log.Write("Nota: " + ex.Message); }
    }

    // --- Recordatorios ---

    void RemindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RemindPlaceholder.Visibility = RemindBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var r = Reminders.Parse(RemindBox.Text, DateTime.Now);
        RemindPreview.Text = RemindBox.Text.Trim().Length == 0 ? "" : r == null ? "¿cuándo?" : Reminders.When(r.When, DateTime.Now);
    }

    void RemindBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { RemindBox.Clear(); AllowKeyboard(false); e.Handled = true; return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var r = Reminders.Parse(RemindBox.Text, DateTime.Now);
        if (r == null) { RemindPreview.Text = "añade «en 20 min» o «a las 18:30»"; return; }
        _reminders.Add(r);
        _reminders.Sort((a, b) => a.When.CompareTo(b.When));
        Reminders.Save(_reminders);
        RemindBox.Clear();
        RefreshReminders();
    }

    void RefreshReminders()
    {
        var now = DateTime.Now;
        RemindEmpty.Visibility = _reminders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Reutilizar filas si no cambió la lista: solo se actualiza el "en X min"
        if (RemindList.Children.Count == _reminders.Count && RemindList.Children.Cast<FrameworkElement>().Select(c => c.Tag).SequenceEqual(_reminders))
        {
            for (int i = 0; i < _reminders.Count; i++)
                ((TextBlock)((Grid)RemindList.Children[i]).Children[1]).Text = Reminders.When(_reminders[i].When, now);
            return;
        }
        RemindList.Children.Clear();
        foreach (var r in _reminders)
        {
            var row = new Grid { Tag = r, Height = 26, Margin = new Thickness(4, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = r.Text, FontSize = 12.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var when = new TextBlock { Text = Reminders.When(r.When, now), FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
            Grid.SetColumn(when, 1);
            row.Children.Add(when);
            var del = new Button
            {
                Style = (Style)FindResource("TabButton"), Width = 24, Height = 22, Padding = new Thickness(0), ToolTip = "Quitar",
                Content = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 10 },
            };
            del.Click += (_, _) => { _reminders.Remove(r); Reminders.Save(_reminders); RefreshReminders(); };
            Grid.SetColumn(del, 2);
            row.Children.Add(del);
            RemindList.Children.Add(row);
        }
    }

    // --- Uso del PC ---

    void BuildStats()
    {
        var names = new[] { "CPU", "RAM", "GPU" };
        _statRows = new (TextBlock, Border)[names.Length];
        StatsPanel.Children.Clear();
        for (int i = 0; i < names.Length; i++)
        {
            var row = new Grid { Height = 30, Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.Children.Add(new TextBlock { Text = names[i], FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center });
            var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) });
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Children.Add(fill);
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            var value = new TextBlock { FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(value, 2);
            row.Children.Add(value);
            StatsPanel.Children.Add(row);
            _statRows[i] = (value, fill);
        }

        // Intensidad del modo noche (moverla lo enciende)
        var night = new Grid { Height = 30, Margin = new Thickness(0, 8, 0, 0) };
        night.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        night.ColumnDefinitions.Add(new ColumnDefinition());
        night.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        night.Children.Add(new TextBlock { Text = "Noche", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center });
        var slider = new Slider { Style = (Style)FindResource("IslandSlider"), Minimum = 1, Maximum = 30, Value = Settings.NightLevel, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        Grid.SetColumn(slider, 1);
        night.Children.Add(slider);
        var label = new TextBlock { Text = $"intensidad {Settings.NightLevel} %", FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(label, 2);
        night.Children.Add(label);
        slider.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            label.Text = $"intensidad {v} %";
            if (v == Settings.NightLevel && _night != null) return;
            Settings.NightLevel = v;
            if (_night == null) SetNight(true); else { _night.SetLevel(v); Settings.Save(); }
        };
        StatsPanel.Children.Add(night);
    }

    static Brush LoadBrush(double f) => new SolidColorBrush(f >= 0.9 ? Color.FromRgb(0xFF, 0x45, 0x3A) : f >= 0.7 ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x30, 0xD1, 0x58));

    void UpdateStats()
    {
        if (_statRows == null) return;
        _stats.Sample();
        void Set(int i, double f, string text)
        {
            var (value, fill) = _statRows[i];
            value.Text = text;
            var parent = (FrameworkElement)fill.Parent;
            fill.Width = Math.Max(0, parent.ActualWidth * Math.Clamp(f, 0, 1));
            fill.Background = LoadBrush(f);
        }
        Set(0, _stats.Cpu, $"{_stats.Cpu * 100:0} %");
        Set(1, _stats.RamTotalGb > 0 ? _stats.RamUsedGb / _stats.RamTotalGb : 0, $"{_stats.RamUsedGb:0.0} de {_stats.RamTotalGb:0} GB");
        if (_stats.HasGpu)
            Set(2, _stats.GpuLoad / 100.0, $"{_stats.GpuLoad} % · {_stats.GpuTemp} °C · {_stats.VramUsedGb:0.0}/{_stats.VramTotalGb:0} GB");
        else Set(2, 0, "solo tarjetas NVIDIA");
    }

    // --- Modo noche ---

    NightOverlay? _night;

    void Night_Click(object sender, RoutedEventArgs e) => ToggleNight();

    void ToggleNight() => SetNight(_night == null);

    void SetNight(bool on, bool save = true)
    {
        if (on && _night == null) { _night = new NightOverlay(Settings.NightLevel); _night.Show(); }
        else if (!on && _night != null) { _night.Close(); _night = null; }
        if (save) { Settings.NightMode = on; Settings.Save(); }
        RefreshNight();
    }

    void RefreshNight()
    {
        bool on = _night != null;
        NightButton.Background = on ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0x9F, 0x0A)) : new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255));
        NightButton.Foreground = on ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40)) : Brushes.White;
        NightText.Text = on ? "Modo noche: sí" : "Modo noche";
    }
}
