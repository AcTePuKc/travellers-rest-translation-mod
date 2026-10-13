using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace TravellersRestRecipePin;

/// <summary>
/// Remembers which recipe the player pinned, and survives a restart.
///
/// Persisting matters more than it first appears. The reason to pin a recipe is to know what to
/// gather, and gathering happens after the crafting station has been closed — often after the
/// game has been closed too, on the next evening's session. A pin that forgets itself would
/// only be useful for the few minutes between opening the station and leaving it.
///
/// Stored in the BepInEx config file rather than in a save, because this game's save format is
/// a hazard: an earlier investigation found the game rewriting saves in ways that lose data
/// written by mods. A config entry cannot damage a save, and it is the right home for a
/// preference anyway.
/// </summary>
internal static class PinStorage
{
    private const string PinnedIdKey = "PinnedRecipeId";

    private static ConfigEntry<int> _pinnedId;
    private static ManualLogSource _log;

    /// <summary>Recipe ids the player pinned recently, newest first, for the unpin cycle.</summary>
    private static ConfigEntry<string> _history;

    internal static void Initialise(ConfigFile config, ManualLogSource log)
    {
        _log = log;

        _pinnedId = config.Bind(
            "Pinned", PinnedIdKey, 0,
            "Recipe currently pinned to the panel. 0 means nothing is pinned. " +
            "Set by the pin key in game; edit by hand only if you know the recipe id.");

        _history = config.Bind(
            "Pinned", "RecentRecipeIds", string.Empty,
            "Recently pinned recipe ids, most recent first. Used to step back through pins. " +
            "Managed by the mod.");
    }

    internal static int CurrentId => _pinnedId?.Value ?? 0;

    internal static bool HasPin => CurrentId > 0;

    internal static void Set(int recipeId)
    {
        if (_pinnedId == null) { return; }

        _pinnedId.Value = recipeId;

        var recent = ReadHistory();
        recent.Remove(recipeId);
        recent.Insert(0, recipeId);
        if (recent.Count > 12) { recent.RemoveRange(12, recent.Count - 12); }
        WriteHistory(recent);

        _log?.LogInfo($"Pinned recipe {recipeId}.");
    }

    internal static void Clear()
    {
        if (_pinnedId == null) { return; }

        _pinnedId.Value = 0;
        _log?.LogInfo("Recipe unpinned.");
    }

    /// <summary>
    /// Steps to the next recipe in the recent list. Used when the player wants to look at
    /// something pinned earlier without going back to a crafting station.
    /// </summary>
    internal static int CycleNext()
    {
        var recent = ReadHistory();
        if (recent.Count == 0) { return 0; }

        var index = recent.IndexOf(CurrentId);
        var next = recent[(index + 1 + recent.Count) % recent.Count];
        _pinnedId.Value = next;
        _log?.LogInfo($"Cycled the pin to recipe {next}.");
        return next;
    }

    private static List<int> ReadHistory()
    {
        var result = new List<int>();
        if (_history == null) { return result; }

        foreach (var part in _history.Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part.Trim(), out var id) && id > 0 && !result.Contains(id))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private static void WriteHistory(List<int> ids)
    {
        if (_history == null) { return; }
        _history.Value = string.Join(",", ids);
    }
}
