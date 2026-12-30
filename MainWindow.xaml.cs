using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BluntDSX;

public partial class MainWindow : Window
{
    readonly Engine _engine = new();
    readonly Settings _settings;
    readonly ObservableCollection<Profile> _profiles;
    Profile _profile;
    bool _loading;
    bool _running;
    string? _saveError;

    readonly List<Action> _refreshers = [];              // each control's "reload from the current profile"
    readonly List<Action> _dependents = [];              // things that change with the profile (banners, greyed-out groups)
    readonly List<(PadInput Input, Border Chip)> _live = [];   // row labels that light up while the control is held
    readonly Dictionary<uint, DeviceCard> _cards = [];
    readonly DispatcherTimer _uiTimer, _saveTimer, _appTimer;

    static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    // How the controls are grouped wherever they are listed.
    static readonly (string Title, PadInput[] Inputs)[] ButtonGroups =
    [
        ("FACE BUTTONS", [PadInput.A, PadInput.B, PadInput.X, PadInput.Y]),
        ("BUMPERS AND TRIGGERS", [PadInput.LB, PadInput.RB, PadInput.LT, PadInput.RT]),
        ("D-PAD", [PadInput.DUp, PadInput.DDown, PadInput.DLeft, PadInput.DRight]),
        ("MENU BUTTONS", [PadInput.Back, PadInput.Start, PadInput.Guide, PadInput.Touchpad]),
        ("STICK CLICKS", [PadInput.LS, PadInput.RS]),
        ("BACK PADDLES (IF YOUR CONTROLLER HAS THEM)", [PadInput.Paddle1, PadInput.Paddle2, PadInput.Paddle3, PadInput.Paddle4]),
    ];

