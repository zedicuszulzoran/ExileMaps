using System;
using System.Runtime.InteropServices;

namespace ExileMaps;

/// <summary>Clicking an overlay button moves the keyboard focus from the game to the overlay. This hands it back.</summary>
internal static class GameFocus
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    internal static void Give(IntPtr game) { if (game != IntPtr.Zero) SetForegroundWindow(game); }

    /// <summary>True when the window in front is the game or this overlay, and not some other program.</summary>
    internal static bool IsHere(IntPtr game)
    {
        var front = GetForegroundWindow();
        if (front == game) return true;
        GetWindowThreadProcessId(front, out uint process);
        return process == Environment.ProcessId;
    }
}
