using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using MoonSharp.Interpreter;

namespace WindowSwitcher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, "WindowSwitcher_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew) return;

        Application.Run(new TrayApplicationContext());
    }
}

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4
}

public readonly record struct ChordStep(KeyModifiers Modifiers, Keys Key);

public record WindowTarget(
    string ProcessName,
    string TitlePart,
    string ExecutablePath = "",
    bool RunAsAdmin = false
);

public class ConfigManager
{
    public bool AutoStart { get; private set; } = false;
    public int TimeoutMs { get; private set; } = 500;
    public Dictionary<ChordStep, Dictionary<Keys, WindowTarget>> Chords { get; } = new();

    public void Load(string filePath)
    {
        if (!File.Exists(filePath))
            CreateDefaultConfig(filePath);

        var script = new Script();
        script.DoFile(filePath);

        var autoVal = script.Globals.Get("autostart");
        AutoStart = autoVal.Type == DataType.Boolean && autoVal.Boolean;

        var timeoutVal = script.Globals.Get("chord_timeout_ms");
        TimeoutMs = timeoutVal.Type == DataType.Number ? (int)timeoutVal.Number : 500;

        Chords.Clear();
        var table = script.Globals.Get("bindings").Table;
        if (table == null) return;

        foreach (var pair in table.Pairs)
        {
            if (pair.Key.Type != DataType.String || pair.Value.Type != DataType.Table) continue;

            if (!TryParseChord(pair.Key.String, out var firstStep, out var secondKey))
                continue;

            var subTable = pair.Value.Table;
            var proc = subTable.Get("process").String ?? string.Empty;
            var title = subTable.Get("title").String ?? string.Empty;
            var path = subTable.Get("path").String ?? string.Empty;
            var admin = subTable.Get("admin").Type == DataType.Boolean && subTable.Get("admin").Boolean;

            if (!Chords.TryGetValue(firstStep, out var secondMap))
            {
                secondMap = new Dictionary<Keys, WindowTarget>();
                Chords[firstStep] = secondMap;
            }

            secondMap[secondKey] = new WindowTarget(proc.Trim(), title.Trim(), path.Trim(), admin);
        }
    }

    private static bool TryParseChord(string raw, out ChordStep firstStep, out Keys secondKey)
    {
        firstStep = default;
        secondKey = Keys.None;

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;

        var firstTokens = parts[0].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mods = KeyModifiers.None;
        Keys firstKey = Keys.None;

        foreach (var token in firstTokens)
        {
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || token.Equals("Control", StringComparison.OrdinalIgnoreCase))
                mods |= KeyModifiers.Ctrl;
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                mods |= KeyModifiers.Alt;
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                mods |= KeyModifiers.Shift;
            else if (TryParseKeyToken(token, out var parsed))
                firstKey = parsed;
        }

        if (firstKey == Keys.None) return false;
        if (!TryParseKeyToken(parts[1], out secondKey)) return false;

