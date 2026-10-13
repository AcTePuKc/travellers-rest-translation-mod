using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;

namespace TravellersRestRecipePin;

/// <summary>
/// The one ingredient a pinned recipe needs.
/// </summary>
public sealed class RecipeLine
{
    /// <summary>Translation key such as <c>itemButter</c>, or null when the game gave none.</summary>
    public string ItemId;

    /// <summary>
    /// The item's numeric id, used when <see cref="ItemId"/> is empty.
    ///
    /// The game resolves an item's name one of two ways and which one applies is a per-item
    /// flag: either the translation key in nameId, or the key "Items/item_name_&lt;id&gt;". Items
    /// of the second kind have an empty nameId, so without the id there is nothing to look up
    /// and the panel showed the asset name instead — which on this game is a string such as
    /// "1270 - Masa de Pasta".
    /// </summary>
    public int ItemNumber;

    /// <summary>
    /// True when this is one of the game's ingredient groups — "any fish", "any vegetable".
    ///
    /// These are the entries that made the panel say "any". They have no nameId and no id field,
    /// but their asset name is "&lt;id&gt; - &lt;name&gt;" as in "-8 - Grupo Pescado", and that id
    /// is a real localisation key: item_name_-8 is "Риба" and item_description_-8 is "Всякакъв
    /// вид риба." So the group can be named properly rather than described as "any". The group
    /// number is parsed out of the asset name at read time.
    /// </summary>
    public int GroupNumber;

    public int Amount;

    /// <summary>True when the recipe accepts any item of a kind rather than one specific item.</summary>
    public bool IsChoice;

    public override string ToString()
    {
        var name = !string.IsNullOrEmpty(ItemId)
            ? ItemId
            : ItemNumber > 0 ? $"item_name_{ItemNumber}" : "(any)";
        return $"{name} x{Amount}";
    }
}

/// <summary>
/// A recipe, read out of the running game.
/// </summary>
public sealed class PinnedRecipe
{
    public int Id;

    /// <summary>Translation key of the item produced, resolved separately from the recipe.</summary>
    public string OutputItemId;

    /// <summary>Numeric id of the item produced, for the id-based naming scheme.</summary>
    public int OutputItemNumber;

    public int OutputAmount;

    public List<RecipeLine> Ingredients = new List<RecipeLine>();

    public bool UsesNewSystem;

    public override string ToString()
    {
        var output = string.IsNullOrEmpty(OutputItemId) ? $"(recipe {Id})" : OutputItemId;
        return $"{output} x{OutputAmount} from {string.Join(", ", Ingredients)}";
    }
}

/// <summary>
/// Reads recipes out of the game by reflection.
///
/// Reflection rather than a direct reference to Assembly-CSharp, and that is deliberate. The
/// game is obfuscated and its compiler-generated names change with every patch, so a mod that
/// binds those names at compile time breaks on an update with a type-load error the player
/// cannot act on. Reflection resolves at runtime instead, and when a name has moved the mod
/// says so in its log rather than failing to load.
///
/// The names used here that are NOT obfuscated — Recipe, ingredientsNeeded, output, amount,
/// item, nameId, RecipeDatabaseAccessor.GetRecipe — were confirmed against a running game by
/// the probe in src/TrRecipeProbe. The one that was checked and found absent is
/// RecipesManager.instance, which does not exist at runtime despite appearing in decompiled
/// source, so it is not used.
/// </summary>
internal static class RecipeReader
{
    private static ManualLogSource _log;

    private static Assembly _gameAssembly;

    private static MethodInfo _getRecipeById;

    private static bool _reportedMissing;

    /// <summary>
    /// Type and member names that were verified at runtime. Kept as constants so a future patch
    /// has one place to change.
    /// </summary>
    private const string RecipeTypeName = "Recipe";
    private const string AccessorTypeName = "RecipeDatabaseAccessor";
    private const string GetRecipeMethodName = "GetRecipe";

    private static Type RecipeType => FindType(RecipeTypeName);

