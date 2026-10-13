using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace TravellersRestRecipePin;

/// <summary>
/// Works out which recipe the player has chosen in a crafting station.
///
/// This is the hard part of the mod, and the first two attempts got it wrong:
///
///   1. Reading a <c>recipe</c> field. There is no such field. Decompiled source shows one on
///      CraftingUI at line 15, and it does not exist at runtime.
///   2. Patching <c>RecipeElementUI.OnSelect</c>. It patches cleanly, never fires when a recipe
///      row is clicked, and therefore silently recorded nothing. A patch that applies and never
///      runs is the worst kind, because everything looks healthy.
///
/// What is used instead is the method the game actually calls when a recipe is put on screen:
/// <c>RecipeSlot.UpdateSlot(int, RecipeInfo, RecipeElementUI, bool)</c>, whose second argument
/// carries the recipe. Every call is recorded, and the most recent one is taken as the current
/// choice.
///
/// This is a reasoned guess rather than a verified fact, so the mod reports what it captures to
/// its log. If it turns out to capture the whole visible list instead of one recipe, the log
/// will show that plainly and the approach will be replaced — a wrong answer that is visible
/// beats a right answer that is assumed.
/// </summary>
internal static class SelectionTracker
{
    /// <summary>Recipe currently chosen, or 0 when nothing has been chosen yet.</summary>
    internal static int LastSelectedId;

    /// <summary>
    /// The recipe the mouse is over in a crafting station, or 0 when it is over nothing.
    ///
    /// This is what makes pinning feel direct. SlotUI implements IPointerEnterHandler and
    /// SlotUIRecipe carries the recipe it displays, so pointing at a row says exactly which
    /// recipe the player means. Reading the selection itself is not possible on this game —
    /// there is no selection field, and the event that looked like one never fires — but the
    /// pointer is unambiguous and is already raised by the game.
    /// </summary>
    internal static int HoveredId;

    /// <summary>
    /// Every recipe the game has rendered, in the order it rendered them.
    ///
    /// This is the whole visible list rather than one choice, which is why the pin key cannot
    /// use LastSelectedId on its own: UpdateSlot fires once per row, so the last one to arrive
    /// is simply whichever row was rendered last, not the one the player picked. That was
    /// observed directly — the panel pinned Savory Pie when a different recipe was clicked.
    /// The list is kept so the browse keys still work for anyone using a controller or who
    /// would rather not point.
    /// </summary>
    private static readonly List<int> Rendered = new List<int>();

    private static readonly HashSet<int> RenderedSet = new HashSet<int>();

    /// <summary>How many of the rendered recipes have been logged, to keep the log finite.</summary>
    private static int _logged;

    /// <summary>Where the player currently is in the rendered list.</summary>
    private static int _browseIndex = -1;

    internal static int RenderedCount => Rendered.Count;

    internal static void NoteRecipeSeen(int recipeId)
    {
        if (recipeId <= 0) { return; }

        LastSelectedId = recipeId;

        if (RenderedSet.Add(recipeId))
        {
            Rendered.Add(recipeId);
            _browseIndex = Rendered.Count - 1;
            return;
        }

        // Already known. The first pass through the list is the meaningful one; later passes are
        // the same rows re-rendered, so the browse position is not moved by them.
        if (_browseIndex < 0) { _browseIndex = Rendered.IndexOf(recipeId); }
    }

    /// <summary>
    /// Records the recipe under the pointer. Called from the game's own enter and exit events,
    /// so it is exact rather than inferred.
    /// </summary>
    internal static void NoteHovered(int recipeId)
    {
        HoveredId = recipeId > 0 ? recipeId : 0;
    }

    /// <summary>
    /// The recipe the player most likely means: what is under the pointer if anything is, and
    /// otherwise whatever has been browsed to.
    /// </summary>
    internal static int BestGuess()
    {
        return HoveredId > 0 ? HoveredId : LastSelectedId;
    }

    /// <summary>
    /// Steps through the rendered recipes and returns the one landed on.
    ///
    /// Kept as well as the pointer because a controller has no pointer, and because it is the
    /// only way to reach a recipe that is not currently on screen.
    /// </summary>
    internal static int Browse(int delta)
    {
        if (Rendered.Count == 0) { return 0; }

        if (_browseIndex < 0) { _browseIndex = Rendered.Count - 1; }

        _browseIndex = ((_browseIndex + delta) % Rendered.Count + Rendered.Count) % Rendered.Count;
        LastSelectedId = Rendered[_browseIndex];
        return LastSelectedId;
    }

