using System;
using System.Runtime.InteropServices;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit;

/// <summary>The few Win32 calls the jig needs: the cursor position, Revit's focus, and an Esc for the panel's Stop.</summary>
internal static class NativeMethods
{
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const int VkEscape = 0x1B;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>The cursor in screen pixels; None if Windows can't tell (e.g. a secure desktop is showing).</summary>
    public static Maybe<ScreenPixel> Cursor() =>
        GetCursorPos(out Point p) ? new ScreenPixel(p.X, p.Y) : Maybe<ScreenPixel>.None;

    /// <summary>Gives Revit the keyboard before a pick, so Esc and the first click go to the view, not to the panel.</summary>
    public static void FocusRevit(IntPtr revitMainWindow) => SetForegroundWindow(revitMainWindow);

    /// <summary>Ends a running pick as if the user pressed Esc (the panel's Stop button).</summary>
    public static void PressEscape(IntPtr revitMainWindow)
    {
        SetForegroundWindow(revitMainWindow);
        PostMessage(revitMainWindow, WmKeyDown, VkEscape, IntPtr.Zero);
        PostMessage(revitMainWindow, WmKeyUp, VkEscape, IntPtr.Zero);
    }
}