        firstStep = new ChordStep(mods, firstKey);
        return true;
    }

    private static bool TryParseKeyToken(string token, out Keys key)
    {
        if (token.Length == 1 && char.IsDigit(token[0]))
            token = "D" + token;

        return Enum.TryParse(token, true, out key);
    }

    private static void CreateDefaultConfig(string filePath)
    {
        const string defaultLua = """
            autostart = false
            chord_timeout_ms = 500

            bindings = {
                ["Ctrl+A, S"] = {
                    process = "sublime_text",
                    title = "",
                    path = [[C:\Program Files\Sublime Text\sublime_text.exe]],
                    admin = false
                },
                ["Ctrl+D, C"] = {
                    process = "chrome",
                    title = ""
                }
            }
            """;
        File.WriteAllText(filePath, defaultLua);
    }

    public void Save(string filePath)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"autostart = {(AutoStart ? "true" : "false")}");
        sb.AppendLine($"chord_timeout_ms = {TimeoutMs}");
        sb.AppendLine();
        sb.AppendLine("bindings = {");

        foreach (var (firstStep, secondMap) in Chords)
        {
            string prefixStr = FormatStep(firstStep);
            foreach (var (secondKey, target) in secondMap)
            {
                string keyStr = FormatKey(secondKey);
                string chordName = $"{prefixStr}, {keyStr}";
                string adminStr = target.RunAsAdmin ? "true" : "false";

                sb.AppendLine($"    [\"{EscapeLua(chordName)}\"] = {{");
                sb.AppendLine($"        process = \"{EscapeLua(target.ProcessName)}\",");
                sb.AppendLine($"        title = \"{EscapeLua(target.TitlePart)}\",");
                sb.AppendLine($"        path = \"{EscapeLua(target.ExecutablePath)}\",");
                sb.AppendLine($"        admin = {adminStr}");
                sb.AppendLine("    },");
            }
        }

        sb.AppendLine("}");
        File.WriteAllText(filePath, sb.ToString());
    }

    public void UpdateSettings(bool autoStart, int timeoutMs)
    {
        AutoStart = autoStart;
        TimeoutMs = timeoutMs;
    }

    public static string FormatStep(ChordStep step)
    {
        var parts = new List<string>();
        if (step.Modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (step.Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (step.Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        parts.Add(FormatKey(step.Key));
        return string.Join("+", parts);
    }

    public static string FormatKey(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9)
            return ((int)(key - Keys.D0)).ToString();
        return key.ToString();
    }

    private static string EscapeLua(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");


}

public class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ConfigManager _config = new();
    private readonly KeyboardHook _hook = new();
    private readonly System.Windows.Forms.Timer _chordTimer = new();
    private readonly FileSystemWatcher _watcher;
    private readonly string _configPath;
    private readonly ToolStripMenuItem _autoStartItem;

    private ChordStep? _activeFirstStep;
    private Keys _swallowedSecondKey = Keys.None;
    private bool _prefixTimedOut;
    private bool _isSynthesizing;

    private SettingsForm? _settingsForm;
    public TrayApplicationContext()
    {
        string baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        _configPath = Path.Combine(baseDir, "config.lua");

        var uiContext = SynchronizationContext.Current;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Настроить горячие клавиши...", null, (_, _) => OpenGuiEditor());
        menu.Items.Add("Открыть config.lua", null, (_, _) => OpenConfigFile());
        menu.Items.Add("Перезагрузить конфиг", null, (_, _) => ReloadConfig(true));
        menu.Items.Add(new ToolStripSeparator());

        _autoStartItem = new ToolStripMenuItem("Запускать вместе с Windows")
        {
            Checked = AutoStartManager.IsEnabled()
        };
        _autoStartItem.Click += (_, _) => ToggleAutoStart();
        menu.Items.Add(_autoStartItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitApplication());

        baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        string iconPath = Path.Combine(baseDir, "app.ico");
        _trayIcon = new NotifyIcon
        {
            Icon = File.Exists(iconPath) ? new Icon(iconPath) : SystemIcons.Shield,
            Text = "Window Switcher",
            ContextMenuStrip = menu,
            Visible = true
        };
        // _trayIcon.DoubleClick += (_, _) => OpenConfigFile();

        _trayIcon.DoubleClick += (_, _) => OpenGuiEditor();

        ReloadConfig(showBalloon: false);

        _chordTimer.Tick += (_, _) => FlushPendingPrefix(fromTimer: true);

        _watcher = new FileSystemWatcher(AppContext.BaseDirectory, "config.lua")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
        };
        _watcher.Changed += (_, _) =>
        {
            Task.Delay(150).ContinueWith(_ =>
            {
                if (uiContext != null)
                    uiContext.Post(_ => ReloadConfig(true), null);
                else
                    ReloadConfig(true);
            });
        };

        _watcher.EnableRaisingEvents = true;

        _hook.KeyDown += OnGlobalKeyDown;
        _hook.KeyUp += OnGlobalKeyUp;
        _hook.Install();
    }

    private void FlushPendingPrefix(bool fromTimer = false)
    {
        if (!_activeFirstStep.HasValue) return;

        var prefix = _activeFirstStep.Value;
        ResetChordState();

        if (fromTimer)
            _prefixTimedOut = true;

        _isSynthesizing = true;
        try
        {
            KeySender.SendChord(prefix);
        }
        finally
        {
            _isSynthesizing = false;
        }
    }


    private bool OnGlobalKeyDown(Keys key, KeyModifiers modifiers)
    {
        if (_isSynthesizing || IsModifierKey(key))
            return false;

        if (_prefixTimedOut)
        {
            _prefixTimedOut = false;
            if (modifiers != KeyModifiers.None)
                return true; // Глушим случайную вторую клавишу (например, C после проброшенного Ctrl+A)
        }

        // Если клавиша уже зажата и идёт автоповтор после срабатывания аккорда — продолжаем глушить
        if (_swallowedSecondKey == key)
            return true;

        // Шаг 2: ждём вторую клавишу аккорда
        if (_activeFirstStep.HasValue)
        {
            var currentPrefix = _activeFirstStep.Value;

            // 1. Нажата вторая клавиша из config.lua (например, V при удержанном Ctrl) -> переключаем окно и глушим V
            if (_config.Chords.TryGetValue(currentPrefix, out var secondMap) &&
                secondMap.TryGetValue(key, out var target))
            {
                ResetChordState();
                _swallowedSecondKey = key; // Запоминаем, чтобы съесть её WM_KEYUP и автоповторы
                WindowActivator.Activate(target);
                return true;
            }

            // 2. Повтор префикса (Ctrl+A -> A или Ctrl+A -> Ctrl+A) -> сразу отдаём штатный Ctrl+A
            if (key == currentPrefix.Key)
            {
                _swallowedSecondKey = key;
                FlushPendingPrefix();
                return true;
            }

            // 3. Другая непривязанная клавиша -> отдаём отложенный префикс и пропускаем текущую клавишу
            FlushPendingPrefix();
            return false;
        }

        // Шаг 1: ловим префикс из config.lua
        var step = new ChordStep(modifiers, key);
        if (_config.Chords.ContainsKey(step))
        {
            _activeFirstStep = step;
            _chordTimer.Interval = _config.TimeoutMs;
            _chordTimer.Start();
            return true;
        }

        return false;
    }

    private void OnGlobalKeyUp(Keys key)
    {
        if (IsModifierKey(key))
            _prefixTimedOut = false;

        if (_isSynthesizing)
            return;

        // Если отпустили вторую клавишу аккорда (например, V) — снимаем блокировку,
        // но само событие отпускания в активное окно не пускаем (возврат true в хуке не нужен, V уже не нажата)
        if (_swallowedSecondKey == key)
        {
            _swallowedSecondKey = Keys.None;
            return;
        }

        if (!_activeFirstStep.HasValue)
            return;

        // Если отпустили модификатор, не нажав вторую клавишу -> сразу выполняем одиночный хоткей
        if (IsModifierKey(key))
        {
            FlushPendingPrefix();
        }
    }


    private static bool IsModifierKey(Keys key) => key is
        Keys.LControlKey or Keys.RControlKey or Keys.ControlKey or
        Keys.LShiftKey or Keys.RShiftKey or Keys.ShiftKey or
        Keys.LMenu or Keys.RMenu or Keys.Menu;

    private void ResetChordState()
    {
        _activeFirstStep = null;
        _chordTimer.Stop();
    }

    private void ReloadConfig(bool showBalloon)
    {
        try
        {
            _config.Load(_configPath);

            AutoStartManager.SetEnabled(_config.AutoStart);
            if (_autoStartItem != null)
                _autoStartItem.Checked = _config.AutoStart;

            if (showBalloon && _trayIcon != null)
            {
                int total = _config.Chords.Values.Sum(d => d.Count);
                _trayIcon.ShowBalloonTip(1500, "Window Switcher",
                    $"Конфиг обновлён. Активных комбинаций: {total}", ToolTipIcon.Info);
            }
}
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка в config.lua:\n{ex.Message}", "Window Switcher",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    private void ToggleAutoStart()
    {
        bool nextState = !_autoStartItem.Checked;
        AutoStartManager.SetEnabled(nextState);
        _autoStartItem.Checked = nextState;
    }
    private void OpenConfigFile()
    {
        Process.Start(new ProcessStartInfo(_configPath) { UseShellExecute = true });
    }
    private void ExitApplication()
    {
        _hook.Dispose();
        _watcher.Dispose();
        _chordTimer.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        Application.Exit();
    }

    private void OpenGuiEditor()
    {
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.Activate();
            return;
        }

        _settingsForm = new SettingsForm(_config, _configPath, () =>
        {
            ResetChordState();
            _swallowedSecondKey = Keys.None;
            ReloadConfig(true);
        });
        _settingsForm.Show();
    }



}
public static class AutoStartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "WindowSwitcher";
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
        return key?.GetValue(AppName) != null;
    }
    public static void SetEnabled(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
        if (key == null) return;
        if (enable)
        {
            string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
            key.SetValue(AppName, $"\"{exePath}\"");
        }
        else
        {
            key.DeleteValue(AppName, false);
        }
    }
}
public static class KeySender
{
    private const byte VK_CONTROL = 0x11;
    private const byte VK_MENU = 0x12;
    private const byte VK_SHIFT = 0x10;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
    public static void SendChord(ChordStep step)
    {
        bool physCtrl = (GetAsyncKeyState((int)Keys.ControlKey) & 0x8000) != 0;
        bool physAlt = (GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0;
        bool physShift = (GetAsyncKeyState((int)Keys.ShiftKey) & 0x8000) != 0;
        bool needCtrl = step.Modifiers.HasFlag(KeyModifiers.Ctrl) && !physCtrl;
        bool needAlt = step.Modifiers.HasFlag(KeyModifiers.Alt) && !physAlt;
        bool needShift = step.Modifiers.HasFlag(KeyModifiers.Shift) && !physShift;
        if (needCtrl) keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
        if (needAlt) keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
        if (needShift) keybd_event(VK_SHIFT, 0, 0, UIntPtr.Zero);
        keybd_event((byte)step.Key, 0, 0, UIntPtr.Zero);
        keybd_event((byte)step.Key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        if (needShift) keybd_event(VK_SHIFT, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        if (needAlt) keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        if (needCtrl) keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }
}
public static class WindowActivator
{
    private const int SW_RESTORE = 9;
    private const byte VK_MENU = 0x12;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public static void Activate(WindowTarget target)
    {
        var matches = Process.GetProcesses()
            .Where(p => p.MainWindowHandle != IntPtr.Zero)
            .Where(p =>
                (string.IsNullOrEmpty(target.ProcessName) ||
                 p.ProcessName.Equals(target.ProcessName, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(target.TitlePart) ||
                 p.MainWindowTitle.Contains(target.TitlePart, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Id)
            .ToList();

        if (matches.Count == 0)
        {
            LaunchApplication(target);
            return;
        }

        IntPtr foregroundHwnd = GetForegroundWindow();
        int currentIndex = matches.FindIndex(p => p.MainWindowHandle == foregroundHwnd);

        var nextMatch = currentIndex >= 0
            ? matches[(currentIndex + 1) % matches.Count]
            : matches[0];

        IntPtr targetHwnd = nextMatch.MainWindowHandle;

        if (IsIconic(targetHwnd))
        {
            ShowWindow(targetHwnd, SW_RESTORE);
        }

        // Трюк с Alt снимает запрет Windows на смену Z-order из фонового потока
        keybd_event(VK_MENU, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
        keybd_event(VK_MENU, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);

        // Эмулируем системное переключение как при Alt+Tab
        SwitchToThisWindow(targetHwnd, true);
        SetForegroundWindow(targetHwnd);
    }

    private static void LaunchApplication(WindowTarget target)
    {
        if (string.IsNullOrEmpty(target.ExecutablePath))
            return;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = target.ExecutablePath,
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(target.ExecutablePath) ?? string.Empty
            };

            if (target.RunAsAdmin)
                psi.Verb = "runas";

            Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Пользователь отклонил UAC или указан неверный путь
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось запустить {target.ExecutablePath}:\n{ex.Message}",
                "Window Switcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}


public sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    public event Func<Keys, KeyModifiers, bool>? KeyDown;
    public event Action<Keys>? KeyUp;
    public KeyboardHook()
    {
        _proc = HookCallback;
    }
    public void Install()
    {
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule!;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(curModule.ModuleName), 0);
    }
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int vkCode = Marshal.ReadInt32(lParam);
            Keys key = (Keys)vkCode;
            if (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN)
            {
                var mods = KeyModifiers.None;
                if ((GetAsyncKeyState((int)Keys.ControlKey) & 0x8000) != 0) mods |= KeyModifiers.Ctrl;
                if ((GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0) mods |= KeyModifiers.Alt;
                if ((GetAsyncKeyState((int)Keys.ShiftKey) & 0x8000) != 0) mods |= KeyModifiers.Shift;
                if (KeyDown != null && KeyDown.Invoke(key, mods))
                    return 1;
            }
            else if (wParam == WM_KEYUP || wParam == WM_SYSKEYUP)
            {
                KeyUp?.Invoke(key);
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }
    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}