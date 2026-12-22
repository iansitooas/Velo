// Copyright 2026 The Velo Authors. All rights reserved.
// Hyper-Optimized Native Windows Shell for Velo Browser (Blink + V8 + Rust AVX2 FFI)
// Featuring Tomex "40MB RAM / Chromex Thorium" Optimizations:
// - Disabled Speculative Page Preloading (`Prerender2`, `NoStatePrefetch`, `NetworkPrediction`) & 0 spare background renderers
// - Disabled Per-Iframe Site Isolation Overhead (`--disable-site-isolation-trials`, `site-per-process` off, `--renderer-process-limit=4`)
// - Full Process-Tree RAM Trimming (`K32EmptyWorkingSet` on Velo.exe AND all Chromium child processes)
// - Secondary `<iframe>` Pruner + YouTube `#cinematics` Ambient Canvas Remover
// - Interactive Shield Popover Modes: [Pro / Extreme 0-Animation Mode], [YouTube Mobile Lite Mode], and [Purge RAM Now]
// - 30-second Non-Destructive Tab Freezer (NO 5-minute tab kill)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace VeloBrowser;

internal static class NativeWin32
{
    public const int WM_NCLBUTTONDOWN = 0x00A1;
    public const int HT_CAPTION = 0x0002;

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    public static void ForceForegroundWindow(nint handle)
    {
        try
        {
            ShowWindow(handle, 9); // SW_RESTORE if minimized
            nint fg = GetForegroundWindow();
            uint fgThread = GetWindowThreadProcessId(fg, out _);
            uint curThread = GetCurrentThreadId();
            if (fgThread != 0 && fgThread != curThread)
            {
                AttachThreadInput(curThread, fgThread, true);
                SetForegroundWindow(handle);
                AttachThreadInput(curThread, fgThread, false);
            }
            else
            {
                SetForegroundWindow(handle);
            }
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool K32EmptyWorkingSet(nint hProcess);

    public static void ApplyModernDarkFrame(nint handle, bool rounded)
    {
        try
        {
            int darkMode = 1;
            DwmSetWindowAttribute(handle, 20, ref darkMode, sizeof(int));
            int cornerPref = rounded ? 2 : 1;
            DwmSetWindowAttribute(handle, 33, ref cornerPref, sizeof(int));
        }
        catch
        {
            // Ignore on older builds
        }
    }

    // Trims unused pages from both Velo.exe AND all Chromium WebView2 child processes
    public static void TrimEntireBrowserTreeWorkingSet(bool compactGc = false)
    {
        try
        {
            if (compactGc)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            using Process proc = Process.GetCurrentProcess();
            K32EmptyWorkingSet(proc.Handle);

            foreach (Process child in Process.GetProcessesByName("msedgewebview2"))
            {
                using (child)
                {
                    try { K32EmptyWorkingSet(child.Handle); } catch { }
                }
            }
        }
        catch
        {
            // Ignore if restricted
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn, string? szDataDescr, nint pOptionalEntropy,
        nint pvReserved, nint pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn, nint ppszDataDescr, nint pOptionalEntropy,
        nint pvReserved, nint pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint hMem);

    public static byte[] ProtectDpapi(byte[] plain)
    {
        DATA_BLOB inBlob = default, outBlob = default;
        try
        {
            inBlob.cbData = plain.Length;
            inBlob.pbData = Marshal.AllocHGlobal(plain.Length);
            Marshal.Copy(plain, 0, inBlob.pbData, plain.Length);
            if (!CryptProtectData(ref inBlob, "VeloVault", nint.Zero, nint.Zero, nint.Zero, 1, out outBlob))
                return Array.Empty<byte>();
            byte[] res = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, res, 0, res.Length);
            return res;
        }
        finally
        {
            if (inBlob.pbData != nint.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static byte[] UnprotectDpapi(byte[] cipher)
    {
        DATA_BLOB inBlob = default, outBlob = default;
        try
        {
            inBlob.cbData = cipher.Length;
            inBlob.pbData = Marshal.AllocHGlobal(cipher.Length);
            Marshal.Copy(cipher, 0, inBlob.pbData, cipher.Length);
            if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, 1, out outBlob))
                return Array.Empty<byte>();
            byte[] res = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, res, 0, res.Length);
            return res;
        }
        finally
        {
            if (inBlob.pbData != nint.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
        }
    }
}

// Pre-allocated static GDI+ resources so OnPaint performs zero Font/Brush/Pen allocations
internal static class UiPalette
{
    public static readonly Font FontTitleBold = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);
    public static readonly Font FontRowRegular = new("Segoe UI", 9f, FontStyle.Regular);
    public static readonly Font FontRowBold = new("Segoe UI Semibold", 9f, FontStyle.Bold);
    public static readonly Font FontChip = new("Segoe UI Semibold", 8f, FontStyle.Regular);
    public static readonly Font FontFile = new("Segoe UI Semibold", 8.8f, FontStyle.Regular);
    public static readonly Font FontSub = new("Segoe UI", 7.8f, FontStyle.Regular);

    public static readonly SolidBrush BrushPopoverBg = new(Color.FromArgb(43, 42, 51));
    public static readonly SolidBrush BrushAddressBg = new(Color.FromArgb(28, 27, 34));
    public static readonly SolidBrush BrushTabActive = new(Color.FromArgb(66, 65, 77));
    public static readonly SolidBrush BrushTabHover = new(Color.FromArgb(43, 42, 51));
    public static readonly SolidBrush BrushTabIdle = new(Color.FromArgb(28, 27, 34));
    public static readonly SolidBrush BrushCloseHover = new(Color.FromArgb(88, 87, 102));
    public static readonly SolidBrush BrushFreezeDot = new(Color.FromArgb(56, 189, 248));
    public static readonly SolidBrush BrushActiveDot = new(Color.FromArgb(0, 221, 255));
    public static readonly SolidBrush BrushGoHover = new(Color.FromArgb(74, 73, 88));
    public static readonly SolidBrush BrushGoIdle = new(Color.FromArgb(43, 42, 51));
    public static readonly SolidBrush BrushRowHover = new(Color.FromArgb(66, 65, 77));
    public static readonly SolidBrush BrushRowIdle = new(Color.FromArgb(52, 51, 62));
    public static readonly SolidBrush BrushBarTrack = new(Color.FromArgb(28, 27, 34));
    public static readonly SolidBrush BrushBarDone = new(Color.FromArgb(110, 231, 183));
    public static readonly SolidBrush BrushBarError = new(Color.FromArgb(248, 113, 113));
    public static readonly SolidBrush BrushBarActive = new(Color.FromArgb(0, 221, 255));
    public static readonly SolidBrush BrushChipHover = new(Color.FromArgb(82, 81, 96));
    public static readonly SolidBrush BrushChipIdle = new(Color.FromArgb(56, 55, 66));
    public static readonly SolidBrush BrushChipActive = new(Color.FromArgb(34, 78, 72));

    public static readonly Pen PenPopoverBorder = new(Color.FromArgb(82, 82, 94), 1.1f);
    public static readonly Pen PenDivider = new(Color.FromArgb(62, 61, 72), 1f);
    public static readonly Pen PenTabBorderActive = new(Color.FromArgb(92, 91, 104), 1f);
    public static readonly Pen PenTabBorderHover = new(Color.FromArgb(58, 57, 68), 1f);
    public static readonly Pen PenTabBorderIdle = new(Color.FromArgb(0, 0, 0, 0), 1f);
    public static readonly Pen PenAddressFocus = new(Color.FromArgb(0, 221, 255), 1.7f);
    public static readonly Pen PenAddressIdle = new(Color.FromArgb(66, 65, 77), 1f);
    public static readonly Pen PenShieldEmerald = new(Color.FromArgb(110, 231, 183), 1.75f) { LineJoin = LineJoin.Round };
    public static readonly Pen PenLockEmerald = new(Color.FromArgb(110, 231, 183), 1.5f) { LineJoin = LineJoin.Round };
    public static readonly Pen PenSearchIcon = new(Color.FromArgb(148, 163, 194), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

    public static readonly SolidBrush BrushTextPrimary = new(Color.FromArgb(241, 245, 255));
    public static readonly SolidBrush BrushTextMuted = new(Color.FromArgb(164, 176, 200));
    public static readonly SolidBrush BrushTextSubtle = new(Color.FromArgb(136, 148, 172));
    public static readonly SolidBrush BrushTextEmerald = new(Color.FromArgb(110, 231, 183));
    public static readonly SolidBrush BrushTextSky = new(Color.FromArgb(56, 189, 248));
    public static readonly SolidBrush BrushTextIndigo = new(Color.FromArgb(165, 180, 252));
    public static readonly SolidBrush BrushTabShadow = new(Color.FromArgb(55, 0, 0, 0));
    public static readonly SolidBrush BrushBadgeBg = new(Color.FromArgb(34, 42, 60));
    public static readonly SolidBrush BrushDownloadGlow = new(Color.FromArgb(26, 0, 221, 255));
    public static readonly SolidBrush BrushShieldGlow = new(Color.FromArgb(24, 110, 231, 183));
    public static readonly SolidBrush BrushGoldStar = new(Color.FromArgb(250, 204, 21));
    public static readonly SolidBrush BrushToastBtn = new(Color.FromArgb(0, 221, 255));
    public static readonly SolidBrush BrushToastBtnHover = new(Color.FromArgb(64, 234, 255));
    public static readonly SolidBrush BrushDarkText = new(Color.FromArgb(22, 22, 28));

    public static readonly Pen PenTabSeparator = new(Color.FromArgb(45, 255, 255, 255), 1f);
    public static readonly Pen PenDownloadCyan = new(Color.FromArgb(0, 221, 255), 1.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    public static readonly Pen PenActionIcon = new(Color.FromArgb(196, 204, 224), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    public static readonly Pen PenCloseIdle = new(Color.FromArgb(148, 158, 180), 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    public static readonly Pen PenCloseHover = new(Color.White, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    public static readonly Pen PenSpeakerMuted = new(Color.FromArgb(248, 113, 113), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    public static readonly Pen PenSpeakerActive = new(Color.FromArgb(110, 231, 183), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    public static readonly Pen PenStarIdle = new(Color.FromArgb(132, 144, 168), 1.3f) { LineJoin = LineJoin.Round };
    public static readonly Pen PenStarHover = new(Color.White, 1.3f) { LineJoin = LineJoin.Round };
    public static readonly Pen PenArrowIdle = new(Color.FromArgb(180, 192, 220), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    public static readonly Pen PenArrowHover = new(Color.White, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    public static readonly StringFormat FormatLeftEllipsis = new()
    {
        Alignment = StringAlignment.Near,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap
    };

    public static readonly StringFormat FormatRight = new()
    {
        Alignment = StringAlignment.Far,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap
    };

    public static readonly StringFormat FormatCenter = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap
    };

    public static Color Blend(Color a, Color b, float t)
    {
        int r = (int)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255);
        int g = (int)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255);
        int bl = (int)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255);
        return Color.FromArgb(r, g, bl);
    }

    public static void ApplyTheme(Color baseColor)
    {
        Color header = Blend(baseColor, Color.Black, 0.34f);
        Color addressRecess = Blend(baseColor, Color.Black, 0.30f);
        Color activeTab = Blend(baseColor, Color.White, 0.11f);
        Color hoverTab = Blend(baseColor, Color.White, 0.04f);
        Color border = Blend(baseColor, Color.White, 0.18f);

        BrushPopoverBg.Color = baseColor;
        BrushAddressBg.Color = addressRecess;
        BrushTabActive.Color = activeTab;
        BrushTabHover.Color = hoverTab;
        BrushTabIdle.Color = header;
        BrushRowIdle.Color = Blend(baseColor, Color.White, 0.04f);
        BrushRowHover.Color = activeTab;
        PenTabBorderActive.Color = Blend(baseColor, Color.White, 0.22f);
        PenTabBorderHover.Color = Blend(baseColor, Color.White, 0.08f);
        PenTabBorderIdle.Color = Color.FromArgb(0, 0, 0, 0);
        PenAddressIdle.Color = border;
        PenPopoverBorder.Color = Blend(baseColor, Color.White, 0.20f);
    }
}

internal static class RustAdblockFfi
{
    [DllImport("velo_adblock_rs.dll", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern unsafe bool velo_adblock_should_block(
        byte* urlPtr, nuint urlLen,
        byte* hostPtr, nuint hostLen,
        byte* fpHostPtr, nuint fpHostLen,
        byte resourceType);

    [DllImport("velo_adblock_rs.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe byte* velo_adblock_get_cosmetic_css(out nuint outLen);

    // Extracts the hostname slice from an HTTP/HTTPS URL in ~3ns with 0 heap allocations
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<char> ExtractHostSpan(ReadOnlySpan<char> url)
    {
        int schemeIdx = url.IndexOf("://".AsSpan(), StringComparison.Ordinal);
        if (schemeIdx < 0) return ReadOnlySpan<char>.Empty;

        ReadOnlySpan<char> rest = url[(schemeIdx + 3)..];
        int endIdx = rest.IndexOfAny("/:?#".AsSpan());
        if (endIdx >= 0) rest = rest[..endIdx];

        int atIdx = rest.LastIndexOf('@');
        if (atIdx >= 0) rest = rest[(atIdx + 1)..];

        return rest;
    }

    // Zero-heap-allocation hot path using stackalloc spans
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe bool ShouldBlock(
        ReadOnlySpan<char> url,
        ReadOnlySpan<char> host,
        ReadOnlySpan<char> firstPartyHost,
        byte resourceType)
    {
        if (host.IsEmpty) return false;
        if (url.Length > 512) url = url[..512];
        if (host.Length > 253) host = host[..253];
        if (firstPartyHost.Length > 253) firstPartyHost = firstPartyHost[..253];

        Span<byte> urlBuf = stackalloc byte[1024];
        Span<byte> hostBuf = stackalloc byte[256];
        Span<byte> fpBuf = stackalloc byte[256];

        int uLen = Encoding.UTF8.GetBytes(url, urlBuf);
        int hLen = Encoding.UTF8.GetBytes(host, hostBuf);
        int fLen = firstPartyHost.IsEmpty ? 0 : Encoding.UTF8.GetBytes(firstPartyHost, fpBuf);

        fixed (byte* uPtr = urlBuf)
        fixed (byte* hPtr = hostBuf)
        fixed (byte* fPtr = fpBuf)
        {
            return velo_adblock_should_block(
                uPtr, (nuint)uLen,
                hPtr, (nuint)hLen,
                fPtr, (nuint)fLen,
                resourceType);
        }
    }

    public static unsafe string GetEngineScriptlet()
    {
        byte* ptr = velo_adblock_get_cosmetic_css(out nuint len);
        if (ptr == null || len == 0) return string.Empty;
        return Encoding.UTF8.GetString(ptr, (int)len);
    }
}

internal static class UiGeometry
{
    public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        if (radius <= 0.5f || rect.Width <= 0 || rect.Height <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }
        if (d > rect.Width) d = rect.Width;
        if (d > rect.Height) d = rect.Height;

        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    public static Region CreateRoundedRegion(RectangleF bounds, float radius)
    {
        using GraphicsPath path = CreateRoundedRect(bounds, radius);
        return new Region(path);
    }
}

internal enum VectorIconKind
{
    Back,
    Forward,
    Reload,
    Home,
    Menu,
    Plus,
    Downloads,
    Shield,
    Minimize,
    Maximize,
    Restore,
    CloseWindow
}

// Custom anti-aliased rounded button with cached GraphicsPath and crisp vector icons
internal sealed class VectorIconButton : Control
{
    private bool _hovered;
    private bool _pressed;
    private GraphicsPath? _cachedPath;

    public VectorIconKind IconKind { get; set; }
    public bool IsActiveToggle { get; set; }
    public bool HasActiveBadge { get; set; }
    public float CornerRadius { get; set; } = 10f;
    public Color NormalBg { get; set; } = Color.Transparent;
    public Color HoverBg { get; set; } = Color.FromArgb(34, 40, 54);
    public Color PressBg { get; set; } = Color.FromArgb(46, 54, 72);
    public Color IconColor { get; set; } = Color.FromArgb(226, 232, 244);
    public Color DisabledIconColor { get; set; } = Color.FromArgb(88, 96, 114);

    public VectorIconButton(VectorIconKind kind, int width = 34, int height = 32)
    {
        IconKind = kind;
        Size = new Size(width, height);
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedPath?.Dispose();
        _cachedPath = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cachedPath?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        Color bg = !Enabled ? NormalBg : (_pressed || IsActiveToggle ? PressBg : (_hovered ? HoverBg : NormalBg));
        if (bg.A > 0)
        {
            _cachedPath ??= UiGeometry.CreateRoundedRect(new RectangleF(1f, 1f, Width - 2f, Height - 2f), CornerRadius);
            using var brush = new SolidBrush(bg);
            g.FillPath(brush, _cachedPath);

            if (IconKind == VectorIconKind.Shield || IconKind == VectorIconKind.Downloads)
            {
                Color borderCol = IsActiveToggle
                    ? (IconKind == VectorIconKind.Shield ? Color.FromArgb(110, 231, 183) : Color.FromArgb(56, 189, 248))
                    : Color.FromArgb(36, 44, 60);
                using var borderPen = new Pen(borderCol, 1f);
                g.DrawPath(borderPen, _cachedPath);
            }
        }

        Color fg = Enabled ? IconColor : DisabledIconColor;
        if (_hovered && IconKind == VectorIconKind.CloseWindow)
        {
            fg = Color.White;
        }

        using var pen = new Pen(fg, 1.85f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        float cx = Width / 2f;
        float cy = Height / 2f;

        switch (IconKind)
        {
            case VectorIconKind.Back:
                g.DrawLine(pen, cx + 5f, cy, cx - 5f, cy);
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 1f, cy - 4.5f),
                    new PointF(cx - 5.5f, cy),
                    new PointF(cx - 1f, cy + 4.5f)
                });
                break;

            case VectorIconKind.Forward:
                g.DrawLine(pen, cx - 5f, cy, cx + 5f, cy);
                g.DrawLines(pen, new[]
                {
                    new PointF(cx + 1f, cy - 4.5f),
                    new PointF(cx + 5.5f, cy),
                    new PointF(cx + 1f, cy + 4.5f)
                });
                break;

            case VectorIconKind.Reload:
                g.DrawArc(pen, cx - 5.5f, cy - 5.5f, 11f, 11f, 35f, 290f);
                g.DrawLines(pen, new[]
                {
                    new PointF(cx + 2.2f, cy - 6.2f),
                    new PointF(cx + 5.8f, cy - 3.0f),
                    new PointF(cx + 1.5f, cy - 2.2f)
                });
                break;

            case VectorIconKind.Plus:
                g.DrawLine(pen, cx - 4.5f, cy, cx + 4.5f, cy);
                g.DrawLine(pen, cx, cy - 4.5f, cx, cy + 4.5f);
                break;

            case VectorIconKind.Home:
                using (var hPen = new Pen(fg, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(hPen, new[] { new PointF(cx - 6.5f, cy - 0.5f), new PointF(cx, cy - 6.5f), new PointF(cx + 6.5f, cy - 0.5f) });
                    g.DrawLines(hPen, new[] { new PointF(cx - 4.8f, cy - 1.5f), new PointF(cx - 4.8f, cy + 5.8f), new PointF(cx + 4.8f, cy + 5.8f), new PointF(cx + 4.8f, cy - 1.5f) });
                }
                break;

            case VectorIconKind.Menu:
                using (var dotBrush = new SolidBrush(fg))
                {
                    g.FillEllipse(dotBrush, cx - 1.6f, cy - 6.2f, 3.2f, 3.2f);
                    g.FillEllipse(dotBrush, cx - 1.6f, cy - 1.6f, 3.2f, 3.2f);
                    g.FillEllipse(dotBrush, cx - 1.6f, cy + 3.0f, 3.2f, 3.2f);
                }
                break;

            case VectorIconKind.Downloads:
                Color dlColor = HasActiveBadge ? Color.FromArgb(56, 189, 248) : Color.FromArgb(216, 226, 246);
                using (var dlPen = new Pen(dlColor, 1.75f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                })
                {
                    g.DrawLine(dlPen, cx, cy - 6.2f, cx, cy + 2.5f);
                    g.DrawLines(dlPen, new[]
                    {
                        new PointF(cx - 3.8f, cy - 1.0f),
                        new PointF(cx, cy + 2.8f),
                        new PointF(cx + 3.8f, cy - 1.0f)
                    });
                    g.DrawLines(dlPen, new[]
                    {
                        new PointF(cx - 5.8f, cy + 3.2f),
                        new PointF(cx - 5.8f, cy + 6.0f),
                        new PointF(cx + 5.8f, cy + 6.0f),
                        new PointF(cx + 5.8f, cy + 3.2f)
                    });
                }
                if (HasActiveBadge)
                {
                    g.FillEllipse(UiPalette.BrushFreezeDot, Width - 10f, 5f, 5.5f, 5.5f);
                }
                break;

            case VectorIconKind.Shield:
                g.DrawPolygon(UiPalette.PenShieldEmerald, new[]
                {
                    new PointF(cx, cy - 6.8f),
                    new PointF(cx + 5.8f, cy - 4.4f),
                    new PointF(cx + 4.8f, cy + 2.6f),
                    new PointF(cx, cy + 7.0f),
                    new PointF(cx - 4.8f, cy + 2.6f),
                    new PointF(cx - 5.8f, cy - 4.4f)
                });
                if (HasActiveBadge)
                {
                    g.FillEllipse(UiPalette.BrushFreezeDot, Width - 10f, 5f, 5.5f, 5.5f);
                }
                break;

            case VectorIconKind.Minimize:
                g.DrawLine(pen, cx - 5f, cy, cx + 5f, cy);
                break;

            case VectorIconKind.Maximize:
                using (var thinPen = new Pen(fg, 1.5f) { LineJoin = LineJoin.Round })
                using (GraphicsPath box = UiGeometry.CreateRoundedRect(new RectangleF(cx - 4.5f, cy - 4.5f, 9f, 9f), 2f))
                {
                    g.DrawPath(thinPen, box);
                }
                break;

            case VectorIconKind.Restore:
                using (var thinPen = new Pen(fg, 1.4f) { LineJoin = LineJoin.Round })
                {
                    g.DrawRectangle(thinPen, cx - 4.5f, cy - 2.5f, 7f, 7f);
                    g.DrawLines(thinPen, new[]
                    {
                        new PointF(cx - 2.5f, cy - 2.5f),
                        new PointF(cx - 2.5f, cy - 4.5f),
                        new PointF(cx + 4.5f, cy - 4.5f),
                        new PointF(cx + 4.5f, cy + 2.5f),
                        new PointF(cx + 2.5f, cy + 2.5f)
                    });
                }
                break;

            case VectorIconKind.CloseWindow:
                g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                g.DrawLine(pen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                break;
        }
    }
}

internal sealed class VeloDownloadEntry
{
    public string FileName { get; set; } = string.Empty;
    public string ResultFilePath { get; set; } = string.Empty;
    public long BytesReceived { get; set; }
    public long TotalBytes { get; set; }
    public long LastPaintTick { get; set; }
    public long StartTick { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public CoreWebView2DownloadState State { get; set; } = CoreWebView2DownloadState.InProgress;
    public CoreWebView2DownloadOperation? Operation { get; set; }
}

internal sealed class SavedDownloadRecord
{
    public string FileName { get; set; } = string.Empty;
    public string ResultFilePath { get; set; } = string.Empty;
    public long BytesReceived { get; set; }
}

// Modern Floating Rounded Downloads Manager Popover (30 FPS throttled, persistent, live speed, zero GDI+ leaks)
internal sealed class VeloDownloadsPopover : Control
{
    private static readonly Font FontExtBadge = new("Segoe UI Semibold", 6.8f, FontStyle.Bold);
    private readonly List<VeloDownloadEntry> _entries = new();
    private GraphicsPath? _cachedCard;
    private int _hoveredIndex = -1;
    private bool _hoverActionBtn;
    private bool _hoverOpenFolderHeader;
    private bool _hoverClearHeader;
    private readonly bool _persistToDisk;
    private readonly System.Windows.Forms.Timer _syncTimer;

    public event Action? ActiveDownloadsStateChanged;

    private static string DownloadsHistoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "downloads.json");

    public VeloDownloadsPopover(bool persistToDisk = true)
    {
        _persistToDisk = persistToDisk;
        Size = new Size(384, 128);
        Visible = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = UiPalette.BrushPopoverBg.Color;
        _syncTimer = new System.Windows.Forms.Timer { Interval = 450 };
        _syncTimer.Tick += (_, _) => SyncActiveDownloads();
        if (_persistToDisk) LoadSavedDownloads();
    }

    private void SyncActiveDownloads()
    {
        bool anyActive = false;
        bool changed = false;
        foreach (var entry in _entries)
        {
            if (entry.State != CoreWebView2DownloadState.InProgress || entry.Operation == null)
                continue;
            try
            {
                var st = entry.Operation.State;
                long rec = entry.Operation.BytesReceived;
                long tot = (long)(entry.Operation.TotalBytesToReceive ?? 0);
                if (rec != entry.BytesReceived || (tot > 0 && tot != entry.TotalBytes) || st != entry.State)
                {
                    entry.BytesReceived = rec;
                    if (tot > 0) entry.TotalBytes = tot;
                    entry.State = st;
                    changed = true;
                }
                if (st != CoreWebView2DownloadState.InProgress)
                {
                    if (st == CoreWebView2DownloadState.Completed)
                    {
                        if (File.Exists(entry.ResultFilePath))
                        {
                            try { entry.BytesReceived = Math.Max(entry.BytesReceived, new FileInfo(entry.ResultFilePath).Length); } catch { }
                        }
                        if (entry.TotalBytes <= 0) entry.TotalBytes = entry.BytesReceived;
                        SaveCompletedDownloads();
                    }
                    entry.Operation = null;
                    entry.SpeedBytesPerSec = 0;
                    changed = true;
                }
                else
                {
                    anyActive = true;
                }
            }
            catch
            {
                entry.Operation = null;
                changed = true;
            }
        }
        if (!anyActive) _syncTimer.Stop();
        if (changed)
        {
            ActiveDownloadsStateChanged?.Invoke();
            if (Visible) Invalidate();
        }
    }

    public bool HasActiveDownloads => _entries.Any(e => e.State == CoreWebView2DownloadState.InProgress);

    private void LoadSavedDownloads()
    {
        try
        {
            if (!File.Exists(DownloadsHistoryPath)) return;
            var saved = JsonSerializer.Deserialize<List<SavedDownloadRecord>>(File.ReadAllText(DownloadsHistoryPath));
            if (saved == null) return;
            foreach (var rec in saved.Take(7))
            {
                if (string.IsNullOrWhiteSpace(rec.ResultFilePath)) continue;
                _entries.Add(new VeloDownloadEntry
                {
                    FileName = string.IsNullOrWhiteSpace(rec.FileName) ? Path.GetFileName(rec.ResultFilePath) : rec.FileName,
                    ResultFilePath = rec.ResultFilePath,
                    BytesReceived = rec.BytesReceived,
                    TotalBytes = rec.BytesReceived,
                    State = CoreWebView2DownloadState.Completed
                });
            }
            UpdateDynamicHeight();
        }
        catch { }
    }

    private void SaveCompletedDownloads()
    {
        if (!_persistToDisk) return;
        try
        {
            var records = _entries
                .Where(x => x.State == CoreWebView2DownloadState.Completed && !string.IsNullOrWhiteSpace(x.ResultFilePath))
                .Take(10)
                .Select(x => new SavedDownloadRecord
                {
                    FileName = x.FileName,
                    ResultFilePath = x.ResultFilePath,
                    BytesReceived = x.BytesReceived
                })
                .ToList();
            string? dir = Path.GetDirectoryName(DownloadsHistoryPath);
            if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(DownloadsHistoryPath, JsonSerializer.Serialize(records));
        }
        catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedCard?.Dispose();
        _cachedCard = null;
        Region?.Dispose();
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cachedCard?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    public void TrackDownload(CoreWebView2DownloadOperation op, string resultPath)
    {
        long nowTick = Environment.TickCount64;
        var entry = new VeloDownloadEntry
        {
            FileName = Path.GetFileName(resultPath),
            ResultFilePath = resultPath,
            BytesReceived = op.BytesReceived,
            TotalBytes = (long)(op.TotalBytesToReceive ?? 0),
            StartTick = nowTick,
            LastPaintTick = nowTick,
            State = op.State,
            Operation = op
        };

        _entries.Insert(0, entry);
        // Cap visible list to 7 items, never evicting active InProgress downloads
        while (_entries.Count > 7)
        {
            int removeIdx = _entries.FindLastIndex(x => x.State != CoreWebView2DownloadState.InProgress);
            if (removeIdx < 0) break;
            _entries.RemoveAt(removeIdx);
        }

        UpdateDynamicHeight();

        void SafeUi(Action action)
        {
            if (IsDisposed) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }

        op.BytesReceivedChanged += (_, _) =>
        {
            long received = op.BytesReceived;
            long total = (long)(op.TotalBytesToReceive ?? 0);
            long tick = Environment.TickCount64;
            double elapsedSec = Math.Max(0.15, (tick - entry.StartTick) / 1000.0);
            double speed = received / elapsedSec;

            SafeUi(() =>
            {
                if (entry.State != CoreWebView2DownloadState.InProgress) return;
                entry.BytesReceived = received;
                if (total > 0) entry.TotalBytes = total;
                entry.SpeedBytesPerSec = speed;
                if (Visible && tick - entry.LastPaintTick >= 50)
                {
                    entry.LastPaintTick = tick;
                    Invalidate();
                }
            });
        };

        op.StateChanged += (_, _) =>
        {
            CoreWebView2DownloadState st = op.State;
            long received = op.BytesReceived;
            long total = (long)(op.TotalBytesToReceive ?? 0);

            SafeUi(() =>
            {
                entry.State = st;
                entry.BytesReceived = Math.Max(received, entry.BytesReceived);
                if (total > 0) entry.TotalBytes = total;
                if (st != CoreWebView2DownloadState.InProgress)
                {
                    // Release COM reference immediately to free memory
                    entry.Operation = null;
                    entry.SpeedBytesPerSec = 0;
                    if (st == CoreWebView2DownloadState.Completed)
                    {
                        if (File.Exists(entry.ResultFilePath))
                        {
                            try { entry.BytesReceived = Math.Max(entry.BytesReceived, new FileInfo(entry.ResultFilePath).Length); } catch { }
                        }
                        if (entry.TotalBytes <= 0) entry.TotalBytes = entry.BytesReceived;
                        SaveCompletedDownloads();
                    }
                }
                ActiveDownloadsStateChanged?.Invoke();
                if (Visible) Invalidate();
            });
        };

        _syncTimer.Start();
        ActiveDownloadsStateChanged?.Invoke();
        Invalidate();
    }

    private void UpdateDynamicHeight()
    {
        int count = Math.Max(1, _entries.Count);
        int newH = _entries.Count == 0 ? 128 : 56 + count * 66 + 8;
        if (Height != newH)
        {
            Height = newH;
            _cachedCard?.Dispose();
            _cachedCard = null;
            Region?.Dispose();
            Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
        }
    }

    private Rectangle OpenFolderHeaderBounds => new(Width - 138, 12, 66, 24);
    private Rectangle ClearHeaderBounds => new(Width - 66, 12, 52, 24);
    private Rectangle GetRowBounds(int index) => new(14, 52 + index * 66, Width - 28, 58);
    private Rectangle GetRowActionBounds(int index) => new(Width - 48, 68 + index * 66, 26, 26);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool openHov = OpenFolderHeaderBounds.Contains(e.Location);
        bool clearHov = ClearHeaderBounds.Contains(e.Location);
        int rowHov = -1;
        bool actHov = false;

        for (int i = 0; i < _entries.Count; i++)
        {
            if (GetRowBounds(i).Contains(e.Location))
            {
                rowHov = i;
                actHov = GetRowActionBounds(i).Contains(e.Location);
                break;
            }
        }

        if (openHov != _hoverOpenFolderHeader || clearHov != _hoverClearHeader ||
            rowHov != _hoveredIndex || actHov != _hoverActionBtn)
        {
            _hoverOpenFolderHeader = openHov;
            _hoverClearHeader = clearHov;
            _hoveredIndex = rowHov;
            _hoverActionBtn = actHov;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverOpenFolderHeader = false;
        _hoverClearHeader = false;
        _hoveredIndex = -1;
        _hoverActionBtn = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        for (int i = 0; i < _entries.Count; i++)
        {
            if (!GetRowBounds(i).Contains(e.Location) || GetRowActionBounds(i).Contains(e.Location))
                continue;

            VeloDownloadEntry entry = _entries[i];
            if (entry.State == CoreWebView2DownloadState.Completed)
            {
                if (!File.Exists(entry.ResultFilePath))
                {
                    Invalidate();
                    return;
                }
                string ext = Path.GetExtension(entry.ResultFilePath).ToLowerInvariant();
                bool isExec = ext is ".exe" or ".msi" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".scr" or ".com";
                if (isExec)
                {
                    var res = MessageBox.Show(
                        $"¿Seguro que querés ejecutar el archivo descargado?\n\n{Path.GetFileName(entry.ResultFilePath)}",
                        "Velo Security — Confirmar ejecución",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);
                    if (res != DialogResult.Yes) return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(entry.ResultFilePath) { UseShellExecute = true });
                }
                catch { }
            }
            return;
        }
        base.OnMouseDoubleClick(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (OpenFolderHeaderBounds.Contains(e.Location))
        {
            OpenDownloadsFolder();
            return;
        }

        if (ClearHeaderBounds.Contains(e.Location))
        {
            _entries.RemoveAll(x => x.State != CoreWebView2DownloadState.InProgress);
            SaveCompletedDownloads();
            UpdateDynamicHeight();
            Invalidate();
            return;
        }

        for (int i = 0; i < _entries.Count; i++)
        {
            if (!GetRowBounds(i).Contains(e.Location)) continue;

            VeloDownloadEntry entry = _entries[i];
            if (GetRowActionBounds(i).Contains(e.Location))
            {
                if (entry.State == CoreWebView2DownloadState.InProgress)
                {
                    try { entry.Operation?.Cancel(); } catch { }
                    entry.Operation = null;
                    entry.State = CoreWebView2DownloadState.Interrupted;
                    ActiveDownloadsStateChanged?.Invoke();
                    Invalidate();
                }
                else if (File.Exists(entry.ResultFilePath))
                {
                    try
                    {
                        Process.Start("explorer.exe", $"/select,\"{entry.ResultFilePath}\"");
                    }
                    catch { }
                }
                return;
            }
            return;
        }

        base.OnMouseUp(e);
    }

    private static void OpenDownloadsFolder()
    {
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        if (Region == null) Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        float dx = 24f;
        float dy = 24f;
        g.FillEllipse(UiPalette.BrushDownloadGlow, dx - 12f, dy - 12f, 24f, 24f);
        g.DrawLine(UiPalette.PenDownloadCyan, dx, dy - 5.5f, dx, dy + 2.5f);
        g.DrawLines(UiPalette.PenDownloadCyan, new[] { new PointF(dx - 3.5f, dy - 0.8f), new PointF(dx, dy + 2.8f), new PointF(dx + 3.5f, dy - 0.8f) });
        g.DrawLine(UiPalette.PenDownloadCyan, dx - 5f, dy + 5.5f, dx + 5f, dy + 5.5f);

        g.DrawString("Descargas", UiPalette.FontTitleBold, UiPalette.BrushTextPrimary, new RectangleF(42, 12, 150, 24), UiPalette.FormatLeftEllipsis);

        DrawHeaderChip(g, OpenFolderHeaderBounds, "Carpeta", _hoverOpenFolderHeader, false);
        DrawHeaderChip(g, ClearHeaderBounds, "Limpiar", _hoverClearHeader, false);

        g.DrawLine(UiPalette.PenDivider, 14, 44, Width - 14, 44);

        if (_entries.Count == 0)
        {
            g.DrawString(
                "Sin descargas recientes · Ctrl+J",
                UiPalette.FontRowRegular,
                UiPalette.BrushTextSubtle,
                new RectangleF(0, 48, Width, Height - 52),
                UiPalette.FormatCenter);
            return;
        }

        for (int i = 0; i < _entries.Count; i++)
        {
            VeloDownloadEntry item = _entries[i];
            Rectangle rowRect = GetRowBounds(i);
            using GraphicsPath rowPath = UiGeometry.CreateRoundedRect(rowRect, 10f);

            g.FillPath(i == _hoveredIndex ? UiPalette.BrushRowHover : UiPalette.BrushRowIdle, rowPath);
            g.DrawPath(UiPalette.PenDivider, rowPath);

            string ext = Path.GetExtension(item.FileName).TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(ext)) ext = "FILE";
            if (ext.Length > 4) ext = ext[..4];

            var badgeRect = new RectangleF(rowRect.X + 10, rowRect.Y + 12, 34, 34);
            using (GraphicsPath bp = UiGeometry.CreateRoundedRect(badgeRect, 8f))
            {
                g.FillPath(UiPalette.BrushBadgeBg, bp);
            }
            SolidBrush extBrush = (ext == "EXE" || ext == "MSI")
                ? UiPalette.BrushTextSky
                : (item.State == CoreWebView2DownloadState.Completed ? UiPalette.BrushTextEmerald : UiPalette.BrushTextMuted);
            g.DrawString(ext, FontExtBadge, extBrush, badgeRect, UiPalette.FormatCenter);

            var nameRect = new RectangleF(rowRect.X + 52, rowRect.Y + 7, rowRect.Width - 92, 18);
            g.DrawString(item.FileName, UiPalette.FontFile, UiPalette.BrushTextPrimary, nameRect, UiPalette.FormatLeftEllipsis);

            var barBgRect = new RectangleF(rowRect.X + 52, rowRect.Y + 29, rowRect.Width - 94, 5f);
            using (GraphicsPath barBgPath = UiGeometry.CreateRoundedRect(barBgRect, 2.5f))
            {
                g.FillPath(UiPalette.BrushBarTrack, barBgPath);
            }

            bool fileMissing = item.State == CoreWebView2DownloadState.Completed && !File.Exists(item.ResultFilePath);
            float ratio = item.State == CoreWebView2DownloadState.Completed
                ? 1f
                : (item.TotalBytes > 0 ? Math.Clamp((float)item.BytesReceived / item.TotalBytes, 0.04f, 1f) : 0.35f);

            SolidBrush barBrush = fileMissing || item.State == CoreWebView2DownloadState.Interrupted
                ? UiPalette.BrushBarError
                : (item.State == CoreWebView2DownloadState.Completed ? UiPalette.BrushBarDone : UiPalette.BrushBarActive);

            var fillRect = new RectangleF(barBgRect.X, barBgRect.Y, Math.Max(6f, barBgRect.Width * ratio), barBgRect.Height);
            using (GraphicsPath fillPath = UiGeometry.CreateRoundedRect(fillRect, 2.5f))
            {
                g.FillPath(barBrush, fillPath);
            }

            string speedStr = item.SpeedBytesPerSec >= 1024 ? $" · {UiGeometry.FormatBytes((long)item.SpeedBytesPerSec)}/s" : "";
            string statusText = item.State switch
            {
                CoreWebView2DownloadState.Completed => fileMissing
                    ? "Archivo movido o eliminado"
                    : $"{UiGeometry.FormatBytes(item.BytesReceived)} · Doble clic para abrir",
                CoreWebView2DownloadState.Interrupted => "Cancelada / Interrumpida",
                _ => item.TotalBytes > 0
                    ? $"{UiGeometry.FormatBytes(item.BytesReceived)} / {UiGeometry.FormatBytes(item.TotalBytes)} ({(int)(ratio * 100)}%){speedStr}"
                    : $"{UiGeometry.FormatBytes(item.BytesReceived)}{speedStr}"
            };

            var subRect = new RectangleF(rowRect.X + 52, rowRect.Y + 37, rowRect.Width - 92, 16);
            g.DrawString(statusText, UiPalette.FontSub, UiPalette.BrushTextMuted, subRect, UiPalette.FormatLeftEllipsis);

            Rectangle actRect = GetRowActionBounds(i);
            if (i == _hoveredIndex && _hoverActionBtn)
            {
                g.FillEllipse(UiPalette.BrushCloseHover, actRect);
            }

            float acx = actRect.X + actRect.Width / 2f;
            float acy = actRect.Y + actRect.Height / 2f;

            if (item.State == CoreWebView2DownloadState.InProgress)
            {
                g.DrawLine(UiPalette.PenActionIcon, acx - 3.5f, acy - 3.5f, acx + 3.5f, acy + 3.5f);
                g.DrawLine(UiPalette.PenActionIcon, acx + 3.5f, acy - 3.5f, acx - 3.5f, acy + 3.5f);
            }
            else if (!fileMissing)
            {
                g.DrawRectangle(UiPalette.PenActionIcon, acx - 5f, acy - 3f, 10f, 7f);
                g.DrawLine(UiPalette.PenActionIcon, acx - 5f, acy - 4.5f, acx - 1f, acy - 4.5f);
            }
        }
    }

    internal static void DrawHeaderChip(Graphics g, Rectangle bounds, string text, bool hovered, bool activeToggle)
    {
        using GraphicsPath path = UiGeometry.CreateRoundedRect(bounds, 8f);
        SolidBrush bg = hovered ? UiPalette.BrushChipHover : (activeToggle ? UiPalette.BrushChipActive : UiPalette.BrushChipIdle);
        g.FillPath(bg, path);
        SolidBrush fg = activeToggle ? UiPalette.BrushTextEmerald : (hovered ? UiPalette.BrushTextPrimary : UiPalette.BrushTextMuted);
        g.DrawString(text, UiPalette.FontChip, fg, bounds, UiPalette.FormatCenter);
    }
}

// Modern 2x2 Metric Grid Shield Popover & Theme Customizer
internal sealed class VeloShieldPopover : Control
{
    private static readonly Color[] PresetColors =
    {
        Color.FromArgb(43, 42, 51),   // Firefox Proton Dark (Default)
        Color.FromArgb(24, 30, 48),   // Midnight Cobalt
        Color.FromArgb(38, 28, 58),   // Deep Amethyst
        Color.FromArgb(20, 42, 38),   // Forest Emerald
        Color.FromArgb(48, 22, 32),   // Dark Crimson
    };

    private static readonly Font FontTinyLabel = new("Segoe UI Semibold", 7.2f, FontStyle.Bold);
    private static readonly Font FontBigValue = new("Segoe UI Semibold", 12.5f, FontStyle.Bold);
    private static readonly Font FontBadge = new("Segoe UI Semibold", 7.5f, FontStyle.Bold);

    private GraphicsPath? _cachedCard;
    private int _hoverSwatch = -1;
    private bool _hoverDefaultBtn;
    private bool _hoverUpdateBtn;
    private bool _hoverIncognitoBtn;
    private bool _hoverImportBtn;
    private bool _hoverVaultBtn;

    public long BlockedCount { get; set; }
    public int FrozenTabsCount { get; set; }
    public long ShellRamMb { get; set; }
    public long BootMs { get; set; }
    public string AppVersionText { get; set; } = "v1.0.11";
    public string UpdateStatusText { get; set; } = "Check Updates";
    public bool UpdateAvailable { get; set; }
    public Color ActiveThemeColor { get; set; } = PresetColors[0];

    public event Action<Color>? ThemeColorSelected;
    public event Action? SetDefaultBrowserRequested;
    public event Action? UpdateActionRequested;
    public event Action? IncognitoRequested;
    public event Action? ImportDataRequested;
    public event Action? VaultRequested;

    public VeloShieldPopover()
    {
        Size = new Size(296, 386);
        Visible = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = UiPalette.BrushPopoverBg.Color;
    }

    private RectangleF GetSwatchBounds(int index) => new(20f + index * 44f, 192f, 26f, 26f);
    private Rectangle DefaultBtnBounds => new(16, 230, 108, 28);
    private Rectangle UpdateBtnBounds => new(132, 230, Width - 148, 28);
    private Rectangle IncognitoBtnBounds => new(16, 266, Width - 32, 30);
    private Rectangle ImportBtnBounds => new(16, 304, Width - 32, 30);
    private Rectangle VaultBtnBounds => new(16, 342, Width - 32, 30);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedCard?.Dispose();
        _cachedCard = null;
        Region?.Dispose();
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cachedCard?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hov = -1;
        for (int i = 0; i < 6; i++)
        {
            if (GetSwatchBounds(i).Contains(e.Location))
            {
                hov = i;
                break;
            }
        }
        bool defHov = DefaultBtnBounds.Contains(e.Location);
        bool updHov = UpdateBtnBounds.Contains(e.Location);
        bool incHov = IncognitoBtnBounds.Contains(e.Location);
        bool impHov = ImportBtnBounds.Contains(e.Location);
        bool vltHov = VaultBtnBounds.Contains(e.Location);
        if (hov != _hoverSwatch || defHov != _hoverDefaultBtn || updHov != _hoverUpdateBtn || incHov != _hoverIncognitoBtn || impHov != _hoverImportBtn || vltHov != _hoverVaultBtn)
        {
            _hoverSwatch = hov;
            _hoverDefaultBtn = defHov;
            _hoverUpdateBtn = updHov;
            _hoverIncognitoBtn = incHov;
            _hoverImportBtn = impHov;
            _hoverVaultBtn = vltHov;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverSwatch = -1;
        _hoverDefaultBtn = false;
        _hoverUpdateBtn = false;
        _hoverIncognitoBtn = false;
        _hoverImportBtn = false;
        _hoverVaultBtn = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (DefaultBtnBounds.Contains(e.Location))
        {
            SetDefaultBrowserRequested?.Invoke();
            return;
        }

        if (UpdateBtnBounds.Contains(e.Location))
        {
            UpdateActionRequested?.Invoke();
            return;
        }

        if (IncognitoBtnBounds.Contains(e.Location))
        {
            IncognitoRequested?.Invoke();
            return;
        }

        if (ImportBtnBounds.Contains(e.Location))
        {
            ImportDataRequested?.Invoke();
            return;
        }

        if (VaultBtnBounds.Contains(e.Location))
        {
            VaultRequested?.Invoke();
            return;
        }

        for (int i = 0; i < PresetColors.Length; i++)
        {
            if (GetSwatchBounds(i).Contains(e.Location))
            {
                ThemeColorSelected?.Invoke(PresetColors[i]);
                return;
            }
        }

        if (GetSwatchBounds(5).Contains(e.Location))
        {
            using var dlg = new ColorDialog
            {
                FullOpen = true,
                Color = ActiveThemeColor
            };
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                ThemeColorSelected?.Invoke(dlg.Color);
            }
            return;
        }

        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        if (Region == null) Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        // Header: Shield Emblem + Title + Version Pill
        float sx = 24f;
        float sy = 25f;
        g.FillEllipse(UiPalette.BrushShieldGlow, sx - 12f, sy - 12f, 24f, 24f);
        g.DrawPolygon(UiPalette.PenShieldEmerald, new[]
        {
            new PointF(sx, sy - 6.5f),
            new PointF(sx + 5.6f, sy - 4.0f),
            new PointF(sx + 4.5f, sy + 2.5f),
            new PointF(sx, sy + 6.5f),
            new PointF(sx - 4.5f, sy + 2.5f),
            new PointF(sx - 5.6f, sy - 4.0f)
        });

        g.DrawString("Velo Shield", UiPalette.FontTitleBold, UiPalette.BrushTextPrimary, new RectangleF(42, 13, 140, 24), UiPalette.FormatLeftEllipsis);

        var verPill = new RectangleF(Width - 68f, 15f, 52f, 20f);
        using (GraphicsPath vp = UiGeometry.CreateRoundedRect(verPill, 10f))
        {
            g.FillPath(UiPalette.BrushRowIdle, vp);
            g.DrawPath(UiPalette.PenDivider, vp);
        }
        g.DrawString(AppVersionText, FontBadge, UiPalette.BrushTextEmerald, verPill, UiPalette.FormatCenter);

        // 2x2 Metric Grid Cards
        DrawMetricCard(g, new RectangleF(16, 48, 128, 52), "BLOCKED", $"{BlockedCount}", UiPalette.BrushTextEmerald);
        DrawMetricCard(g, new RectangleF(152, 48, 128, 52), "FROZEN (30S)", $"{FrozenTabsCount}", UiPalette.BrushTextSky);
        DrawMetricCard(g, new RectangleF(16, 108, 128, 52), "SHELL RAM", $"{ShellRamMb} MB", UiPalette.BrushTextPrimary);
        DrawMetricCard(g, new RectangleF(152, 108, 128, 52), "STARTUP", $"{BootMs} ms", UiPalette.BrushTextIndigo);

        // Appearance / Theme Swatches
        g.DrawString("APPEARANCE", FontTinyLabel, UiPalette.BrushTextSubtle, new RectangleF(16, 170, 120, 16), UiPalette.FormatLeftEllipsis);

        for (int i = 0; i < PresetColors.Length; i++)
        {
            RectangleF sw = GetSwatchBounds(i);
            using var b = new SolidBrush(UiPalette.Blend(PresetColors[i], Color.White, 0.20f));
            g.FillEllipse(b, sw);

            bool selected = ActiveThemeColor.ToArgb() == PresetColors[i].ToArgb();
            if (selected || _hoverSwatch == i)
            {
                using var p = new Pen(selected ? Color.FromArgb(110, 231, 183) : Color.White, selected ? 2f : 1.4f);
                g.DrawEllipse(p, sw);
            }
        }

        RectangleF customSw = GetSwatchBounds(5);
        using (var cb = new SolidBrush(Color.FromArgb(36, 42, 58)))
        {
            g.FillEllipse(cb, customSw);
        }
        using (var cp = new Pen(_hoverSwatch == 5 ? Color.White : Color.FromArgb(180, 192, 220), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float ccx = customSw.X + customSw.Width / 2f;
            float ccy = customSw.Y + customSw.Height / 2f;
            g.DrawLine(cp, ccx - 4.5f, ccy, ccx + 4.5f, ccy);
            g.DrawLine(cp, ccx, ccy - 4.5f, ccx, ccy + 4.5f);
            g.DrawEllipse(cp, customSw);
        }

        // Bottom Action Buttons
        VeloDownloadsPopover.DrawHeaderChip(g, DefaultBtnBounds, "Set Default", _hoverDefaultBtn, false);
        VeloDownloadsPopover.DrawHeaderChip(g, UpdateBtnBounds, UpdateStatusText, _hoverUpdateBtn, UpdateAvailable);
        VeloDownloadsPopover.DrawHeaderChip(g, IncognitoBtnBounds, "Nueva Ventana Privada (Incógnito)", _hoverIncognitoBtn, false);
        VeloDownloadsPopover.DrawHeaderChip(g, ImportBtnBounds, "Importar datos (Chrome / Brave / Firefox)", _hoverImportBtn, false);
        VeloDownloadsPopover.DrawHeaderChip(g, VaultBtnBounds, "Contraseñas y Tarjetas (Autofill / GPay)", _hoverVaultBtn, false);
    }

    private static void DrawMetricCard(Graphics g, RectangleF bounds, string label, string value, SolidBrush valueBrush)
    {
        using GraphicsPath card = UiGeometry.CreateRoundedRect(bounds, 10f);
        g.FillPath(UiPalette.BrushRowIdle, card);
        g.DrawPath(UiPalette.PenDivider, card);

        g.DrawString(label, FontTinyLabel, UiPalette.BrushTextSubtle, new RectangleF(bounds.X + 10, bounds.Y + 7, bounds.Width - 20, 14), UiPalette.FormatLeftEllipsis);
        g.DrawString(value, FontBigValue, valueBrush, new RectangleF(bounds.X + 10, bounds.Y + 22, bounds.Width - 20, 24), UiPalette.FormatLeftEllipsis);
    }
}

// Sleek dark rounded hover tooltip showing tab title + live renderer process RAM
internal sealed class VeloTabTooltip : Control
{
    private GraphicsPath? _cachedCard;
    public string TabTitle { get; set; } = string.Empty;
    public string RamText { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;

    public VeloTabTooltip()
    {
        Size = new Size(220, 48);
        Visible = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(13, 15, 21);
    }

    public void ShowForTab(Point screenAlignedLoc, string title, long ramMb, bool isFrozen, bool isPlayingAudio)
    {
        TabTitle = string.IsNullOrWhiteSpace(title) ? "Tab" : title;
        RamText = ramMb > 0 ? $"{ramMb} MB RAM" : "Loading...";
        StatusText = isFrozen ? "❄️ Frozen (0% CPU)" : (isPlayingAudio ? "🔊 Playing Audio" : "Active");
        Location = screenAlignedLoc;
        if (Region == null)
            Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 11f);
        Visible = true;
        BringToFront();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _cachedCard?.Dispose(); Region?.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 11f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        g.DrawString(TabTitle, UiPalette.FontChip, UiPalette.BrushTextPrimary, new RectangleF(10, 6, Width - 20, 17), UiPalette.FormatLeftEllipsis);
        g.DrawString(RamText, UiPalette.FontSub, UiPalette.BrushTextEmerald, new RectangleF(10, 24, 96, 16), UiPalette.FormatLeftEllipsis);
        g.DrawString(StatusText, UiPalette.FontSub, UiPalette.BrushTextSky, new RectangleF(104, 24, Width - 114, 16), UiPalette.FormatRight);
    }
}

// Sleek Firefox/Chrome-style rounded 3-dot Menu Popover (theme-synced, vector icons, aligned shortcuts, inline Zoom bar)
internal sealed class VeloMenuPopover : Control
{
    private readonly record struct MenuEntry(string Id, string Label, string Shortcut, bool IsSeparator = false, bool IsZoomRow = false);

    private static readonly MenuEntry[] Entries =
    {
        new("newtab",    "Nueva pestaña",            "Ctrl+T"),
        new("incognito", "Nueva ventana privada",    "Ctrl+Shift+N"),
        new("reopen",    "Reabrir pestaña cerrada",  "Ctrl+Shift+T"),
        new("", "", "", IsSeparator: true),
        new("bookmarks", "Barra de marcadores",      "Ctrl+Shift+B"),
        new("downloads", "Descargas",                "Ctrl+J"),
        new("vault",     "Contraseñas y Tarjetas",   ""),
        new("import",    "Importar de navegadores",  ""),
        new("", "", "", IsSeparator: true),
        new("find",      "Buscar en la página",      "Ctrl+F"),
        new("zoom",      "Zoom",                     "", IsZoomRow: true),
        new("", "", "", IsSeparator: true),
        new("shield",    "Configuración y Escudo",   "")
    };

    private readonly Rectangle[] _rowBounds = new Rectangle[Entries.Length];
    private GraphicsPath? _cachedCard;
    private int _hoveredRow = -1;
    private int _hoveredZoomBtn = -1; // 0:-, 1:%, 2:+, 3:fullscreen
    private int _zoomRowIndex = -1;

    public int ZoomPercent { get; set; } = 100;
    public event Action<string>? ItemActivated;

    public VeloMenuPopover()
    {
        int y = 10;
        for (int i = 0; i < Entries.Length; i++)
        {
            if (Entries[i].IsSeparator)
            {
                _rowBounds[i] = new Rectangle(12, y + 4, 286 - 24, 1);
                y += 9;
            }
            else
            {
                if (Entries[i].IsZoomRow) _zoomRowIndex = i;
                _rowBounds[i] = new Rectangle(8, y, 286 - 16, 32);
                y += 34;
            }
        }
        Size = new Size(286, y + 8);
        Visible = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = UiPalette.BrushPopoverBg.Color;
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cachedCard?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    private Rectangle GetZoomControlBounds(int btnIdx)
    {
        int y = _zoomRowIndex >= 0 ? _rowBounds[_zoomRowIndex].Y + 3 : 0;
        return btnIdx switch
        {
            0 => new Rectangle(Width - 156, y, 28, 26), // -
            1 => new Rectangle(Width - 124, y, 48, 26), // 100%
            2 => new Rectangle(Width - 72,  y, 28, 26), // +
            _ => new Rectangle(Width - 40,  y, 28, 26), // F11 fullscreen
        };
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hovRow = -1;
        int hovZoom = -1;
        for (int i = 0; i < Entries.Length; i++)
        {
            if (Entries[i].IsSeparator) continue;
            if (_rowBounds[i].Contains(e.Location))
            {
                hovRow = i;
                if (Entries[i].IsZoomRow)
                {
                    for (int z = 0; z < 4; z++)
                    {
                        if (GetZoomControlBounds(z).Contains(e.Location)) { hovZoom = z; break; }
                    }
                }
                break;
            }
        }
        if (hovRow != _hoveredRow || hovZoom != _hoveredZoomBtn)
        {
            _hoveredRow = hovRow;
            _hoveredZoomBtn = hovZoom;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hoveredRow != -1 || _hoveredZoomBtn != -1)
        {
            _hoveredRow = -1;
            _hoveredZoomBtn = -1;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < Entries.Length; i++)
        {
            if (Entries[i].IsSeparator || !_rowBounds[i].Contains(e.Location)) continue;
            if (Entries[i].IsZoomRow)
            {
                for (int z = 0; z < 4; z++)
                {
                    if (GetZoomControlBounds(z).Contains(e.Location))
                    {
                        string id = z switch { 0 => "zoom_out", 1 => "zoom_reset", 2 => "zoom_in", _ => "fullscreen" };
                        ItemActivated?.Invoke(id);
                        Invalidate();
                        return;
                    }
                }
                return;
            }
            ItemActivated?.Invoke(Entries[i].Id);
            return;
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        for (int i = 0; i < Entries.Length; i++)
        {
            MenuEntry item = Entries[i];
            Rectangle r = _rowBounds[i];
            if (item.IsSeparator)
            {
                g.DrawLine(UiPalette.PenDivider, r.X, r.Y, r.Right, r.Y);
                continue;
            }

            if (item.IsZoomRow)
            {
                g.DrawString("Zoom", UiPalette.FontRowRegular, UiPalette.BrushTextPrimary, new RectangleF(r.X + 12, r.Y, 90, r.Height), UiPalette.FormatLeftEllipsis);
                string[] labels = { "−", $"{ZoomPercent}%", "+", "⛶" };
                for (int z = 0; z < 4; z++)
                {
                    Rectangle zb = GetZoomControlBounds(z);
                    using GraphicsPath zp = UiGeometry.CreateRoundedRect(zb, 7f);
                    g.FillPath(_hoveredZoomBtn == z ? UiPalette.BrushChipHover : UiPalette.BrushChipIdle, zp);
                    g.DrawString(labels[z], UiPalette.FontChip, _hoveredZoomBtn == z ? UiPalette.BrushTextPrimary : UiPalette.BrushTextMuted, zb, UiPalette.FormatCenter);
                }
                continue;
            }

            if (i == _hoveredRow)
            {
                using GraphicsPath hp = UiGeometry.CreateRoundedRect(r, 8f);
                g.FillPath(UiPalette.BrushRowHover, hp);
            }

            // Crisp dot/accent indicator on left
            float icx = r.X + 16f;
            float icy = r.Y + r.Height / 2f;
            Pen iconPen = i == _hoveredRow ? UiPalette.PenDownloadCyan : UiPalette.PenActionIcon;
            DrawEntryIcon(g, item.Id, icx, icy, iconPen);

            g.DrawString(item.Label, UiPalette.FontRowRegular, UiPalette.BrushTextPrimary, new RectangleF(r.X + 32, r.Y, r.Width - 110, r.Height), UiPalette.FormatLeftEllipsis);
            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                g.DrawString(item.Shortcut, UiPalette.FontSub, UiPalette.BrushTextSubtle, new RectangleF(r.Right - 96, r.Y, 86, r.Height), UiPalette.FormatRight);
            }
        }
    }

    private static void DrawEntryIcon(Graphics g, string id, float cx, float cy, Pen p)
    {
        switch (id)
        {
            case "newtab":
                g.DrawLine(p, cx - 4f, cy, cx + 4f, cy);
                g.DrawLine(p, cx, cy - 4f, cx, cy + 4f);
                break;
            case "incognito":
                g.DrawEllipse(p, cx - 4.5f, cy - 4.5f, 9f, 9f);
                g.DrawLine(p, cx - 2f, cy, cx + 2f, cy);
                break;
            case "reopen":
                g.DrawArc(p, cx - 4.5f, cy - 4.5f, 9f, 9f, 45f, 270f);
                break;
            case "bookmarks":
                g.DrawRectangle(p, cx - 4.5f, cy - 4f, 9f, 8f);
                g.DrawLine(p, cx - 4.5f, cy - 1.5f, cx + 4.5f, cy - 1.5f);
                break;
            case "downloads":
                g.DrawLine(p, cx, cy - 4.5f, cx, cy + 2.5f);
                g.DrawLine(p, cx - 3.5f, cy + 4.5f, cx + 3.5f, cy + 4.5f);
                break;
            case "vault":
                g.DrawEllipse(p, cx - 4f, cy - 3f, 5f, 5f);
                g.DrawLine(p, cx + 1f, cy - 0.5f, cx + 5f, cy - 0.5f);
                break;
            case "import":
                g.DrawLine(p, cx - 4f, cy, cx + 3f, cy);
                g.DrawLine(p, cx + 0.5f, cy - 3f, cx + 3.5f, cy);
                g.DrawLine(p, cx + 0.5f, cy + 3f, cx + 3.5f, cy);
                break;
            case "find":
                g.DrawEllipse(p, cx - 4.5f, cy - 4.5f, 7f, 7f);
                g.DrawLine(p, cx + 1.5f, cy + 1.5f, cx + 4.5f, cy + 4.5f);
                break;
            default:
                g.DrawEllipse(p, cx - 4f, cy - 4f, 8f, 8f);
                break;
        }
    }
}

// Sleek Firefox Proton Dark floating toast for restoring previous session tabs (hover-pauses auto-dismiss)
internal sealed class VeloRestoreToast : Control
{
    private const int DurationMs = 12_000;
    private const int TickIntervalMs = 50;

    private readonly System.Windows.Forms.Timer _timer;
    private readonly int _tabCount;
    private int _remainingMs = DurationMs;
    private GraphicsPath? _cachedCard;
    private GraphicsPath? _cachedRestoreBtn;
    private bool _hoverRestore;
    private bool _hoverClose;
    private bool _mouseInside;

    public event Action? RestoreClicked;
    public event Action? Dismissed;

    private Rectangle RestoreBtnBounds => new(Width - 134, 17, 88, 30);
    private Rectangle CloseBtnBounds => new(Width - 38, 19, 26, 26);

    public VeloRestoreToast(int tabCount)
    {
        _tabCount = tabCount;
        Size = new Size(396, 66);
        Cursor = Cursors.Hand;
        Anchor = AnchorStyles.Top | AnchorStyles.Right;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = UiPalette.BrushPopoverBg.Color;
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);

        _timer = new System.Windows.Forms.Timer { Interval = TickIntervalMs };
        _timer.Tick += (_, _) =>
        {
            if (_mouseInside) return;
            _remainingMs -= TickIntervalMs;
            if (_remainingMs <= 0)
            {
                _timer.Stop();
                Dismissed?.Invoke();
            }
            else
            {
                Invalidate(new Rectangle(0, Height - 6, Width, 6));
            }
        };
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _cachedCard?.Dispose();
            _cachedRestoreBtn?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _mouseInside = true;
        base.OnMouseEnter(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool hr = RestoreBtnBounds.Contains(e.Location);
        bool hc = CloseBtnBounds.Contains(e.Location);
        if (hr != _hoverRestore || hc != _hoverClose)
        {
            _hoverRestore = hr;
            _hoverClose = hc;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _mouseInside = false;
        if (_hoverRestore || _hoverClose)
        {
            _hoverRestore = false;
            _hoverClose = false;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (RestoreBtnBounds.Contains(e.Location))
            {
                _timer.Stop();
                RestoreClicked?.Invoke();
                return;
            }
            if (CloseBtnBounds.Contains(e.Location))
            {
                _timer.Stop();
                Dismissed?.Invoke();
                return;
            }
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        // Circular cyan history/restore icon on the left
        float ix = 28f, iy = 31f;
        g.FillEllipse(UiPalette.BrushDownloadGlow, ix - 15f, iy - 15f, 30f, 30f);
        g.DrawArc(UiPalette.PenDownloadCyan, ix - 7f, iy - 7f, 14f, 14f, 45f, 275f);
        g.DrawLine(UiPalette.PenDownloadCyan, ix, iy - 4f, ix, iy + 0.5f);
        g.DrawLine(UiPalette.PenDownloadCyan, ix, iy + 0.5f, ix + 3.2f, iy + 2.2f);

        // Title + Subtitle
        string title = "¿Restaurar sesión anterior?";
        string sub = _tabCount == 1 ? "1 pestaña guardada" : $"{_tabCount} pestañas guardadas";
        g.DrawString(title, UiPalette.FontRowBold, UiPalette.BrushTextPrimary, new RectangleF(52, 13, 200, 19), UiPalette.FormatLeftEllipsis);
        g.DrawString(sub, UiPalette.FontSub, UiPalette.BrushTextMuted, new RectangleF(52, 33, 200, 16), UiPalette.FormatLeftEllipsis);

        // Rounded "Restaurar" button
        _cachedRestoreBtn ??= UiGeometry.CreateRoundedRect(RestoreBtnBounds, 9f);
        g.FillPath(_hoverRestore ? UiPalette.BrushToastBtnHover : UiPalette.BrushToastBtn, _cachedRestoreBtn);
        g.DrawString("Restaurar", UiPalette.FontChip, UiPalette.BrushDarkText, RestoreBtnBounds, UiPalette.FormatCenter);

        // Circular Close button
        if (_hoverClose) g.FillEllipse(UiPalette.BrushCloseHover, CloseBtnBounds);
        float cx = CloseBtnBounds.X + CloseBtnBounds.Width / 2f;
        float cy = CloseBtnBounds.Y + CloseBtnBounds.Height / 2f;
        Pen xPen = _hoverClose ? UiPalette.PenCloseHover : UiPalette.PenCloseIdle;
        g.DrawLine(xPen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
        g.DrawLine(xPen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);

        // Smooth bottom countdown progress bar
        float progress = Math.Clamp((float)_remainingMs / DurationMs, 0f, 1f);
        float barW = (Width - 28f) * progress;
        if (barW > 2f)
        {
            using GraphicsPath barPath = UiGeometry.CreateRoundedRect(new RectangleF(14f, Height - 5f, barW, 2.5f), 1.25f);
            g.FillPath(UiPalette.BrushBarActive, barPath);
        }
    }
}

internal sealed class VeloSavedLogin
{
    public string Host { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

internal sealed class VeloSavedCard
{
    public string Holder { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
    public string Expiry { get; set; } = string.Empty;
    public string Last4 => Number.Length >= 4 ? Number[^4..] : Number;
}

internal sealed class VeloVaultData
{
    public List<VeloSavedLogin> Logins { get; set; } = new();
    public List<VeloSavedCard> Cards { get; set; } = new();
}

// DPAPI-encrypted local vault for passwords & payment cards (zero plain-text storage, never stores CVV)
internal static class VeloAutofillVault
{
    private static string VaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "vault.dat");

    public static VeloVaultData Load()
    {
        try
        {
            if (!File.Exists(VaultPath)) return new VeloVaultData();
            byte[] cipher = File.ReadAllBytes(VaultPath);
            byte[] plain = NativeWin32.UnprotectDpapi(cipher);
            if (plain.Length == 0) return new VeloVaultData();
            return JsonSerializer.Deserialize<VeloVaultData>(plain) ?? new VeloVaultData();
        }
        catch { return new VeloVaultData(); }
    }

    public static void Save(VeloVaultData data)
    {
        try
        {
            string? dir = Path.GetDirectoryName(VaultPath);
            if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(data);
            byte[] cipher = NativeWin32.ProtectDpapi(plain);
            if (cipher.Length > 0) File.WriteAllBytes(VaultPath, cipher);
        }
        catch { }
    }
}

// Sleek Firefox Proton Dark prompt for saving passwords, payment cards, or 1-click autofill
internal sealed class VeloSavePromptToast : Control
{
    private const int DurationMs = 15_000;
    private const int TickIntervalMs = 50;

    private readonly System.Windows.Forms.Timer _timer;
    private readonly string _title;
    private readonly string _subtitle;
    private readonly string _actionText;
    private int _remainingMs = DurationMs;
    private GraphicsPath? _cachedCard;
    private GraphicsPath? _cachedActionBtn;
    private bool _hoverAction;
    private bool _hoverClose;
    private bool _mouseInside;

    public event Action? ActionClicked;
    public event Action? Dismissed;

    private Rectangle ActionBtnBounds => new(Width - 134, 17, 88, 30);
    private Rectangle CloseBtnBounds => new(Width - 38, 19, 26, 26);

    public VeloSavePromptToast(string title, string subtitle, string actionText = "Guardar")
    {
        _title = title;
        _subtitle = subtitle;
        _actionText = actionText;
        Size = new Size(416, 68);
        Cursor = Cursors.Hand;
        Anchor = AnchorStyles.Top | AnchorStyles.Right;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = UiPalette.BrushPopoverBg.Color;
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);

        _timer = new System.Windows.Forms.Timer { Interval = TickIntervalMs };
        _timer.Tick += (_, _) =>
        {
            if (_mouseInside) return;
            _remainingMs -= TickIntervalMs;
            if (_remainingMs <= 0)
            {
                _timer.Stop();
                Dismissed?.Invoke();
            }
            else
            {
                Invalidate(new Rectangle(0, Height - 6, Width, 6));
            }
        };
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _cachedCard?.Dispose();
            _cachedActionBtn?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e) { _mouseInside = true; base.OnMouseEnter(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool ha = ActionBtnBounds.Contains(e.Location);
        bool hc = CloseBtnBounds.Contains(e.Location);
        if (ha != _hoverAction || hc != _hoverClose)
        {
            _hoverAction = ha;
            _hoverClose = hc;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _mouseInside = false;
        if (_hoverAction || _hoverClose) { _hoverAction = false; _hoverClose = false; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (ActionBtnBounds.Contains(e.Location)) { _timer.Stop(); ActionClicked?.Invoke(); return; }
            if (CloseBtnBounds.Contains(e.Location)) { _timer.Stop(); Dismissed?.Invoke(); return; }
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        // Key/Shield icon on left
        float ix = 28f, iy = 32f;
        g.FillEllipse(UiPalette.BrushShieldGlow, ix - 15f, iy - 15f, 30f, 30f);
        g.DrawEllipse(UiPalette.PenLockEmerald, ix - 6f, iy - 5f, 8f, 8f);
        g.DrawLine(UiPalette.PenLockEmerald, ix + 2f, iy - 1f, ix + 8f, iy - 1f);
        g.DrawLine(UiPalette.PenLockEmerald, ix + 6f, iy - 1f, ix + 6f, iy + 3f);

        g.DrawString(_title, UiPalette.FontRowBold, UiPalette.BrushTextPrimary, new RectangleF(52, 13, 222, 19), UiPalette.FormatLeftEllipsis);
        g.DrawString(_subtitle, UiPalette.FontSub, UiPalette.BrushTextMuted, new RectangleF(52, 34, 222, 16), UiPalette.FormatLeftEllipsis);

        _cachedActionBtn ??= UiGeometry.CreateRoundedRect(ActionBtnBounds, 9f);
        g.FillPath(_hoverAction ? UiPalette.BrushToastBtnHover : UiPalette.BrushToastBtn, _cachedActionBtn);
        g.DrawString(_actionText, UiPalette.FontChip, UiPalette.BrushDarkText, ActionBtnBounds, UiPalette.FormatCenter);

        if (_hoverClose) g.FillEllipse(UiPalette.BrushCloseHover, CloseBtnBounds);
        float cx = CloseBtnBounds.X + CloseBtnBounds.Width / 2f;
        float cy = CloseBtnBounds.Y + CloseBtnBounds.Height / 2f;
        Pen xPen = _hoverClose ? UiPalette.PenCloseHover : UiPalette.PenCloseIdle;
        g.DrawLine(xPen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
        g.DrawLine(xPen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);

        float progress = Math.Clamp((float)_remainingMs / DurationMs, 0f, 1f);
        float barW = (Width - 28f) * progress;
        if (barW > 2f)
        {
            using GraphicsPath barPath = UiGeometry.CreateRoundedRect(new RectangleF(14f, Height - 5f, barW, 2.5f), 1.25f);
            g.FillPath(UiPalette.BrushBarDone, barPath);
        }
    }
}

// Rounded pill tab control with cached GraphicsPath and static brushes/pens
internal sealed class RoundedTabPill : Control
{
    private bool _hovered;
    private bool _closeHovered;
    private bool _muteHovered;
    private GraphicsPath? _cachedPill;

    public bool IsActiveTab { get; set; }
    public bool IsFrozenTab { get; set; }
    public bool IsPlayingAudio { get; set; }
    public bool IsMutedTab { get; set; }
    public event EventHandler? TabSelected;
    public event EventHandler? TabClosed;
    public event EventHandler? MuteToggled;
    public event EventHandler? HoverStarted;
    public event EventHandler? HoverEnded;

    public RoundedTabPill()
    {
        Size = new Size(192, 32);
        Margin = new Padding(0, 0, 6, 0);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    private RectangleF CloseButtonBounds => new(Width - 25f, (Height - 18f) / 2f, 18f, 18f);
    private RectangleF MuteButtonBounds => new(Width - 45f, (Height - 18f) / 2f, 18f, 18f);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedPill?.Dispose();
        _cachedPill = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cachedPill?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        HoverStarted?.Invoke(this, EventArgs.Empty);
        base.OnMouseEnter(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool overClose = CloseButtonBounds.Contains(e.Location);
        bool overMute = (IsPlayingAudio || IsMutedTab) && MuteButtonBounds.Contains(e.Location);
        if (overClose != _closeHovered || overMute != _muteHovered)
        {
            _closeHovered = overClose;
            _muteHovered = overMute;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _closeHovered = false;
        _muteHovered = false;
        Invalidate();
        HoverEnded?.Invoke(this, EventArgs.Empty);
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle ||
            (e.Button == MouseButtons.Left && CloseButtonBounds.Contains(e.Location)))
        {
            TabClosed?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Button == MouseButtons.Left && (IsPlayingAudio || IsMutedTab) && MuteButtonBounds.Contains(e.Location))
        {
            MuteToggled?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Button == MouseButtons.Left)
        {
            TabSelected?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        // Floating Firefox Proton tab pill (rounded 8px, subtle elevation shadow on active)
        _cachedPill ??= UiGeometry.CreateRoundedRect(new RectangleF(1f, 2f, Width - 2f, Height - 5f), 8f);

        if (IsActiveTab)
        {
            using GraphicsPath shadowPath = UiGeometry.CreateRoundedRect(new RectangleF(1f, 3.5f, Width - 2f, Height - 5f), 8f);
            g.FillPath(UiPalette.BrushTabShadow, shadowPath);
        }

        SolidBrush bgBrush = IsActiveTab
            ? UiPalette.BrushTabActive
            : (_hovered ? UiPalette.BrushTabHover : UiPalette.BrushTabIdle);
        g.FillPath(bgBrush, _cachedPill);

        if (IsActiveTab || _hovered)
        {
            Pen borderPen = IsActiveTab ? UiPalette.PenTabBorderActive : UiPalette.PenTabBorderHover;
            g.DrawPath(borderPen, _cachedPill);
        }
        else
        {
            // Subtle Firefox vertical tab divider on idle tabs
            g.DrawLine(UiPalette.PenTabSeparator, Width - 1f, 7f, Width - 1f, Height - 9f);
        }

        float textLeft = 11f;
        if (IsFrozenTab)
        {
            g.FillEllipse(UiPalette.BrushFreezeDot, 10f, (Height - 7f) / 2f, 7f, 7f);
            textLeft = 22f;
        }
        else if (IsActiveTab)
        {
            g.FillEllipse(UiPalette.BrushActiveDot, 10f, (Height - 6f) / 2f, 6f, 6f);
            textLeft = 21f;
        }

        // Pure GDI+ DrawString writes full alpha=255 so text never disappears on transparent controls
        float rightPad = (IsPlayingAudio || IsMutedTab) ? 48f : 28f;
        var textRect = new RectangleF(textLeft, 0, Math.Max(20f, Width - textLeft - rightPad), Height);
        g.DrawString(
            Text,
            Font,
            IsActiveTab ? UiPalette.BrushTextPrimary : UiPalette.BrushTextMuted,
            textRect,
            UiPalette.FormatLeftEllipsis);

        if (IsPlayingAudio || IsMutedTab)
        {
            RectangleF mRect = MuteButtonBounds;
            if (_muteHovered) g.FillEllipse(UiPalette.BrushCloseHover, mRect);
            float mx = mRect.X + mRect.Width / 2f;
            float my = mRect.Y + mRect.Height / 2f;
            Pen spPen = IsMutedTab ? UiPalette.PenSpeakerMuted : UiPalette.PenSpeakerActive;
            g.DrawPolygon(spPen, new[] { new PointF(mx - 4f, my - 2f), new PointF(mx - 1.5f, my - 2f), new PointF(mx + 1.5f, my - 4.5f), new PointF(mx + 1.5f, my + 4.5f), new PointF(mx - 1.5f, my + 2f), new PointF(mx - 4f, my + 2f) });
            if (IsMutedTab) g.DrawLine(spPen, mx - 4.5f, my + 4.5f, mx + 4.5f, my - 4.5f);
            else g.DrawArc(spPen, mx + 1.5f, my - 3f, 4f, 6f, -60f, 120f);
        }

        RectangleF closeRect = CloseButtonBounds;
        if (_closeHovered)
        {
            g.FillEllipse(UiPalette.BrushCloseHover, closeRect);
        }

        float cx = closeRect.X + closeRect.Width / 2f;
        float cy = closeRect.Y + closeRect.Height / 2f;
        Pen xPen = _closeHovered ? UiPalette.PenCloseHover : UiPalette.PenCloseIdle;
        g.DrawLine(xPen, cx - 3.2f, cy - 3.2f, cx + 3.2f, cy + 3.2f);
        g.DrawLine(xPen, cx + 3.2f, cy - 3.2f, cx - 3.2f, cy + 3.2f);
    }
}

internal sealed class OmniboxSuggestion
{
    public string Text { get; set; } = string.Empty;
    public bool IsUrl { get; set; }
    public bool IsBookmark { get; set; }
}

// Lightweight floating Find-in-Page pill (Ctrl+F)
internal sealed class VeloFindBar : Control
{
    private readonly TextBox _query;
    private GraphicsPath? _cachedCard;
    private int _hoverBtn = -1; // 0 = Prev, 1 = Next, 2 = Close

    public event Action<string, bool>? FindRequested;
    public event Action? CloseRequested;

    public VeloFindBar()
    {
        Size = new Size(276, 40);
        Visible = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(13, 15, 21);

        _query = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiPalette.BrushAddressBg.Color,
            ForeColor = Color.FromArgb(238, 242, 255),
            Font = UiPalette.FontRowRegular,
            PlaceholderText = "Find in page...",
            Location = new Point(14, 11),
            Width = 166
        };
        _query.TextChanged += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_query.Text))
                FindRequested?.Invoke(_query.Text, false);
        };
        _query.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                FindRequested?.Invoke(_query.Text, e.Shift);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                CloseRequested?.Invoke();
            }
        };
        Controls.Add(_query);
    }

    public void OpenAndFocus()
    {
        if (Region == null)
            Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 13f);
        _query.BackColor = UiPalette.BrushAddressBg.Color;
        Visible = true;
        BringToFront();
        _query.Focus();
        _query.SelectAll();
    }

    private Rectangle GetBtnBounds(int idx) => new(190 + idx * 26, 8, 24, 24);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hov = -1;
        for (int i = 0; i < 3; i++)
        {
            if (GetBtnBounds(i).Contains(e.Location)) { hov = i; break; }
        }
        if (hov != _hoverBtn) { _hoverBtn = hov; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverBtn = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (GetBtnBounds(0).Contains(e.Location)) FindRequested?.Invoke(_query.Text, true);
        else if (GetBtnBounds(1).Contains(e.Location)) FindRequested?.Invoke(_query.Text, false);
        else if (GetBtnBounds(2).Contains(e.Location)) CloseRequested?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _cachedCard?.Dispose(); Region?.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 13f);
        g.FillPath(UiPalette.BrushAddressBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        for (int i = 0; i < 3; i++)
        {
            Rectangle b = GetBtnBounds(i);
            if (_hoverBtn == i) g.FillEllipse(UiPalette.BrushCloseHover, b);
            float cx = b.X + b.Width / 2f;
            float cy = b.Y + b.Height / 2f;
            using var p = new Pen(Color.FromArgb(200, 210, 232), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (i == 0) g.DrawLines(p, new[] { new PointF(cx - 4f, cy + 2f), new PointF(cx, cy - 2.5f), new PointF(cx + 4f, cy + 2f) });
            else if (i == 1) g.DrawLines(p, new[] { new PointF(cx - 4f, cy - 2f), new PointF(cx, cy + 2.5f), new PointF(cx + 4f, cy - 2f) });
            else { g.DrawLine(p, cx - 3.2f, cy - 3.2f, cx + 3.2f, cy + 3.2f); g.DrawLine(p, cx + 3.2f, cy - 3.2f, cx - 3.2f, cy + 3.2f); }
        }
    }
}

// Ultra-fast double-buffered Omnibox Autocomplete Dropdown (0-ms local + 120-ms Google suggestions)
internal sealed class VeloOmniboxDropdown : Control
{
    private readonly List<OmniboxSuggestion> _items = new();
    private GraphicsPath? _cachedCard;
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;

    public event Action<string>? SuggestionChosen;

    public VeloOmniboxDropdown()
    {
        Visible = false;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(13, 15, 21);
    }

    public bool HasItems => _items.Count > 0;

    public void SetSuggestions(List<OmniboxSuggestion> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = -1;
        _hoveredIndex = -1;

        if (_items.Count == 0)
        {
            Visible = false;
            return;
        }

        int targetHeight = _items.Count * 40 + 14;
        if (Height != targetHeight)
        {
            Height = targetHeight;
            _cachedCard?.Dispose();
            _cachedCard = null;
            Region?.Dispose();
            Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
        }
        if (!Visible)
        {
            Visible = true;
            BringToFront();
        }
        Invalidate();
    }

    public string? MoveSelection(int delta)
    {
        if (_items.Count == 0) return null;
        _selectedIndex = (_selectedIndex + delta + _items.Count) % _items.Count;
        Invalidate();
        return _items[_selectedIndex].Text;
    }

    public string? GetSelectedText() =>
        _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex].Text : null;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedCard?.Dispose();
        _cachedCard = null;
        Region?.Dispose();
        Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cachedCard?.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }

    private Rectangle GetRowBounds(int index) => new(8, 7 + index * 40, Width - 16, 38);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hov = -1;
        for (int i = 0; i < _items.Count; i++)
        {
            if (GetRowBounds(i).Contains(e.Location))
            {
                hov = i;
                break;
            }
        }
        if (hov != _hoveredIndex)
        {
            _hoveredIndex = hov;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoveredIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < _items.Count; i++)
        {
            if (GetRowBounds(i).Contains(e.Location))
            {
                SuggestionChosen?.Invoke(_items[i].Text);
                return;
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        _cachedCard ??= UiGeometry.CreateRoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 14f);
        if (Region == null) Region = UiGeometry.CreateRoundedRegion(new RectangleF(0, 0, Width, Height), 14f);
        g.FillPath(UiPalette.BrushPopoverBg, _cachedCard);
        g.DrawPath(UiPalette.PenPopoverBorder, _cachedCard);

        for (int i = 0; i < _items.Count; i++)
        {
            OmniboxSuggestion item = _items[i];
            Rectangle row = GetRowBounds(i);
            bool active = i == _selectedIndex || i == _hoveredIndex;
            if (active)
            {
                using GraphicsPath rowPath = UiGeometry.CreateRoundedRect(row, 10f);
                g.FillPath(UiPalette.BrushRowHover, rowPath);

                if (i == _selectedIndex)
                {
                    using GraphicsPath bar = UiGeometry.CreateRoundedRect(new RectangleF(row.X + 3f, row.Y + 8f, 3f, row.Height - 16f), 1.5f);
                    g.FillPath(UiPalette.BrushActiveDot, bar);
                }
            }

            float icx = row.X + 22f;
            float icy = row.Y + row.Height / 2f;
            DrawSuggestionBrandIcon(g, item, icx, icy);

            var textRect = new RectangleF(row.X + 42f, row.Y, row.Width - 112f, row.Height);
            g.DrawString(
                item.Text,
                UiPalette.FontRowRegular,
                item.IsUrl ? UiPalette.BrushTextSky : (active ? UiPalette.BrushTextPrimary : UiPalette.BrushTextMuted),
                textRect,
                UiPalette.FormatLeftEllipsis);

            if (active || item.IsUrl)
            {
                string hint = item.IsBookmark ? "★ Saved" : (item.IsUrl ? "Open" : "Google");
                g.DrawString(hint, UiPalette.FontSub, UiPalette.BrushTextSubtle, new RectangleF(row.Right - 66f, row.Y, 56f, row.Height), UiPalette.FormatRight);
            }
        }
    }

    private static void DrawSuggestionBrandIcon(Graphics g, OmniboxSuggestion item, float cx, float cy)
    {
        string t = item.Text.ToLowerInvariant();

        if (t.Contains("youtube"))
        {
            using GraphicsPath yt = UiGeometry.CreateRoundedRect(new RectangleF(cx - 8f, cy - 5.5f, 16f, 11f), 3f);
            using var red = new SolidBrush(Color.FromArgb(239, 68, 68));
            g.FillPath(red, yt);
            using var white = new SolidBrush(Color.White);
            g.FillPolygon(white, new[] { new PointF(cx - 2f, cy - 3f), new PointF(cx + 3.5f, cy), new PointF(cx - 2f, cy + 3f) });
            return;
        }
        if (t.Contains("discord"))
        {
            using GraphicsPath dc = UiGeometry.CreateRoundedRect(new RectangleF(cx - 8f, cy - 6f, 16f, 12f), 4f);
            using var blurple = new SolidBrush(Color.FromArgb(88, 101, 242));
            g.FillPath(blurple, dc);
            using var white = new SolidBrush(Color.White);
            g.FillEllipse(white, cx - 4.2f, cy - 1.8f, 3f, 3.2f);
            g.FillEllipse(white, cx + 1.2f, cy - 1.8f, 3f, 3.2f);
            return;
        }
        if (t.Contains("github"))
        {
            using var bg = new SolidBrush(Color.FromArgb(36, 41, 47));
            g.FillEllipse(bg, cx - 7.5f, cy - 7.5f, 15f, 15f);
            using var white = new SolidBrush(Color.White);
            g.FillEllipse(white, cx - 4.2f, cy - 3.5f, 8.4f, 7.5f);
            return;
        }
        if (t.Contains("twitch"))
        {
            using GraphicsPath tw = UiGeometry.CreateRoundedRect(new RectangleF(cx - 7f, cy - 7f, 14f, 14f), 3.5f);
            using var purple = new SolidBrush(Color.FromArgb(145, 70, 255));
            g.FillPath(purple, tw);
            using var white = new SolidBrush(Color.White);
            g.FillRectangle(white, cx - 2.5f, cy - 3f, 1.8f, 4.5f);
            g.FillRectangle(white, cx + 1.2f, cy - 3f, 1.8f, 4.5f);
            return;
        }
        if (t.Contains("spotify"))
        {
            using var green = new SolidBrush(Color.FromArgb(30, 215, 96));
            g.FillEllipse(green, cx - 7.5f, cy - 7.5f, 15f, 15f);
            using var dark = new Pen(Color.FromArgb(18, 22, 20), 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(dark, cx - 4.5f, cy - 3f, 9f, 5f, 200f, 140f);
            g.DrawArc(dark, cx - 3.5f, cy - 0.5f, 7f, 4f, 200f, 140f);
            return;
        }
        if (t.Contains("netflix"))
        {
            using GraphicsPath nf = UiGeometry.CreateRoundedRect(new RectangleF(cx - 7f, cy - 7f, 14f, 14f), 3.5f);
            using var dark = new SolidBrush(Color.FromArgb(24, 24, 28));
            g.FillPath(dark, nf);
            using var nPen = new Pen(Color.FromArgb(229, 9, 20), 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(nPen, new[] { new PointF(cx - 3.2f, cy + 4f), new PointF(cx - 3.2f, cy - 4f), new PointF(cx + 3.2f, cy + 4f), new PointF(cx + 3.2f, cy - 4f) });
            return;
        }
        if (t.Contains("whatsapp"))
        {
            using var wa = new SolidBrush(Color.FromArgb(37, 211, 102));
            g.FillEllipse(wa, cx - 7.5f, cy - 7.5f, 15f, 15f);
            using var white = new Pen(Color.White, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(white, cx - 3.5f, cy - 3.5f, 7f, 7f, 25f, 200f);
            return;
        }
        if (t.Contains("gemini") || t.Contains("chatgpt"))
        {
            using var b = new SolidBrush(t.Contains("gemini") ? Color.FromArgb(96, 165, 250) : Color.FromArgb(16, 185, 129));
            g.FillPolygon(b, new[] { new PointF(cx, cy - 7f), new PointF(cx + 2.5f, cy - 2.5f), new PointF(cx + 7f, cy), new PointF(cx + 2.5f, cy + 2.5f), new PointF(cx, cy + 7f), new PointF(cx - 2.5f, cy + 2.5f), new PointF(cx - 7f, cy), new PointF(cx - 2.5f, cy - 2.5f) });
            return;
        }
        if (t.Contains("google"))
        {
            using var blue = new Pen(Color.FromArgb(66, 133, 244), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var red = new Pen(Color.FromArgb(234, 67, 53), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var green = new Pen(Color.FromArgb(52, 168, 83), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(red, cx - 5.5f, cy - 5.5f, 11f, 11f, 200f, 110f);
            g.DrawArc(green, cx - 5.5f, cy - 5.5f, 11f, 11f, 75f, 120f);
            g.DrawArc(blue, cx - 5.5f, cy - 5.5f, 11f, 11f, -30f, 100f);
            return;
        }
        if (t.Contains("steam"))
        {
            using var st = new SolidBrush(Color.FromArgb(27, 40, 56));
            g.FillEllipse(st, cx - 7.5f, cy - 7.5f, 15f, 15f);
            using var white = new Pen(Color.White, 1.5f);
            g.DrawEllipse(white, cx - 2.5f, cy - 3.5f, 6f, 6f);
            return;
        }

        if (item.IsUrl)
        {
            using var linkPen = new Pen(Color.FromArgb(56, 189, 248), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLine(linkPen, cx - 3.5f, cy + 3.5f, cx + 3.5f, cy - 3.5f);
            g.DrawLines(linkPen, new[]
            {
                new PointF(cx - 1.5f, cy - 3.5f),
                new PointF(cx + 3.5f, cy - 3.5f),
                new PointF(cx + 3.5f, cy + 1.5f)
            });
        }
        else
        {
            g.DrawEllipse(UiPalette.PenSearchIcon, cx - 4.5f, cy - 4.5f, 7.5f, 7.5f);
            g.DrawLine(UiPalette.PenSearchIcon, cx + 1.8f, cy + 1.8f, cx + 4.5f, cy + 4.5f);
        }
    }
}

// Rounded Pill Address Bar with cached paths and static palette resources
internal sealed class RoundedAddressPill : Control
{
    private readonly TextBox _input;
    private bool _focused;
    private bool _selectAllOnMouseUp;
    private bool _suppressTextChanged;
    private bool _goHovered;
    private bool _starHovered;
    private bool _isSecureHttps = true;
    private bool _isBookmarked;
    private GraphicsPath? _cachedPill;
    private GraphicsPath? _cachedGoPath;
    private GraphicsPath? _cachedLockBody;

    public event Action<string>? NavigateRequested;
    public event Action<string>? QueryTextChanged;
    public event Func<int, string?>? SuggestionMoveRequested;
    public event Action? DismissSuggestionsRequested;
    public event Action? BookmarkToggled;

    public RoundedAddressPill()
    {
        Height = 34;
        Width = 640;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.IBeam;

        _input = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(238, 242, 255),
            Font = new Font("Segoe UI", 10f, FontStyle.Regular),
            PlaceholderText = "Search Google (AI Overview) or type a URL..."
        };

        _input.GotFocus += (_, _) =>
        {
            _focused = true;
            _selectAllOnMouseUp = Control.MouseButtons == MouseButtons.Left;
            _input.SelectAll();
            Invalidate();
        };
        _input.MouseUp += (_, e) =>
        {
            if (_selectAllOnMouseUp && e.Button == MouseButtons.Left)
            {
                _selectAllOnMouseUp = false;
                if (_input.SelectionLength == 0)
                {
                    _input.SelectAll();
                }
            }
        };
        _input.LostFocus += (_, _) =>
        {
            _focused = false;
            _selectAllOnMouseUp = false;
            Invalidate();
            BeginInvoke(() => DismissSuggestionsRequested?.Invoke());
        };
        _input.TextChanged += (_, _) =>
        {
            if (!_suppressTextChanged && _focused)
            {
                QueryTextChanged?.Invoke(_input.Text);
            }
        };
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                e.SuppressKeyPress = true;
                string? chosen = SuggestionMoveRequested?.Invoke(e.KeyCode == Keys.Down ? 1 : -1);
                if (chosen != null)
                {
                    _suppressTextChanged = true;
                    _input.Text = chosen;
                    _input.SelectionStart = chosen.Length;
                    _suppressTextChanged = false;
                }
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                DismissSuggestionsRequested?.Invoke();
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                DismissSuggestionsRequested?.Invoke();
                NavigateRequested?.Invoke(_input.Text);
            }
        };

        Controls.Add(_input);
        LayoutInputBox();
    }

    public string UrlText
    {
        get => _input.Text;
        set
        {
            _suppressTextChanged = true;
            _input.Text = value;
            _suppressTextChanged = false;
            _isSecureHttps = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            Invalidate();
        }
    }

    public void SyncThemeColors()
    {
        _input.BackColor = UiPalette.BrushAddressBg.Color;
        Invalidate();
    }

    public bool InputFocused => _input.Focused;

    public void SetBookmarked(bool bookmarked)
    {
        if (_isBookmarked != bookmarked)
        {
            _isBookmarked = bookmarked;
            Invalidate();
        }
    }

    public void FocusAndSelectAll()
    {
        _input.Focus();
        _input.SelectAll();
    }

    private RectangleF GoButtonBounds => new(Width - 32f, 4f, 26f, Height - 8f);
    private RectangleF StarButtonBounds => new(Width - 60f, 4f, 24f, Height - 8f);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cachedPill?.Dispose();
        _cachedPill = null;
        _cachedGoPath?.Dispose();
        _cachedGoPath = null;
        LayoutInputBox();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cachedPill?.Dispose();
            _cachedGoPath?.Dispose();
            _cachedLockBody?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void LayoutInputBox()
    {
        if (_input == null) return;
        int y = (Height - _input.PreferredHeight) / 2;
        _input.Location = new Point(36, Math.Max(6, y));
        _input.Width = Math.Max(80, Width - 102);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool overGo = GoButtonBounds.Contains(e.Location);
        bool overStar = StarButtonBounds.Contains(e.Location);
        Cursor = (overGo || overStar) ? Cursors.Hand : Cursors.IBeam;
        if (overGo != _goHovered || overStar != _starHovered)
        {
            _goHovered = overGo;
            _starHovered = overStar;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_goHovered || _starHovered)
        {
            _goHovered = false;
            _starHovered = false;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (StarButtonBounds.Contains(e.Location))
            {
                BookmarkToggled?.Invoke();
            }
            else if (GoButtonBounds.Contains(e.Location))
            {
                NavigateRequested?.Invoke(_input.Text);
            }
            else
            {
                FocusAndSelectAll();
            }
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        _cachedPill ??= UiGeometry.CreateRoundedRect(new RectangleF(1f, 1f, Width - 2f, Height - 2f), 8f);
        g.FillPath(UiPalette.BrushAddressBg, _cachedPill);
        g.DrawPath(_focused ? UiPalette.PenAddressFocus : UiPalette.PenAddressIdle, _cachedPill);

        float lcx = 19f;
        float lcy = Height / 2f;
        if (_isSecureHttps && !_focused)
        {
            g.DrawArc(UiPalette.PenLockEmerald, lcx - 3.5f, lcy - 6f, 7f, 6.5f, 180f, 180f);
            _cachedLockBody ??= UiGeometry.CreateRoundedRect(new RectangleF(lcx - 5f, lcy - 1.2f, 10f, 7.5f), 2f);
            g.DrawPath(UiPalette.PenLockEmerald, _cachedLockBody);
        }
        else
        {
            g.DrawEllipse(UiPalette.PenSearchIcon, lcx - 5f, lcy - 5f, 8.5f, 8.5f);
            g.DrawLine(UiPalette.PenSearchIcon, lcx + 2.2f, lcy + 2.2f, lcx + 5.2f, lcy + 5.2f);
        }

        // Bookmark Star Button inside URL pill
        RectangleF starRect = StarButtonBounds;
        float scx = starRect.X + starRect.Width / 2f;
        float scy = starRect.Y + starRect.Height / 2f;
        PointF[] starPts = new PointF[10];
        for (int i = 0; i < 10; i++)
        {
            double angle = -Math.PI / 2 + i * Math.PI / 5;
            float r = (i % 2 == 0) ? 6.2f : 2.8f;
            starPts[i] = new PointF(scx + (float)(Math.Cos(angle) * r), scy + (float)(Math.Sin(angle) * r));
        }
        if (_isBookmarked)
        {
            g.FillPolygon(UiPalette.BrushGoldStar, starPts);
        }
        else
        {
            g.DrawPolygon(_starHovered ? UiPalette.PenStarHover : UiPalette.PenStarIdle, starPts);
        }

        RectangleF goRect = GoButtonBounds;
        _cachedGoPath ??= UiGeometry.CreateRoundedRect(goRect, 7f);
        g.FillPath(_goHovered ? UiPalette.BrushGoHover : UiPalette.BrushGoIdle, _cachedGoPath);

        float gcx = goRect.X + goRect.Width / 2f;
        float gcy = goRect.Y + goRect.Height / 2f;
        Pen arrowPen = _goHovered ? UiPalette.PenArrowHover : UiPalette.PenArrowIdle;
        g.DrawLine(arrowPen, gcx - 3.5f, gcy, gcx + 3.5f, gcy);
        g.DrawLines(arrowPen, new[]
        {
            new PointF(gcx + 0.5f, gcy - 3.2f),
            new PointF(gcx + 3.8f, gcy),
            new PointF(gcx + 0.5f, gcy + 3.2f)
        });
    }
}

// Lightweight dark rounded popup window for payment gateways (PayPal, MercadoPago, 3DS) & OAuth logins
internal sealed class VeloPopupWindow : Form
{
    public WebView2 WebView { get; }

    public VeloPopupWindow(int width, int height, Icon? appIcon)
    {
        Text = "Velo";
        Icon = appIcon;
        BackColor = Color.FromArgb(13, 15, 21);
        ForeColor = Color.FromArgb(236, 240, 248);
        StartPosition = FormStartPosition.CenterParent;
        Width = Math.Clamp(width > 0 ? width : 520, 360, 1100);
        Height = Math.Clamp(height > 0 ? height : 680, 400, 900);

        WebView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.White
        };
        Controls.Add(WebView);

        Load += (_, _) => NativeWin32.ApplyModernDarkFrame(Handle, rounded: true);
    }

    public event Action<CoreWebView2DownloadStartingEventArgs>? DownloadRequested;

    public void AttachCoreEvents(CoreWebView2 core, string? cleanUserAgent)
    {
        if (!string.IsNullOrEmpty(cleanUserAgent))
        {
            core.Settings.UserAgent = cleanUserAgent;
        }
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.DownloadStarting += (_, e) => DownloadRequested?.Invoke(e);
        try { core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark; } catch { }

        core.DocumentTitleChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(core.DocumentTitle))
                Text = $"{core.DocumentTitle} — Velo";
        };
        core.WindowCloseRequested += (_, _) =>
        {
            if (!IsDisposed) Close();
        };
    }
}

internal sealed class VeloTab
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Title { get; set; } = "New Tab";
    public string CurrentUrl { get; set; } = "https://www.google.com/";
    public string FirstPartyHost { get; set; } = "www.google.com";
    public WebView2 View { get; }
    public RoundedTabPill TabPill { get; }
    public System.Windows.Forms.Timer FreezeTimer { get; }
    public bool IsFrozen { get; set; }

    public VeloTab(WebView2 view, RoundedTabPill tabPill)
    {
        View = view;
        TabPill = tabPill;
        // 30-second non-destructive Tab Freezer timer (never kills or discards the tab)
        FreezeTimer = new System.Windows.Forms.Timer { Interval = 30_000 };
    }
}

internal sealed class VeloWindow : Form
{
    // Synchronized with velo/common/velo_features.cc (Tomex Anti-Preload + Iframe Process Consolidation + V8 Size Opt)
    private static readonly string VeloChromiumArgs = string.Join(" ", new[]
    {
        "--no-first-run",
        "--no-default-browser-check",
        "--no-pings",
        "--no-service-autorun",
        "--disable-background-networking",
        "--disable-component-update",
        "--disable-domain-reliability",
        "--disable-breakpad",
        "--disable-crash-reporter",
        "--disable-client-side-phishing-detection",
        "--disable-default-apps",
        "--disable-sync",
        "--metrics-recording-only",
        "--no-report-upload",
        "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
        "--dns-prefetch-disable",
        "--process-per-site",
        "--renderer-process-limit=4",
        "--num-raster-threads=2",
        "--disk-cache-size=33554432",
        "--media-cache-size=16777216",
        "--enable-quic",
        "--enable-tcp-fast-open",
        "--enable-async-dns",
        "--enable-gpu-rasterization",
        "--enable-oop-rasterization",
        "--enable-checker-imaging",
        "--enable-accelerated-video-decode",
        "--enable-direct-composition-video-overlays",
        "--js-flags=\"--maglev --sparkplug --turbofan --turbo-fast-api-calls --optimize-for-size --concurrent-recompilation --concurrent-marking --parallel-scavenge --lazy-feedback-allocation --wasm-tier-up --max-semi-space-size=8\"",
        "--enable-features=V8VmFuture,ThreadedPreloadScanner,PrecompileInlineScripts,OptimizeDataUrls,CanvasOopRasterization,CompositeBGColorAnimation,MainThreadCompositingPriority,BlinkHeapCompaction,PartitionAllocMemoryReclaimer,CompressParkableStrings,BackForwardCache,HttpCacheNoVarySearch,AvoidUnnecessaryBeforeUnloadCheckSync,AlignWakeUps,QuickIntensiveWakeUpThrottlingAfterLoading,ThrottleDisplayNoneAndVisibilityHiddenCrossOriginIframes",
        "--disable-features=Prerender2,NoStatePrefetch,NetworkPrediction,SpeculativeServiceWorkerWarmUp,OmniboxTriggerForPrerender2,OptimizationHints,OptimizationGuideModelDownloading,OptimizationTargetPrediction,Translate,MediaRouter,CalculateNativeWinOcclusion,SafeBrowsing,ChromeLabs,SidePanelPinning,LensOverlay,SpareRendererForSitePerProcess,HeavyAdIntervention,PrivacySandboxSettings4,TopicsAPI,Fledge,AttributionReportingCrossAppWeb"
    });

    private static readonly HashSet<string> GoogleTrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "rlz", "aqs", "gs_lcrp", "sourceid", "sclient", "client", "ei", "ved", "oq", "gs_lp", "uact"
    };

    private readonly Panel _headerBar;
    private readonly FlowLayoutPanel _tabStrip;
    private readonly VectorIconButton _newTabBtn;
    private readonly VectorIconButton _minBtn;
    private readonly VectorIconButton _maxBtn;
    private readonly VectorIconButton _closeBtn;

    private readonly Panel _toolbarPanel;
    private readonly VectorIconButton _backBtn;
    private readonly VectorIconButton _forwardBtn;
    private readonly VectorIconButton _reloadBtn;
    private readonly VectorIconButton _homeBtn;
    private readonly RoundedAddressPill _addressPill;
    private readonly VectorIconButton _downloadsBtn;
    private readonly VectorIconButton _shieldBtn;
    private readonly VectorIconButton _menuBtn;
    private readonly VeloMenuPopover _menuPopover;
    private readonly VeloDownloadsPopover _downloadsPopover;
    private readonly VeloShieldPopover _shieldPopover;
    private readonly VeloOmniboxDropdown _omniboxDropdown;
    private readonly VeloFindBar _findBar;
    private readonly VeloTabTooltip _tabTooltip;
    private readonly Panel _contentContainer;

    private static readonly HttpClient SharedSuggestHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly HttpClient SharedUpdaterHttp = CreateUpdaterHttpClient();

    private static HttpClient CreateUpdaterHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
        {
            Timeout = TimeSpan.FromMinutes(3)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Velo-Browser-Updater/1.0");
        return client;
    }
    private static readonly string[] TopSites =
    {
        "youtube.com", "google.com", "gemini.google.com", "discord.com",
        "github.com", "twitch.tv", "mercadolibre.com.ar", "netflix.com",
        "instagram.com", "web.whatsapp.com", "x.com", "reddit.com",
        "open.spotify.com", "store.steampowered.com", "chatgpt.com"
    };
    private readonly List<string> _recentDomains = new();
    private readonly List<string> _bookmarks = new();
    private readonly Dictionary<string, CoreWebView2PermissionState> _sitePermissions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _closedTabUrls = new();
    private readonly List<string> _lastSessionUrls = new();
    private VeloRestoreToast? _restoreSessionPopup;
    private VeloSavePromptToast? _savePromptPopup;
    private VeloVaultData _vault = new();
    private readonly Panel _bookmarksBar = new() { Dock = DockStyle.Top, Height = 28, Visible = false, Padding = new Padding(10, 2, 10, 2) };
    private readonly bool _isIncognito;
    private readonly System.Windows.Forms.Timer _suggestDebounceTimer;
    private CancellationTokenSource? _suggestCts;
    private string _pendingSuggestQuery = string.Empty;

    private readonly List<VeloTab> _tabs = new();
    private VeloTab? _activeTab;
    private CoreWebView2Environment? _webViewEnv;
    private CoreWebView2WebResourceResponse? _cachedBlockedResponse;
    private static readonly byte[] BlockedJsonBytes = Encoding.UTF8.GetBytes("{}");
    private readonly Task<CoreWebView2Environment> _envBootTask;

    private long _blockedRequestsCount;
    private long _bootTimeMs;
    private readonly Stopwatch _startupWatch;
    private readonly string _initialUrl;
    private readonly System.Windows.Forms.Timer _ramTrimTimer;
    private readonly System.Windows.Forms.Timer _fsHoverTimer;
    private string _engineScriptlet = string.Empty;
    private string? _cleanChromeUserAgent;

    private bool _isCustomMaximized;
    private bool _isFullScreen;
    private bool _wasMaximizedBeforeFullScreen;
    private Rectangle _restoreBounds = new(120, 70, 1420, 880);

    public VeloWindow(Stopwatch startupWatch, string? initialUrl = null, bool isIncognito = false)
    {
        _startupWatch = startupWatch;
        _isIncognito = isIncognito;
        _initialUrl = string.IsNullOrWhiteSpace(initialUrl) ? "https://www.google.com/" : initialUrl;

        try
        {
            using Process currentProc = Process.GetCurrentProcess();
            currentProc.PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch { }

        _envBootTask = CreateVeloEnvironmentAsync();
        InitializeAdblockScriptletPayload();
        LoadBookmarks();
        LoadSitePermissions();
        if (!_isIncognito) _vault = VeloAutofillVault.Load();
        LoadLastSessionIntoClosedStack();

        Text = _isIncognito ? "Velo Private" : "Velo";
        try
        {
            if (Application.ExecutablePath is string exePath && File.Exists(exePath))
                Icon = Icon.ExtractAssociatedIcon(exePath);
        }
        catch { }
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(720, 460);
        StartPosition = FormStartPosition.CenterScreen;
        Bounds = _restoreBounds;
        BackColor = Color.FromArgb(13, 15, 21);
        ForeColor = Color.FromArgb(236, 240, 248);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        KeyPreview = true;
        DoubleBuffered = true;

        // 1. Unified Top Header Bar
        _headerBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(11, 13, 18),
            Padding = new Padding(10, 4, 146, 0)
        };
        _headerBar.MouseDown += Header_MouseDown;
        _headerBar.MouseMove += Header_MouseMove;
        _headerBar.MouseUp += Header_MouseUp;

        _tabStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent
        };
        _tabStrip.MouseDown += Header_MouseDown;
        _tabStrip.MouseMove += Header_MouseMove;
        _tabStrip.MouseUp += Header_MouseUp;

        _newTabBtn = new VectorIconButton(VectorIconKind.Plus, 32, 32)
        {
            CornerRadius = 10f,
            NormalBg = Color.FromArgb(20, 24, 33),
            HoverBg = Color.FromArgb(36, 43, 58),
            Margin = new Padding(2, 0, 0, 0)
        };
        _newTabBtn.Click += async (_, _) => await CreateNewTabAsync("https://www.google.com/");

        _minBtn = new VectorIconButton(VectorIconKind.Minimize, 46, 34) { CornerRadius = 0f };
        _minBtn.Click += (_, _) => WindowState = FormWindowState.Minimized;

        _maxBtn = new VectorIconButton(VectorIconKind.Maximize, 46, 34) { CornerRadius = 0f };
        _maxBtn.Click += (_, _) => ToggleCustomMaximize();

        _closeBtn = new VectorIconButton(VectorIconKind.CloseWindow, 46, 34)
        {
            CornerRadius = 0f,
            HoverBg = Color.FromArgb(232, 17, 35),
            PressBg = Color.FromArgb(190, 20, 34)
        };
        _closeBtn.Click += (_, _) => Close();

        _headerBar.Controls.Add(_tabStrip);
        _headerBar.Controls.Add(_minBtn);
        _headerBar.Controls.Add(_maxBtn);
        _headerBar.Controls.Add(_closeBtn);
        _headerBar.Resize += (_, _) =>
        {
            LayoutWindowControlButtons();
            UpdateDynamicTabWidths();
        };

        // 2. Unified Rounded Navigation Toolbar
        _toolbarPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(13, 15, 21),
            Padding = new Padding(10, 6, 10, 6)
        };
        _toolbarPanel.MouseDown += Header_MouseDown;
        _toolbarPanel.MouseMove += Header_MouseMove;
        _toolbarPanel.MouseUp += Header_MouseUp;

        _backBtn = new VectorIconButton(VectorIconKind.Back, 34, 34)
        {
            CornerRadius = 11f,
            NormalBg = Color.FromArgb(20, 24, 33),
            Enabled = false
        };
        _backBtn.Click += (_, _) =>
        {
            if (_activeTab?.View.CoreWebView2?.CanGoBack == true)
                _activeTab.View.CoreWebView2.GoBack();
        };

        _forwardBtn = new VectorIconButton(VectorIconKind.Forward, 34, 34)
        {
            CornerRadius = 11f,
            NormalBg = Color.FromArgb(20, 24, 33),
            Enabled = false
        };
        _forwardBtn.Click += (_, _) =>
        {
            if (_activeTab?.View.CoreWebView2?.CanGoForward == true)
                _activeTab.View.CoreWebView2.GoForward();
        };

        _reloadBtn = new VectorIconButton(VectorIconKind.Reload, 34, 34)
        {
            CornerRadius = 8f,
            NormalBg = Color.FromArgb(20, 24, 33)
        };
        _reloadBtn.Click += (_, _) => _activeTab?.View.CoreWebView2?.Reload();

        _homeBtn = new VectorIconButton(VectorIconKind.Home, 34, 34)
        {
            CornerRadius = 8f,
            NormalBg = Color.FromArgb(20, 24, 33)
        };
        _homeBtn.Click += (_, _) =>
        {
            if (_activeTab?.View.CoreWebView2 != null)
            {
                _activeTab.View.CoreWebView2.Navigate("https://www.google.com/");
                _activeTab.View.Focus();
            }
        };

        _addressPill = new RoundedAddressPill();
        _addressPill.NavigateRequested += urlText =>
        {
            HideAllPopovers();
            if (_activeTab?.View.CoreWebView2 != null)
            {
                string targetUrl = ResolveOmniboxInput(urlText);
                _activeTab.View.CoreWebView2.Navigate(targetUrl);
                _activeTab.View.Focus();
            }
        };
        _addressPill.QueryTextChanged += OnAddressBarQueryChanged;
        _addressPill.SuggestionMoveRequested += delta => _omniboxDropdown?.MoveSelection(delta);
        _addressPill.BookmarkToggled += ToggleCurrentPageBookmark;
        _addressPill.DismissSuggestionsRequested += () =>
        {
            if (_omniboxDropdown != null && !_omniboxDropdown.ClientRectangle.Contains(_omniboxDropdown.PointToClient(Cursor.Position)))
            {
                _omniboxDropdown.Visible = false;
            }
        };

        _downloadsBtn = new VectorIconButton(VectorIconKind.Downloads, 34, 34)
        {
            CornerRadius = 11f,
            NormalBg = Color.FromArgb(20, 24, 33),
            HoverBg = Color.FromArgb(32, 39, 54),
            PressBg = Color.FromArgb(40, 50, 70)
        };
        _downloadsBtn.Click += (_, _) => ToggleDownloadsPopover();

        _shieldBtn = new VectorIconButton(VectorIconKind.Shield, 34, 34)
        {
            CornerRadius = 8f,
            NormalBg = Color.FromArgb(20, 24, 33),
            HoverBg = Color.FromArgb(32, 39, 54),
            PressBg = Color.FromArgb(40, 50, 70)
        };
        _shieldBtn.Click += (_, _) => ToggleShieldPopover();

        _menuBtn = new VectorIconButton(VectorIconKind.Menu, 34, 34)
        {
            CornerRadius = 8f,
            NormalBg = Color.FromArgb(20, 24, 33),
            HoverBg = Color.FromArgb(32, 39, 54),
            PressBg = Color.FromArgb(40, 50, 70)
        };

        _menuPopover = new VeloMenuPopover();
        _menuPopover.ItemActivated += OnMenuAction;
        _menuBtn.Click += (_, _) => ToggleMenuPopover();

        _toolbarPanel.Controls.Add(_backBtn);
        _toolbarPanel.Controls.Add(_forwardBtn);
        _toolbarPanel.Controls.Add(_reloadBtn);
        _toolbarPanel.Controls.Add(_homeBtn);
        _toolbarPanel.Controls.Add(_addressPill);
        _toolbarPanel.Controls.Add(_downloadsBtn);
        _toolbarPanel.Controls.Add(_shieldBtn);
        _toolbarPanel.Controls.Add(_menuBtn);
        _toolbarPanel.Paint += (_, e) =>
        {
            e.Graphics.DrawLine(UiPalette.PenDivider, 0, _toolbarPanel.Height - 1, _toolbarPanel.Width, _toolbarPanel.Height - 1);
        };
        _toolbarPanel.Resize += (_, _) => LayoutToolbarControls();

        // 3. Content Area & Floating Popovers
        _contentContainer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(13, 15, 21)
        };

        _downloadsPopover = new VeloDownloadsPopover(persistToDisk: !_isIncognito);
        _downloadsPopover.ActiveDownloadsStateChanged += () =>
        {
            _downloadsBtn.HasActiveBadge = _downloadsPopover.HasActiveDownloads;
            _downloadsBtn.Invalidate();
        };

        _shieldPopover = new VeloShieldPopover();
        _shieldPopover.ThemeColorSelected += color => ApplyAndSaveThemeColor(color);
        _shieldPopover.SetDefaultBrowserRequested += () => OpenDefaultBrowserSettings();
        _shieldPopover.IncognitoRequested += () =>
        {
            HideAllPopovers();
            var incog = new VeloWindow(Stopwatch.StartNew(), "https://www.google.com/", isIncognito: true);
            incog.Show();
        };
        _shieldPopover.ImportDataRequested += () =>
        {
            HideAllPopovers();
            OpenImportDataDialog();
        };
        _shieldPopover.VaultRequested += () =>
        {
            HideAllPopovers();
            OpenVaultDialog();
        };
        _shieldPopover.UpdateActionRequested += async () => await HandleUpdateActionAsync();

        _omniboxDropdown = new VeloOmniboxDropdown();
        _omniboxDropdown.SuggestionChosen += text =>
        {
            _omniboxDropdown.Visible = false;
            if (_activeTab?.View.CoreWebView2 != null)
            {
                _activeTab.View.CoreWebView2.Navigate(ResolveOmniboxInput(text));
                _activeTab.View.Focus();
            }
        };

        _suggestDebounceTimer = new System.Windows.Forms.Timer { Interval = 65 };
        _suggestDebounceTimer.Tick += async (_, _) =>
        {
            _suggestDebounceTimer.Stop();
            await FetchGoogleSuggestionsAsync(_pendingSuggestQuery);
        };

        _findBar = new VeloFindBar();
        _findBar.FindRequested += (q, backward) =>
        {
            if (_activeTab?.View.CoreWebView2 == null || string.IsNullOrEmpty(q)) return;
            string escaped = JsonSerializer.Serialize(q);
            _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync($"window.find({escaped}, false, {(backward ? "true" : "false")}, true, false, true, false);");
        };
        _findBar.CloseRequested += () =>
        {
            _findBar.Visible = false;
            _activeTab?.View.Focus();
        };

        _tabTooltip = new VeloTabTooltip();
        Controls.Add(_tabTooltip);
        Controls.Add(_findBar);
        Controls.Add(_omniboxDropdown);
        Controls.Add(_menuPopover);
        Controls.Add(_downloadsPopover);
        Controls.Add(_shieldPopover);
        Controls.Add(_contentContainer);
        Controls.Add(_bookmarksBar);
        Controls.Add(_toolbarPanel);
        Controls.Add(_headerBar);

        _bookmarksBar.BackColor = Color.FromArgb(14, 17, 24);
        RebuildBookmarksBar();

        FormClosing += (_, _) => OnVeloFormClosing();

        Load += (_, _) =>
        {
            NativeWin32.ApplyModernDarkFrame(Handle, rounded: true);
            LoadSavedThemeColor();
            ToggleCustomMaximize();
            LayoutWindowControlButtons();
            LayoutToolbarControls();
        };

        Shown += async (_, _) => await CompleteStartupAsync();

        // Trim working set every 45s instead of 15s to prevent periodic process-enumeration micro-stutters
        _ramTrimTimer = new System.Windows.Forms.Timer { Interval = 45_000 };
        _ramTrimTimer.Tick += (_, _) => NativeWin32.TrimEntireBrowserTreeWorkingSet();
        _ramTrimTimer.Start();

        // Lightweight top-edge hover detector active ONLY during fullscreen so user can switch tabs with mouse
        _fsHoverTimer = new System.Windows.Forms.Timer { Interval = 120 };
        _fsHoverTimer.Tick += (_, _) =>
        {
            if (!_isFullScreen || IsDisposed || Form.ActiveForm != this) return;
            Point pt = PointToClient(Cursor.Position);
            if (!_headerBar.Visible && pt.Y >= 0 && pt.Y <= 5 && pt.X >= 0 && pt.X <= Width)
            {
                _headerBar.Visible = true;
                _headerBar.BringToFront();
                LayoutWindowControlButtons();
            }
            else if (_headerBar.Visible && pt.Y > _headerBar.Height + 16)
            {
                _headerBar.Visible = false;
            }
        };
    }

    private void OpenImportDataDialog()
    {
        var browsers = VeloBrowserImporter.DetectBrowsers();
        using var dlg = new Form
        {
            Text = "Importar datos a Velo",
            Size = new Size(430, 355),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Color.FromArgb(14, 17, 23),
            ForeColor = Color.FromArgb(241, 245, 255)
        };
        dlg.Load += (_, _) => NativeWin32.ApplyModernDarkFrame(dlg.Handle, rounded: true);

        var title = new Label
        {
            Text = "Importar marcadores y sitios frecuentes",
            Font = UiPalette.FontTitleBold,
            ForeColor = Color.FromArgb(110, 231, 183),
            AutoSize = true,
            Location = new Point(20, 18)
        };
        var sub = new Label
        {
            Text = "Elegí el navegador desde el cual querés traer tus datos:",
            Font = UiPalette.FontSub,
            ForeColor = Color.FromArgb(164, 176, 200),
            AutoSize = true,
            Location = new Point(20, 44)
        };
        var statusLbl = new Label
        {
            Text = "",
            Font = UiPalette.FontChip,
            ForeColor = Color.FromArgb(110, 231, 183),
            AutoSize = false,
            Size = new Size(375, 40),
            Location = new Point(20, 268)
        };

        dlg.Controls.Add(title);
        dlg.Controls.Add(sub);
        dlg.Controls.Add(statusLbl);

        void RunImport(string id, string displayName)
        {
            var (urls, domains) = VeloBrowserImporter.Import(id);
            int addedBm = 0;
            foreach (string u in urls)
            {
                if (!_bookmarks.Contains(u, StringComparer.OrdinalIgnoreCase))
                {
                    _bookmarks.Add(u);
                    addedBm++;
                }
            }
            int addedDom = 0;
            foreach (string d in domains)
            {
                if (!_recentDomains.Contains(d, StringComparer.OrdinalIgnoreCase))
                {
                    _recentDomains.Add(d);
                    addedDom++;
                }
            }
            if (addedBm > 0)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(BookmarksFilePath);
                    if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllLines(BookmarksFilePath, _bookmarks);
                }
                catch { }
                _bookmarksBar.Visible = true;
                RebuildBookmarksBar();
            }
            statusLbl.Text = (addedBm > 0 || addedDom > 0)
                ? $"✓ {displayName}: +{addedBm} marcadores y +{addedDom} sitios importados."
                : $"No se encontraron datos nuevos en {displayName} (o ya estaban importados).";
        }

        int y = 76;
        foreach (var (id, name, found) in browsers)
        {
            var btn = new Button
            {
                Text = found ? $"Importar desde {name}" : $"{name} (no detectado)",
                Enabled = found,
                Size = new Size(375, 36),
                Location = new Point(20, y),
                FlatStyle = FlatStyle.Flat,
                BackColor = found ? Color.FromArgb(24, 30, 44) : Color.FromArgb(18, 21, 28),
                ForeColor = found ? Color.FromArgb(241, 245, 255) : Color.FromArgb(100, 112, 134),
                Font = UiPalette.FontRowBold,
                Cursor = found ? Cursors.Hand : Cursors.Default
            };
            btn.FlatAppearance.BorderColor = found ? Color.FromArgb(52, 64, 88) : Color.FromArgb(30, 36, 48);
            string bid = id, bname = name;
            btn.Click += (_, _) => RunImport(bid, bname);
            dlg.Controls.Add(btn);
            y += 44;
        }

        dlg.ShowDialog(this);
    }

    private const string VeloAutofillFormScript = """
        (() => {
            if (window.__veloAutofillHooked) return;
            window.__veloAutofillHooked = true;
            const post = (obj) => { try { window.chrome?.webview?.postMessage(JSON.stringify(obj)); } catch (_) {} };
            const scanAndSend = (root) => {
                const scope = root && root.querySelectorAll ? root : document;
                const pw = scope.querySelector('input[type="password"]');
                if (pw && pw.value && pw.value.length >= 2) {
                    const userInp = scope.querySelector('input[type="email"], input[autocomplete*="user" i], input[name*="user" i], input[name*="email" i], input[id*="email" i], input[type="text"]');
                    post({ type: 'velo_save_login', host: location.hostname, user: userInp ? (userInp.value || '') : '', pass: pw.value });
                    return;
                }
                const ccInp = scope.querySelector('input[autocomplete="cc-number"], input[name*="card" i], input[id*="card" i], input[name*="tarjeta" i], input[placeholder*="tarjeta" i], input[placeholder*="card" i]');
                if (ccInp) {
                    const digits = (ccInp.value || '').replace(/\D/g, '');
                    if (digits.length >= 13 && digits.length <= 19) {
                        const expInp = scope.querySelector('input[autocomplete="cc-exp"], input[name*="exp" i], input[placeholder*="MM" i]');
                        const nameInp = scope.querySelector('input[autocomplete="cc-name"], input[name*="holder" i], input[name*="titular" i]');
                        post({ type: 'velo_save_card', number: digits, expiry: expInp ? (expInp.value || '') : '', holder: nameInp ? (nameInp.value || '') : '' });
                    }
                }
            };
            document.addEventListener('submit', (e) => scanAndSend(e.target), true);
            document.addEventListener('click', (e) => {
                const btn = e.target && e.target.closest ? e.target.closest('button, input[type="submit"]') : null;
                if (btn) scanAndSend(btn.form || document);
            }, true);
        })();
        """;

    private void OnWebViewAutofillMessage(VeloTab tab, string rawJson)
    {
        if (_isIncognito || string.IsNullOrWhiteSpace(rawJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("type", out JsonElement typeEl)) return;
            string kind = typeEl.GetString() ?? "";

            if (kind == "velo_save_login")
            {
                string host = root.TryGetProperty("host", out var hEl) ? (hEl.GetString() ?? tab.FirstPartyHost) : tab.FirstPartyHost;
                string user = root.TryGetProperty("user", out var uEl) ? (uEl.GetString() ?? "") : "";
                string pass = root.TryGetProperty("pass", out var pEl) ? (pEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(pass)) return;

                bool exists = _vault.Logins.Any(l =>
                    l.Host.Equals(host, StringComparison.OrdinalIgnoreCase) &&
                    l.Username.Equals(user, StringComparison.OrdinalIgnoreCase) &&
                    l.Password == pass);
                if (exists) return;

                ShowSavePrompt(
                    $"¿Guardar contraseña en {host}?",
                    string.IsNullOrWhiteSpace(user) ? "Contraseña detectada al iniciar sesión" : $"Usuario: {user}",
                    () =>
                    {
                        _vault.Logins.RemoveAll(l => l.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && l.Username.Equals(user, StringComparison.OrdinalIgnoreCase));
                        _vault.Logins.Insert(0, new VeloSavedLogin { Host = host, Username = user, Password = pass });
                        VeloAutofillVault.Save(_vault);
                    });
            }
            else if (kind == "velo_save_card")
            {
                string num = root.TryGetProperty("number", out var nEl) ? (nEl.GetString() ?? "") : "";
                string exp = root.TryGetProperty("expiry", out var eEl) ? (eEl.GetString() ?? "") : "";
                string holder = root.TryGetProperty("holder", out var hoEl) ? (hoEl.GetString() ?? "") : "";
                if (num.Length < 13) return;

                string last4 = num[^4..];
                if (_vault.Cards.Any(c => c.Number == num)) return;

                ShowSavePrompt(
                    $"¿Guardar tarjeta terminada en {last4}?",
                    string.IsNullOrWhiteSpace(exp) ? "Autocompletar seguro (sin CVV)" : $"Vence: {exp} · Sin CVV",
                    () =>
                    {
                        _vault.Cards.Insert(0, new VeloSavedCard { Number = num, Expiry = exp, Holder = holder });
                        VeloAutofillVault.Save(_vault);
                    });
            }
        }
        catch { }
    }

    private void ShowSavePrompt(string title, string subtitle, Action onSave)
    {
        if (_savePromptPopup != null)
        {
            Controls.Remove(_savePromptPopup);
            _savePromptPopup.Dispose();
            _savePromptPopup = null;
        }

        var toast = new VeloSavePromptToast(title, subtitle, "Guardar")
        {
            Location = new Point(Width - 434, _headerBar.Height + _toolbarPanel.Height + (_restoreSessionPopup != null ? 84 : 10))
        };

        void Dismiss()
        {
            if (_savePromptPopup == toast)
            {
                Controls.Remove(toast);
                toast.Dispose();
                _savePromptPopup = null;
            }
        }

        toast.Dismissed += Dismiss;
        toast.ActionClicked += () =>
        {
            onSave();
            Dismiss();
        };

        _savePromptPopup = toast;
        Controls.Add(toast);
        toast.BringToFront();
    }

    private void OpenVaultDialog()
    {
        using var dlg = new Form
        {
            Text = "Bóveda de Contraseñas y Tarjetas (DPAPI)",
            Size = new Size(470, 420),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = UiPalette.BrushPopoverBg.Color,
            ForeColor = Color.FromArgb(241, 245, 255)
        };
        dlg.Load += (_, _) => NativeWin32.ApplyModernDarkFrame(dlg.Handle, rounded: true);

        var title = new Label
        {
            Text = $"Bóveda Velo ({_vault.Logins.Count} contraseñas · {_vault.Cards.Count} tarjetas)",
            Font = UiPalette.FontTitleBold,
            ForeColor = Color.FromArgb(0, 221, 255),
            AutoSize = true,
            Location = new Point(18, 16)
        };

        var list = new ListBox
        {
            Location = new Point(18, 48),
            Size = new Size(418, 260),
            BackColor = UiPalette.BrushAddressBg.Color,
            ForeColor = Color.FromArgb(241, 245, 255),
            BorderStyle = BorderStyle.FixedSingle,
            Font = UiPalette.FontRowRegular
        };

        void RefreshList()
        {
            list.Items.Clear();
            foreach (var l in _vault.Logins)
                list.Items.Add($"[Clave] {l.Host} — {l.Username}");
            foreach (var c in _vault.Cards)
                list.Items.Add($"[Tarjeta] •••• {c.Last4} ({(string.IsNullOrWhiteSpace(c.Expiry) ? "Sin venc." : c.Expiry)})");
            if (list.Items.Count == 0)
                list.Items.Add("Todavía no guardaste contraseñas ni tarjetas.");
        }
        RefreshList();

        var btnFill = new Button
        {
            Text = "Rellenar en esta página",
            Size = new Size(165, 32),
            Location = new Point(18, 322),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 221, 255),
            ForeColor = Color.FromArgb(18, 20, 26),
            Font = UiPalette.FontChip,
            Cursor = Cursors.Hand
        };
        btnFill.FlatAppearance.BorderSize = 0;
        btnFill.Click += (_, _) =>
        {
            int idx = list.SelectedIndex;
            if (idx < 0 || _activeTab?.View.CoreWebView2 == null) return;
            if (idx < _vault.Logins.Count)
            {
                var l = _vault.Logins[idx];
                string uJson = JsonSerializer.Serialize(l.Username);
                string pJson = JsonSerializer.Serialize(l.Password);
                _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync(
                    $"(() => {{ const u = document.querySelector('input[type=\"email\"], input[autocomplete*=\"user\" i], input[name*=\"user\" i], input[type=\"text\"]'); const p = document.querySelector('input[type=\"password\"]'); const setV = (el, val) => {{ if (!el) return; el.focus(); el.value = val; el.dispatchEvent(new Event('input', {{bubbles:true}})); el.dispatchEvent(new Event('change', {{bubbles:true}})); }}; setV(u, {uJson}); setV(p, {pJson}); }})();");
                dlg.Close();
            }
            else
            {
                int cIdx = idx - _vault.Logins.Count;
                if (cIdx >= 0 && cIdx < _vault.Cards.Count)
                {
                    var c = _vault.Cards[cIdx];
                    string nJson = JsonSerializer.Serialize(c.Number);
                    string eJson = JsonSerializer.Serialize(c.Expiry);
                    string hJson = JsonSerializer.Serialize(c.Holder);
                    _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync(
                        $"(() => {{ const setV = (sel, val) => {{ const el = document.querySelector(sel); if (!el || !val) return; el.focus(); el.value = val; el.dispatchEvent(new Event('input', {{bubbles:true}})); el.dispatchEvent(new Event('change', {{bubbles:true}})); }}; setV('input[autocomplete=\"cc-number\"], input[name*=\"card\" i], input[name*=\"tarjeta\" i]', {nJson}); setV('input[autocomplete=\"cc-exp\"], input[name*=\"exp\" i]', {eJson}); setV('input[autocomplete=\"cc-name\"], input[name*=\"holder\" i], input[name*=\"titular\" i]', {hJson}); }})();");
                    dlg.Close();
                }
            }
        };

        var btnGPay = new Button
        {
            Text = "Google Pay",
            Size = new Size(110, 32),
            Location = new Point(192, 322),
            FlatStyle = FlatStyle.Flat,
            BackColor = UiPalette.BrushRowIdle.Color,
            ForeColor = Color.FromArgb(241, 245, 255),
            Font = UiPalette.FontChip,
            Cursor = Cursors.Hand
        };
        btnGPay.Click += (_, _) =>
        {
            dlg.Close();
            _ = CreateNewTabAsync("https://pay.google.com/");
        };

        var btnDel = new Button
        {
            Text = "Borrar",
            Size = new Size(125, 32),
            Location = new Point(311, 322),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(58, 26, 32),
            ForeColor = Color.FromArgb(248, 113, 113),
            Font = UiPalette.FontChip,
            Cursor = Cursors.Hand
        };
        btnDel.Click += (_, _) =>
        {
            int idx = list.SelectedIndex;
            if (idx < 0) return;
            if (idx < _vault.Logins.Count) _vault.Logins.RemoveAt(idx);
            else if (idx - _vault.Logins.Count < _vault.Cards.Count) _vault.Cards.RemoveAt(idx - _vault.Logins.Count);
            VeloAutofillVault.Save(_vault);
            RefreshList();
        };

        dlg.Controls.Add(title);
        dlg.Controls.Add(list);
        dlg.Controls.Add(btnFill);
        dlg.Controls.Add(btnGPay);
        dlg.Controls.Add(btnDel);
        dlg.ShowDialog(this);
    }

    private static string ThemeFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "theme.txt");

    private void LoadSavedThemeColor()
    {
        try
        {
            Color defaultProton = Color.FromArgb(43, 42, 51);
            if (File.Exists(ThemeFilePath))
            {
                int argb = int.Parse(File.ReadAllText(ThemeFilePath).Trim());
                Color saved = Color.FromArgb(argb);
                // Upgrade legacy dark default to Firefox Proton Dark seamlessly
                if (saved.R == 13 && saved.G == 15 && saved.B == 21)
                    ApplyAndSaveThemeColor(defaultProton, saveToDisk: true);
                else
                    ApplyAndSaveThemeColor(saved, saveToDisk: false);
            }
            else
            {
                ApplyAndSaveThemeColor(defaultProton, saveToDisk: false);
            }
        }
        catch { ApplyAndSaveThemeColor(Color.FromArgb(43, 42, 51), saveToDisk: false); }
    }

    private void ApplyAndSaveThemeColor(Color baseColor, bool saveToDisk = true)
    {
        UiPalette.ApplyTheme(baseColor);

        Color header = UiPalette.Blend(baseColor, Color.Black, 0.34f);
        Color toolbar = baseColor;
        Color btnHover = UiPalette.Blend(baseColor, Color.White, 0.14f);

        BackColor = toolbar;
        _headerBar.BackColor = header;
        _toolbarPanel.BackColor = toolbar;
        _bookmarksBar.BackColor = toolbar;
        _contentContainer.BackColor = header;

        // Flat Firefox Proton toolbar buttons (transparent at rest, subtle rounded hover)
        _newTabBtn.NormalBg = header;
        _newTabBtn.HoverBg = btnHover;
        _newTabBtn.Invalidate();

        foreach (VectorIconButton btn in new[] { _backBtn, _forwardBtn, _reloadBtn, _homeBtn, _downloadsBtn, _shieldBtn, _menuBtn })
        {
            btn.NormalBg = toolbar;
            btn.HoverBg = btnHover;
            btn.Invalidate();
        }
        _minBtn.NormalBg = header;
        _minBtn.HoverBg = btnHover;
        _maxBtn.NormalBg = header;
        _maxBtn.HoverBg = btnHover;
        _closeBtn.NormalBg = header;
        _minBtn.Invalidate();
        _maxBtn.Invalidate();
        _closeBtn.Invalidate();

        _addressPill.SyncThemeColors();
        foreach (VeloTab t in _tabs)
        {
            t.TabPill.Invalidate();
        }

        _shieldPopover.ActiveThemeColor = baseColor;
        _shieldPopover.BackColor = UiPalette.BrushPopoverBg.Color;
        _downloadsPopover.BackColor = UiPalette.BrushPopoverBg.Color;
        _menuPopover.BackColor = UiPalette.BrushPopoverBg.Color;
        _tabTooltip.BackColor = UiPalette.BrushPopoverBg.Color;
        _omniboxDropdown.BackColor = UiPalette.BrushPopoverBg.Color;
        if (_restoreSessionPopup != null)
        {
            _restoreSessionPopup.BackColor = UiPalette.BrushPopoverBg.Color;
            _restoreSessionPopup.Invalidate();
        }
        if (_savePromptPopup != null)
        {
            _savePromptPopup.BackColor = UiPalette.BrushPopoverBg.Color;
            _savePromptPopup.Invalidate();
        }
        _shieldPopover.Invalidate();
        _downloadsPopover.Invalidate();
        _menuPopover.Invalidate();

        if (saveToDisk)
        {
            try
            {
                string? dir = Path.GetDirectoryName(ThemeFilePath);
                if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(ThemeFilePath, baseColor.ToArgb().ToString());
            }
            catch { }
        }
    }

    private void ToggleDownloadsPopover()
    {
        if (_downloadsPopover.Visible)
        {
            HideAllPopovers();
        }
        else
        {
            HideAllPopovers();
            _downloadsPopover.Location = new Point(Width - _downloadsPopover.Width - 52, _headerBar.Height + _toolbarPanel.Height + 4);
            _downloadsBtn.IsActiveToggle = true;
            _downloadsBtn.Invalidate();
            _downloadsPopover.Visible = true;
            _downloadsPopover.BringToFront();
        }
    }

    private void ToggleShieldPopover()
    {
        if (_shieldPopover.Visible)
        {
            HideAllPopovers();
        }
        else
        {
            HideAllPopovers();
            RefreshShieldPopoverStats();
            _shieldPopover.Location = new Point(Width - _shieldPopover.Width - 14, _headerBar.Height + _toolbarPanel.Height + 4);
            _shieldBtn.IsActiveToggle = true;
            _shieldBtn.Invalidate();
            _shieldPopover.Visible = true;
            _shieldPopover.BringToFront();
        }
    }

    private void HideAllPopovers()
    {
        if (_shieldPopover != null && _shieldPopover.Visible)
        {
            _shieldPopover.Visible = false;
            _shieldBtn.IsActiveToggle = false;
            _shieldBtn.Invalidate();
        }
        if (_downloadsPopover != null && _downloadsPopover.Visible)
        {
            _downloadsPopover.Visible = false;
            _downloadsBtn.IsActiveToggle = false;
            _downloadsBtn.Invalidate();
        }
        if (_omniboxDropdown != null && _omniboxDropdown.Visible)
        {
            _omniboxDropdown.Visible = false;
        }
        if (_menuPopover != null && _menuPopover.Visible)
        {
            _menuPopover.Visible = false;
            _menuBtn.IsActiveToggle = false;
            _menuBtn.Invalidate();
        }
    }

    private void ToggleMenuPopover()
    {
        if (_menuPopover.Visible)
        {
            HideAllPopovers();
        }
        else
        {
            HideAllPopovers();
            _menuPopover.ZoomPercent = _activeTab != null ? (int)Math.Round(_activeTab.View.ZoomFactor * 100) : 100;
            _menuPopover.Location = new Point(Width - _menuPopover.Width - 10, _headerBar.Height + _toolbarPanel.Height + 4);
            _menuBtn.IsActiveToggle = true;
            _menuBtn.Invalidate();
            _menuPopover.Visible = true;
            _menuPopover.BringToFront();
        }
    }

    private void RefreshShieldPopoverStats()
    {
        _shieldPopover.AppVersionText = $"v{CurrentAppVersion.Major}.{CurrentAppVersion.Minor}.{Math.Max(0, CurrentAppVersion.Build)}";
        _shieldPopover.BlockedCount = _blockedRequestsCount;
        _shieldPopover.FrozenTabsCount = _tabs.Count(t => t.IsFrozen);
        _shieldPopover.ShellRamMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
        _shieldPopover.BootMs = _bootTimeMs;
        if (_shieldPopover.Visible)
        {
            _shieldPopover.Invalidate();
        }
    }

    private static Task<CoreWebView2Environment> CreateVeloEnvironmentAsync()
    {
        string userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VeloBrowser", "UserData");
        var options = new CoreWebView2EnvironmentOptions(additionalBrowserArguments: VeloChromiumArgs);
        return CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
    }

    private void InitializeAdblockScriptletPayload()
    {
        try
        {
            _engineScriptlet = RustAdblockFfi.GetEngineScriptlet();
        }
        catch
        {
            _engineScriptlet = string.Empty;
        }
    }

    private void LayoutWindowControlButtons()
    {
        int right = _headerBar.Width;
        _closeBtn.Location = new Point(right - 46, 0);
        _maxBtn.Location = new Point(right - 92, 0);
        _minBtn.Location = new Point(right - 138, 0);
    }

    private void LayoutToolbarControls()
    {
        int cy = (_toolbarPanel.Height - 34) / 2;
        _backBtn.Location = new Point(10, cy);
        _forwardBtn.Location = new Point(46, cy);
        _reloadBtn.Location = new Point(82, cy);
        _homeBtn.Location = new Point(118, cy);

        _menuBtn.Location = new Point(_toolbarPanel.Width - _menuBtn.Width - 10, cy);
        _shieldBtn.Location = new Point(_menuBtn.Left - _shieldBtn.Width - 4, cy);
        _downloadsBtn.Location = new Point(_shieldBtn.Left - _downloadsBtn.Width - 4, cy);

        int leftLimit = 164;
        int rightLimit = _downloadsBtn.Left - 12;
        int available = Math.Max(240, rightLimit - leftLimit);
        _addressPill.Bounds = new Rectangle(leftLimit, cy, available, 34);

        if (_shieldPopover != null && _shieldPopover.Visible)
        {
            _shieldPopover.Location = new Point(Width - _shieldPopover.Width - 48, _headerBar.Height + _toolbarPanel.Height + 4);
        }
        if (_downloadsPopover != null && _downloadsPopover.Visible)
        {
            _downloadsPopover.Location = new Point(Width - _downloadsPopover.Width - 86, _headerBar.Height + _toolbarPanel.Height + 4);
        }
        if (_menuPopover != null && _menuPopover.Visible)
        {
            _menuPopover.Location = new Point(Width - _menuPopover.Width - 10, _headerBar.Height + _toolbarPanel.Height + 4);
        }
        if (_omniboxDropdown != null)
        {
            _omniboxDropdown.Left = _addressPill.Left;
            _omniboxDropdown.Top = _headerBar.Height + _toolbarPanel.Height + 2;
            _omniboxDropdown.Width = _addressPill.Width;
        }
        if (_findBar != null && _findBar.Visible)
        {
            _findBar.Location = new Point(Width - _findBar.Width - 18, _headerBar.Height + _toolbarPanel.Height + 8);
        }
    }

    private bool _isPotentialDrag;
    private Point _dragStartScreenPoint;

    private void Header_MouseDown(object? sender, MouseEventArgs e)
    {
        HideAllPopovers();
        if (_isFullScreen) return;

        // Prevent clicks on disabled toolbar buttons (like Back/Forward on first page)
        // from falling through to the toolbar and triggering window drag/unmaximize.
        if (sender == _toolbarPanel &&
            (_backBtn.Bounds.Contains(e.Location) ||
             _forwardBtn.Bounds.Contains(e.Location) ||
             _reloadBtn.Bounds.Contains(e.Location) ||
             _homeBtn.Bounds.Contains(e.Location) ||
             _addressPill.Bounds.Contains(e.Location) ||
             _downloadsBtn.Bounds.Contains(e.Location) ||
             _shieldBtn.Bounds.Contains(e.Location) ||
             _menuBtn.Bounds.Contains(e.Location)))
        {
            return;
        }

        if (e.Button == MouseButtons.Left && e.Clicks == 2)
        {
            _isPotentialDrag = false;
            ToggleCustomMaximize();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            if (!_isCustomMaximized)
            {
                NativeWin32.ReleaseCapture();
                NativeWin32.SendMessage(Handle, NativeWin32.WM_NCLBUTTONDOWN, NativeWin32.HT_CAPTION, 0);
            }
            else
            {
                _isPotentialDrag = true;
                _dragStartScreenPoint = Cursor.Position;
            }
        }
    }

    private void Header_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isPotentialDrag || e.Button != MouseButtons.Left) return;

        Point cur = Cursor.Position;
        if (Math.Abs(cur.X - _dragStartScreenPoint.X) > 5 || Math.Abs(cur.Y - _dragStartScreenPoint.Y) > 5)
        {
            _isPotentialDrag = false;
            if (_isCustomMaximized)
            {
                Rectangle work = Screen.FromHandle(Handle).WorkingArea;
                double ratio = work.Width > 0 ? (double)cur.X / work.Width : 0.5;
                ToggleCustomMaximize();
                Left = cur.X - (int)(Width * ratio);
                Top = Math.Max(work.Top, cur.Y - 18);
            }
            NativeWin32.ReleaseCapture();
            NativeWin32.SendMessage(Handle, NativeWin32.WM_NCLBUTTONDOWN, NativeWin32.HT_CAPTION, 0);
        }
    }

    private void Header_MouseUp(object? sender, MouseEventArgs e)
    {
        _isPotentialDrag = false;
    }

    private void ToggleCustomMaximize()
    {
        if (_isFullScreen)
        {
            SetFullScreenMode(false);
            return;
        }

        Screen screen = Screen.FromHandle(Handle);
        if (!_isCustomMaximized)
        {
            _restoreBounds = Bounds;
            _isCustomMaximized = true;
            _maxBtn.IconKind = VectorIconKind.Restore;
            NativeWin32.ApplyModernDarkFrame(Handle, rounded: false);
            Bounds = screen.WorkingArea;
        }
        else
        {
            _isCustomMaximized = false;
            _maxBtn.IconKind = VectorIconKind.Maximize;
            NativeWin32.ApplyModernDarkFrame(Handle, rounded: true);
            Bounds = _restoreBounds;
        }
        _maxBtn.Invalidate();
        LayoutWindowControlButtons();
        LayoutToolbarControls();
    }

    // =========================================================================
    // TRUE 100% MONITOR FULLSCREEN (COVERS TASKBAR, TABS & ADDRESS BAR)
    // =========================================================================
    private void SetFullScreenMode(bool fullScreen)
    {
        if (_isFullScreen == fullScreen) return;
        _isFullScreen = fullScreen;
        HideAllPopovers();

        Screen screen = Screen.FromHandle(Handle);

        if (fullScreen)
        {
            _wasMaximizedBeforeFullScreen = _isCustomMaximized;
            if (!_isCustomMaximized)
            {
                _restoreBounds = Bounds;
            }

            _headerBar.Visible = false;
            _toolbarPanel.Visible = false;
            NativeWin32.ApplyModernDarkFrame(Handle, rounded: false);

            // Never force TopMost=true in fullscreen so Alt+Tab / Win key can switch to other apps freely;
            // borderless Bounds = screen.Bounds already covers the taskbar while Velo is active.
            TopMost = false;
            Bounds = screen.Bounds;
            _contentContainer.BringToFront();
            _activeTab?.View.Focus();
            _fsHoverTimer.Start();
        }
        else
        {
            _fsHoverTimer.Stop();
            TopMost = false;
            _headerBar.Visible = true;
            _toolbarPanel.Visible = true;

            if (_activeTab?.View.CoreWebView2?.ContainsFullScreenElement == true)
            {
                _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen().catch(()=>{});");
            }

            if (_wasMaximizedBeforeFullScreen)
            {
                _isCustomMaximized = true;
                _maxBtn.IconKind = VectorIconKind.Restore;
                NativeWin32.ApplyModernDarkFrame(Handle, rounded: false);
                Bounds = screen.WorkingArea;
            }
            else
            {
                _isCustomMaximized = false;
                _maxBtn.IconKind = VectorIconKind.Maximize;
                NativeWin32.ApplyModernDarkFrame(Handle, rounded: true);
                Bounds = _restoreBounds;
            }

            LayoutWindowControlButtons();
            LayoutToolbarControls();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            SetFullScreenMode(!_isFullScreen);
            return true;
        }
        if (keyData == Keys.Escape)
        {
            if (_findBar.Visible)
            {
                _findBar.Visible = false;
                _activeTab?.View.Focus();
                return true;
            }
            if (_shieldPopover.Visible || _downloadsPopover.Visible)
            {
                HideAllPopovers();
                return true;
            }
            if (_isFullScreen)
            {
                SetFullScreenMode(false);
                return true;
            }
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            _findBar.Location = new Point(Width - _findBar.Width - 18, _headerBar.Height + _toolbarPanel.Height + 8);
            _findBar.OpenAndFocus();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.B))
        {
            _bookmarksBar.Visible = !_bookmarksBar.Visible;
            if (_bookmarksBar.Visible) RebuildBookmarksBar();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.T))
        {
            if (_closedTabUrls.Count > 0)
            {
                _ = CreateNewTabAsync(_closedTabUrls.Pop());
            }
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.N))
        {
            var incog = new VeloWindow(Stopwatch.StartNew(), "https://www.google.com/", isIncognito: true);
            incog.Show();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.P) && _activeTab?.View.CoreWebView2 != null)
        {
            _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync("(() => { const v = document.querySelector('video'); if (v && document.pictureInPictureEnabled) { document.pictureInPictureElement ? document.exitPictureInPicture() : v.requestPictureInPicture().catch(()=>{}); } })();");
            return true;
        }
        if (keyData == (Keys.Control | Keys.Tab) && _tabs.Count > 1 && _activeTab != null)
        {
            int next = (_tabs.IndexOf(_activeTab) + 1) % _tabs.Count;
            ActivateTab(_tabs[next]);
            return true;
        }
        if (keyData == (Keys.Control | Keys.Shift | Keys.Tab) && _tabs.Count > 1 && _activeTab != null)
        {
            int prev = (_tabs.IndexOf(_activeTab) - 1 + _tabs.Count) % _tabs.Count;
            ActivateTab(_tabs[prev]);
            return true;
        }
        if ((keyData & Keys.Control) == Keys.Control && (keyData & Keys.Shift) == 0)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k >= Keys.D1 && k <= Keys.D9 && _tabs.Count > 0)
            {
                int idx = (k == Keys.D9) ? _tabs.Count - 1 : Math.Min((int)(k - Keys.D1), _tabs.Count - 1);
                ActivateTab(_tabs[idx]);
                return true;
            }
            if ((k == Keys.Oemplus || k == Keys.Add) && _activeTab != null)
            {
                _activeTab.View.ZoomFactor = Math.Min(3.0, _activeTab.View.ZoomFactor + 0.1);
                return true;
            }
            if ((k == Keys.OemMinus || k == Keys.Subtract) && _activeTab != null)
            {
                _activeTab.View.ZoomFactor = Math.Max(0.4, _activeTab.View.ZoomFactor - 0.1);
                return true;
            }
            if (k == Keys.D0 && _activeTab != null)
            {
                _activeTab.View.ZoomFactor = 1.0;
                return true;
            }
        }
        if (keyData == (Keys.Control | Keys.J))
        {
            ToggleDownloadsPopover();
            return true;
        }
        if (keyData == (Keys.Control | Keys.T))
        {
            _ = CreateNewTabAsync("https://www.google.com/");
            return true;
        }
        if (keyData == (Keys.Control | Keys.W) && _activeTab != null)
        {
            CloseTab(_activeTab);
            return true;
        }
        if (keyData == (Keys.Control | Keys.L) || keyData == (Keys.Alt | Keys.D))
        {
            _addressPill.FocusAndSelectAll();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task CompleteStartupAsync()
    {
        try
        {
            _webViewEnv = await _envBootTask;
            _cachedBlockedResponse = _webViewEnv.CreateWebResourceResponse(Stream.Null, 403, "BlockedByVeloShield", "");

            await CreateNewTabAsync(_initialUrl);

            _startupWatch.Stop();
            _bootTimeMs = _startupWatch.ElapsedMilliseconds;

            NativeWin32.TrimEntireBrowserTreeWorkingSet(compactGc: true);
            RefreshShieldPopoverStats();

            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "velo_boot.log"),
                $"OK: Booted in {_bootTimeMs}ms | Title={Text}");

            if (!_isIncognito && _lastSessionUrls.Count > 0)
            {
                ShowRestoreSessionPopup();
            }

            _ = CheckForUpdatesQuietlyAsync();
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "velo_boot.log"),
                $"ERROR: {ex}");
        }
    }

    private async Task<VeloTab?> CreateNewTabAsync(string initialUrl, bool skipNavigate = false)
    {
        if (_webViewEnv == null) return null;
        HideAllPopovers();

        var webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.White,
            AllowExternalDrop = true,
            Visible = false
        };
        _contentContainer.Controls.Add(webView);

        var tabPill = new RoundedTabPill { Text = "New Tab" };
        var tab = new VeloTab(webView, tabPill);

        // 30-second Non-Destructive Tab Freezer (NO 5-minute tab kill)
        tab.FreezeTimer.Tick += async (_, _) => await FreezeTabAfter30SecondsAsync(tab);

        tabPill.TabSelected += (_, _) => ActivateTab(tab);
        tabPill.TabClosed += (_, _) => CloseTab(tab);
        tabPill.MuteToggled += (_, _) =>
        {
            if (tab.View.CoreWebView2 != null)
            {
                tab.View.CoreWebView2.IsMuted = !tab.View.CoreWebView2.IsMuted;
                tabPill.IsMutedTab = tab.View.CoreWebView2.IsMuted;
                tabPill.Invalidate();
            }
        };
        tabPill.HoverStarted += (_, _) => ShowTabRamTooltip(tab);
        tabPill.HoverEnded += (_, _) => _tabTooltip.Visible = false;

        _tabs.Add(tab);
        RebuildTabStripUI();
        ActivateTab(tab);

        if (_isIncognito)
        {
            CoreWebView2ControllerOptions ctrlOpts = _webViewEnv.CreateCoreWebView2ControllerOptions();
            ctrlOpts.IsInPrivateModeEnabled = true;
            await webView.EnsureCoreWebView2Async(_webViewEnv, ctrlOpts);
        }
        else
        {
            await webView.EnsureCoreWebView2Async(_webViewEnv);
        }

        webView.CoreWebView2!.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        ConfigureCoreWebView2ForVelo(tab);
        if (!skipNavigate)
        {
            webView.CoreWebView2.Navigate(ResolveOmniboxInput(initialUrl));
        }
        return tab;
    }

    private void ConfigureCoreWebView2ForVelo(VeloTab tab)
    {
        CoreWebView2 core = tab.View.CoreWebView2;

        if (_cleanChromeUserAgent == null)
        {
            string defaultUa = core.Settings.UserAgent;
            int edgIdx = defaultUa.IndexOf(" Edg/", StringComparison.OrdinalIgnoreCase);
            _cleanChromeUserAgent = edgIdx > 0 ? defaultUa[..edgIdx] : defaultUa;
        }
        core.Settings.UserAgent = _cleanChromeUserAgent;

        core.Settings.IsGeneralAutofillEnabled = !_isIncognito;
        core.Settings.IsPasswordAutosaveEnabled = !_isIncognito;
        core.Settings.IsWebMessageEnabled = true;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsStatusBarEnabled = false;

        if (!_isIncognito)
        {
            core.WebMessageReceived += (_, args) => OnWebViewAutofillMessage(tab, args.TryGetWebMessageAsString());
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(VeloAutofillFormScript);
        }

        // Interactive per-site permission prompt (Clipboard, Camera, Mic, Geolocation, Notifications, etc.)
        core.PermissionRequested += (_, e) =>
        {
            string host = RustAdblockFfi.ExtractHostSpan(e.Uri.AsSpan()).ToString();
            if (string.IsNullOrWhiteSpace(host)) host = tab.FirstPartyHost;
            string permKey = $"{host}|{e.PermissionKind}";

            if (_sitePermissions.TryGetValue(permKey, out CoreWebView2PermissionState savedState))
            {
                e.State = savedState;
                return;
            }

            string permLabel = e.PermissionKind switch
            {
                CoreWebView2PermissionKind.ClipboardRead => "leer el portapapeles",
                CoreWebView2PermissionKind.Camera => "usar la cámara",
                CoreWebView2PermissionKind.Microphone => "usar el micrófono",
                CoreWebView2PermissionKind.Geolocation => "acceder a tu ubicación",
                CoreWebView2PermissionKind.Notifications => "mostrar notificaciones",
                CoreWebView2PermissionKind.FileReadWrite => "acceder a archivos locales",
                _ => e.PermissionKind.ToString()
            };

            DialogResult answer = MessageBox.Show(
                this,
                $"El sitio '{host}' solicita permiso para {permLabel}.\n\n¿Permitir y recordar para este sitio?",
                "Velo Security — Permiso solicitado",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            CoreWebView2PermissionState decision = answer == DialogResult.Yes
                ? CoreWebView2PermissionState.Allow
                : CoreWebView2PermissionState.Deny;

            e.State = decision;
            if (!_isIncognito && !string.IsNullOrWhiteSpace(host))
            {
                _sitePermissions[permKey] = decision;
                SaveSitePermissions();
            }
        };

        try
        {
            // Dark-capable sites render in Dark Mode; Balanced prevents breaking X, Gmail, OAuth & cross-site logins
            core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            core.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Balanced;
        }
        catch { }

        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (_activeTab == tab)
            {
                SetFullScreenMode(core.ContainsFullScreenElement);
            }
        };

        core.DownloadStarting += (_, e) =>
        {
            try { core.CloseDefaultDownloadDialog(); } catch { }
            OnDownloadStarting(e);
        };

        // HTTPS-First Auto-Upgrade for public domains (0 RAM overhead)
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> host = RustAdblockFfi.ExtractHostSpan(e.Uri.AsSpan());
                bool isLocal = host.Equals("localhost".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                               host.StartsWith("127.".AsSpan(), StringComparison.Ordinal) ||
                               host.StartsWith("192.168.".AsSpan(), StringComparison.Ordinal) ||
                               host.StartsWith("10.".AsSpan(), StringComparison.Ordinal) ||
                               host.Equals("[::1]".AsSpan(), StringComparison.Ordinal);
                if (!isLocal && !host.IsEmpty)
                {
                    e.Cancel = true;
                    core.Navigate(string.Concat("https://", e.Uri.AsSpan(7)));
                }
            }
        };

        if (!string.IsNullOrEmpty(_engineScriptlet))
        {
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(_engineScriptlet);
        }

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) => OnWebResourceRequested(tab, args);

        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "Velo" : core.DocumentTitle;
            UpdateTabButtonLabel(tab);
            if (_activeTab == tab)
            {
                Text = _isIncognito ? $"{tab.Title} — Velo Private" : $"{tab.Title} — Velo";
            }
        };

        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            tab.TabPill.IsPlayingAudio = core.IsDocumentPlayingAudio;
            tab.TabPill.IsMutedTab = core.IsMuted;
            tab.TabPill.Invalidate();
        };

        core.SourceChanged += (_, _) =>
        {
            tab.CurrentUrl = core.Source;
            string host = RustAdblockFfi.ExtractHostSpan(core.Source.AsSpan()).ToString();
            tab.FirstPartyHost = host;
            if (!_isIncognito && !string.IsNullOrWhiteSpace(host))
            {
                string cleanHost = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
                _recentDomains.RemoveAll(d => d.Equals(cleanHost, StringComparison.OrdinalIgnoreCase));
                _recentDomains.Insert(0, cleanHost);
                if (_recentDomains.Count > 50) _recentDomains.RemoveAt(_recentDomains.Count - 1);
            }
            if (_activeTab == tab)
            {
                if (!_addressPill.InputFocused)
                {
                    _addressPill.UrlText = core.Source;
                }
                _addressPill.SetBookmarked(_bookmarks.Contains(core.Source, StringComparer.OrdinalIgnoreCase));
                _backBtn.Enabled = core.CanGoBack;
                _forwardBtn.Enabled = core.CanGoForward;
            }
        };

        core.NavigationCompleted += (_, _) =>
        {
            if (_activeTab == tab)
            {
                _backBtn.Enabled = core.CanGoBack;
                _forwardBtn.Enabled = core.CanGoForward;
            }
            if (!string.IsNullOrEmpty(_engineScriptlet))
            {
                _ = core.ExecuteScriptAsync(_engineScriptlet);
            }

            // Reclaim unused pages from the browser process tree after page load finishes
            NativeWin32.TrimEntireBrowserTreeWorkingSet();
            RefreshShieldPopoverStats();
        };

        core.WindowCloseRequested += (_, _) =>
        {
            if (_tabs.Contains(tab) && _tabs.Count > 1)
            {
                CloseTab(tab);
            }
        };

        core.NewWindowRequested += async (_, e) =>
        {
            ReadOnlySpan<char> popupUrl = e.Uri.AsSpan();
            ReadOnlySpan<char> popupHost = RustAdblockFfi.ExtractHostSpan(popupUrl);

            // Allow async/fetch-delayed OAuth, payment, and same-site popups strictly on trusted domains
            bool isTrustedAuthOrCheckout =
                e.Uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase) ||
                (!popupHost.IsEmpty && (
                    popupHost.Equals(tab.FirstPartyHost.AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("google.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("discord.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("github.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("microsoftonline.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("live.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("apple.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("mercadopago.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("mercadopago.com.ar".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("paypal.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                    popupHost.EndsWith("stripe.com".AsSpan(), StringComparison.OrdinalIgnoreCase)));

            if (!e.IsUserInitiated && !isTrustedAuthOrCheckout)
            {
                e.Handled = true;
                _blockedRequestsCount++;
                RefreshShieldPopoverStats();
                return;
            }

            // Pass native app protocols (steam://, discord://, mailto:) ONLY when user-initiated
            if (e.Uri.StartsWith("steam://", StringComparison.OrdinalIgnoreCase) ||
                e.Uri.StartsWith("discord://", StringComparison.OrdinalIgnoreCase) ||
                e.Uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                e.Handled = true;
                if (e.IsUserInitiated)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
                    }
                    catch { }
                }
                return;
            }

            if (!popupHost.IsEmpty && RustAdblockFfi.ShouldBlock(popupUrl, popupHost, tab.FirstPartyHost.AsSpan(), 0))
            {
                e.Handled = true;
                _blockedRequestsCount++;
                RefreshShieldPopoverStats();
                return;
            }

            if (_webViewEnv == null)
            {
                e.Handled = true;
                return;
            }

            // Always bind `e.NewWindow` via deferral (both for sized popup dialogs AND new tabs)
            // so `window.opener` and OAuth/payment callbacks work 100% reliably.
            CoreWebView2Deferral deferral = e.GetDeferral();
            e.Handled = true;
            try
            {
                if (e.WindowFeatures.HasSize)
                {
                    int w = (int)e.WindowFeatures.Width;
                    int h = (int)e.WindowFeatures.Height;
                    var popup = new VeloPopupWindow(w, h, Icon);
                    popup.Show(this);
                    await popup.WebView.EnsureCoreWebView2Async(_webViewEnv);
                    popup.AttachCoreEvents(popup.WebView.CoreWebView2, _cleanChromeUserAgent);
                    popup.DownloadRequested += OnDownloadStarting;
                    e.NewWindow = popup.WebView.CoreWebView2;
                }
                else
                {
                    VeloTab? newTab = await CreateNewTabAsync(e.Uri, skipNavigate: true);
                    if (newTab?.View.CoreWebView2 != null)
                    {
                        e.NewWindow = newTab.View.CoreWebView2;
                    }
                }
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled = true;
        e.Cancel = false;

        string downloadsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        if (!Directory.Exists(downloadsDir))
        {
            Directory.CreateDirectory(downloadsDir);
        }

        string fileName = Path.GetFileName(e.ResultFilePath);
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            foreach (char bad in Path.GetInvalidFileNameChars())
                fileName = fileName.Replace(bad, '_');
            fileName = fileName.Trim();
        }
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = "download_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }

        string destPath = GetUniqueFilePath(Path.Combine(downloadsDir, fileName));
        e.ResultFilePath = destPath;

        _downloadsPopover.TrackDownload(e.DownloadOperation, destPath);

        if (!_isFullScreen && !_downloadsPopover.Visible)
        {
            ToggleDownloadsPopover();
        }
    }

    private static string GetUniqueFilePath(string fullPath)
    {
        if (!File.Exists(fullPath)) return fullPath;

        string dir = Path.GetDirectoryName(fullPath) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(fullPath);
        string ext = Path.GetExtension(fullPath);
        int count = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name} ({count++}){ext}");
        } while (File.Exists(candidate));
        return candidate;
    }

    private void OnWebResourceRequested(VeloTab tab, CoreWebView2WebResourceRequestedEventArgs args)
    {
        CoreWebView2WebResourceContext ctx = args.ResourceContext;
        if (ctx == CoreWebView2WebResourceContext.Media ||
            ctx == CoreWebView2WebResourceContext.Font)
        {
            return;
        }

        string rawUrl = args.Request.Uri;
        ReadOnlySpan<char> urlSpan = rawUrl.AsSpan();
        ReadOnlySpan<char> hostSpan = RustAdblockFfi.ExtractHostSpan(urlSpan);
        if (hostSpan.IsEmpty) return;

        byte resourceType = ctx == CoreWebView2WebResourceContext.Document ? (byte)0 :
                            ctx == CoreWebView2WebResourceContext.Ping ? (byte)14 : (byte)6;

        bool isApiCall = ctx == CoreWebView2WebResourceContext.XmlHttpRequest ||
                         ctx == CoreWebView2WebResourceContext.Fetch;

        // Never block first-party Fetch/XHR API calls (fixes trackers, dashboards & SPAs)
        if (isApiCall && !string.IsNullOrEmpty(tab.FirstPartyHost))
        {
            ReadOnlySpan<char> fpSpan = tab.FirstPartyHost.AsSpan();
            if (hostSpan.Equals(fpSpan, StringComparison.OrdinalIgnoreCase) ||
                (hostSpan.Length > fpSpan.Length + 1 &&
                 hostSpan[hostSpan.Length - fpSpan.Length - 1] == '.' &&
                 hostSpan.EndsWith(fpSpan, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
        }

        // Never block critical auth/login/SPA endpoints for Google Sign-In, Gmail, X/Twitter
        if (hostSpan.Equals("accounts.google.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.Equals("mail.google.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.Equals("myaccount.google.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.Equals("x.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.Equals("twitter.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.EndsWith(".twimg.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.EndsWith(".x.com".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (RustAdblockFfi.ShouldBlock(urlSpan, hostSpan, tab.FirstPartyHost.AsSpan(), resourceType))
        {
            args.Response = isApiCall
                ? _webViewEnv!.CreateWebResourceResponse(new MemoryStream(BlockedJsonBytes), 200, "OK", "Content-Type: application/json; charset=utf-8")
                : (_cachedBlockedResponse ?? _webViewEnv!.CreateWebResourceResponse(Stream.Null, 403, "BlockedByVeloShield", ""));
            _blockedRequestsCount++;
            return;
        }

        if (hostSpan.EndsWith("google.com".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            hostSpan.EndsWith("googleapis.com".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            CoreWebView2HttpRequestHeaders headers = args.Request.Headers;
            headers.RemoveHeader("X-Client-Data");
            headers.RemoveHeader("X-Chrome-UMA-Enabled");
            headers.RemoveHeader("X-Chrome-Connected");
            headers.RemoveHeader("X-Chrome-Variations");
            headers.RemoveHeader("RLZ-Header");
            headers.RemoveHeader("Sec-CH-UA-Full-Version-List");
        }
    }

    // =========================================================================
    // 30-SECOND NON-DESTRUCTIVE TAB FREEZER (NEVER KILLS TABS AT 5 MINUTES)
    // =========================================================================
    private async Task FreezeTabAfter30SecondsAsync(VeloTab tab)
    {
        tab.FreezeTimer.Stop();

        if (_activeTab == tab || tab.IsFrozen || tab.View.CoreWebView2 == null)
            return;

        if (tab.View.CoreWebView2.IsDocumentPlayingAudio)
        {
            tab.FreezeTimer.Start();
            return;
        }

        tab.IsFrozen = true;
        UpdateTabButtonLabel(tab);

        try
        {
            tab.View.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            await tab.View.CoreWebView2.TrySuspendAsync();
        }
        catch
        {
            // Ignore if page prevents immediate suspend
        }

        NativeWin32.TrimEntireBrowserTreeWorkingSet();
        RefreshShieldPopoverStats();
    }

    private void ActivateTab(VeloTab tab)
    {
        HideAllPopovers();
        if (_activeTab == tab) return;

        if (_activeTab != null)
        {
            _activeTab.View.Visible = false;
            if (_activeTab.View.CoreWebView2 != null)
            {
                if (_activeTab.View.CoreWebView2.ContainsFullScreenElement)
                {
                    _ = _activeTab.View.CoreWebView2.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen().catch(()=>{});");
                }
                _activeTab.View.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            }
            _activeTab.TabPill.IsActiveTab = false;
            _activeTab.TabPill.Invalidate();
            _activeTab.FreezeTimer.Stop();
            _activeTab.FreezeTimer.Start();
        }

        if (_isFullScreen && tab.View.CoreWebView2?.ContainsFullScreenElement != true)
        {
            SetFullScreenMode(false);
        }

        _activeTab = tab;
        _activeTab.FreezeTimer.Stop();

        if (_activeTab.View.CoreWebView2 != null)
        {
            _activeTab.View.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        }

        if (_activeTab.IsFrozen)
        {
            _activeTab.IsFrozen = false;
            _activeTab.View.CoreWebView2?.Resume();
            UpdateTabButtonLabel(_activeTab);
        }

        _activeTab.View.Visible = true;
        _activeTab.View.BringToFront();
        _activeTab.TabPill.IsActiveTab = true;
        _activeTab.TabPill.Invalidate();

        _addressPill.UrlText = _activeTab.CurrentUrl;
        _addressPill.SetBookmarked(_bookmarks.Contains(_activeTab.CurrentUrl, StringComparer.OrdinalIgnoreCase));
        Text = _isIncognito ? $"{_activeTab.Title} — Velo Private" : $"{_activeTab.Title} — Velo";

        if (_activeTab.View.CoreWebView2 != null)
        {
            _backBtn.Enabled = _activeTab.View.CoreWebView2.CanGoBack;
            _forwardBtn.Enabled = _activeTab.View.CoreWebView2.CanGoForward;
        }

        RefreshShieldPopoverStats();
    }

    private void CloseTab(VeloTab tab)
    {
        HideAllPopovers();
        if (_tabs.Count <= 1)
        {
            tab.View.CoreWebView2?.Navigate("https://www.google.com/");
            return;
        }

        if (!_isIncognito && !string.IsNullOrWhiteSpace(tab.CurrentUrl))
        {
            _closedTabUrls.Push(tab.CurrentUrl);
        }

        int idx = _tabs.IndexOf(tab);
        tab.FreezeTimer.Stop();
        tab.FreezeTimer.Dispose();
        _tabs.Remove(tab);
        _contentContainer.Controls.Remove(tab.View);
        tab.View.Dispose();
        tab.TabPill.Dispose();

        RebuildTabStripUI();

        if (_activeTab == tab)
        {
            _activeTab = null;
            VeloTab nextTab = _tabs[Math.Max(0, idx - 1)];
            ActivateTab(nextTab);
        }

        NativeWin32.TrimEntireBrowserTreeWorkingSet(compactGc: true);
        RefreshShieldPopoverStats();
    }

    private void ShowTabRamTooltip(VeloTab tab)
    {
        if (!_headerBar.Visible || tab.TabPill.IsDisposed) return;

        long ramMb = 0;
        bool isPlaying = false;
        try
        {
            if (tab.View.CoreWebView2 != null)
            {
                isPlaying = tab.View.CoreWebView2.IsDocumentPlayingAudio;
                if (_webViewEnv != null)
                {
                    long totalRendererBytes = 0;
                    int rendererCount = 0;
                    foreach (CoreWebView2ProcessInfo info in _webViewEnv.GetProcessInfos())
                    {
                        if (info.Kind == CoreWebView2ProcessKind.Renderer)
                        {
                            try
                            {
                                using Process p = Process.GetProcessById(info.ProcessId);
                                totalRendererBytes += p.WorkingSet64;
                                rendererCount++;
                            }
                            catch { }
                        }
                    }
                    int activeTabs = Math.Max(1, _tabs.Count(t => !t.IsFrozen));
                    ramMb = tab.IsFrozen
                        ? 2
                        : (totalRendererBytes > 0 ? (totalRendererBytes / Math.Max(1, activeTabs)) / (1024 * 1024) : 18);
                }
            }
        }
        catch { }

        Point pillScreen = tab.TabPill.PointToScreen(new Point(0, tab.TabPill.Height + 6));
        Point locInForm = PointToClient(pillScreen);
        locInForm.X = Math.Clamp(locInForm.X, 8, Math.Max(8, Width - _tabTooltip.Width - 8));
        _tabTooltip.ShowForTab(locInForm, tab.Title, ramMb, tab.IsFrozen, isPlaying);
    }

    private void RebuildTabStripUI()
    {
        _tabStrip.SuspendLayout();
        _tabStrip.Controls.Clear();
        foreach (VeloTab t in _tabs)
        {
            _tabStrip.Controls.Add(t.TabPill);
        }
        _tabStrip.Controls.Add(_newTabBtn);
        _tabStrip.ResumeLayout();
        UpdateDynamicTabWidths();
    }

    private void UpdateDynamicTabWidths()
    {
        if (_tabs.Count == 0 || _tabStrip.Width <= 0) return;
        int available = Math.Max(120, _tabStrip.Width - 46);
        int perTab = Math.Clamp(available / _tabs.Count - 6, 72, 192);
        foreach (VeloTab t in _tabs)
        {
            if (t.TabPill.Width != perTab)
            {
                t.TabPill.Width = perTab;
            }
        }
    }

    private static void UpdateTabButtonLabel(VeloTab tab)
    {
        tab.TabPill.IsFrozenTab = tab.IsFrozen;
        tab.TabPill.Text = tab.Title;
        tab.TabPill.Invalidate();
    }

    private void OnMenuAction(string id)
    {
        if (id is "zoom_in" or "zoom_out" or "zoom_reset")
        {
            if (_activeTab != null)
            {
                _activeTab.View.ZoomFactor = id switch
                {
                    "zoom_in" => Math.Min(3.0, _activeTab.View.ZoomFactor + 0.1),
                    "zoom_out" => Math.Max(0.4, _activeTab.View.ZoomFactor - 0.1),
                    _ => 1.0
                };
                _menuPopover.ZoomPercent = (int)Math.Round(_activeTab.View.ZoomFactor * 100);
            }
            return;
        }

        HideAllPopovers();
        switch (id)
        {
            case "newtab": _ = CreateNewTabAsync("https://www.google.com/"); break;
            case "incognito":
                var incog = new VeloWindow(Stopwatch.StartNew(), "https://www.google.com/", isIncognito: true);
                incog.Show();
                break;
            case "reopen":
                if (_closedTabUrls.Count > 0) _ = CreateNewTabAsync(_closedTabUrls.Pop());
                break;
            case "bookmarks":
                _bookmarksBar.Visible = !_bookmarksBar.Visible;
                if (_bookmarksBar.Visible) RebuildBookmarksBar();
                break;
            case "downloads": ToggleDownloadsPopover(); break;
            case "vault": OpenVaultDialog(); break;
            case "import": OpenImportDataDialog(); break;
            case "find":
                _findBar.Location = new Point(Width - _findBar.Width - 18, _headerBar.Height + _toolbarPanel.Height + 8);
                _findBar.OpenAndFocus();
                break;
            case "fullscreen": SetFullScreenMode(!_isFullScreen); break;
            case "shield": ToggleShieldPopover(); break;
        }
    }

    private void OpenDefaultBrowserSettings()
    {
        HideAllPopovers();
        Program.EnsureRegisteredAsWindowsBrowser();
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Velo")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps")
                {
                    UseShellExecute = true
                });
            }
            catch { }
        }
    }

    private string? _pendingUpdateZipUrl;
    private string? _pendingUpdateShaUrl;
    private string? _pendingUpdateTag;
    private bool _isUpdating;

    private static Version CurrentAppVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    private async Task CheckForUpdatesQuietlyAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            string json = await SharedUpdaterHttp.GetStringAsync("https://api.github.com/repos/iansitooas/Velo/releases/latest", cts.Token);
            using var doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (!root.TryGetProperty("tag_name", out JsonElement tagEl)) return;
            string tag = tagEl.GetString() ?? string.Empty;
            string cleanVerStr = tag.TrimStart('v', 'V');
            if (!Version.TryParse(cleanVerStr, out Version? latestVer)) return;

            Version cur = new(CurrentAppVersion.Major, CurrentAppVersion.Minor, Math.Max(0, CurrentAppVersion.Build));
            Version lat = new(latestVer.Major, latestVer.Minor, Math.Max(0, latestVer.Build));

            if (lat > cur && root.TryGetProperty("assets", out JsonElement assets))
            {
                string? foundZipUrl = null;
                string? foundShaUrl = null;
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string name = asset.GetProperty("name").GetString() ?? "";
                    string dlUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                    if (!dlUrl.StartsWith("https://github.com/iansitooas/Velo/releases/download/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        foundZipUrl = dlUrl;
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        foundShaUrl = dlUrl;
                }
                if (!string.IsNullOrEmpty(foundZipUrl))
                {
                    _pendingUpdateZipUrl = foundZipUrl;
                    _pendingUpdateShaUrl = foundShaUrl;
                    _pendingUpdateTag = tag;
                    _shieldPopover.UpdateAvailable = true;
                    _shieldPopover.UpdateStatusText = $"Updating to {tag}...";
                    _shieldBtn.HasActiveBadge = true;
                    _shieldBtn.Invalidate();
                    if (_shieldPopover.Visible) _shieldPopover.Invalidate();

                    // Automatically download, verify SHA-256, install & restart
                    await HandleUpdateActionAsync();
                    return;
                }
            }

            _shieldPopover.UpdateAvailable = false;
            _shieldPopover.UpdateStatusText = $"Up to date (v{cur})";
            if (_shieldPopover.Visible) _shieldPopover.Invalidate();
        }
        catch
        {
            _shieldPopover.UpdateStatusText = $"v{CurrentAppVersion.Major}.{CurrentAppVersion.Minor}.{Math.Max(0, CurrentAppVersion.Build)} · Check Updates";
        }
    }

    private async Task HandleUpdateActionAsync()
    {
        if (_isUpdating) return;

        if (string.IsNullOrEmpty(_pendingUpdateZipUrl))
        {
            _shieldPopover.UpdateStatusText = "Checking GitHub...";
            _shieldPopover.Invalidate();
            await CheckForUpdatesQuietlyAsync();
            return;
        }

        _isUpdating = true;
        try
        {
            _shieldPopover.UpdateStatusText = $"Downloading {_pendingUpdateTag}...";
            _shieldPopover.Invalidate();

            string tempDir = Path.Combine(Path.GetTempPath(), "VeloUpdate");
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            Directory.CreateDirectory(tempDir);

            string zipPath = Path.Combine(tempDir, "VeloUpdate.zip");
            string extractDir = Path.Combine(tempDir, "extracted");

            if (!_pendingUpdateZipUrl.StartsWith("https://github.com/iansitooas/Velo/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Untrusted update origin.");

            byte[] data = await SharedUpdaterHttp.GetByteArrayAsync(_pendingUpdateZipUrl);

            // Verify SHA-256 integrity if SHA256SUMS.txt is published in the release
            if (!string.IsNullOrEmpty(_pendingUpdateShaUrl))
            {
                string shaText = await SharedUpdaterHttp.GetStringAsync(_pendingUpdateShaUrl);
                string actualHash = Convert.ToHexString(SHA256.HashData(data));
                if (!shaText.Contains(actualHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("SHA-256 verification failed.");
            }

            await File.WriteAllBytesAsync(zipPath, data);

            _shieldPopover.UpdateStatusText = "Installing & restarting...";
            _shieldPopover.Invalidate();

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            string exePath = Application.ExecutablePath;
            int pid = Environment.ProcessId;

            string updaterBat = Path.Combine(tempDir, "apply_update.bat");
            string script = $"""
                @echo off
                :waitloop
                tasklist /FI "PID eq {pid}" 2>NUL | find /I "{pid}" >NUL
                if not errorlevel 1 (
                    timeout /t 1 /nobreak >NUL
                    goto waitloop
                )
                xcopy /E /Y /I "{extractDir}\*" "{appDir}\" >NUL
                start "" "{exePath}"
                rmdir /S /Q "{tempDir}"
                """;
            File.WriteAllText(updaterBat, script, Encoding.ASCII);

            Process.Start(new ProcessStartInfo("cmd.exe", $"/C \"{updaterBat}\"")
            {
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            Application.Exit();
        }
        catch
        {
            _shieldPopover.UpdateStatusText = "Update failed · Retry";
            _shieldPopover.Invalidate();
            _isUpdating = false;
        }
    }

    private void OnAddressBarQueryChanged(string query)
    {
        _suggestDebounceTimer.Stop();
        _suggestCts?.Cancel();

        string trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length < 2 || trimmed.Contains("://"))
        {
            _omniboxDropdown.Visible = false;
            return;
        }

        // 1. Instant 0-ms local match from recent domains + top sites
        List<OmniboxSuggestion> instant = BuildLocalSuggestions(trimmed);
        _omniboxDropdown.Left = _addressPill.Left;
        _omniboxDropdown.Top = _headerBar.Height + _toolbarPanel.Height + 2;
        _omniboxDropdown.Width = _addressPill.Width;
        _omniboxDropdown.SetSuggestions(instant);

        // 2. Schedule 110-ms debounced Google Search suggestions
        _pendingSuggestQuery = trimmed;
        _suggestDebounceTimer.Start();
    }

    private static string BookmarksFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "bookmarks.txt");

    private void LoadBookmarks()
    {
        try
        {
            if (File.Exists(BookmarksFilePath))
            {
                foreach (string line in File.ReadAllLines(BookmarksFilePath))
                {
                    string trimmed = line.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && !_bookmarks.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                        _bookmarks.Add(trimmed);
                }
            }
        }
        catch { }
    }

    private void ToggleCurrentPageBookmark()
    {
        if (_activeTab == null || string.IsNullOrWhiteSpace(_activeTab.CurrentUrl)) return;
        string url = _activeTab.CurrentUrl;
        int idx = _bookmarks.FindIndex(b => b.Equals(url, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            _bookmarks.RemoveAt(idx);
            _addressPill.SetBookmarked(false);
        }
        else
        {
            _bookmarks.Insert(0, url);
            _addressPill.SetBookmarked(true);
        }
        try
        {
            string? dir = Path.GetDirectoryName(BookmarksFilePath);
            if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(BookmarksFilePath, _bookmarks);
        }
        catch { }
        RebuildBookmarksBar();
    }

    private static string PermissionsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "permissions.txt");

    private void LoadSitePermissions()
    {
        try
        {
            if (!File.Exists(PermissionsFilePath)) return;
            foreach (string line in File.ReadAllLines(PermissionsFilePath))
            {
                string[] parts = line.Split('|');
                if (parts.Length == 3 && Enum.TryParse(parts[2], out CoreWebView2PermissionState st))
                {
                    _sitePermissions[$"{parts[0]}|{parts[1]}"] = st;
                }
            }
        }
        catch { }
    }

    private void SaveSitePermissions()
    {
        try
        {
            string? dir = Path.GetDirectoryName(PermissionsFilePath);
            if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(PermissionsFilePath, _sitePermissions.Select(kv => $"{kv.Key}|{kv.Value}"));
        }
        catch { }
    }

    private static string LastSessionFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeloBrowser", "last_session.txt");

    private void LoadLastSessionIntoClosedStack()
    {
        if (_isIncognito) return;
        try
        {
            if (File.Exists(LastSessionFilePath))
            {
                string[] lines = File.ReadAllLines(LastSessionFilePath);
                // Consume once so stale/old tabs never repeat across restarts
                try { File.Delete(LastSessionFilePath); } catch { }
                foreach (string raw in lines)
                {
                    string u = raw.Trim();
                    if ((u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                         u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
                        !_lastSessionUrls.Contains(u, StringComparer.OrdinalIgnoreCase))
                    {
                        _lastSessionUrls.Add(u);
                    }
                }
                for (int i = _lastSessionUrls.Count - 1; i >= 0; i--)
                {
                    _closedTabUrls.Push(_lastSessionUrls[i]);
                }
            }
        }
        catch { }
    }

    private void ShowRestoreSessionPopup()
    {
        if (_restoreSessionPopup != null) return;
        int count = _lastSessionUrls.Count;
        var toast = new VeloRestoreToast(count)
        {
            Location = new Point(Width - 414, _headerBar.Height + _toolbarPanel.Height + 10)
        };

        void DismissToast()
        {
            if (_restoreSessionPopup != null)
            {
                Controls.Remove(_restoreSessionPopup);
                _restoreSessionPopup.Dispose();
                _restoreSessionPopup = null;
            }
        }

        toast.Dismissed += DismissToast;
        toast.RestoreClicked += async () =>
        {
            var urls = _lastSessionUrls.ToArray();
            _lastSessionUrls.Clear();
            DismissToast();
            for (int i = 0; i < urls.Length; i++)
            {
                if (i == 0 && _tabs.Count == 1 && _activeTab?.View.CoreWebView2 != null &&
                    _activeTab.CurrentUrl.StartsWith("https://www.google.com", StringComparison.OrdinalIgnoreCase))
                {
                    _activeTab.View.CoreWebView2.Navigate(urls[0]);
                }
                else
                {
                    await CreateNewTabAsync(urls[i]);
                }
            }
        };

        _restoreSessionPopup = toast;
        Controls.Add(toast);
        toast.BringToFront();
    }

    private void RebuildBookmarksBar()
    {
        _bookmarksBar.SuspendLayout();
        _bookmarksBar.Controls.Clear();
        int x = 10;
        foreach (string bm in _bookmarks.Take(12))
        {
            string label = bm;
            if (Uri.TryCreate(bm, UriKind.Absolute, out Uri? u))
                label = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
            if (label.Length > 20) label = label[..19] + "…";

            var chip = new Label
            {
                Text = "★ " + label,
                AutoSize = true,
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.FromArgb(24, 30, 44),
                Font = UiPalette.FontChip,
                Padding = new Padding(8, 3, 8, 3),
                Cursor = Cursors.Hand,
                Location = new Point(x, 3),
                Tag = bm
            };
            chip.MouseEnter += (_, _) => chip.BackColor = Color.FromArgb(38, 48, 70);
            chip.MouseLeave += (_, _) => chip.BackColor = Color.FromArgb(24, 30, 44);
            chip.MouseUp += (_, e) =>
            {
                if (chip.Tag is not string targetUrl) return;
                if (e.Button == MouseButtons.Middle)
                {
                    _ = CreateNewTabAsync(targetUrl);
                }
                else if (e.Button == MouseButtons.Left && _activeTab?.View.CoreWebView2 != null)
                {
                    _activeTab.View.CoreWebView2.Navigate(targetUrl);
                    _activeTab.View.Focus();
                }
            };
            _bookmarksBar.Controls.Add(chip);
            x += chip.PreferredWidth + 6;
            if (x > Math.Max(600, Width - 40)) break;
        }
        _bookmarksBar.ResumeLayout();
    }

    private void OnVeloFormClosing()
    {
        try
        {
            if (!_isIncognito)
            {
                var urls = _tabs
                    .Select(t => t.CurrentUrl)
                    .Where(u => !string.IsNullOrWhiteSpace(u) &&
                                !u.Equals("https://www.google.com/", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(15)
                    .ToArray();
                if (urls.Length > 0)
                {
                    string? dir = Path.GetDirectoryName(LastSessionFilePath);
                    if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllLines(LastSessionFilePath, urls);
                }
                else if (File.Exists(LastSessionFilePath))
                {
                    File.Delete(LastSessionFilePath);
                }

                // Trim oversized disk cache (> 180 MB) without touching cookies/logins
                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "VeloBrowser", "UserData", "EBWebView", "Default", "Cache", "Cache_Data");
                if (Directory.Exists(cacheDir))
                {
                    long totalBytes = 0;
                    var files = Directory.GetFiles(cacheDir);
                    foreach (string f in files)
                    {
                        try { totalBytes += new FileInfo(f).Length; } catch { }
                    }
                    if (totalBytes > 180L * 1024 * 1024)
                    {
                        foreach (string f in files)
                        {
                            try { File.Delete(f); } catch { }
                        }
                    }
                }
            }
        }
        catch { }
    }

    private List<OmniboxSuggestion> BuildLocalSuggestions(string query)
    {
        var results = new List<OmniboxSuggestion>(8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string bm in _bookmarks)
        {
            if (bm.Contains(query, StringComparison.OrdinalIgnoreCase) && seen.Add(bm))
            {
                results.Add(new OmniboxSuggestion { Text = bm, IsUrl = true, IsBookmark = true });
                if (results.Count >= 2) break;
            }
        }

        foreach (string domain in _recentDomains)
        {
            if (domain.Contains(query, StringComparison.OrdinalIgnoreCase) && seen.Add(domain))
            {
                results.Add(new OmniboxSuggestion { Text = domain, IsUrl = true });
                if (results.Count >= 3) break;
            }
        }

        if (results.Count < 3)
        {
            foreach (string site in TopSites)
            {
                if (site.Contains(query, StringComparison.OrdinalIgnoreCase) && seen.Add(site))
                {
                    results.Add(new OmniboxSuggestion { Text = site, IsUrl = true });
                    if (results.Count >= 3) break;
                }
            }
        }

        return results;
    }

    private async Task FetchGoogleSuggestionsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || !_addressPill.InputFocused) return;

        var cts = new CancellationTokenSource();
        _suggestCts = cts;
        try
        {
            string url = $"https://suggestqueries.google.com/complete/search?client=firefox&q={Uri.EscapeDataString(query)}";
            string json = await SharedSuggestHttp.GetStringAsync(url, cts.Token);
            if (cts.IsCancellationRequested || !_addressPill.InputFocused) return;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 2) return;

            List<OmniboxSuggestion> merged = BuildLocalSuggestions(query);
            var seen = new HashSet<string>(merged.Select(m => m.Text), StringComparer.OrdinalIgnoreCase);

            foreach (JsonElement item in doc.RootElement[1].EnumerateArray())
            {
                string? text = item.GetString();
                if (!string.IsNullOrWhiteSpace(text) && seen.Add(text))
                {
                    merged.Add(new OmniboxSuggestion { Text = text, IsUrl = false });
                    if (merged.Count >= 7) break;
                }
            }

            _omniboxDropdown.SetSuggestions(merged);
        }
        catch
        {
            // Keep local suggestions silently on network timeout/cancel
        }
    }

    public void OpenExternalUrl(string url)
    {
        bool focusOnly = url.Equals("__FOCUS__", StringComparison.Ordinal);
        if (!focusOnly &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (InvokeRequired)
        {
            BeginInvoke(() => OpenExternalUrl(url));
            return;
        }
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        if (!_isFullScreen)
        {
            TopMost = true;
            TopMost = false;
        }
        NativeWin32.ForceForegroundWindow(Handle);
        BringToFront();
        Activate();
        if (!focusOnly)
        {
            _ = CreateNewTabAsync(url);
        }
    }

    // =========================================================================
    // HARDCODED GOOGLE SEARCH PROVIDER (WITH NATIVE AI OVERVIEW & URL SANITIZER)
    // =========================================================================
    private static string ResolveOmniboxInput(string rawInput)
    {
        string trimmed = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "https://www.google.com/";

        bool looksLikeUrl = !trimmed.Contains(' ') &&
            (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
             (trimmed.Contains('.') && !trimmed.StartsWith('.') && !trimmed.EndsWith('.')));

        if (looksLikeUrl)
        {
            if (!trimmed.Contains("://", StringComparison.Ordinal))
                trimmed = "https://" + trimmed;

            if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? candidate))
                return SanitizeGoogleSearchUrl(candidate).ToString();
        }

        string encoded = Uri.EscapeDataString(trimmed);
        return $"https://www.google.com/search?q={encoded}&ie=UTF-8";
    }

    private static Uri SanitizeGoogleSearchUrl(Uri uri)
    {
        if (!uri.Host.EndsWith("google.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.Equals("/search", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(uri.Query))
        {
            return uri;
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        foreach (string key in query.AllKeys.Where(k => k != null).ToArray()!)
        {
            if (GoogleTrackingParams.Contains(key!))
            {
                query.Remove(key);
            }
        }

        var builder = new UriBuilder(uri) { Query = query.ToString() ?? string.Empty };
        return builder.Uri;
    }
}

internal static class VeloBrowserImporter
{
    private static readonly string LocalApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string RoamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static List<(string Id, string Name, bool Found)> DetectBrowsers()
    {
        return new List<(string, string, bool)>
        {
            ("chrome",  "Google Chrome",   GetChromiumBookmarkFiles(@"Google\Chrome\User Data").Count > 0),
            ("brave",   "Brave Browser",   GetChromiumBookmarkFiles(@"BraveSoftware\Brave-Browser\User Data").Count > 0),
            ("firefox", "Mozilla Firefox", GetFirefoxBackupFiles().Count > 0),
            ("edge",    "Microsoft Edge",  GetChromiumBookmarkFiles(@"Microsoft\Edge\User Data").Count > 0),
        };
    }

    public static (List<string> Bookmarks, List<string> Domains) Import(string browserId)
    {
        var urls = new List<string>();
        var domains = new List<string>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenDom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddUrl(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            if (seenUrls.Add(raw)) urls.Add(raw);
            if (Uri.TryCreate(raw, UriKind.Absolute, out Uri? u) && !string.IsNullOrWhiteSpace(u.Host))
            {
                string h = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
                if (seenDom.Add(h)) domains.Add(h);
            }
        }

        try
        {
            if (browserId == "firefox")
            {
                foreach (string lz4File in GetFirefoxBackupFiles())
                {
                    byte[]? jsonBytes = DecompressMozLz4(lz4File);
                    if (jsonBytes == null) continue;
                    using var doc = JsonDocument.Parse(jsonBytes);
                    WalkFirefoxJson(doc.RootElement, AddUrl);
                }
            }
            else
            {
                string sub = browserId switch
                {
                    "chrome" => @"Google\Chrome\User Data",
                    "brave" => @"BraveSoftware\Brave-Browser\User Data",
                    "edge" => @"Microsoft\Edge\User Data",
                    _ => ""
                };
                if (!string.IsNullOrEmpty(sub))
                {
                    foreach (string bmFile in GetChromiumBookmarkFiles(sub))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(bmFile, Encoding.UTF8));
                        if (doc.RootElement.TryGetProperty("roots", out JsonElement roots))
                        {
                            foreach (JsonProperty prop in roots.EnumerateObject())
                            {
                                WalkChromiumJson(prop.Value, AddUrl);
                            }
                        }
                    }
                }
            }
        }
        catch { }

        return (urls, domains);
    }

    private static List<string> GetChromiumBookmarkFiles(string relUserData)
    {
        var list = new List<string>();
        string baseDir = Path.Combine(LocalApp, relUserData);
        if (!Directory.Exists(baseDir)) return list;
        foreach (string profile in new[] { "Default", "Profile 1", "Profile 2", "Profile 3" })
        {
            string p = Path.Combine(baseDir, profile, "Bookmarks");
            if (File.Exists(p)) list.Add(p);
        }
        return list;
    }

    private static List<string> GetFirefoxBackupFiles()
    {
        var list = new List<string>();
        string profilesDir = Path.Combine(RoamingApp, @"Mozilla\Firefox\Profiles");
        if (!Directory.Exists(profilesDir)) return list;
        foreach (string prof in Directory.GetDirectories(profilesDir))
        {
            string backups = Path.Combine(prof, "bookmarkbackups");
            if (!Directory.Exists(backups)) continue;
            string? newest = Directory.GetFiles(backups, "*.jsonlz4")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (newest != null) list.Add(newest);
        }
        return list;
    }

    private static void WalkChromiumJson(JsonElement node, Action<string?> addUrl)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String)
        {
            addUrl(urlEl.GetString());
        }
        if (node.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in children.EnumerateArray())
                WalkChromiumJson(child, addUrl);
        }
    }

    private static void WalkFirefoxJson(JsonElement node, Action<string?> addUrl)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("uri", out JsonElement uriEl) && uriEl.ValueKind == JsonValueKind.String)
        {
            addUrl(uriEl.GetString());
        }
        if (node.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in children.EnumerateArray())
                WalkFirefoxJson(child, addUrl);
        }
    }

    // Zero-dependency Mozilla mozLz40 block decompressor (for Firefox *.jsonlz4 bookmark backups)
    private static byte[]? DecompressMozLz4(string path)
    {
        byte[] src = File.ReadAllBytes(path);
        if (src.Length < 12) return null;
        if (src[0] != (byte)'m' || src[1] != (byte)'o' || src[2] != (byte)'z' ||
            src[3] != (byte)'L' || src[4] != (byte)'z' || src[5] != (byte)'4' ||
            src[6] != (byte)'0' || src[7] != 0)
            return null;

        int dstLen = BitConverter.ToInt32(src, 8);
        if (dstLen <= 0 || dstLen > 32 * 1024 * 1024) return null;

        byte[] dst = new byte[dstLen];
        int s = 12, d = 0;
        while (s < src.Length && d < dstLen)
        {
            int token = src[s++];
            int litLen = token >> 4;
            if (litLen == 15)
            {
                int b;
                do { if (s >= src.Length) break; b = src[s++]; litLen += b; } while (b == 255);
            }
            if (s + litLen > src.Length || d + litLen > dstLen) return null;
            Buffer.BlockCopy(src, s, dst, d, litLen);
            s += litLen;
            d += litLen;
            if (s >= src.Length || d >= dstLen) break;

            if (s + 2 > src.Length) return null;
            int offset = src[s] | (src[s + 1] << 8);
            s += 2;
            if (offset == 0 || offset > d) return null;

            int matchLen = (token & 0x0F) + 4;
            if ((token & 0x0F) == 15)
            {
                int b;
                do { if (s >= src.Length) break; b = src[s++]; matchLen += b; } while (b == 255);
            }
            if (d + matchLen > dstLen) return null;
            for (int i = 0; i < matchLen; i++)
            {
                dst[d] = dst[d - offset];
                d++;
            }
        }
        return dst;
    }
}

