using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Rush;

// Rush's own settings, on top of the game while it runs. The game's settings
// screen has no room for new ones, and this way nothing in the game has to change.
public partial class GamePanel : Window
{
    private static readonly TimeSpan HintTime = TimeSpan.FromSeconds(9);

    private readonly int _gameId;
    private readonly GameOptions _options;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly nint _handle;

    private Func<string, string, Task<(bool Posted, string Message)>>? _postMap;
    private nint _gameWindow;
    private bool _keyTaken, _hintWanted;
    private DateTime _hintUntil;

    public GamePanel(int gameId, GameOptions options)
    {
        InitializeComponent();
        (_gameId, _options) = (gameId, options);

        var logo = new BitmapImage();
        logo.BeginInit();
        logo.UriSource = new Uri(Path.Combine(AppContext.BaseDirectory, "ui", "img", "logo.png"));
        logo.DecodePixelWidth = 180;
        logo.CacheOption = BitmapCacheOption.OnLoad; // read it now, else the file stays open and blocks updates
        logo.EndInit();
        HintLogo.ImageSource = PanelLogo.ImageSource = logo;

        _handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(_handle)!.AddHook(OnMessage);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) ClosePanel();
        };
        SizeChanged += (_, _) => Place();
        Closed += (_, _) =>
        {
            _watch.Stop();
            TakeKey(false);
        };
        _watch.Tick += (_, _) => Watch();
        _watch.Start();
    }

    private bool PanelOpen => IsVisible && Panel.IsVisible;

    // The lobby is open, so there's something to see behind the hint.
    public void ShowHint() => _hintWanted = true;

    // The key only belongs to Rush while the game or this panel is in front.
    private void Watch()
    {
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var owner);
        var gameInFront = owner == _gameId;
        if (gameInFront) _gameWindow = front;

        // Delete is also a key for typing, so it's left alone while a text box has the keys.
        TakeKey(gameInFront || front == _handle && Keyboard.FocusedElement is not TextBox);

        if (gameInFront && _hintWanted && !PanelOpen)
        {
            _hintWanted = false;
            _hintUntil = DateTime.UtcNow + HintTime;
            Open(Hint);
        }
        else if (IsVisible && (PanelOpen ? front != _handle : !gameInFront || DateTime.UtcNow > _hintUntil))
        {
            Hide();
        }
    }

    private void Open(UIElement part)
    {
        Hint.Visibility = part == Hint ? Visibility.Visible : Visibility.Collapsed;
        Panel.Visibility = part == Panel ? Visibility.Visible : Visibility.Collapsed;
        Show();
        UpdateLayout();
        Place();
    }

    private void OpenPanel()
    {
        PotatoGraphics.IsChecked = _options.PotatoGraphics;
        BubbleBuilds.IsChecked = _options.BubbleBuilds;
        Open(Panel);

        // The game lets go of the mouse once another window is in front.
        Activate();
        PotatoGraphics.Focus();
    }

    private void ClosePanel()
    {
        Hide();
        SetForegroundWindow(_gameWindow);
    }

    private void OnPotatoGraphics(object sender, RoutedEventArgs e) => _options.PotatoGraphics = PotatoGraphics.IsChecked == true;
    private void OnBubbleBuilds(object sender, RoutedEventArgs e) => _options.BubbleBuilds = BubbleBuilds.IsChecked == true;

    // Shown for the players the server lets post Creative maps.
    public void AllowMapPosting(Func<string, string, Task<(bool Posted, string Message)>> post)
    {
        _postMap = post;
        MapPost.Visibility = Visibility.Visible;
        MapName.GotKeyboardFocus += (_, _) => TakeKey(false);
        MapText.GotKeyboardFocus += (_, _) => TakeKey(false);
        if (IsVisible) Place();
    }

    private async void OnPostMap(object sender, RoutedEventArgs e)
    {
        if (_postMap is null) return;
        if (MapName.Text.Trim() == "")
        {
            ShowMapStatus(false, "Give your map a name first.");
            MapName.Focus();
            return;
        }

        PostMapButton.IsEnabled = false;
        ShowMapStatus(true, "Posting your map. This takes a few seconds.");
        var (posted, message) = await _postMap(MapName.Text, MapText.Text);
        ShowMapStatus(posted, message);
        if (posted) MapName.Text = MapText.Text = "";
        PostMapButton.IsEnabled = true;
    }

    private void ShowMapStatus(bool good, string text)
    {
        MapStatus.Text = text;
        MapStatus.Foreground = good ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0xB4));
        MapStatus.Visibility = Visibility.Visible;
        if (IsVisible) Place();
    }

    // The panel goes in the middle of the game, the hint near its top.
    private void Place()
    {
        if (!IsVisible || !GetWindowRect(_gameWindow, out var game)) return;

        var scale = VisualTreeHelper.GetDpi(this);
        var (width, height) = ((int)(ActualWidth * scale.DpiScaleX), (int)(ActualHeight * scale.DpiScaleY));
        var left = game.Left + (game.Right - game.Left - width) / 2;
        var top = Panel.IsVisible ? game.Top + (game.Bottom - game.Top - height) / 2 : game.Top + (game.Bottom - game.Top) / 12;
        SetWindowPos(_handle, Topmost, left, top, 0, 0, NoSize | NoActivate);
    }

    private void TakeKey(bool take)
    {
        if (take == _keyTaken) return;

        if (take) _keyTaken = RegisterHotKey(_handle, HotKey, NoRepeat, OpenKey);
        else _keyTaken = !UnregisterHotKey(_handle, HotKey);
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != HotKeyMessage || wParam != HotKey) return 0;

        handled = true;
        if (PanelOpen) ClosePanel();
        else OpenPanel();
        return 0;
    }

    private const int HotKey = 1, HotKeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000, OpenKey = 0x2E; // Delete
    private new const nint Topmost = -1;
    private const uint NoSize = 0x0001, NoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);
}