    internal static void Initialise(ManualLogSource log)
    {
        _log = log;
        _gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");

        if (_gameAssembly == null)
        {
            return;
        }

        var accessor = FindType(AccessorTypeName);
        _getRecipeById = accessor?
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == GetRecipeMethodName &&
                                 m.GetParameters().Length == 1 &&
                                 m.GetParameters()[0].ParameterType == typeof(int));

        if (_getRecipeById == null && !_reportedMissing)
        {
            _reportedMissing = true;
            _log?.LogWarning(
                $"{AccessorTypeName}.{GetRecipeMethodName}(int) was not found. " +
                "Pinning will not work until the game restores it.");
        }
    }

    internal static bool IsReady => _getRecipeById != null;

    private static Type FindType(string simpleName)
    {
        if (_gameAssembly == null) { return null; }

        try
        {
            return _gameAssembly.GetTypes().FirstOrDefault(t => t.Name == simpleName);
        }
        catch (ReflectionTypeLoadException error)
        {
            return error.Types?.FirstOrDefault(t => t?.Name == simpleName);
        }
    }

    private static object GetField(object target, string name)
    {
        if (target == null) { return null; }

        var field = target.GetType().GetField(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null) { return null; }

        try { return field.GetValue(target); }
        catch { return null; }
    }

    /// <summary>
    /// Resolves a recipe id to a readable recipe, or null when the id is unknown or the game's
    /// shape has changed.
    /// </summary>
    internal static PinnedRecipe Resolve(int id)
    {
        if (_getRecipeById == null) { return null; }

        object raw;
        try { raw = _getRecipeById.Invoke(null, new object[] { id }); }
        catch (Exception error)
        {
            _log?.LogWarning($"Resolving recipe {id} threw: {error.InnerException?.Message ?? error.Message}");
            return null;
        }

        return raw == null ? null : Describe(raw);
    }

    internal static PinnedRecipe Describe(object raw)
    {
        var recipe = new PinnedRecipe
        {
            Id = ReadInt(raw, "id"),
            UsesNewSystem = ReadBool(raw, "usingNewRecipesSystem")
        };

        ReadOutput(raw, recipe);
        ReadIngredients(raw, recipe);

        return recipe;
    }

    private static int ReadInt(object target, string name)
    {
        var value = GetField(target, name);
        return value == null ? 0 : Convert.ToInt32(value);
    }

    private static bool ReadBool(object target, string name)
    {
        var value = GetField(target, name);
        return value != null && Convert.ToBoolean(value);
    }

    /// <summary>
    /// Reads what the recipe produces.
    ///
    /// The name is resolved separately because the probe found recipes built on the newer
    /// system report an empty name for their output item. Showing the ingredients but not what
    /// they make would be a strange half-answer, so the empty case is handled rather than
    /// displayed.
    /// </summary>
    private static void ReadOutput(object raw, PinnedRecipe recipe)
    {
        var output = GetField(raw, "output");
        if (output == null) { return; }

        recipe.OutputAmount = ReadInt(output, "amount");

        var item = GetField(output, "item");
        recipe.OutputItemId = ReadItemId(item);
        recipe.OutputItemNumber = ReadItemNumber(item);

        // The newer recipe system leaves the direct item reference empty and names the result
        // elsewhere. These are tried in order and the first hit wins; a miss leaves the output
        // unnamed, which the panel renders as a numbered recipe rather than as blank.
        if (string.IsNullOrEmpty(recipe.OutputItemId) && recipe.OutputItemNumber <= 0)
        {
            foreach (var candidate in new[] { "result", "outputItem", "itemToBuy", "mainItemMultiOptions" })
            {
                var alternative = GetField(raw, candidate);
                var alternativeId = ReadItemId(alternative);
                var alternativeNumber = ReadItemNumber(alternative);

                if (!string.IsNullOrEmpty(alternativeId) || alternativeNumber > 0)
                {
                    recipe.OutputItemId = alternativeId;
                    recipe.OutputItemNumber = alternativeNumber;
                    break;
                }
            }
        }
    }

    private static string ReadItemId(object item)
    {
        if (item == null) { return null; }

        var nameId = GetField(item, "nameId") as string;

        // An asset name is not a translation key, and on this game it is not even a name: a live
        // recipe showed items whose asset name was the whole string "1270 - Masa de Pasta". It
        // is therefore never returned as an identifier. When nameId is empty the numeric id is
        // used instead, which the panel turns into the key the game itself uses.
        return string.IsNullOrEmpty(nameId) ? null : nameId;
    }

    private static int ReadItemNumber(object item)
    {
        if (item == null) { return 0; }

        // 'id' is the field the game's own name lookup uses: GetTranslation("Items/item_name_"
        // + id). It is empty for most items, which is why group numbers are parsed separately.
        var value = GetField(item, "id");
        return value == null ? 0 : Convert.ToInt32(value);
    }

    /// <summary>
    /// Parses the leading number out of an asset name such as "-8 - Grupo Pescado".
    ///
    /// This is how an ingredient group is identified. The group has no id field and no nameId,
    /// but its asset is named after the id it belongs to, and that id is a real localisation
    /// key. Without this the panel could only say "any", which is true and unhelpful.
    /// </summary>
    private static int ParseAssetNumber(object item)
    {
        if (!(item is UnityEngine.Object unityObject)) { return 0; }

        var name = unityObject.name;
        if (string.IsNullOrEmpty(name)) { return 0; }

        var end = 0;
        if (name[0] == '-') { end = 1; }
        while (end < name.Length && char.IsDigit(name[end])) { end++; }

        // A number with nothing after it is an item id, not a group name, so the separator is
        // required. Otherwise an asset simply named "1270" would be mistaken for a group.
        if (end == 0 || end == (name[0] == '-' ? 1 : 0)) { return 0; }
        if (end >= name.Length || name[end] != ' ') { return 0; }

        return int.TryParse(name.Substring(0, end), out var number) ? number : 0;
    }

    /// <summary>
    /// Reads the ingredient list.
    ///
    /// A recipe whose ingredients are all concrete is rendered directly. One that accepts a
    /// choice — "any fish" — has entries with no item, and those are kept as choices rather
    /// than dropped, because dropping them would silently show a recipe as needing one item
    /// fewer than it does.
    /// </summary>
    private static void ReadIngredients(object raw, PinnedRecipe recipe)
    {
        var needed = GetField(raw, "ingredientsNeeded") as IEnumerable;
        if (needed == null) { return; }

        foreach (var entry in needed)
        {
            if (entry == null) { continue; }

            var item = GetField(entry, "item");
            var itemId = ReadItemId(item);
            var itemNumber = ReadItemNumber(item);
            var amount = ReadInt(entry, "amount");

            // A group name is only parsed when the item has neither key nor id, so an ordinary
            // item named "1270 - Pasta Dough" is not mistaken for a group.
            var groupNumber = string.IsNullOrEmpty(itemId) && itemNumber <= 0
                ? ParseAssetNumber(item)
                : 0;

            recipe.Ingredients.Add(new RecipeLine
            {
                ItemId = itemId,
                ItemNumber = itemNumber,
                GroupNumber = groupNumber,
                Amount = amount,
                IsChoice = string.IsNullOrEmpty(itemId) && itemNumber <= 0 && groupNumber <= 0
            });
        }
    }

    /// <summary>
    /// Every recipe id the game knows, by asking for ids until enough consecutive misses prove
    /// the end has been reached. Used only for the debug dump, never on a normal frame.
    /// </summary>
    internal static List<int> EnumerateKnownIds(int limit = 6000)
    {
        var ids = new List<int>();
        if (_getRecipeById == null) { return ids; }

        for (var id = 0; id < limit; id++)
        {
            try
            {
                if (_getRecipeById.Invoke(null, new object[] { id }) != null) { ids.Add(id); }
            }
            catch { /* an id the game cannot map is simply skipped */ }
        }

        return ids;
    }
}