    public MainWindow()
    {
        InitializeComponent();

        _settings = ProfileStore.Load();
        _profiles = new ObservableCollection<Profile>(_settings.Profiles);
        _profile = _profiles.FirstOrDefault(p => p.Name == _settings.Active) ?? _profiles[0];

        BuildOutputPanel();
        BuildPadPanel();
        BuildKbmPanel();
        BuildSticksPanel();
        BuildFeedbackPanel();
        _dependents.Add(UpdateSummary);

        _loading = true;
        ProfileBox.ItemsSource = _profiles;
        ProfileBox.SelectedItem = _profile;
        _loading = false;
        LoadProfile();

        _engine.Start();
        _running = _settings.StartRunning;
        ApplyRunning();

        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => RefreshLive(), Dispatcher);
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        _appTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => AutoSwitch(), Dispatcher);

        Closed += (_, _) =>
        {
            _uiTimer.Stop();
            _appTimer.Stop();
            _saveTimer.Stop();
            Save();
            _engine.Dispose();
        };
    }

    // ---------------------------------------------------------------- profile plumbing

    void LoadProfile()
    {
        _loading = true;
        foreach (var refresh in _refreshers) refresh();
        _loading = false;
        foreach (var update in _dependents) update();
        _engine.SetProfile(_profile);
    }

    /// <summary>Called after any edit: push to the engine now, write to disk shortly.</summary>
    void Changed()
    {
        if (_loading) return;
        foreach (var update in _dependents) update();
        _engine.SetProfile(_profile);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void Save()
    {
        _settings.Profiles = [.. _profiles];
        _settings.Active = _profile.Name;
        _settings.StartRunning = _running;
        try
        {
            ProfileStore.Save(_settings);
            _saveError = null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _saveError = "Could not save settings: " + ex.Message;
        }
    }

    void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileBox.SelectedItem is not Profile p) return;
        _profile = p;
        LoadProfile();
        Changed();
    }

    void Select(Profile p)
    {
        _loading = true;
        ProfileBox.SelectedItem = p;
        _loading = false;
        _profile = p;
        LoadProfile();
        Changed();
    }

    string UniqueName(string wanted)
    {
        string name = wanted;
        for (int n = 2; _profiles.Any(p => p.Name == name); n++) name = $"{wanted} {n}";
        return name;
    }

    void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = new Profile { Name = UniqueName("New profile"), KbmMap = Profile.DefaultKbm() };
        _profiles.Add(p);
        Select(p);
    }

    void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = _profile.Clone();
        p.Name = UniqueName(_profile.Name + " copy");
        p.Apps = "";   // two profiles claiming the same game would fight over it
        _profiles.Add(p);
        Select(p);
    }

    void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_profiles.Count <= 1)
        {
            MessageBox.Show(this, "This is the only profile, so it can't be deleted.", "Blunt DSX", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Delete the profile \"{_profile.Name}\"? This can't be undone.", "Blunt DSX",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var gone = _profile;
        int index = _profiles.IndexOf(gone);
        Select(_profiles[index == 0 ? 1 : index - 1]);
        _profiles.Remove(gone);
        Changed();
    }

    void RunButton_Click(object sender, RoutedEventArgs e)
    {
        _running = !_running;
        ApplyRunning();
        Save();
    }

    void ApplyRunning()
    {
        _engine.Running = _running;
        RunLabel.Text = _running ? "Stop emulation" : "Start emulation";
        RunGlyph.Text = _running ? "\uE71A" : "\uE768";
        RunButton.Background = Res(_running ? "Halt" : "Go");
        RunButton.ToolTip = _running
            ? "Stop sending input to games. Emulated controllers are unplugged and any held keys are released."
            : "Start sending this profile's output to games. Nothing reaches a game until this is on.";
    }

    // ---------------------------------------------------------------- small UI builders

    /// <summary>A titled box that groups related settings.</summary>
    static StackPanel Card(Panel parent, string title, string? description = null)
    {
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        inner.Children.Add(new TextBlock
        {
            Text = description ?? "", TextWrapping = TextWrapping.Wrap, Foreground = Res("Dim"),
            Margin = new Thickness(0, 4, 0, 12), Visibility = description == null ? Visibility.Collapsed : Visibility.Visible,
        });
        if (description == null) inner.Children.Add(new Border { Height = 12 });
        parent.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["CardBorder"], Margin = new Thickness(0, 0, 0, 14), Child = inner,
        });
        return inner;
    }

    static void Sub(Panel parent, string text) => parent.Children.Add(new TextBlock
    {
        Text = text, Style = (Style)Application.Current.Resources["SectionLabel"], Margin = new Thickness(0, 14, 0, 6),
    });

    static TextBlock Note(Panel parent, string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8), Foreground = Res("Dim") };
        parent.Children.Add(t);
        return t;
    }

    /// <summary>An amber notice, shown only while <paramref name="visible"/> says so, with an optional fix-it button.</summary>
    void Banner(Panel parent, string text, Func<bool> visible, string? action = null, Action? onAction = null)
    {
        var row = new DockPanel();
        if (action != null && onAction != null)
        {
            var button = new Button { Content = action, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => { onAction(); LoadProfile(); Changed(); };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var box = new Border
        {
            Background = Res("WarnFill"), BorderBrush = Res("Warn"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 14), Child = row,
        };
        _dependents.Add(() => box.Visibility = visible() ? Visibility.Visible : Visibility.Collapsed);
        parent.Children.Add(box);
    }

    /// <summary>A "label on the left, control on the right" row.</summary>
    static void Row(Panel parent, string label, FrameworkElement control, string? tip = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        if (tip != null) grid.ToolTip = tip;
        parent.Children.Add(grid);
    }

    /// <summary>A mapping row: the physical control (lights up while held), an arrow, and what it does.</summary>
    void MapRow(Panel parent, PadInput input, FrameworkElement control)
    {
        var chip = new Border
        {
            Background = Res("Unlit"), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = "Lights up while you hold this control on your controller",
            Child = new TextBlock { Text = PadInputs.Label(input) },
        };
        _live.Add((input, chip));

        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var arrow = new TextBlock
        {
            Text = "\uE72A", FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = Res("Dim"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(arrow, 1);
        Grid.SetColumn(control, 2);
        grid.Children.Add(chip);
        grid.Children.Add(arrow);
        grid.Children.Add(control);
        parent.Children.Add(grid);
    }

    static void MapHeader(Panel parent, string left, string right)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(264) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var a = new TextBlock { Text = left, FontWeight = FontWeights.SemiBold };
        var b = new TextBlock { Text = right, FontWeight = FontWeights.SemiBold };
        Grid.SetColumn(b, 1);
        grid.Children.Add(a);
        grid.Children.Add(b);
        parent.Children.Add(grid);
        parent.Children.Add(new Border { Height = 1, Background = Res("Line"), Margin = new Thickness(0, 6, 0, 0) });
    }

    CheckBox Check(Panel parent, string label, string? tip, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = label, Margin = new Thickness(0, 3, 0, 3), ToolTip = tip };
        box.Click += (_, _) => { set(box.IsChecked == true); Changed(); };
        _refreshers.Add(() => box.IsChecked = get());
        parent.Children.Add(box);
        return box;
    }

    /// <summary>One choice out of a few, each with its own explanation.</summary>
    void Option<T>(Panel parent, string group, string title, string description, T value, Func<T> get, Action<T> set)
    {
        var radio = new RadioButton
        {
            GroupName = group, Margin = new Thickness(0, 4, 0, 4),
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = title, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Foreground = Res("Dim") },
                },
            },
        };
        radio.Checked += (_, _) =>
        {
            if (_loading) return;
            set(value);
            Changed();
        };
        _refreshers.Add(() => radio.IsChecked = Equals(get(), value));
        parent.Children.Add(radio);
    }

    ComboBox Combo<T>(IEnumerable<(string Text, T Value)> items, Func<T> get, Action<T> set, double width = 260)
    {
        var box = new ComboBox { Width = width };
        foreach (var (text, value) in items) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem item) return;
            set((T)item.Tag!);
            Changed();
        };
        _refreshers.Add(() =>
        {
            T current = get();
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, current));
        });
        return box;
    }

    void SliderRow(Panel parent, string label, string? tip, double min, double max, Func<double> get, Action<double> set, Func<double, string> format)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Width = 260, VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock { Width = 90, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, _) =>
        {
            value.Text = format(slider.Value);
            if (_loading) return;
            set(slider.Value);
            Changed();
        };
        _refreshers.Add(() => { slider.Value = get(); value.Text = format(slider.Value); });
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(slider);
        panel.Children.Add(value);
        Row(parent, label, panel, tip);
    }

    static string Percent(double v) => $"{v * 100:0}%";

    // ---------------------------------------------------------------- tabs

    void BuildOutputPanel()
    {
        var root = OutputPanel;

        var games = Card(root, "What games see", "Choose the controller your real one pretends to be. Each connected controller gets its own emulated one.");
        Option(games, "pad", "Xbox 360 controller", "Works with nearly every game that supports a controller. The safe choice.",
            VirtualPadType.Xbox360, () => _profile.VirtualPad, v => _profile.VirtualPad = v);
        Option(games, "pad", "DualShock 4 controller", "For games that show PlayStation button prompts or need a PlayStation controller.",
            VirtualPadType.DualShock4, () => _profile.VirtualPad, v => _profile.VirtualPad = v);
        Option(games, "pad", "No emulated controller", "Use this with keyboard and mouse output below, for games with no controller support at all.",
            VirtualPadType.None, () => _profile.VirtualPad, v => _profile.VirtualPad = v);

        var kbm = Card(root, "Games with no controller support", "Turn controller buttons into key presses and a stick into the mouse. This can be used together with an emulated controller.");
        Check(kbm, "Send keyboard and mouse input", "The keys are set on the Keyboard & mouse tab.", () => _profile.KbmEnabled, v => _profile.KbmEnabled = v);

        var extra = Card(root, "Vibration");
        Check(extra, "Pass rumble from the game to my real controller", "Needs an emulated controller, since that is where the game sends rumble.",
            () => _profile.Rumble, v => _profile.Rumble = v);

        var prof = Card(root, "This profile", "Name it after the game or the setup it is for.");
        var name = new TextBox { Width = 320 };
        name.TextChanged += (_, _) =>
        {
            if (_loading || string.IsNullOrWhiteSpace(name.Text)) return;
            _profile.Name = name.Text.Trim();
            Changed();
        };
        name.LostFocus += (_, _) =>
        {
            // The profile list shows names, so it has to be told when one changes.
            _loading = true;
            name.Text = _profile.Name;
            ProfileBox.Items.Refresh();
            ProfileBox.SelectedItem = _profile;
            _loading = false;
        };
        _refreshers.Add(() => name.Text = _profile.Name);
        Row(prof, "Profile name", name);

        var apps = new TextBox { Width = 320 };
        apps.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _profile.Apps = apps.Text;
            Changed();
        };
        _refreshers.Add(() => apps.Text = _profile.Apps);
        Row(prof, "Switch to it automatically for", apps,
            "When one of these programs comes to the front, Blunt DSX switches to this profile by itself.");
        Note(prof, "Program names separated by commas, as shown in Task Manager, for example: eldenring, GTA5. Leave empty to switch by hand only.");
    }

    void BuildPadPanel()
    {
        var root = PadPanel;
        Banner(root, "This profile has no emulated controller, so the layout below is not used.",
            () => _profile.VirtualPad == VirtualPadType.None, "Emulate Xbox 360", () => _profile.VirtualPad = VirtualPadType.Xbox360);

        var card = Card(root, "Button layout", "Pick what each control on your real controller presses on the emulated one. Hold a button on your controller to see its row light up.");
        MapHeader(card, "On your controller", "Presses on the emulated controller");

        var targets = new List<(string, PadInput?)> { ("Nothing", null) };
        targets.AddRange(PadInputs.Targets.Select(t => (PadInputs.Label(t), (PadInput?)t)));

        foreach (var (title, inputs) in ButtonGroups)
        {
            Sub(card, title);
            foreach (var input in inputs)
            {
                PadInput src = input;
                MapRow(card, src, Combo(targets, () => _profile.TargetFor(src), v =>
                {
                    // Only store what differs from the standard layout.
                    bool isDefault = Array.IndexOf(PadInputs.Targets, src) >= 0 ? v == src : v == null;
                    if (isDefault) _profile.PadMap.Remove(src); else _profile.PadMap[src] = v;
                }));
            }
        }

        Sub(card, "STICKS");
        Check(card, "Swap the left and right sticks", "The left stick acts as the right stick and the other way round.",
            () => _profile.SwapSticks, v => _profile.SwapSticks = v);

        var reset = new Button
        {
            Content = "Reset to the standard layout", Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Every button presses the same button again, and the sticks are un-swapped",
        };
        reset.Click += (_, _) =>
        {
            _profile.PadMap.Clear();
            _profile.SwapSticks = false;
            LoadProfile();
            Changed();
        };
        card.Children.Add(reset);
    }

    void BuildKbmPanel()
    {
        var root = KbmPanel;
        Banner(root, "Keyboard and mouse output is turned off for this profile, so nothing below is sent.",
            () => !_profile.KbmEnabled, "Turn it on", () => _profile.KbmEnabled = true);

        (string, StickMode)[] modes =
        [
            ("Press keys (set below)", StickMode.Keys), ("Move the mouse pointer", StickMode.Mouse),
            ("Scroll up and down", StickMode.Scroll), ("Do nothing", StickMode.Off),
        ];

        void StickCard(string title, string description, Func<StickMode> get, Action<StickMode> set, PadInput[] directions)
        {
            var card = Card(root, title, description);
            Row(card, "This stick will", Combo(modes, get, set));
            var keys = new StackPanel();
            foreach (var d in directions) MapRow(keys, d, BindControl(d));
            card.Children.Add(keys);
            _dependents.Add(() =>
            {
                bool on = get() == StickMode.Keys;
                keys.IsEnabled = on;
                keys.Opacity = on ? 1 : 0.4;
            });
        }

        StickCard("Left stick", "Usually movement: W, A, S and D.", () => _profile.LeftStickMode, v => _profile.LeftStickMode = v,
            [PadInput.LSUp, PadInput.LSDown, PadInput.LSLeft, PadInput.LSRight]);
        StickCard("Right stick", "Usually the camera: moving the mouse.", () => _profile.RightStickMode, v => _profile.RightStickMode = v,
            [PadInput.RSUp, PadInput.RSDown, PadInput.RSLeft, PadInput.RSRight]);

        var speed = Card(root, "Mouse and scroll speed", "Applies to any stick set to move the mouse or scroll.");
        SliderRow(speed, "Pointer speed", "How fast the pointer moves with the stick pushed all the way.", 200, 4000,
            () => _profile.MouseSpeed, v => _profile.MouseSpeed = v, v => $"{v:0} px/s");
        SliderRow(speed, "Fine control", "Higher values make small stick movements slower, for careful aiming. 1.0 is a straight line.", 1, 3,
            () => _profile.MouseCurve, v => _profile.MouseCurve = v, v => $"{v:0.0}");
        SliderRow(speed, "Scroll speed", "Wheel steps per second with the stick pushed all the way.", 2, 40,
            () => _profile.ScrollSpeed, v => _profile.ScrollSpeed = v, v => $"{v:0} steps/s");

        var card2 = Card(root, "Buttons", "Click a binding to change it. Hold a button on your controller to see its row light up.");
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var defaults = new Button { Content = "Load the standard WASD + mouse layout", ToolTip = "Replaces every binding on this tab with a common first/third-person layout" };
        defaults.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Replace all key bindings in this profile with the standard layout?", "Blunt DSX",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            _profile.KbmMap = Profile.DefaultKbm();
            _profile.LeftStickMode = StickMode.Keys;
            _profile.RightStickMode = StickMode.Mouse;
            LoadProfile();
            Changed();
        };
        var clear = new Button { Content = "Clear all bindings", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Removes every key and mouse binding in this profile" };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Remove every key binding in this profile?", "Blunt DSX",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            _profile.KbmMap.Clear();
            LoadProfile();
            Changed();
        };
        tools.Children.Add(defaults);
        tools.Children.Add(clear);
        card2.Children.Add(tools);
        MapHeader(card2, "On your controller", "Presses this key or mouse button");

        foreach (var (title, inputs) in ButtonGroups)
        {
            Sub(card2, title);
            foreach (var input in inputs) MapRow(card2, input, BindControl(input));
        }
    }

    static string BindText(Bind b) => b.Kind == BindKind.None ? "Not set" : b.ToString();

    /// <summary>The button showing a control's key binding, plus a small button that clears it.</summary>
    FrameworkElement BindControl(PadInput src)
    {
        var bind = new Button { Width = 200, HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = "Click to choose a key, mouse button or wheel direction" };
        var clear = new Button
        {
            Content = "\uE711", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(8, 7, 8, 7), ToolTip = "Remove this binding",
        };
        void Show()
        {
            Bind b = _profile.BindFor(src);
            bind.Content = BindText(b);
            bind.Opacity = b.Kind == BindKind.None ? 0.6 : 1;
            clear.Visibility = b.Kind == BindKind.None ? Visibility.Hidden : Visibility.Visible;
        }
        bind.Click += (_, _) =>
        {
            var dialog = new BindDialog(this, PadInputs.Label(src), _profile.BindFor(src));
            if (dialog.ShowDialog() != true) return;
            _profile.KbmMap[src] = dialog.Result;
            Show();
            Changed();
        };
        clear.Click += (_, _) =>
        {
            _profile.KbmMap.Remove(src);
            Show();
            Changed();
        };
        _refreshers.Add(Show);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { bind, clear } };
    }

    void BuildSticksPanel()
    {
        var root = SticksPanel;
        var dead = Card(root, "Deadzones", "The small area around the centre that is ignored. Raise it if the camera or character drifts when you are not touching the stick.");
        SliderRow(dead, "Left stick", null, 0, 0.5, () => _profile.LeftDeadzone, v => _profile.LeftDeadzone = v, Percent);
        SliderRow(dead, "Right stick", null, 0, 0.5, () => _profile.RightDeadzone, v => _profile.RightDeadzone = v, Percent);
        SliderRow(dead, "Triggers", "Raise it if a trigger registers without being touched.", 0, 0.5,
            () => _profile.TriggerDeadzone, v => _profile.TriggerDeadzone = v, Percent);

        var dir = Card(root, "Direction");
        Check(dir, "Invert left stick up/down", "Pushing up acts as down.", () => _profile.InvertLeftY, v => _profile.InvertLeftY = v);
        Check(dir, "Invert right stick up/down", "Pushing up looks down, as in flight controls.", () => _profile.InvertRightY, v => _profile.InvertRightY = v);

        var press = Card(root, "Press point", "When a stick or trigger is used as a button or a key, this is how far it has to travel before it counts as pressed.");
        SliderRow(press, "Counts as pressed at", null, 0.1, 0.95, () => _profile.PressThreshold, v => _profile.PressThreshold = v, Percent);
    }

    void BuildFeedbackPanel()
    {
        var root = FeedbackPanel;
        var light = Card(root, "Lightbar colour", "For DualSense, DualShock 4 and other controllers with a colour light. Other controllers ignore it.");
        Check(light, "Set the lightbar to this colour while emulation is running", null, () => _profile.LightbarEnabled, v => _profile.LightbarEnabled = v);

        var swatch = new Border { Width = 260, Height = 20, CornerRadius = new CornerRadius(4), BorderBrush = Res("Line"), BorderThickness = new Thickness(1) };
        void Paint() => swatch.Background = new SolidColorBrush(Color.FromRgb(_profile.LightR, _profile.LightG, _profile.LightB));
        Row(light, "Preview", swatch);
        SliderRow(light, "Red", null, 0, 255, () => _profile.LightR, v => { _profile.LightR = (byte)v; Paint(); }, v => $"{v:0}");
        SliderRow(light, "Green", null, 0, 255, () => _profile.LightG, v => { _profile.LightG = (byte)v; Paint(); }, v => $"{v:0}");
        SliderRow(light, "Blue", null, 0, 255, () => _profile.LightB, v => { _profile.LightB = (byte)v; Paint(); }, v => $"{v:0}");
        _refreshers.Add(Paint);

        var trig = Card(root, "Adaptive triggers", "DualSense only. Changes how the triggers feel while emulation is running; they go back to normal when you stop.");
        (string, TriggerEffect)[] effects =
        [
            ("Normal (no effect)", TriggerEffect.Off), ("Soft resistance", TriggerEffect.Soft),
            ("Medium resistance", TriggerEffect.Medium), ("Hard resistance", TriggerEffect.Hard),
            ("Weapon (click-through point)", TriggerEffect.WeaponBreak), ("Pulse (vibrating)", TriggerEffect.Pulse),
        ];
        Row(trig, "Left trigger (L2)", Combo(effects, () => _profile.LeftTrigger, v => _profile.LeftTrigger = v));
        Row(trig, "Right trigger (R2)", Combo(effects, () => _profile.RightTrigger, v => _profile.RightTrigger = v));
    }

    // ---------------------------------------------------------------- live view

    void RefreshLive()
    {
        DeviceView[] views = _engine.Devices;

        foreach (uint id in _cards.Keys.Where(id => !views.Any(v => v.Id == id)).ToList())
        {
            DeviceList.Children.Remove(_cards[id].Root);
            _cards.Remove(id);
        }
        var held = new PadState();
        foreach (var v in views)
        {
            if (!_cards.TryGetValue(v.Id, out var card))
            {
                card = new DeviceCard();
                _cards[v.Id] = card;
                DeviceList.Children.Add(card.Root);
            }
            card.Update(v);

            held.Buttons |= v.State.Buttons;
            held.LT = Math.Max(held.LT, v.State.LT);
            held.RT = Math.Max(held.RT, v.State.RT);
            if (Math.Abs(v.State.LX) + Math.Abs(v.State.LY) > Math.Abs(held.LX) + Math.Abs(held.LY)) { held.LX = v.State.LX; held.LY = v.State.LY; }
            if (Math.Abs(v.State.RX) + Math.Abs(v.State.RY) > Math.Abs(held.RX) + Math.Abs(held.RY)) { held.RX = v.State.RX; held.RY = v.State.RY; }
        }
        NoDevices.Visibility = views.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        Brush lit = Res("Lit"), unlit = Res("Unlit");
        foreach (var (input, chip) in _live) chip.Background = held.Value(input) >= 0.5f ? lit : unlit;

        bool vigem = _engine.ViGEmAvailable;
        if (!vigem && _engine.ViGEmChecked && !_driverOffered && IsActive) OfferDriver();
        DriverButton.Visibility = vigem ? Visibility.Collapsed : Visibility.Visible;
        DriverDot.Fill = Res(vigem ? "Good" : "Warn");
        DriverTitle.Text = vigem ? "Controller driver ready" : "Controller driver missing";
        DriverText.Text = vigem
            ? "ViGEmBus is installed, so emulated Xbox and DualShock controllers are available."
            : "Emulated Xbox and DualShock controllers need the free ViGEmBus driver. Keyboard and mouse output works without it.";

        bool needsDriver = _profile.VirtualPad != VirtualPadType.None && !vigem;
        (string text, string colour) = !_running ? ("Stopped", "")
            : views.Length == 0 ? ("Running · waiting for a controller", "Warn")
            : needsDriver && !_profile.KbmEnabled ? ("Running · driver missing", "Warn")
            : ("Running", "Good");
        StateText.Text = text;
        StateDot.Fill = colour.Length == 0 ? Brushes.Gray : Res(colour);

        StatusText.Text = _saveError
            ?? (_engine.Status.StartsWith("Controller", StringComparison.Ordinal) && !_engine.Status.StartsWith("Controller driver") ? _engine.Status
            : !_running ? "Emulation is off. Press Start emulation to begin sending input to games."
            : needsDriver ? "This profile emulates a controller, which needs the ViGEmBus driver. Keyboard and mouse output still works."
            : views.Length == 0 ? "Waiting for a controller to be connected."
            : "Sending input to games. Keyboard and mouse output pauses while this window is in front.");
    }

    void UpdateSummary()
    {
        string pad = _profile.VirtualPad switch
        {
            VirtualPadType.Xbox360 => "an Xbox 360 controller",
            VirtualPadType.DualShock4 => "a DualShock 4 controller",
            _ => "",
        };
        ProfileSummary.Text =
            pad.Length > 0 && _profile.KbmEnabled ? $"Games see {pad}, plus keyboard and mouse input."
            : pad.Length > 0 ? $"Games see {pad}."
            : _profile.KbmEnabled ? "Games get keyboard and mouse input only."
            : "Nothing is sent to games yet. Choose an output on the Output tab.";
    }

    bool _driverBusy, _driverOffered;

    async void DriverButton_Click(object sender, RoutedEventArgs e) => await InstallDriver();

    /// <summary>Downloads and runs the driver installer, reporting progress on the button itself.</summary>
    async Task InstallDriver()
    {
        if (_driverBusy) return;
        _driverBusy = true;
        DriverButton.IsEnabled = false;
        try
        {
            await DriverInstaller.InstallAsync(text => Dispatcher.Invoke(() => DriverLabel.Text = text));
            // The engine re-checks for the driver every few seconds and the box turns green by itself.
        }
        catch (DriverInstallException ex)
        {
            if (MessageBox.Show(this, ex.Message + "\n\nOpen the driver's download page in your browser instead?", "Blunt DSX",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(DriverInstaller.ReleasesPage) { UseShellExecute = true }); }
                catch (Exception open) when (open is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    MessageBox.Show(this, "Could not open the browser. The driver is at:\n" + DriverInstaller.ReleasesPage, "Blunt DSX");
                }
            }
        }
        finally
        {
            _driverBusy = false;
            DriverButton.IsEnabled = true;
            DriverLabel.Text = "Download and install driver";
        }
    }

    /// <summary>Once, the first time the driver is found missing, offer to fetch it.</summary>
    async void OfferDriver()
    {
        _driverOffered = true;
        if (_settings.DriverOfferDeclined) return;
        var answer = MessageBox.Show(this,
            "Emulated Xbox and DualShock controllers need the free ViGEmBus driver, which is not installed yet.\n\n" +
            "Download and install it now? Windows will ask for permission once.", "Blunt DSX",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) await InstallDriver();
        else
        {
            // Do not nag on every start; the button in the corner stays available.
            _settings.DriverOfferDeclined = true;
            Save();
        }
    }

    // ---------------------------------------------------------------- auto profile switching

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    string _lastForeground = "";

    void AutoSwitch()
    {
        string name;
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) return;
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return;   // the window closed between the two calls
        }

        // Only react when the foreground program changes, so a manual choice is not immediately undone.
        if (name == _lastForeground) return;
        _lastForeground = name;

        var match = _profiles.FirstOrDefault(p => p.Apps
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(a => string.Equals(a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a, name, StringComparison.OrdinalIgnoreCase)));
        if (match != null && match != _profile) Select(match);
    }
}

