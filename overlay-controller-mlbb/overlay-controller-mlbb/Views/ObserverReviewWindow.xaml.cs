using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MlbbOverlay.Services;

namespace MlbbOverlay.Views;

public partial class ObserverReviewWindow : Window
{
    private sealed record Frame(BitmapSource Image, ObserverGame Game, DateTimeOffset At, bool FromDevice);
    private sealed record Sample(string Name, string File);
    private sealed record ReviewRow(string Id, string Region, string Ocr, string Last);

    private readonly LiveStatService _stats;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, int[]> _rowSlots = new();
    private ObserverLayout _layout = ObserverLayout.Synthetic();
    private ObserverGame? _game, _mappedGame, _loopGame;
    private Frame? _frame;
    private ObserverScan? _scan;
    private Point? _drag;
    private DateTimeOffset _nextScan;
    private CancellationTokenSource? _scanOperation;
    private bool _busy, _refreshing, _synthetic;

    public ObserverReviewWindow(LiveStatService stats)
    {
        _stats = stats;
        InitializeComponent();
        SampleChoice.ItemsSource = new Sample[] { new("Scoreboard open", "scoreboard"), new("New gold", "updated"),
            new("Scoreboard hidden", "hidden"), new("Replay", "replay"), new("HUD missing", "missing") };
        SampleChoice.DisplayMemberPath = nameof(Sample.Name);
        SampleChoice.SelectedIndex = 0;
        TowerMode.ItemsSource = Enum.GetValues<TowerCounter>();
        BlueRows.TextChanged += (_, _) => InvalidateMapping();
        RedRows.TextChanged += (_, _) => InvalidateMapping();
        ReadingsGrid.ItemsSource = Array.Empty<ReviewRow>();
        LoadLayout();
        Refresh();
        _poll.Tick += async (_, _) =>
        {
            Refresh();
            if (_loopGame != null && !_busy && DateTimeOffset.UtcNow >= _nextScan)
                await CaptureAsync(read: true);
        };
        _poll.Start();
        Closed += (_, _) =>
        {
            _poll.Stop();
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private string? SelectedId => (ReadingsGrid.SelectedItem as ReviewRow)?.Id;
    private bool EligibleFrame => _frame != null && _frame.Game == _game && (_frame.FromDevice || _game!.Rehearsal);
    private bool HasLiveScan => EligibleFrame && _scan?.Live == true;

    private void SetLayout(ObserverLayout profile)
    {
        _layout = profile;
        TesseractPath.Text = profile.Tesseract;
        FfmpegPath.Text = profile.Ffmpeg;
        DeviceName.SelectedItem = null;
        DeviceName.Text = profile.Device;
        LiveMarker.Text = profile.LiveText;
        ReplayMarker.Text = profile.ReplayText;
        ScoreboardMarker.Text = profile.ScoreboardText;
        TowerMode.SelectedItem = profile.TowerMode;
        MaxTowers.Text = profile.MaxTowers.ToString(CultureInfo.InvariantCulture);
        _scan = null;
    }

    private void LoadLayout()
    {
        try
        {
            SetLayout(ObserverLayout.Load());
            _synthetic = false;
            StatusText.Text = "Review mode. Select an approved video device or open a synthetic frame.";
        }
        catch (Exception ex)
        {
            SetLayout(ObserverLayout.Synthetic());
            StatusText.Text = "Could not load the layout. " + ex.Message;
        }
    }

    private ObserverLayout ReadLayout()
    {
        if (!int.TryParse(MaxTowers.Text, out var max) || max is < 1 or > 30)
            throw new InvalidOperationException("Set the maximum towers to a number from 1 to 30.");
        return new ObserverLayout
        {
            Tesseract = TesseractPath.Text.Trim(), Ffmpeg = FfmpegPath.Text.Trim(),
            Device = DeviceName.SelectedValue as string ?? DeviceName.Text.Trim(),
            LiveText = LiveMarker.Text.Trim(), ReplayText = ReplayMarker.Text.Trim(),
            ScoreboardText = ScoreboardMarker.Text.Trim(), TowerMode = (TowerCounter)TowerMode.SelectedItem,
            MaxTowers = max, Crops = new(_layout.Crops)
        };
    }

    private void ReloadLayout(object sender, RoutedEventArgs e)
    {
        LoadLayout();
        Refresh();
    }

    private void SaveLayout(object sender, RoutedEventArgs e)
    {
        try
        {
            var profile = ReadLayout();
            profile.Validate();
            if (_synthetic) throw new InvalidOperationException("Load the saved layout and open a device frame or approved image to calibrate it.");
            profile.Save();
            StatusText.Text = "Observer layout saved on this PC.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void BrowseTesseract(object sender, RoutedEventArgs e) => BrowseExecutable(TesseractPath);
    private void BrowseFfmpeg(object sender, RoutedEventArgs e) => BrowseExecutable(FfmpegPath);

    private void BrowseExecutable(TextBox target)
    {
        var dialog = new OpenFileDialog { Filter = "Executables (*.exe)|*.exe" };
        if (dialog.ShowDialog(this) == true) target.Text = dialog.FileName;
    }

    private async void FindDevices(object sender, RoutedEventArgs e) => await WorkAsync(async token =>
    {
        var devices = await ObserverRecognition.ListDevicesAsync(FfmpegPath.Text.Trim(), token);
        var previous = DeviceName.SelectedValue as string ?? DeviceName.Text;
        DeviceName.ItemsSource = devices;
        DeviceName.SelectedValue = previous;
        if (DeviceName.SelectedIndex < 0) DeviceName.Text = previous;
        StatusText.Text = devices.Count == 0 ? "FFmpeg found no DirectShow video devices." : "Select the approved observer device.";
    });

    private async void OpenSample(object sender, RoutedEventArgs e)
    {
        if (SampleChoice.SelectedItem is not Sample sample) return;
        var tools = (TesseractPath.Text, FfmpegPath.Text, DeviceName.Text);
        var profile = ObserverLayout.Synthetic();
        (profile.Tesseract, profile.Ffmpeg, profile.Device) = tools;
        SetLayout(profile);
        _synthetic = true;
        await OpenAsync(Path.Combine(AppContext.BaseDirectory, "ObserverSamples", sample.File + ".png"));
    }

    private async void OpenImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Frames (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) == true) await OpenAsync(dialog.FileName);
    }

    private Task OpenAsync(string path) => WorkAsync(async token =>
    {
        var game = _stats.CurrentGame;
        ClearFrame();
        var image = await ObserverRecognition.OpenImageAsync(path, token);
        SetFrame(new(image, game, DateTimeOffset.UtcNow, false));
        StatusText.Text = game.Rehearsal ? "Frame open. Read the frame to review its values."
            : "Frame open for calibration. Start rehearsal to accept readings from an image.";
    });

    private async void Capture(object sender, RoutedEventArgs e) => await CaptureAsync(read: false);

    private Task CaptureAsync(bool read) => WorkAsync(async token =>
    {
        var game = _stats.CurrentGame;
        var profile = ReadLayout();
        if (_synthetic) throw new InvalidOperationException("Use the saved layout before capturing the device.");
        ClearFrame();
        try
        {
            var image = await ObserverRecognition.CaptureAsync(profile.Ffmpeg, profile.Device, token);
            var frame = new Frame(image, game, DateTimeOffset.UtcNow, true);
            SetFrame(frame);
            if (read) await RecognizeAsync(frame, profile, token);
            else StatusText.Text = "Device frame captured. Draw crops or read this frame.";
        }
        catch when (!token.IsCancellationRequested)
        {
            await HoldAsync(game, LiveStatKey.All, DateTimeOffset.UtcNow);
            throw;
        }
        finally { _nextScan = DateTimeOffset.UtcNow.AddSeconds(3); }
    });

    private async void ReadFrame(object sender, RoutedEventArgs e)
    {
        if (_frame is not { } frame) return;
        await WorkAsync(async token =>
        {
            _scan = null;
            try { await RecognizeAsync(frame, ReadLayout(), token); }
            catch when (!token.IsCancellationRequested)
            {
                if (EligibleFrame) await HoldAsync(frame.Game, LiveStatKey.All, frame.At);
                throw;
            }
        });
    }

    private async void ToggleScans(object sender, RoutedEventArgs e)
    {
        if (_loopGame != null)
        {
            StopScans();
            StatusText.Text = "Device scans stopped. Manual entry is available.";
            Refresh();
            return;
        }
        try
        {
            var layout = ReadLayout();
            layout.Validate();
            if (_synthetic || string.IsNullOrWhiteSpace(layout.Device))
                throw new InvalidOperationException("Load the saved layout and select an approved device.");
            _loopGame = _stats.CurrentGame;
            _nextScan = DateTimeOffset.UtcNow;
            await CaptureAsync(read: true);
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void StopScans()
    {
        _loopGame = null;
        _scanOperation?.Cancel();
    }

    private async Task WorkAsync(Func<CancellationToken, Task> operation)
    {
        if (_busy) return;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _scanOperation = cancel;
        _busy = true;
        StatusText.Text = "Working…";
        Refresh();
        try { await operation(cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_loopGame != null) StopScans();
            StatusText.Text = ex.Message;
        }
        finally
        {
            _scanOperation = null;
            _busy = false;
            if (!_lifetime.IsCancellationRequested) Refresh();
        }
    }

    private async Task RecognizeAsync(Frame frame, ObserverLayout layout, CancellationToken token)
    {
        _scan = await ObserverRecognition.ReadAsync(frame.Image, frame.At, layout, token);
        token.ThrowIfCancellationRequested();
        if (!EligibleFrame)
        {
            StatusText.Text = _scan.Status + " This frame is available for calibration.";
            return;
        }
        var held = new HashSet<LiveStatKey>();
        foreach (var key in LiveStatKey.All)
        {
            var side = frame.Game.BlueIsTeam1 == (key.Team == 1) ? "Blue" : "Red";
            var region = key.Metric == "gold" ? ObserverLayout.Gold(side) : ObserverLayout.Towers(side);
            var readable = key.Slot == 0 ? Value(region) != null :
                _scan.Scoreboard && _mappedGame == frame.Game &&
                Value(ObserverLayout.Row(side, Array.IndexOf(_rowSlots[side], key.Slot) + 1)) != null;
            if (!_scan.Live || !readable) held.Add(key);
        }
        var goldComplete = ObserverLayout.Sides.All(side => Value(ObserverLayout.Gold(side)) != null);
        if (!goldComplete) held.UnionWith(LiveStatKey.All.Where(key => key.Metric == "gold"));
        await HoldAsync(frame.Game, held, frame.At);
        StatusText.Text = _scan.Status + (!goldComplete && _scan.Live ? " Both gold crops must be readable to accept the pair." : "");
    }

    private async Task HoldAsync(ObserverGame game, IEnumerable<LiveStatKey> keys, DateTimeOffset at)
    {
        _stats.Hold(game, keys, at);
        await _stats.PublishAsync();
    }

    private string? Value(string region) => _scan?.Crops.GetValueOrDefault(region)?.Value;

    private void SetFrame(Frame frame)
    {
        _frame = frame;
        _scan = null;
        FrameImage.Source = frame.Image;
        UpdateDetail();
    }

    private void ClearFrame()
    {
        _frame = null;
        _scan = null;
        FrameImage.Source = null;
    }

    private LiveStatKey? KeyFor(string region, bool requireMapping = false)
    {
        if (_game == null) return null;
        foreach (var side in ObserverLayout.Sides)
        {
            var team = _game.TeamForSide(side);
            if (region == ObserverLayout.Gold(side)) return new(team, "gold");
            if (region == ObserverLayout.Towers(side)) return new(team, "towers");
            for (var row = 1; row <= 5; row++)
            {
                if (region != ObserverLayout.Row(side, row)) continue;
                if (requireMapping && _mappedGame != _game) return null;
                var slot = _mappedGame == _game ? _rowSlots[side][row - 1] : row;
                return Player(team, slot).Length == 0 ? null : new(team, "kda", slot);
            }
        }
        return null;
    }

    private string Player(int team, int slot) => _game?.Match.TeamOf(team).Players.ElementAtOrDefault(slot - 1)?.Trim() ?? "";

    private void InvalidateMapping()
    {
        _mappedGame = null;
        if (!_refreshing && IsLoaded) Refresh();
    }

    private void ConfirmRows(object sender, RoutedEventArgs e)
    {
        if (_game == null) return;
        if (!TryRowOrder(BlueRows.Text, out var blue) || !TryRowOrder(RedRows.Text, out var red) ||
            Enumerable.Range(1, 5).Any(slot => Player(1, slot) == "" || Player(2, slot) == ""))
        {
            StatusText.Text = "Confirm all player names in Team setup and enter each slot number from 1 through 5 once per side.";
            return;
        }
        _rowSlots["Blue"] = blue;
        _rowSlots["Red"] = red;
        _mappedGame = _game;
        StatusText.Text = "Scoreboard rows confirmed for this game and side assignment.";
        Refresh();
    }

    private static bool TryRowOrder(string text, out int[] rows)
    {
        rows = text.Split(',').Select(part => int.TryParse(part.Trim(), out var slot) ? slot : 0).ToArray();
        return rows.Order().SequenceEqual(Enumerable.Range(1, 5));
    }

    private bool CanAccept(string region) => HasLiveScan && Value(region) != null &&
        KeyFor(region, requireMapping: true) is { } key && key.Metric != "gold" &&
        (key.Metric != "kda" || _scan!.Scoreboard);

    private async void AcceptSelected(object sender, RoutedEventArgs e)
    {
        if (SelectedId is not { } region || !CanAccept(region)) return;
        await ApplyAsync([region], manual: false);
    }

    private async void AcceptGold(object sender, RoutedEventArgs e)
    {
        if (!HasLiveScan) return;
        await ApplyAsync(ObserverLayout.Sides.Select(ObserverLayout.Gold).ToArray(), manual: false);
    }

    private async void ApplyManual(object sender, RoutedEventArgs e)
    {
        if (SelectedId is { } region) await ApplyAsync([region], manual: true);
    }

    private async Task ApplyAsync(string[] regions, bool manual)
    {
        if (_game is not { } game || _busy) return;
        var values = new Dictionary<LiveStatKey, LiveStatReading>();
        var at = manual ? DateTimeOffset.UtcNow : _scan!.At;
        foreach (var region in regions)
        {
            if (KeyFor(region, requireMapping: !manual) is not { } key) return;
            var max = int.TryParse(MaxTowers.Text, out var parsed) && parsed is >= 1 and <= 30 ? parsed : 9;
            var value = manual ? ObserverRecognition.ParseValue(region, ManualValue.Text, max) : Value(region);
            if (value == null)
            {
                StatusText.Text = $"Unreadable or out-of-range value for {region}. Use a gold value like 36.4k, an absolute tower count, or K/D/A like 5/2/7.";
                return;
            }
            var mode = manual ? (TowerCounter)TowerMode.SelectedItem : _scan!.TowerMode;
            values.Add(key, new(value, at, key.Metric == "towers" ? mode.ToString() : null));
        }
        if (!_stats.Accept(game, values))
        {
            StatusText.Text = "A newer reading is already accepted or the game changed. Read a new frame.";
            return;
        }
        ManualValue.Clear();
        StatusText.Text = manual ? "Manual value accepted." : values.Count == 2 ? "Both gold values accepted from the same frame." : "Reading accepted.";
        Refresh();
        await _stats.PublishAsync();
    }

    private void Refresh()
    {
        _refreshing = true;
        var current = _stats.CurrentGame;
        if (_game != current)
        {
            var changed = _game != null;
            if (_loopGame != null && _loopGame != current) StopScans();
            _game = current;
            _mappedGame = null;
            BlueRows.Text = RedRows.Text = "1,2,3,4,5";
            ManualValue.Clear();
            if (changed) StatusText.Text = "Game or output changed. Capture a new frame and confirm the scoreboard rows.";
        }
        OutputLabel.Text = $"{(_game.Rehearsal ? "Rehearsal" : "Program")} · Game {_game.Number} · Observer stats review";
        Roster.Text = string.Join("\n", ObserverLayout.Sides.Select(side =>
        {
            var team = _game.TeamForSide(side);
            return $"{side} · {_game.Match.TeamOf(team).Name} · " +
                string.Join(" · ", Enumerable.Range(1, 5).Select(slot => $"{slot} {Player(team, slot)}"));
        }));
        MappingStatus.Text = _mappedGame == _game ? "Rows confirmed" : "Rows awaiting confirmation";
        var selected = SelectedId ?? ObserverLayout.Gold("Blue");
        var rows = ObserverLayout.Regions.Select(region =>
        {
            var key = KeyFor(region);
            var accepted = key is { } stat ? _stats.LastAccepted(_game, stat) : null;
            var last = key == null ? "—" : accepted == null ? "Unknown" :
                $"{accepted.Value} · {LiveStatService.Status(accepted, DateTimeOffset.UtcNow)}";
            var name = key is { Slot: > 0 } player ? $"{region} · {Player(player.Team, player.Slot)}" : region;
            var ocr = _scan?.Crops.GetValueOrDefault(region);
            return new ReviewRow(region, name, ocr == null ? "—" : ocr.Text.Length == 0 ? "(empty)" : ocr.Text, last);
        }).ToArray();
        if (!ReadingsGrid.Items.Cast<ReviewRow>().SequenceEqual(rows))
        {
            ReadingsGrid.ItemsSource = rows;
            var selection = rows.FirstOrDefault(row => row.Id == selected);
            ReadingsGrid.SelectedItem = selection;
            if (selection != null) ReadingsGrid.ScrollIntoView(selection);
        }
        var scanning = _loopGame != null;
        SettingsPanel.IsEnabled = SampleButton.IsEnabled = ImageButton.IsEnabled = CaptureButton.IsEnabled = !_busy && !scanning;
        ReadButton.IsEnabled = !_busy && !scanning && _frame != null;
        LoopButton.IsEnabled = !_busy || scanning;
        LoopButton.Content = scanning ? "Stop device scans" : "Start device scans";
        _refreshing = false;
        UpdateDetail();
    }

    private void SelectReading(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing) return;
        ManualValue.Clear();
        UpdateDetail();
    }

    private void UpdateDetail()
    {
        if (SelectedId is not { } region) return;
        if (_drag == null)
        {
            var exists = _layout.Crops.TryGetValue(region, out var crop);
            CropHint.Text = $"Crop for {region}. Drag on the frame to change it.";
            ShowCrop(_frame != null && exists ? crop : null);
            CropImage.Source = _scan?.Crops.GetValueOrDefault(region)?.Image ??
                (_frame != null && crop != null ? ObserverRecognition.Crop(_frame.Image, crop) : null);
        }
        var key = KeyFor(region);
        var reading = key is { } stat && _game != null ? _stats.LastAccepted(_game, stat) : null;
        var verified = reading == null ? "" :
            $" Last accepted {reading.Value} at {reading.At.ToLocalTime():HH:mm:ss} · {LiveStatService.Status(reading, DateTimeOffset.UtcNow)}.";
        var mapped = key is { Slot: > 0 } player ? $" Slot {player.Slot} · {Player(player.Team, player.Slot)}." : "";
        var invalid = _scan?.Crops.ContainsKey(region) == true && key != null && Value(region) == null ? " Reading rejected." : "";
        ReadingDetail.Text = region + "." + mapped + verified + invalid;
        AcceptButton.IsEnabled = !_busy && CanAccept(region);
        GoldButton.IsEnabled = !_busy && HasLiveScan && ObserverLayout.Sides.All(side => Value(ObserverLayout.Gold(side)) != null);
        ManualButton.IsEnabled = !_busy && key != null;
    }

    private void BeginCrop(object sender, MouseButtonEventArgs e)
    {
        if (_busy || _loopGame != null || _frame == null || SelectedId == null) return;
        _drag = e.GetPosition(FrameCanvas);
        FrameCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void MoveCrop(object sender, MouseEventArgs e)
    {
        if (_drag is { } start) ShowCrop(RectangleBetween(start, e.GetPosition(FrameCanvas)));
    }

    private void EndCrop(object sender, MouseButtonEventArgs e)
    {
        if (_drag is not { } start || SelectedId is not { } region) return;
        var crop = RectangleBetween(start, e.GetPosition(FrameCanvas));
        _drag = null;
        FrameCanvas.ReleaseMouseCapture();
        if (crop.IsValid)
        {
            _layout.Crops[region] = crop;
            _scan = null;
            StatusText.Text = $"{region} crop updated. Read the frame again.";
        }
        Refresh();
    }

    private void CancelCrop(object sender, MouseEventArgs e)
    {
        _drag = null;
        UpdateDetail();
    }

    private static HudCrop RectangleBetween(Point start, Point end)
    {
        var left = Math.Clamp((int)Math.Min(start.X, end.X), 0, ObserverLayout.Width);
        var top = Math.Clamp((int)Math.Min(start.Y, end.Y), 0, ObserverLayout.Height);
        var right = Math.Clamp((int)Math.Max(start.X, end.X), left, ObserverLayout.Width);
        var bottom = Math.Clamp((int)Math.Max(start.Y, end.Y), top, ObserverLayout.Height);
        return new(left, top, right - left, bottom - top);
    }

    private void ShowCrop(HudCrop? crop)
    {
        CropOutline.Visibility = crop == null ? Visibility.Collapsed : Visibility.Visible;
        if (crop == null) return;
        Canvas.SetLeft(CropOutline, crop.X);
        Canvas.SetTop(CropOutline, crop.Y);
        CropOutline.Width = crop.Width;
        CropOutline.Height = crop.Height;
    }
}
