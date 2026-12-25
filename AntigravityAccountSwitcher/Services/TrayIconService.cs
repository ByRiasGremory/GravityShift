using System.Runtime.InteropServices;
using AntigravityAccountSwitcher.Core.Models;
using AntigravityAccountSwitcher.Services.Interfaces;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace AntigravityAccountSwitcher.Services;

/// <summary>
/// Native Win32 System Tray (Shell_NotifyIconW) service with right-click account switching menu.
/// Requires zero third-party WinUI tray dependencies.
/// </summary>
public sealed class TrayIconService : ITrayIconService
{
    private const int WmUser = 0x0400;
    private const int WmTrayCallback = WmUser + 0x42;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int WmPowerBroadcast = 0x0218;
    private const int PbtApmResumeSuspend = 0x0007;
    private const int PbtApmResumeAutomatic = 0x0012;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;
    private const uint NotifyIconVersion4 = 4;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NifShowTip = 0x00000080;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint MfDisabled = 0x00000002;
    private const uint MfGrayed = 0x00000001;

    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmBottomAlign = 0x0020;

    private const uint CmdAccountBase = 1000;
    private const uint CmdRefreshQuotas = 2001;
    private const uint CmdOpenWindow = 2002;
    private const uint CmdExit = 2003;

    private const uint DeviceNotifyWindowHandle = 0x00000000;
    private static readonly UIntPtr SubclassId = new(0x47535452); // 'GSTR'

    private readonly ILocalizationService _loc;
    private readonly List<AccountProfile> _accounts = [];
    private bool _isDryRunMode = true;

    private IntPtr _hwnd;
    private IntPtr _hIconDefault;
    private IntPtr _hIconActive;
    private bool _ownsDefaultIcon;
    private bool _ownsActiveIcon;
    private bool _subclassInstalled;
    private IntPtr _powerNotifyHandle;
    private SubclassProcDelegate? _subclassProcDelegate;
    private bool _iconAdded;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? RefreshQuotasRequested;
    public event Action? ExitRequested;
    public event Action<Guid>? SwitchAccountRequested;
    public event Action? PowerResumed;

    public TrayIconService(ILocalizationService localizationService)
    {
        _loc = localizationService;
    }

    public void Initialize(Window window)
    {
        if (_hwnd != IntPtr.Zero)
            return;

        _hwnd = WindowNative.GetWindowHandle(window);
        if (_hwnd == IntPtr.Zero)
            return;

        var loadedDefault = LoadTrayIconFromFile("GravityShift.ico");
        if (loadedDefault != IntPtr.Zero)
        {
            _hIconDefault = loadedDefault;
            _ownsDefaultIcon = true;
        }
        else
        {
            _hIconDefault = LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION shared fallback
            _ownsDefaultIcon = false;
        }

        var loadedActive = LoadTrayIconFromFile("TrayActive.ico");
        if (loadedActive != IntPtr.Zero)
        {
            _hIconActive = loadedActive;
            _ownsActiveIcon = true;
        }
        else
        {
            _hIconActive = _hIconDefault;
            _ownsActiveIcon = false;
        }

        _subclassProcDelegate = SubclassWndProc;
        _subclassInstalled = SetWindowSubclass(_hwnd, _subclassProcDelegate, SubclassId, UIntPtr.Zero);

        // Register for Modern Standby (S0) + S3 suspend/resume notifications so WM_POWERBROADCAST fires on all laptops
        try
        {
            _powerNotifyHandle = RegisterSuspendResumeNotification(_hwnd, DeviceNotifyWindowHandle);
        }
        catch { /* non-fatal on unsupported builds */ }

        var data = CreateNotifyIconData();
        data.uFlags = NifMessage | NifIcon | NifTip | NifShowTip;
        data.uCallbackMessage = WmTrayCallback;
        data.hIcon = _hIconDefault;
        data.szTip = "GravityShift — Antigravity Account Switcher";

        if (Shell_NotifyIcon(NimAdd, ref data))
        {
            _iconAdded = true;
            data.uTimeoutOrVersion = NotifyIconVersion4;
            Shell_NotifyIcon(NimSetVersion, ref data);
        }
    }

    public void UpdateAccounts(IReadOnlyList<AccountProfile> accounts, bool isDryRunMode)
    {
        _accounts.Clear();
        _accounts.AddRange(accounts);
        _isDryRunMode = isDryRunMode;

        if (!_iconAdded || _hwnd == IntPtr.Zero)
            return;

        var active = _accounts.FirstOrDefault(a => a.Status == AccountStatus.Active);
        var tip = active is not null
            ? $"GravityShift: {active.Label} ({active.Quotas.OverallHealthPct:F0}%)"
            : "GravityShift — HBY Software";
        if (tip.Length > 120) tip = tip[..120];

        var data = CreateNotifyIconData();
        data.uFlags = NifIcon | NifTip | NifShowTip;
        data.hIcon = active is not null ? _hIconActive : _hIconDefault;
        data.szTip = tip;
        Shell_NotifyIcon(NimModify, ref data);
    }