    internal static int BrowsePosition => _browseIndex + 1;

    internal static void ReportCapture(ManualLogSource log)
    {
        if (log == null) { return; }

        if (Rendered.Count == 0 && HoveredId == 0)
        {
            log.LogInfo(
                "No recipe has been seen yet. Open a crafting station first, then point at a " +
                "recipe and press the pin key, or use the browse keys.");
            return;
        }

        log.LogInfo(
            $"{Rendered.Count} recipe(s) rendered by the game. " +
            $"Pointing at {HoveredId}, showing {BrowsePosition} of {Rendered.Count} " +
            $"(recipe {LastSelectedId}). " +
            "Point at a recipe and press the pin key, or browse to one and pin that.");
    }

    internal static void Reset()
    {
        Rendered.Clear();
        RenderedSet.Clear();
        _browseIndex = -1;
        _logged = 0;
        HoveredId = 0;
    }

    /// <summary>
    /// Logs newly rendered recipes, up to a limit.
    ///
    /// The first version logged every one, and the list is re-rendered on every station open,
    /// so a single session produced hundreds of identical lines and buried everything else in
    /// the log. The cap keeps it readable.
    /// </summary>
    internal static void LogNewRenders(ManualLogSource log, int recipeId)
    {
        if (log == null || _logged >= 80) { return; }
        _logged++;
        log.LogInfo($"Recipe {recipeId} rendered.");
    }
}

/// <summary>
/// Reads the recipe out of whatever object the game hands us, without knowing its shape.
///
/// The names tried here are the ones the decompiled source suggests, and the reading is
/// deliberately forgiving: any failure returns null rather than throwing, because a mod that
/// interrupts play to complain about its own reflection bug is worse than one that quietly
/// pinned nothing.
/// </summary>
internal static class RecipeExtractor
{
    /// <summary>
    /// Pulls a recipe id out of a RecipeInfo, a Recipe, a RecipeElementUI or a RecipeSlot.
    /// Returns 0 when none can be found.
    /// </summary>
    internal static int IdFrom(object candidate)
    {
        if (candidate == null) { return 0; }

        var recipe = RecipeFrom(candidate);
        if (recipe == null) { return 0; }

        var id = ReadField(recipe, "id");
        return id == null ? 0 : Convert.ToInt32(id);
    }

    internal static object RecipeFrom(object candidate)
    {
        if (candidate == null) { return null; }

        var type = candidate.GetType();

        // Already a recipe: the type has an id and an ingredient list.
        if (type.GetField("ingredientsNeeded") != null) { return candidate; }

        // A RecipeInfo, which is what UpdateSlot receives.
        var direct = ReadField(candidate, "recipe");
        if (direct != null && direct.GetType().GetField("ingredientsNeeded") != null)
        {
            return direct;
        }

        // A recipe element or slot, which holds a RecipeInfo under one of several names.
        foreach (var wrapperName in new[] { "recipeInfo", "GKIJAGGIABI", "recipeElementInfo" })
        {
            var wrapper = ReadField(candidate, wrapperName);
            if (wrapper == null) { continue; }

            var nested = ReadField(wrapper, "recipe");
            if (nested != null && nested.GetType().GetField("ingredientsNeeded") != null)
            {
                return nested;
            }
        }

        return null;
    }

    internal static object ReadField(object target, string name)
    {
        if (target == null) { return null; }

        var field = target.GetType().GetField(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null) { return null; }

        try { return field.GetValue(target); }
        catch { return null; }
    }
}

/// <summary>
/// Captures which recipe the player is pointing at.
///
/// This is the answer to the problem the mod spent three attempts on. RecipeElementUI is a
/// plain MonoBehaviour with no selection state and no pointer handling, which is why patching
/// its OnSelect applied cleanly and never fired. Its slots are different: SlotUI implements
/// IPointerEnterHandler and IPointerExitHandler, and SlotUIRecipe carries the recipe it shows.
/// The game therefore already knows exactly which row the pointer is over, and says so through
/// events it raises itself.
///
/// Enter and exit are separate patches because Harmony identifies a target per class. The exit
/// matters as much as the enter: recording only the enter would leave the last hovered recipe
/// claimed as current forever.
/// </summary>
internal static class HoverTargets
{
    internal static Type SlotType()
    {
        return AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp")
            ?.GetTypes().FirstOrDefault(t => t.Name == "SlotUIRecipe");
    }

