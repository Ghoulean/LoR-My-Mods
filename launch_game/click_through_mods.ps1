<#
.SYNOPSIS
    Clicks through the two screens Library of Ruina shows when it starts with mods.

.DESCRIPTION
    Started with "-mod", the game first shows the "Mods" list (ModSelectionMenu.png) and, after OK is
    pressed and the mods load, usually an "Error Log" popup (ModSelectionMenu2.png). Both appear before
    any mod code runs, so nothing inside the game can dismiss them: this script does it with real OS
    mouse clicks.

    It finds the game window, then watches the window's pixels (captured from the window itself, so a
    window in front of the game doesn't hide them) for each screen and clicks its OK button.
    Each screen is recognised by two independent signals, so a screen that only looks similar is not
    clicked: the panel's gold left border (x=287 for Mods, x=167 for Error Log) and the "OK" text in the
    bottom-right corner (gold, or cyan when highlighted). Coordinates come from 1920x1080 screenshots
    and are scaled to the window's client area, so any 16:9 resolution works.

    The Error Log popup only appears when the mod loader reports something. If it hasn't appeared
    within -ErrorLogTimeoutSeconds after the Mods screen is dismissed, the script assumes there is none.

.PARAMETER Launch
    Start the game with mods first (runs launch_ruina.bat mods from this folder).

.PARAMETER ParkMouse
    When done, move the mouse to the lower-left corner of the monitor the game is on.

.PARAMETER TimeoutSeconds
    How long to wait for the game window and the Mods screen. Default 180.

.PARAMETER ErrorLogTimeoutSeconds
    How long to wait for the Error Log popup after the Mods screen is dismissed. Default 60.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File click_through_mods.ps1 -Launch -ParkMouse
#>
[CmdletBinding()]
param(
    [switch]$Launch,
    [switch]$ParkMouse,
    [int]$TimeoutSeconds = 180,
    [int]$ErrorLogTimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class RuinaClicker
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    const uint MOUSEEVENTF_LEFTDOWN = 0x02, MOUSEEVENTF_LEFTUP = 0x04, KEYEVENTF_KEYUP = 0x02;
    const byte VK_MENU = 0x12;
    const int SW_RESTORE = 9;
    const uint PW_CLIENTONLY = 0x1, PW_RENDERFULLCONTENT = 0x2, GA_ROOT = 2;

    // Reference resolution the coordinates below were measured at.
    const double RefW = 1920.0, RefH = 1080.0;

    // Screen-space rectangle of the window's client area, or Empty if the window is gone/minimised.
    public static Rectangle ClientBounds(IntPtr hWnd)
    {
        RECT r;
        if (hWnd == IntPtr.Zero || IsIconic(hWnd) || !GetClientRect(hWnd, out r)) { return Rectangle.Empty; }
        POINT p = new POINT();
        if (!ClientToScreen(hWnd, ref p)) { return Rectangle.Empty; }
        return new Rectangle(p.X, p.Y, r.Right - r.Left, r.Bottom - r.Top);
    }

    // Asks the window to draw itself rather than copying the screen, so it works while another window
    // (such as the terminal running this script) covers the game.
    public static Bitmap Capture(IntPtr hWnd, Rectangle b)
    {
        Bitmap bmp = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            PrintWindow(hWnd, hdc, PW_CLIENTONLY | PW_RENDERFULLCONTENT);
            g.ReleaseHdc(hdc);
        }
        return bmp;
    }

    static bool IsGold(int r, int g, int b, int t)
    {
        return r > t && g > t * 3 / 4 && r - b > 40;
    }

    // "OK" is gold, but cyan while the game thinks the cursor is over it (it keeps the last position it
    // saw, so after a click the next popup's OK can start out highlighted).
    static bool IsOkText(int r, int g, int b)
    {
        return IsGold(r, g, b, 170) || (g > 170 && b > 150 && g - r > 60);
    }

    // "OK" text pixels in a reference-space box. About 600 on the real screen, 0 elsewhere.
    static int CountGold(byte[] px, int stride, int w, int h, int x0, int y0, int x1, int y1)
    {
        int n = 0;
        int sx0 = (int)(x0 * w / RefW), sx1 = (int)(x1 * w / RefW);
        int sy0 = (int)(y0 * h / RefH), sy1 = (int)(y1 * h / RefH);
        for (int y = Math.Max(0, sy0); y < Math.Min(h, sy1); y++)
        {
            for (int x = Math.Max(0, sx0); x < Math.Min(w, sx1); x++)
            {
                int i = y * stride + x * 4;
                if (IsOkText(px[i + 2], px[i + 1], px[i])) { n++; }
            }
        }
        return n;
    }

    // Of 50 rows sampled down the panel's left side, how many have the gold border near reference x.
    static int BorderRows(byte[] px, int stride, int w, int h, int refX)
    {
        int rows = 0;
        int cx = (int)(refX * w / RefW);
        int span = Math.Max(3, (int)(6 * w / RefW));
        for (int ry = 300; ry < 800; ry += 10)
        {
            int y = (int)(ry * h / RefH);
            for (int x = Math.Max(0, cx - span); x <= Math.Min(w - 1, cx + span); x++)
            {
                int i = y * stride + x * 4;
                if (IsGold(px[i + 2], px[i + 1], px[i], 80)) { rows++; break; }
            }
        }
        return rows;
    }

    // Returns "Mods", "ErrorLog" or "" for the current window contents.
    public static string Detect(IntPtr hWnd)
    {
        Rectangle b = ClientBounds(hWnd);
        if (b.Width < 320 || b.Height < 180) { return ""; }
        using (Bitmap bmp = Capture(hWnd, b))
        {
            return DetectBitmap(bmp);
        }
    }

    // Separate from Detect so it can be checked against the saved screenshots.
    public static string DetectBitmap(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] px = new byte[data.Stride * h];
        Marshal.Copy(data.Scan0, px, 0, px.Length);
        bmp.UnlockBits(data);
        int s = data.Stride;

        if (BorderRows(px, s, w, h, 287) >= 40 && BorderRows(px, s, w, h, 167) <= 10
            && CountGold(px, s, w, h, 1405, 890, 1485, 945) >= 200)
        {
            return "Mods";
        }
        if (BorderRows(px, s, w, h, 167) >= 40 && BorderRows(px, s, w, h, 287) <= 10
            && CountGold(px, s, w, h, 1562, 845, 1645, 905) >= 200)
        {
            return "ErrorLog";
        }
        return "";
    }

    public static void Focus(IntPtr hWnd)
    {
        if (IsIconic(hWnd)) { ShowWindow(hWnd, SW_RESTORE); }
        // Windows refuses SetForegroundWindow from a background process unless it has just seen input;
        // a lone Alt press counts and does nothing in the game.
        keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        SetForegroundWindow(hWnd);
    }

    // Left-clicks a point given in reference (1920x1080) client coordinates. Returns false without
    // clicking if the game can't be brought to the front, so the click never lands in another window.
    public static bool ClickRef(IntPtr hWnd, int refX, int refY)
    {
        Rectangle b = ClientBounds(hWnd);
        POINT pt = new POINT();
        pt.X = b.X + (int)(refX * b.Width / RefW);
        pt.Y = b.Y + (int)(refY * b.Height / RefH);
        for (int i = 0; ; i++)
        {
            Focus(hWnd);
            System.Threading.Thread.Sleep(200);
            if (GetForegroundWindow() == hWnd && GetAncestor(WindowFromPoint(pt), GA_ROOT) == hWnd) { break; }
            if (i == 10) { return false; }
        }
        SetCursorPos(pt.X, pt.Y);
        // Unity samples the mouse once per frame: let it see the cursor arrive, then hold the button
        // down across a few frames so the press and the release land in different frames.
        System.Threading.Thread.Sleep(100);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(80);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        return true;
    }

    public static void MoveTo(int x, int y)
    {
        SetCursorPos(x, y);
    }
}
'@