internal static class Program
{
    private const string PipeName = "VeloBrowserSingleInstancePipe";

    [STAThread]
    private static void Main(string[] args)
    {
        string? urlArg = args.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a) && !a.StartsWith("-", StringComparison.Ordinal));

        using var mutex = new Mutex(true, "Global\\VeloBrowserSingleInstanceMutex", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            SendUrlToRunningInstance(string.IsNullOrWhiteSpace(urlArg) ? "__FOCUS__" : urlArg);
            return;
        }

        EnsureRegisteredAsWindowsBrowser();

        var startupWatch = Stopwatch.StartNew();
        ApplicationConfiguration.Initialize();
        var window = new VeloWindow(startupWatch, urlArg);
        StartSingleInstancePipeServer(window);
        Application.Run(window);
    }

    private static void SendUrlToRunningInstance(string url)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            writer.WriteLine(url);
        }
        catch { }
    }

    private static void StartSingleInstancePipeServer(VeloWindow window)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? url = reader.ReadLine();
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        window.OpenExternalUrl(url);
                    }
                }
                catch { }
            }
        })
        { IsBackground = true };
        thread.Start();
    }

    // Registers Velo in HKCU so it appears in Windows Settings -> Default Apps (no admin required)
    internal static void EnsureRegisteredAsWindowsBrowser()
    {
        try
        {
            string exePath = Application.ExecutablePath;
            string openCmd = $"\"{exePath}\" \"%1\"";

            using (var progId = Registry.CurrentUser.CreateSubKey(@"Software\Classes\VeloURL"))
            {
                progId.SetValue("", "Velo URL");
                progId.SetValue("URL Protocol", "");
                using var icon = progId.CreateSubKey("DefaultIcon");
                icon.SetValue("", $"\"{exePath}\",0");
                using var cmd = progId.CreateSubKey(@"shell\open\command");
                cmd.SetValue("", openCmd);
            }

            using (var client = Registry.CurrentUser.CreateSubKey(@"Software\Clients\StartMenuInternet\Velo"))
            {
                client.SetValue("", "Velo");
                using var icon = client.CreateSubKey("DefaultIcon");
                icon.SetValue("", $"\"{exePath}\",0");
                using var cmd = client.CreateSubKey(@"shell\open\command");
                cmd.SetValue("", $"\"{exePath}\"");

                using var caps = client.CreateSubKey("Capabilities");
                caps.SetValue("ApplicationName", "Velo");
                caps.SetValue("ApplicationDescription", "Velo — Ultra-fast lightweight browser");
                caps.SetValue("ApplicationIcon", $"\"{exePath}\",0");

                using var urlAssoc = caps.CreateSubKey("URLAssociations");
                urlAssoc.SetValue("http", "VeloURL");
                urlAssoc.SetValue("https", "VeloURL");

                using var fileAssoc = caps.CreateSubKey("FileAssociations");
                fileAssoc.SetValue(".html", "VeloURL");
                fileAssoc.SetValue(".htm", "VeloURL");
            }

            using var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
            regApps.SetValue("Velo", @"Software\Clients\StartMenuInternet\Velo\Capabilities");
        }
        catch { }
    }
}