/// <summary>Asks for the key, mouse button or wheel direction a controller input should press.</summary>
sealed class BindDialog : Window
{
    public Bind Result { get; private set; }

    public BindDialog(Window owner, string inputLabel, Bind current)
    {
        Owner = owner;
        Title = "Choose a binding";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        Brush dim = (Brush)Application.Current.Resources["Dim"];
        var area = new Border
        {
            Height = 120, Margin = new Thickness(0, 16, 0, 16), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand,
            Background = (Brush)Application.Current.Resources["Card"], BorderBrush = (Brush)Application.Current.Resources["Lit"], BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "Press any key now", FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "or click a mouse button / turn the wheel inside this box", Foreground = dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) },
                },
            },
        };
        area.MouseDown += (_, e) => Finish(new Bind(e.ChangedButton switch
        {
            MouseButton.Left => BindKind.MouseLeft,
            MouseButton.Right => BindKind.MouseRight,
            MouseButton.Middle => BindKind.MouseMiddle,
            MouseButton.XButton1 => BindKind.MouseX1,
            _ => BindKind.MouseX2,
        }));
        area.MouseWheel += (_, e) => Finish(new Bind(e.Delta > 0 ? BindKind.WheelUp : BindKind.WheelDown));

        // Not focusable, so Space and Enter reach the key capture instead of pressing Cancel.
        var cancel = new Button { Content = "Cancel", MinWidth = 90, Focusable = false, ToolTip = "Keep the current binding" };
        cancel.Click += (_, _) => DialogResult = false;

        Content = new StackPanel
        {
            Margin = new Thickness(24), Width = 400,
            Children =
            {
                new TextBlock { Text = "WHEN YOU PRESS", Style = (Style)Application.Current.Resources["SectionLabel"], Margin = new Thickness(0) },
                new TextBlock { Text = inputLabel, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) },
                new TextBlock { Text = "Currently: " + (current.Kind == BindKind.None ? "not set" : current.ToString()), Foreground = dim, Margin = new Thickness(0, 4, 0, 0) },
                area,
                new DockPanel
                {
                    LastChildFill = false,
                    Children = { cancel },
                },
            },
        };
        DockPanel.SetDock(cancel, Dock.Right);

        PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            Key key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk != 0) Finish(Bind.Key(vk));
        };
    }

    void Finish(Bind bind)
    {
        Result = bind;
        DialogResult = true;
    }
}