    public void ShowBalloon(string title, string message)
    {
        if (!_iconAdded || _hwnd == IntPtr.Zero)
            return;

        var data = CreateNotifyIconData();
        data.uFlags = NifInfo;
        data.szInfoTitle = title.Length > 60 ? title[..60] : title;
        data.szInfo = message.Length > 250 ? message[..250] : message;
        data.dwInfoFlags = 1; // NIIF_INFO
        Shell_NotifyIcon(NimModify, ref data);
    }

    private IntPtr SubclassWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData)
    {
        try
        {
            if (msg == WmPowerBroadcast)
            {
                var powerEvent = (int)(wParam.ToInt64() & 0xFFFF);
                if (powerEvent is PbtApmResumeAutomatic or PbtApmResumeSuspend)
                {
                    PowerResumed?.Invoke();
                }
            }

            if (msg == WmTrayCallback)
            {
                var mouseEvent = (int)(lParam.ToInt64() & 0xFFFF);
                if (mouseEvent is WmLButtonUp or WmLButtonDblClk)
                {
                    OpenRequested?.Invoke();
                    return IntPtr.Zero;
                }

                if (mouseEvent is WmRButtonUp or WmContextMenu)
                {
                    ShowContextMenu();
                    return IntPtr.Zero;
                }
            }
        }
        catch { /* never allow managed exceptions to cross native WndProc boundary */ }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
            return;

        // Snapshot accounts before TrackPopupMenuEx's modal loop so background sync cannot shift indices
        var menuAccounts = _accounts.Take(25).ToList();

        try
        {
            var modeTag = _isDryRunMode ? "DRY-RUN" : "LIVE";
            AppendMenu(menu, MfString | MfDisabled | MfGrayed, 0, $"GravityShift — HBY Software [{modeTag}]");
            AppendMenu(menu, MfSeparator, 0, string.Empty);

            for (var i = 0; i < menuAccounts.Count; i++)
            {
                var acc = menuAccounts[i];
                var flags = MfString | (acc.Status == AccountStatus.Active ? MfChecked : 0);
                var text = $"{acc.Label} ({acc.Email}) — {acc.Quotas.OverallHealthPct:F0}%";
                AppendMenu(menu, flags, CmdAccountBase + (uint)i, text);
            }

            if (menuAccounts.Count > 0)
                AppendMenu(menu, MfSeparator, 0, string.Empty);

            AppendMenu(menu, MfString, CmdRefreshQuotas, _loc.Get("TrayRefreshQuotas"));
            AppendMenu(menu, MfString, CmdOpenWindow, _loc.Get("TrayOpenWindow"));
            AppendMenu(menu, MfSeparator, 0, string.Empty);
            AppendMenu(menu, MfString, CmdExit, _loc.Get("TrayExit"));

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);

            var cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton | TpmBottomAlign, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);

            if (cmd == CmdOpenWindow)
            {
                OpenRequested?.Invoke();
            }
            else if (cmd == CmdRefreshQuotas)
            {
                RefreshQuotasRequested?.Invoke();
            }
            else if (cmd == CmdExit)
            {
                ExitRequested?.Invoke();
            }
            else if (cmd >= CmdAccountBase && cmd < CmdAccountBase + menuAccounts.Count)
            {
                var idx = (int)(cmd - CmdAccountBase);
                SwitchAccountRequested?.Invoke(menuAccounts[idx].Id);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private NOTIFYICONDATA CreateNotifyIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private static IntPtr LoadTrayIconFromFile(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        if (File.Exists(path))
        {
            var icon = LoadImage(IntPtr.Zero, path, ImageIcon, 16, 16, LrLoadFromFile);
            if (icon != IntPtr.Zero)
                return icon;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (_powerNotifyHandle != IntPtr.Zero)
        {
            try { UnregisterSuspendResumeNotification(_powerNotifyHandle); } catch { /* ignore */ }
            _powerNotifyHandle = IntPtr.Zero;
        }

        if (_iconAdded && _hwnd != IntPtr.Zero)
        {
            var data = CreateNotifyIconData();
            Shell_NotifyIcon(NimDelete, ref data);
            _iconAdded = false;
        }

        if (_subclassInstalled && _subclassProcDelegate is not null && _hwnd != IntPtr.Zero)
        {
            RemoveWindowSubclass(_hwnd, _subclassProcDelegate, SubclassId);
            _subclassInstalled = false;
        }

        if (_ownsActiveIcon && _hIconActive != IntPtr.Zero)
            DestroyIcon(_hIconActive);
        if (_ownsDefaultIcon && _hIconDefault != IntPtr.Zero)
            DestroyIcon(_hIconDefault);

        _hIconActive = IntPtr.Zero;
        _hIconDefault = IntPtr.Zero;
        _ownsActiveIcon = false;
        _ownsDefaultIcon = false;
    }

    #region Win32 P/Invoke

    private delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProcDelegate pfnSubclass, UIntPtr uIdSubclass, UIntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProcDelegate pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterSuspendResumeNotification(IntPtr hRecipient, uint Flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterSuspendResumeNotification(IntPtr Handle);

    #endregion
}
