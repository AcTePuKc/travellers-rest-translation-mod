using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;

namespace TravellersRestRecipePin;

/// <summary>
/// Answers one question: is the game showing a window right now?
///
/// The panel is drawn with IMGUI, which has no depth to share with the game's canvas, so it sits
/// on top of every window the game opens — the inventory, the crafting book, dialogue, the
/// pause menu. That was reported as the panel covering whatever the player was doing.
///
/// The game knows the answer itself: MainUI.GetCurrentOpenWindows(playerNum) returns the windows
/// currently on screen. Asking it is what lets the panel get out of the way, and it respects the
/// game's own idea of what counts as open rather than the mod guessing from pixels.
///
/// The call is resolved once and cached. Its parameter type is the game's player-number type,
/// which is not something this mod should name, so reflection is used and the null case is
/// handled rather than assumed.
/// </summary>
internal static class WindowWatcher
{
    private static ManualLogSource _log;

    private static MethodInfo _getOpenWindows;

    private static bool _resolved;

    private static bool _reported;

    /// <summary>How many windows were open the last time it was checked, for the diagnostic.</summary>
    internal static int LastOpenCount = -1;

    internal static void Initialise(ManualLogSource log)
    {
        _log = log;

        try
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");

            var mainUi = assembly?.GetTypes().FirstOrDefault(t => t.Name == "MainUI");
            if (mainUi == null) { return; }

            _getOpenWindows = mainUi
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "GetCurrentOpenWindows" && m.GetParameters().Length == 1);

            _resolved = _getOpenWindows != null;
        }
        catch (Exception error)
        {
            _log?.LogWarning($"Could not locate the open-window list: {error.Message}");
        }

        if (!_resolved && !_reported)
        {
            _reported = true;
            _log?.LogWarning(
                "MainUI.GetCurrentOpenWindows was not found, so the panel cannot tell when the " +
                "game has a window open and will draw over it.");
        }
    }

    internal static bool WasFound => _resolved;

    /// <summary>
    /// True when the game has at least one window on screen.
    ///
    /// Any window counts, including the crafting book. Hiding the panel while a window is open
    /// also hides it exactly when a recipe is being starred, which sounds unhelpful and is not:
    /// the window already shows the ingredients of whatever is selected, so the panel is
    /// repeating what the player can see. What it is for is the moment the window closes.
    /// </summary>
    internal static bool AnyWindowOpen()
    {
        if (_getOpenWindows == null) { return false; }

        try
        {
            // Player 1 is the only number this mod should need to name, and it is the number the
            // game's own single-player code uses.
            var list = _getOpenWindows.Invoke(null, new object[] { 1 }) as ICollection;
            if (list == null)
            {
                // A LinkedList is not an ICollection on this runtime, so the count is taken from
                // the enumerable instead of being assumed.
                var enumerable = _getOpenWindows.Invoke(null, new object[] { 1 }) as IEnumerable;
                if (enumerable == null) { return false; }

                var count = 0;
                foreach (var _ in enumerable) { count++; }
                LastOpenCount = count;
                return count > 0;
            }

            LastOpenCount = list.Count;
            return list.Count > 0;
        }
        catch (Exception error)
        {
            // Reported once, then the panel simply behaves as it did before rather than throwing
            // every frame.
            if (!_reported)
            {
                _reported = true;
                _log?.LogWarning($"Checking the open windows failed: {error.InnerException?.Message ?? error.Message}");
            }

            // Nulling the method stops the retry, so a failure costs one log line and no frames.
            _getOpenWindows = null;
            return false;
        }
    }
}
