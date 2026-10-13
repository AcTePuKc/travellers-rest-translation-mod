using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;

namespace TravellersRestRecipePin;

/// <summary>
/// Reads the game's own recipe favourites.
///
/// This exists because the game already solves the problem the mod was built around. The player
/// marks a recipe with the star the crafting book has always had, and the game stores the list
/// itself:
///
///     RecipesManager.AddFavoriteRecipe(int)
///     RecipesManager.RemoveFavoriteRecipe(int)
///     RecipesManager.GetFavoriteRecipes() -> List&lt;int&gt;
///     RecipesManager.IsFavoriteRecipe(Recipe)
///
/// and SaveData serialises the list as `favoriteRecipesId`, so it round-trips with the save.
///
/// That was verified in a running game before this code was written: a probe patched the add
/// and remove calls and saw AddFavoriteRecipe fire with the correct id on every star click,
/// four recipes held at once, and the list survive a reload.
///
/// What this replaces is not the tracking code — that is still here and still selectable — but
/// the need to guess. The star says exactly which recipe, the game remembers it, and several
/// can be held at once. The tracked-selection path can only ever offer one, and it produced
/// wrong answers.
///
/// The methods are public and their names are stable, so they are resolved once by reflection
/// only to avoid a compile-time reference to the game assembly — the same choice the rest of
/// this mod makes, so that a game update cannot stop the plugin from loading.
/// </summary>
internal static class FavouritesReader
{
    private static ManualLogSource _log;

    private static MethodInfo _getFavourites;

    private static MethodInfo _getRecipe;

    private static MethodInfo _removeFavourite;

    private static bool _initialised;

    /// <summary>Reported once so a missing API is visible rather than silently empty.</summary>
    private static bool _reportedMissing;

    internal static void Initialise(ManualLogSource log)
    {
        _log = log;

        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");
        if (assembly == null) { return; }

        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { types = error.Types?.Where(t => t != null).ToArray(); }
        if (types == null) { return; }

        var manager = types.FirstOrDefault(t => t.Name == "RecipesManager");
        _getFavourites = manager?
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "GetFavoriteRecipes" && m.GetParameters().Length == 0);

        // Resolved as well, so a recipe can be taken off the list from the panel without the
        // player having to open the crafting book for something they can already see.
        _removeFavourite = manager?
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "RemoveFavoriteRecipe" &&
                                 m.GetParameters().Length == 1 &&
                                 m.GetParameters()[0].ParameterType == typeof(int));

        var accessor = types.FirstOrDefault(t => t.Name == "RecipeDatabaseAccessor");
        _getRecipe = accessor?
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "GetRecipe" &&
                                 m.GetParameters().Length == 1 &&
                                 m.GetParameters()[0].ParameterType == typeof(int));

        _initialised = _getFavourites != null;

        if (!_initialised && !_reportedMissing)
        {
            _reportedMissing = true;
            _log?.LogWarning(
                "RecipesManager.GetFavoriteRecipes() was not found, so the favourites list " +
                "cannot be read. Set RecipeSource to TrackedSelection in the config to use the " +
                "mod's own tracking instead.");
        }
    }

    internal static bool IsReady => _initialised;

    /// <summary>
    /// The recipe ids the player has marked with the star, in the order the game holds them.
    ///
    /// Read fresh every time rather than cached: the list is small, and a cache would go stale
    /// the moment the player clicks a star — which is exactly when the panel needs to change.
    /// </summary>
    internal static List<int> Ids()
    {
        var result = new List<int>();
        if (_getFavourites == null) { return result; }

        try
        {
            if (!(_getFavourites.Invoke(null, null) is System.Collections.IEnumerable sequence))
            {
                return result;
            }

            foreach (var entry in sequence)
            {
                try { result.Add(Convert.ToInt32(entry)); }
                catch { /* an entry that is not an int is not an id */ }
            }
        }
        catch (Exception error)
        {
            _log?.LogWarning($"Reading the favourites list threw: {error.InnerException?.Message ?? error.Message}");
        }

        return result;
    }

    /// <summary>Resolves one id to a readable recipe, or null when the game has no such id.</summary>
    internal static PinnedRecipe Resolve(int id)
    {
        if (_getRecipe == null) { return null; }

        object raw;
        try { raw = _getRecipe.Invoke(null, new object[] { id }); }
        catch (Exception error)
        {
            _log?.LogWarning($"Resolving recipe {id} threw: {error.InnerException?.Message ?? error.Message}");
            return null;
        }

        return raw == null ? null : RecipeReader.Describe(raw);
    }

    /// <summary>
    /// Takes a recipe off the favourites list, using the game's own call.
    ///
    /// Going through RecipesManager rather than removing the entry ourselves matters: the star
    /// in the crafting book is drawn from this same list, so the two stay in step, and the game
    /// writes the change into the save on its own.
    /// </summary>
    internal static bool Unpin(int id)
    {
        var remove = _removeFavourite;
        if (remove == null) { return false; }

        try
        {
            remove.Invoke(null, new object[] { id });
            _log?.LogInfo($"Removed recipe {id} from the game's favourites.");
            return true;
        }
        catch (Exception error)
        {
            _log?.LogWarning($"Removing favourite {id} threw: {error.InnerException?.Message ?? error.Message}");
            return false;
        }
    }

    /// <summary>Every favourite, resolved, skipping any the game cannot resolve.</summary>
    internal static List<PinnedRecipe> All()
    {
        var recipes = new List<PinnedRecipe>();

        foreach (var id in Ids())
        {
            var recipe = Resolve(id);
            if (recipe != null) { recipes.Add(recipe); }
        }

        return recipes;
    }

    /// <summary>
    /// True once the API has been looked for. Distinguishes "no favourites" from "the mod could
    /// not ask", which matters when reading a diagnostic log.
    /// </summary>
    internal static bool WasSearched => _initialised || _reportedMissing;
}
