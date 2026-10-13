using System;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TravellersRestRecipePin;

/// <summary>
/// Pins a crafting recipe to an on-screen panel.
///
/// The problem this solves: Travellers Rest has hundreds of recipes with several ingredients
/// each, the crafting station shows the list, and the moment it is closed the list is gone.
/// Gathering the ingredients happens afterwards, from memory. This keeps the one recipe that
/// matters visible until it is no longer needed.
///
/// Why pinning is not automatic, which is the whole design of this mod:
///
/// Following the player's selection was attempted twice and does not work on this game. There
/// is no field holding the current recipe — decompiled source shows one on CraftingUI, and it
/// does not exist at runtime. Patching the selection event that appeared to exist applied
/// cleanly and never fired. Patching the method that puts a recipe on screen works, but fires
/// once per visible row, so the last call is whichever row rendered last rather than the one
/// chosen; that was observed pinning Savory Pie when another recipe was clicked.
///
/// So the game's rendered list is captured, and the player picks from it. The browse keys step
/// through the recipes the station has shown and the panel previews each one, so what gets
/// pinned is what the player can see, not a guess. Slower than doing it silently and correct,
/// which is the right trade for a panel whose whole purpose is to be trusted.
///
/// What gets pinned is a recipe id, which is stable, and the panel reads the ingredients from
/// the recipe database whenever it needs them. A pinned recipe therefore survives the station
/// being closed, the recipe list being rebuilt, a scene change, and a restart of the game.
///
/// Nothing here writes to save data. That constraint decides a lot on this game, and this mod
/// respects it by storing its one preference in the BepInEx config.
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class RecipePinPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "actepukc.travellersrest.recipepin";
    public const string PluginName = "Travellers Rest Recipe Pin";
    public const string PluginVersion = "0.1.0";

    internal static ManualLogSource Log;

    private void Awake()
    {
        Log = Logger;

        RecipePinConfig.Bind(Config);
        PinStorage.Initialise(Config, Logger);
        RecipeReader.Initialise(Logger);
        FavouritesReader.Initialise(Logger);
        WindowWatcher.Initialise(Logger);

        if (RecipePinConfig.Diagnostics)
        {
            Log.LogInfo(
                $"Diagnostics are on. Source: {RecipePinConfig.Source}. " +
                $"Favourites API found: {FavouritesReader.WasSearched}.");
        }

        try
        {
            new Harmony(PluginGuid).PatchAll(typeof(RecipePinPlugin).Assembly);
            Log.LogInfo("Patches applied.");
        }
        catch (Exception exception)
        {
            // The panel and a stored pin still work without the patches; only picking up the
            // game's recipe list would stop. Said plainly rather than thrown at the user.
            Log.LogError(
                $"Could not patch the game: {exception.Message}. A pinned recipe will still " +
                "show, but choosing a new one will not work.");
        }

        Log.LogInfo($"{PluginName} {PluginVersion} loaded. " +
                    $"Browse {RecipePinConfig.BrowsePreviousKey}/{RecipePinConfig.BrowseNextKey}, " +
                    $"pin {RecipePinConfig.PinKey}, unpin {RecipePinConfig.ClearKey}, " +
                    $"recent {RecipePinConfig.CycleKey}.");
    }

    /// <summary>
    /// Watches for the keys, once the game is running.
    ///
    /// This lives on its own GameObject rather than on the plugin. A component added to the
    /// BepInEx plugin object never receives Update on this game, because the plugin is created
    /// during Awake; a component added to an object created later does. That distinction cost
    /// real time to find while building the profiler.
    /// </summary>
    internal sealed class Runner : MonoBehaviour
    {
        private bool _nothingRenderedReported;

        /// <summary>
        /// The last state written by the diagnostic, so it logs on change rather than every
        /// frame. A per-frame dump would bury the log it exists to make readable.
        /// </summary>
        private static string _lastDiagnostic;

        private float _nextDiagnostic;

        private void Update()
        {
            try
            {
                RecipePanel.EnsureExists(Log);
                TickDiagnostics();

                if (Input.GetKeyDown(RecipePinConfig.BrowsePreviousKey))
                {
                    Browse(-1);
                    return;
                }

                if (Input.GetKeyDown(RecipePinConfig.BrowseNextKey))
                {
                    Browse(1);
                    return;
                }

                if (Input.GetKeyDown(RecipePinConfig.ClearKey))
                {
                    RecipePanel.Browsing = false;
                    PinStorage.Clear();
                    return;
                }

                if (Input.GetKeyDown(RecipePinConfig.CycleKey))
                {
                    RecipePanel.Browsing = false;
                    PinStorage.CycleNext();
                    RecipePanel.InvalidateCache();
                    return;
                }

                if (Input.GetKeyDown(RecipePinConfig.PinKey))
                {
                    PinCurrentSelection();
                }
            }
            catch (Exception exception)
            {
                Log?.LogError($"Key handling failed: {exception.Message}");
            }
        }

        /// <summary>
        /// Writes both sources to the log whenever either changes.
        ///
        /// The point of this is to answer one question with evidence from the running game:
        /// which source is right. That cannot be settled by reading code, and it is the reason
        /// both paths are still present rather than one having been deleted. Turning the setting
        /// on is all it takes — no rebuild, no new key.
        /// </summary>
        private void TickDiagnostics()
        {
            if (!RecipePinConfig.Diagnostics) { return; }

            // Twice a second is enough for a human to follow and cheap enough to leave on.
            if (Time.unscaledTime < _nextDiagnostic) { return; }
            _nextDiagnostic = Time.unscaledTime + 0.5f;

            var signature = string.Join(",", FavouritesReader.Ids().Select(id => id.ToString()).ToArray())
                + "|" + SelectionTracker.LastSelectedId
                + "|" + SelectionTracker.HoveredId
                + "|" + SelectionTracker.RenderedCount;

            if (signature == _lastDiagnostic) { return; }
            _lastDiagnostic = signature;

            RecipePanel.LogSources();
        }

        /// <summary>
        /// Moves through the recipes the game has rendered. The first press enters browse mode,
        /// which is what makes the panel switch from showing the pin to previewing the choice.
        /// </summary>
        private void Browse(int delta)
        {
            if (SelectionTracker.RenderedCount == 0)
            {
                if (_nothingRenderedReported) { return; }
                _nothingRenderedReported = true;
                SelectionTracker.ReportCapture(Log);
                return;
            }

            RecipePanel.Browsing = true;
            var id = SelectionTracker.Browse(delta);
            RecipePanel.InvalidateCache();

            Log?.LogInfo(
                $"Showing {SelectionTracker.BrowsePosition} of {SelectionTracker.RenderedCount}: " +
                $"recipe {id}. Press {RecipePinConfig.PinKey} to pin this one.");
        }

        private void PinCurrentSelection()
        {
            // What the pointer is over wins, because pointing is the direct act. The browsed
            // recipe is used only when nothing is pointed at, so the keys still work for a
            // controller or for a recipe that is no longer on screen.
            var selected = SelectionTracker.BestGuess();

            if (selected <= 0)
            {
                if (_nothingRenderedReported) { return; }
                _nothingRenderedReported = true;
                SelectionTracker.ReportCapture(Log);
                return;
            }

            PinRecipe(selected);
        }

        private void PinRecipe(int recipeId)
        {
            RecipePanel.Browsing = false;
            PinStorage.Set(recipeId);
            RecipePanel.InvalidateCache();

            if (!RecipePinConfig.AnnounceResolvedRecipe) { return; }

            // Written to the log as well as drawn, so a pin can be checked without a
            // screenshot — which matters here because the game draws its own cursor and its
            // panel text cannot be read back from a capture.
            var recipe = RecipeReader.Resolve(recipeId);
            if (recipe == null)
            {
                Log?.LogWarning($"Pinned recipe {recipeId}, but it could not be read back.");
                return;
            }

            Log?.LogInfo($"Pinned: {string.Join(" | ", RecipePanel.BuildLines(recipe))}");
        }
    }
}
