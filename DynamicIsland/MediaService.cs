using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using global::Windows.Foundation;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace DynamicIsland;

/// <summary>
/// Lee lo que suena en Windows usando las sesiones de medios del sistema
/// (las mismas que usa el control de volumen de Windows): Spotify, navegadores,
/// Reproductor multimedia, VLC... Prioriza la que está sonando y, a igualdad, Spotify.
/// Todo se ejecuta en el hilo de la interfaz.
/// </summary>
public sealed class MediaService
{
    readonly Dispatcher _ui;
    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    GlobalSystemMediaTransportControlsSession? _session;
    readonly List<GlobalSystemMediaTransportControlsSession> _watched = new();

    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, PlaybackInfoChangedEventArgs> _onPlayback;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, MediaPropertiesChangedEventArgs> _onProps;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, TimelinePropertiesChangedEventArgs> _onTimeline;

    int _propsVersion;
    TimeSpan _pos, _start, _end;
    DateTimeOffset _posAt = DateTimeOffset.Now, _statusChangedAt = DateTimeOffset.Now;
    double _rate = 1;

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public string AppId { get; private set; } = "";
    public bool IsPlaying { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanPrev { get; private set; }
    public bool CanSeek { get; private set; }
    public bool CanShuffle { get; private set; }
    public bool CanRepeat { get; private set; }
    public bool Shuffle { get; private set; }
    public Windows.Media.MediaPlaybackAutoRepeatMode Repeat { get; private set; }
    public BitmapSource? Art { get; private set; }
    public Color Accent { get; private set; } = Colors.White;

    public bool HasMedia => _session != null && !string.IsNullOrWhiteSpace(Title);
    public TimeSpan Duration => _end - _start;

    public TimeSpan Position
    {
        get
        {
            var p = _pos - _start;
            if (IsPlaying) p += (DateTimeOffset.Now - _posAt) * _rate;
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
            return p;
        }
    }

    public event Action? StateChanged;
    public event Action? TrackChanged;
    public event Action? ArtChanged;

    public MediaService(Dispatcher ui)
    {
        _ui = ui;
        _onPlayback = (_, _) => _ui.InvokeAsync(Reselect);
        _onProps = (s, args) => _ui.InvokeAsync(() => { if (Same(s, _session)) _ = LoadPropertiesAsync(); });
        _onTimeline = (s, _) => _ui.InvokeAsync(() =>
        {
            if (!Same(s, _session)) return;
            UpdateTimeline();
            StateChanged?.Invoke();
        });
    }

    public async Task StartAsync()
    {
        _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _mgr.SessionsChanged += (_, _) => _ui.InvokeAsync(RefreshSessions);
        _mgr.CurrentSessionChanged += (_, _) => _ui.InvokeAsync(Reselect);
        RefreshSessions();
    }

    static bool Same(GlobalSystemMediaTransportControlsSession? a, GlobalSystemMediaTransportControlsSession? b)
        => a != null && b != null && a.SourceAppUserModelId == b.SourceAppUserModelId;

    void RefreshSessions()
    {
        if (_mgr == null) return;
        foreach (var s in _watched)
            try { s.PlaybackInfoChanged -= _onPlayback; } catch { }
        _watched.Clear();
        try
        {
            foreach (var s in _mgr.GetSessions())
            {
                s.PlaybackInfoChanged += _onPlayback;
                _watched.Add(s);
            }
        }
        catch (Exception ex) { Log.Write(ex); }
        Reselect();
    }

    void Reselect()
    {
        if (_mgr == null) return;
        try
        {
            var current = _mgr.GetCurrentSession();
            GlobalSystemMediaTransportControlsSession? best = null;
            int bestScore = int.MinValue;
            foreach (var s in _mgr.GetSessions())
            {
                int score = 0;
                try
                {
                    if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        score += 100;
                }
                catch { }
                if ((s.SourceAppUserModelId ?? "").Contains("spotify", StringComparison.OrdinalIgnoreCase)) score += 20;
                if (Same(s, current)) score += 10;
                if (Same(s, _session)) score += 5; // no saltar de una app a otra sin motivo
                if (score > bestScore) { best = s; bestScore = score; }
            }

            bool changed = best == null ? _session != null : !Same(best, _session);
            if (changed) Attach(best);
            else
            {
                UpdatePlayback();
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    void Attach(GlobalSystemMediaTransportControlsSession? s)
    {
        if (_session != null)
        {
            try
            {
                _session.MediaPropertiesChanged -= _onProps;
                _session.TimelinePropertiesChanged -= _onTimeline;
            }
            catch { }
        }

        _session = s;
        _propsVersion++;

        if (s == null)
        {
            Title = Artist = Album = AppId = "";
            IsPlaying = false;
            Art = null;
            Accent = Colors.White;
            StateChanged?.Invoke();
            ArtChanged?.Invoke();
            return;
        }

        AppId = s.SourceAppUserModelId ?? "";
        s.MediaPropertiesChanged += _onProps;
        s.TimelinePropertiesChanged += _onTimeline;
        IsPlaying = false;
        UpdatePlayback();
        UpdateTimeline();
        _ = LoadPropertiesAsync();
        StateChanged?.Invoke();
    }

    void UpdatePlayback()
    {
        try
        {
            var pb = _session?.GetPlaybackInfo();
            if (pb == null) return;
            bool playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (playing != IsPlaying)
            {
                // Congelar la posición interpolada en el momento del cambio play/pausa
                _pos = _start + Position;
                _posAt = DateTimeOffset.Now;
                _statusChangedAt = _posAt;
            }
            IsPlaying = playing;
            _rate = pb.PlaybackRate is > 0 ? pb.PlaybackRate.Value : 1.0;
            var c = pb.Controls;
            CanNext = c?.IsNextEnabled ?? false;
            CanPrev = c?.IsPreviousEnabled ?? false;
            CanSeek = c?.IsPlaybackPositionEnabled ?? false;
            CanShuffle = c?.IsShuffleEnabled ?? false;
            CanRepeat = c?.IsRepeatEnabled ?? false;
            Shuffle = pb.IsShuffleActive ?? false;
            Repeat = pb.AutoRepeatMode ?? Windows.Media.MediaPlaybackAutoRepeatMode.None;
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    void UpdateTimeline()
    {
        try
        {
            var t = _session?.GetTimelineProperties();
            if (t == null) return;
            _start = t.StartTime;
            _end = t.EndTime;
            _pos = t.Position;
            var now = DateTimeOffset.Now;
            var lu = t.LastUpdatedTime;
            // Algunas apps (Spotify) mandan marcas de tiempo viejas: solo nos fiamos si son recientes
            _posAt = lu > _statusChangedAt && lu <= now ? lu : now;
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    async Task LoadPropertiesAsync()
    {
        var s = _session;
        if (s == null) return;
        int version = ++_propsVersion;

        GlobalSystemMediaTransportControlsSessionMediaProperties? p;
        try { p = await s.TryGetMediaPropertiesAsync(); }
        catch (Exception ex) { Log.Write(ex); return; }
        if (version != _propsVersion || p == null) return;

        string title = p.Title ?? "";
        string artist = string.IsNullOrWhiteSpace(p.Artist) ? p.AlbumArtist ?? "" : p.Artist;
        bool newTrack = title != Title || artist != Artist;
        bool hadTrack = !string.IsNullOrEmpty(Title);

        Title = title;
        Artist = artist;
        Album = p.AlbumTitle ?? "";
        UpdateTimeline();
        StateChanged?.Invoke();
        if (newTrack && hadTrack && title.Length > 0) TrackChanged?.Invoke();

        var art = await LoadThumbnailAsync(p.Thumbnail);
        if (version != _propsVersion) return;
        if (art != null || newTrack)
        {
            Art = art;
            Accent = art != null ? ColorUtil.ExtractAccent(art) : Colors.White;
            ArtChanged?.Invoke();
        }
    }

    static async Task<BitmapSource?> LoadThumbnailAsync(IRandomAccessStreamReference? reference)
    {
        if (reference == null) return null;
        try
        {
            using var winStream = await reference.OpenReadAsync();
            using var stream = winStream.AsStream();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            if (ms.Length == 0) return null;
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 300;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            return null;
        }
    }

    // ---- Controles ----

    public async void TogglePlayPause()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TryTogglePlayPauseAsync(); } catch (Exception ex) { Log.Write(ex); }
    }

    public async void ToggleShuffle()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TryChangeShuffleActiveAsync(!Shuffle); } catch (Exception ex) { Log.Write(ex); }
    }

    /// <summary>Sin repetir → repetir lista → repetir canción → sin repetir.</summary>
    public async void CycleRepeat()
    {
        var s = _session;
        if (s == null) return;
        var next = Repeat switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.None => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
            _ => Windows.Media.MediaPlaybackAutoRepeatMode.None,
        };
        try { await s.TryChangeAutoRepeatModeAsync(next); } catch (Exception ex) { Log.Write(ex); }
    }

    public async void Next()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TrySkipNextAsync(); } catch (Exception ex) { Log.Write(ex); }
    }

    public async void Previous()
    {
        var s = _session;
        if (s == null) return;
        try { await s.TrySkipPreviousAsync(); } catch (Exception ex) { Log.Write(ex); }
    }

    public async void Seek(double fraction)
    {
        var s = _session;
        if (s == null || Duration <= TimeSpan.Zero) return;
        var target = _start + TimeSpan.FromTicks((long)(Duration.Ticks * Math.Clamp(fraction, 0, 1)));
        _pos = target;
        _posAt = DateTimeOffset.Now;
        _statusChangedAt = _posAt;
        try { await s.TryChangePlaybackPositionAsync(target.Ticks); } catch (Exception ex) { Log.Write(ex); }
    }
}
