using BepInEx.Configuration;
using UnityEngine;

namespace TravellersRestRecipePin;

/// <summary>
/// Where the panel gets the recipes it shows.
///
/// The game has its own favourites list, backed by RecipesManager and saved by the game itself
/// as part of the save file. That was verified in a running game: AddFavoriteRecipe fires with
/// the correct id every time the star is clicked, and the list is what the star state is drawn
/// from.
///
/// The mod also has its own way of working out which recipe the player means — reading the
/// crafting station's rendered rows and following the pointer. That was written before the
/// favourites API was found, it is the part that produced wrong answers (marking Bread
/// selected Bread Dough), and it is what makes the panel re-read every row when a station is
/// opened.
///
/// Both are kept rather than one being deleted, because which one is actually correct is a
/// question for the running game and not for a code review. This switch decides which one the
/// panel trusts.
/// </summary>
internal enum RecipeSource
{
    /// <summary>The game's favourites list. Reliable, several at once, saved by the game.</summary>
    GameFavourites = 0,

    /// <summary>The mod's own tracking of the crafting station's rows.</summary>
    TrackedSelection = 1,

    /// <summary>Favourites when there are any, otherwise the tracked selection.</summary>
    Both = 2
}

/// <summary>
/// Settings, copied into fields on load so a frame does not pay for a config lookup.
///
/// The defaults are chosen so the mod is useful the moment it is installed: no key has to be
/// configured and nothing has to be switched on.
/// </summary>
internal static class RecipePinConfig
{
    internal static KeyCode PinKey = KeyCode.P;

    internal static KeyCode ClearKey = KeyCode.O;

    internal static KeyCode CycleKey = KeyCode.I;

    /// <summary>
    /// Steps through the recipes the crafting station has rendered, so the player can say which
    /// one is theirs. Kept as a fallback for a controller and for the TrackedSelection mode.
    /// </summary>
    internal static KeyCode BrowsePreviousKey = KeyCode.LeftBracket;

    internal static KeyCode BrowseNextKey = KeyCode.RightBracket;

    /// <summary>Which source the panel shows. Defaults to the game's own favourites.</summary>
    internal static RecipeSource Source = RecipeSource.GameFavourites;

    /// <summary>
    /// Writes what the panel and the trackers see to the log. Off by default because it is
    /// noisy, and switchable in the file rather than needing a rebuild — which is the point:
    /// the diagnostic has to be runnable against a running game without touching code.
    /// </summary>
    internal static bool Diagnostics;

    internal static bool HidePanel;

    /// <summary>
    /// Keep the panel out of the way while the game has a window open.
    ///
    /// The panel is drawn with IMGUI, which shares no depth with the game's canvas, so without
    /// this it sits on top of the inventory, the crafting book, dialogue and the pause menu.
    /// The time it is most wanted is when those are closed — that is when the ingredients are no
    /// longer on screen and the panel is the only place they are.
    /// </summary>
    internal static bool HideWhenWindowOpen = true;

    internal static float PanelMargin;

    internal static bool PanelOnLeft = true;

    internal static bool PanelAtBottom;

    internal static bool AnnounceResolvedRecipe = true;

    internal static void Bind(ConfigFile config)
    {
        var source = config.Bind("General", "RecipeSource", RecipeSource.GameFavourites,
            "Where the panel gets its recipes.\n" +
            "GameFavourites: the game's own favourites list, the one the star sets. Several " +
            "recipes at once, and the game saves it with the save file.\n" +
            "TrackedSelection: the mod's own reading of the crafting station's list. One " +
            "recipe, and it can pick the wrong one.\n" +
            "Both: favourites when there are any, otherwise the tracked selection.");

        var diagnostics = config.Bind("General", "Diagnostics", false,
            "Write what the panel and the recipe trackers see to the log. Turning this on is " +
            "how a problem is investigated without rebuilding the mod.");

        var announce = config.Bind("General", "AnnounceResolvedRecipe", true,
            "Write the pinned recipe, with its ingredients, to the log when it is pinned. " +
            "Useful when reporting a problem, and harmless to leave on.");

        var pinKey = config.Bind("Keys", "PinKey", KeyCode.P,
            "Pins the recipe the panel is currently showing. Press the browse keys first to " +
            "find the one you want.");

        var clearKey = config.Bind("Keys", "ClearKey", KeyCode.O,
            "Unpins the recipe and hides the panel.");

        var cycleKey = config.Bind("Keys", "CycleKey", KeyCode.I,
            "Steps through the recipes pinned recently, so one can be looked up without " +
            "walking back to a crafting station.");

        var browsePrevious = config.Bind("Keys", "BrowsePreviousKey", KeyCode.LeftBracket,
            "Steps back through the recipes the crafting station has shown. The panel previews " +
            "each one, so the choice is made by looking rather than guessing.");

        var browseNext = config.Bind("Keys", "BrowseNextKey", KeyCode.RightBracket,
            "Steps forward through the recipes the crafting station has shown.");

        var showPanel = config.Bind("Panel", "ShowPanel", true,
            "Draw the pinned recipe over the game.");

        var hideWhenWindowOpen = config.Bind("Panel", "HideWhenWindowOpen", true,
            "Hide the panel while the game has a window open, such as the inventory, the crafting " +
            "book or dialogue. Set false to keep it visible on top of them.");

        var panelMargin = config.Bind("Panel", "PanelMargin", 0f,
            "Distance from the screen edge, in pixels.");

        var panelOnLeft = config.Bind("Panel", "PanelOnLeft", true,
            "Put the panel on the left. Set false for the right.");

        var panelAtBottom = config.Bind("Panel", "PanelAtBottom", false,
            "Put the panel at the bottom. Set false for the top.");

        AnnounceResolvedRecipe = announce.Value;

        Source = source.Value;
        Diagnostics = diagnostics.Value;

        PinKey = pinKey.Value;
        ClearKey = clearKey.Value;
        CycleKey = cycleKey.Value;
        BrowsePreviousKey = browsePrevious.Value;
        BrowseNextKey = browseNext.Value;

        HidePanel = !showPanel.Value;
        HideWhenWindowOpen = hideWhenWindowOpen.Value;
        PanelMargin = panelMargin.Value;
        PanelOnLeft = panelOnLeft.Value;
        PanelAtBottom = panelAtBottom.Value;
    }
}
