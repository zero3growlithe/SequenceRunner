using System;
using SequenceRunner.Native;

namespace SequenceRunner.Services;

/// <summary>
/// One place decides who receives the captured cursor position. An open editor registers itself here while it
/// is on screen, so the shortcut fills its fields instead of adding a new step to the sequence behind it.
/// </summary>
public static class CaptureBus
{
    /// <summary>Returns true when the position was used by an editor.</summary>
    public static Func<Win32Input.Point, bool>? Handler { get; set; }
}