    internal static MethodBase Enter() => SlotType()
        ?.GetMethod("OnPointerEnter", BindingFlags.Public | BindingFlags.Instance);

    internal static MethodBase Exit() => SlotType()
        ?.GetMethod("OnPointerExit", BindingFlags.Public | BindingFlags.Instance);
}

[HarmonyPatch]
internal static class HoverEnterPatch
{
    [HarmonyPrepare]
    internal static bool Prepare()
    {
        if (HoverTargets.Enter() != null) { return true; }
        RecipePinPlugin.Log?.LogWarning(
            "SlotUIRecipe.OnPointerEnter was not found, so pointing at a recipe will not " +
            "select it. The browse keys still work.");
        return false;
    }

    [HarmonyTargetMethod]
    internal static MethodBase TargetMethod() => HoverTargets.Enter();

    [HarmonyPostfix]
    internal static void Postfix(object __instance)
    {
        try
        {
            SelectionTracker.NoteHovered(RecipeExtractor.IdFrom(__instance));
        }
        catch (Exception exception)
        {
            RecipePinPlugin.Log?.LogDebug($"Could not read the hovered recipe: {exception.Message}");
        }
    }
}

[HarmonyPatch]
internal static class HoverExitPatch
{
    [HarmonyPrepare]
    internal static bool Prepare() => HoverTargets.Exit() != null;

    [HarmonyTargetMethod]
    internal static MethodBase TargetMethod() => HoverTargets.Exit();

    [HarmonyPostfix]
    internal static void Postfix()
    {
        SelectionTracker.NoteHovered(0);
    }
}

/// <summary>
/// Captures the recipe the game puts on screen.
///
/// RecipeSlot.UpdateSlot is patched because it is the method the game calls with a RecipeInfo
/// when a recipe becomes the current one. The patch is written so that a renamed method is
/// reported and skipped rather than breaking the mod.
/// </summary>
[HarmonyPatch]
internal static class SelectionPatches
{
    [HarmonyPrepare]
    internal static bool Prepare()
    {
        if (TargetMethod() != null) { return true; }

        RecipePinPlugin.Log?.LogWarning(
            "RecipeSlot.UpdateSlot was not found, so the pin key cannot tell which recipe is " +
            "selected. The panel and any already pinned recipe still work.");
        return false;
    }

    [HarmonyTargetMethod]
    internal static MethodBase TargetMethod()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp")
            ?.GetTypes().FirstOrDefault(t => t.Name == "RecipeSlot");

        if (type == null) { return null; }

        return type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "UpdateSlot" && m.GetParameters().Length == 4);
    }

    /// <summary>
    /// Reads the recipe from the second argument, which is the CraftingUI.RecipeInfo the game
    /// passes in. Position rather than name, because the parameter names are obfuscated.
    /// </summary>
    [HarmonyPostfix]
    internal static void Postfix(object[] __args)
    {
        try
        {
            if (__args == null || __args.Length < 2) { return; }

            var id = RecipeExtractor.IdFrom(__args[1]);
            if (id <= 0) { return; }

            SelectionTracker.NoteRecipeSeen(id);
            SelectionTracker.LogNewRenders(RecipePinPlugin.Log, id);
        }
        catch (Exception exception)
        {
            RecipePinPlugin.Log?.LogDebug($"Could not read a recipe from UpdateSlot: {exception.Message}");
        }
    }
}

/// <summary>
/// Creates the runner object once the game is up. A component made during Awake never receives
/// Update here, so this is deliberately a separate object created at the first frame.
/// </summary>
[HarmonyPatch]
internal static class RunnerBootstrap
{
    private static bool _created;

    private static MethodBase TargetMethod()
    {
        // Any per-frame method will do; WorldTime.Update is the one the profiler already relies
        // on and has proven stable across sessions.
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp")
            ?.GetTypes().FirstOrDefault(t => t.Name == "WorldTime");

        return type?.GetMethod("Update", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
    }

    [HarmonyPostfix]
    internal static void Postfix()
    {
        if (_created) { return; }
        _created = true;

        try
        {
            var host = new UnityEngine.GameObject("TravellersRestRecipePin.Runner");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<RecipePinPlugin.Runner>();
            RecipePinPlugin.Log?.LogInfo("Runner created; the pin keys are live.");
        }
        catch (Exception exception)
        {
            RecipePinPlugin.Log?.LogError($"Could not create the runner: {exception.Message}");
        }
    }
}