# Without this, Windows scales coordinates on high-DPI displays and every click lands in the wrong place.
[void][RuinaClicker]::SetProcessDPIAware()

# Reference-space centres of each screen's OK button (see the screenshots in this folder).
$okButtons = @{
    'Mods'     = @(1445, 915)
    'ErrorLog' = @(1603, 873)
}

function Get-GameWindow
{
    $proc = Get-Process -Name 'LibraryOfRuina' -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
        Select-Object -First 1
    if ($proc) { return $proc.MainWindowHandle }
    return [IntPtr]::Zero
}

# Polls until the screen shows, clicks its OK, and retries until the screen is gone.
# Returns $true if it was dismissed, $false if it never appeared before the deadline.
function Close-ModScreen([string]$name, [int]$timeout)
{
    $deadline = (Get-Date).AddSeconds($timeout)
    while ((Get-Date) -lt $deadline)
    {
        $hwnd = Get-GameWindow
        if ($hwnd -eq [IntPtr]::Zero)
        {
            throw 'The game window closed.'
        }
        if ([RuinaClicker]::Detect($hwnd) -eq $name)
        {
            for ($attempt = 1; $attempt -le 5; $attempt++)
            {
                Write-Host "Clicking OK on the $name screen (attempt $attempt)..."
                if (-not [RuinaClicker]::ClickRef($hwnd, $okButtons[$name][0], $okButtons[$name][1]))
                {
                    Write-Warning 'Could not bring the game window to the front; not clicking.'
                }
                Start-Sleep -Milliseconds 1500
                if ([RuinaClicker]::Detect($hwnd) -ne $name)
                {
                    return $true
                }
            }
            throw "The $name screen is still showing after 5 clicks."
        }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

if ($Launch)
{
    & cmd.exe /c "`"$PSScriptRoot\launch_ruina.bat`" mods"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host 'Waiting for the game window...'
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
while ((Get-GameWindow) -eq [IntPtr]::Zero)
{
    if ((Get-Date) -gt $deadline)
    {
        Write-Error 'Library of Ruina did not start. Launch it with "launch_ruina.bat mods" (or pass -Launch).'
        exit 1
    }
    Start-Sleep -Milliseconds 500
}

$remaining = [int][Math]::Max(1, ($deadline - (Get-Date)).TotalSeconds)
if (-not (Close-ModScreen 'Mods' $remaining))
{
    Write-Error "The Mods screen did not appear within $TimeoutSeconds seconds. Was the game started with mods?"
    exit 1
}

Write-Host 'Waiting for the Error Log popup (it does not always appear)...'
if (Close-ModScreen 'ErrorLog' $ErrorLogTimeoutSeconds)
{
    Write-Host 'Dismissed the Error Log popup.'
}
else
{
    Write-Host "No Error Log popup within $ErrorLogTimeoutSeconds seconds; assuming there is none."
}

if ($ParkMouse)
{
    $screen = [System.Windows.Forms.Screen]::FromHandle((Get-GameWindow))
    [RuinaClicker]::MoveTo($screen.Bounds.Left, $screen.Bounds.Bottom - 1)
    Write-Host 'Moved the mouse to the lower-left corner.'
}

Write-Host 'Done.'
exit 0