/// <summary>One controller in the left-hand list, with a live picture of its sticks, triggers and buttons.</summary>
sealed class DeviceCard
{
    public Border Root { get; }
    readonly TextBlock _name = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _info = new() { Foreground = (Brush)Application.Current.Resources["Dim"], Margin = new Thickness(0, 2, 0, 0) };
    readonly TextBlock _output = new() { TextWrapping = TextWrapping.Wrap };
    readonly Ellipse _outputDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 5, 8, 0), VerticalAlignment = VerticalAlignment.Top };
    readonly TranslateTransform _left = new(), _right = new();
    readonly ProgressBar _lt = Bar(), _rt = Bar();
    readonly Dictionary<PadInput, Border> _chips = [];
    static readonly Brush Lit = (Brush)Application.Current.Resources["Lit"];
    static readonly Brush Unlit = (Brush)Application.Current.Resources["Unlit"];
    static readonly Brush Good = (Brush)Application.Current.Resources["Good"];
    static readonly Style Label = (Style)Application.Current.Resources["SectionLabel"];

    static ProgressBar Bar() => new() { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, 4, 0, 0) };

    static StackPanel Side(string stick, string trigger, TranslateTransform move, ProgressBar bar) => new()
    {
        Children =
        {
            new TextBlock { Text = stick, Style = Label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) },
            new Grid
            {
                Width = 60, Height = 60,
                Children =
                {
                    new Ellipse { Stroke = Unlit, StrokeThickness = 2 },
                    new Ellipse { Width = 14, Height = 14, Fill = Lit, RenderTransform = move },
                },
            },
            new TextBlock { Text = trigger, Style = Label, Margin = new Thickness(0, 10, 0, 0) },
            bar,
        },
    };

    public DeviceCard()
    {
        var sticks = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        sticks.ColumnDefinitions.Add(new ColumnDefinition());
        sticks.ColumnDefinitions.Add(new ColumnDefinition());
        var leftSide = Side("LEFT STICK", "LEFT TRIGGER", _left, _lt);
        var rightSide = Side("RIGHT STICK", "RIGHT TRIGGER", _right, _rt);
        leftSide.Margin = new Thickness(0, 0, 8, 0);
        rightSide.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(rightSide, 1);
        sticks.Children.Add(leftSide);
        sticks.Children.Add(rightSide);

        var chips = new WrapPanel { Margin = new Thickness(0, 12, 0, -4) };
        foreach (var b in PadInputs.Buttons)
        {
            if (b is PadInput.LT or PadInput.RT) continue;   // shown as the bars under the sticks
            var chip = new Border
            {
                Background = Unlit, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 4, 4),
                ToolTip = PadInputs.Label(b),
                Child = new TextBlock { Text = PadInputs.ShortLabel(b), FontSize = 11 },
            };
            _chips[b] = chip;
            chips.Children.Add(chip);
        }

        var output = new DockPanel { Margin = new Thickness(0, 8, 0, 0), ToolTip = "What this controller is currently being turned into" };
        DockPanel.SetDock(_outputDot, Dock.Left);
        output.Children.Add(_outputDot);
        output.Children.Add(_output);

        Root = new Border
        {
            Style = (Style)Application.Current.Resources["CardBorder"], Margin = new Thickness(0, 0, 0, 10),
            Child = new StackPanel { Children = { _name, _info, output, sticks, chips } },
        };
    }

    public void Update(DeviceView v)
    {
        _name.Text = v.Name;
        _info.Text = v.Battery >= 0 ? $"{v.Kind} · battery {v.Battery}%" : v.Kind;
        bool active = v.Output is not ("Idle" or "No output");
        _output.Text = v.Output switch
        {
            "Idle" => "Not sending (emulation is stopped)",
            "No output" => "Not sending (no output available)",
            _ => "Acting as: " + v.Output,
        };
        _outputDot.Fill = active ? Good : Brushes.Gray;
        _left.X = v.State.LX * 22;
        _left.Y = -v.State.LY * 22;
        _right.X = v.State.RX * 22;
        _right.Y = -v.State.RY * 22;
        _lt.Value = v.State.LT;
        _rt.Value = v.State.RT;
        foreach (var (input, chip) in _chips) chip.Background = v.State.Down(input) ? Lit : Unlit;
    }
}
