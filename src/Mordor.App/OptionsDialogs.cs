using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The Common Dialog's Font box, as <c>dlgDialog.Action = 4</c> opens it: Windows' own ChooseFont
/// with CF_SCREENFONTS (Flags = 1, FRMOPTIO.BAS:284), started on the current font and size, and
/// only the name and the size read back (FRMOPTIO.BAS:289-291). Cancel returns false. Anywhere
/// but Windows there is no such dialog and nothing changes.
/// </summary>
public static class FontDialog
{
    public static bool Choose(Window owner, ref string font, ref int size)
    {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr hwnd = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        var lf = new LOGFONT { lfFaceName = font, lfWeight = 400 };
        IntPtr dc = GetDC(IntPtr.Zero);
        int dpi = dc != IntPtr.Zero ? GetDeviceCaps(dc, LOGPIXELSY) : 96;
        if (dc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, dc);
        lf.lfHeight = -(int)Math.Round(size * dpi / 72.0);

        IntPtr plf = Marshal.AllocHGlobal(Marshal.SizeOf<LOGFONT>());
        try
        {
            Marshal.StructureToPtr(lf, plf, false);
            var cf = new CHOOSEFONT
            {
                lStructSize = Marshal.SizeOf<CHOOSEFONT>(),
                hwndOwner = hwnd,
                lpLogFont = plf,
                Flags = CF_SCREENFONTS | CF_INITTOLOGFONTSTRUCT,
            };
            if (!ChooseFontW(ref cf)) return false;
            var got = Marshal.PtrToStructure<LOGFONT>(plf);
            font = got.lfFaceName ?? "";
            size = (int)Math.Round(cf.iPointSize / 10.0);
            return true;
        }
        finally { Marshal.FreeHGlobal(plf); }
    }

    private const int CF_SCREENFONTS = 0x1;
    private const int CF_INITTOLOGFONTSTRUCT = 0x40;
    private const int LOGPIXELSY = 90;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LOGFONT
    {
        public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
        public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision, lfClipPrecision, lfQuality, lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string lfFaceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CHOOSEFONT
    {
        public int lStructSize;
        public IntPtr hwndOwner, hDC, lpLogFont;
        public int iPointSize, Flags, rgbColors;
        public IntPtr lCustData, lpfnHook, lpTemplateName, hInstance, lpszStyle;
        public short nFontType, alignment;
        public int nSizeMin, nSizeMax;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] private static extern bool ChooseFontW(ref CHOOSEFONT cf);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr dc, int index);
}
