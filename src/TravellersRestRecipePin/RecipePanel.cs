using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using UnityEngine;

namespace TravellersRestRecipePin;

/// <summary>
/// Draws the pinned recipe over the game.
///
/// Why this is a separate component rather than drawing from the pin key handler: Unity refuses
/// GUI calls outside OnGUI — "You can only call GUI functions from inside OnGUI" — so input can
/// decide what to pin but cannot draw it.
///
/// The component is created lazily from inside a frame, once the game is running, and NOT from
/// the plugin's Awake. A component created during Awake never receives OnGUI on this game,
/// which was established the hard way while building the profiler.
/// </summary>
public sealed class RecipePanel : MonoBehaviour
{
    private static RecipePanel _instance;
    private static Texture2D _background;
    private static ManualLogSource _log;

    private static MethodInfo _localise;

    private static bool _localiseChecked;

    /// <summary>Re-read from the game when it changes, rather than every frame.</summary>

    internal static void EnsureExists(ManualLogSource logger)
    {
        if (_instance != null) { return; }

        try
        {
            _log = logger;
            var host = new GameObject("TravellersRestRecipePin.Panel");
            UnityEngine.Object.DontDestroyOnLoad(host);
            _instance = host.AddComponent<RecipePanel>();
            _log?.LogInfo("Recipe panel created.");
        }
        catch (Exception exception)
        {
            _log?.LogWarning($"Could not create the recipe panel: {exception.Message}");
        }
    }

    /// <summary>
    /// Resolves a translation key to display text through the game's own localisation.
    ///
    /// This is what makes the panel translatable without a translation file of its own. Going
    /// through the game's system means the Translation Loader, and any other localisation mod,
    /// applies to these strings exactly as it applies to the game's own — which matters,
    /// because a recipe panel that only reads English is useless to the people who need
    /// translation most.
    /// </summary>
    private static string Localise(string key)
    {
        if (string.IsNullOrEmpty(key)) { return null; }

        EnsureLocaliser();

        if (_localise == null) { return Tidy(key); }

        // The bare key is used, and only the bare key. An "Items/" prefix was tried because the
        // game's source contains lookups of that shape elsewhere, and asking the game directly
        // proved it wrong: "Items/itemButter" returns nothing while "itemButter" returns
        // "Масло". Adding the prefix broke every name that had been working.
        return Lookup(key) ?? Tidy(key);
    }

    /// <summary>
    /// Resolves an item by its numeric id, using the key the game itself uses for items that
    /// have no nameId: <c>Items/item_name_&lt;id&gt;</c>.
    ///
    /// This is the second of the game's two naming schemes, and it is the one that applies to
    /// most ingredients. Without it the panel showed the asset name, which on this game is a
    /// string such as "1270 - Masa de Pasta" rather than a name.
    /// </summary>
    private static string LocaliseItemNumber(int number, string fallback)
    {
        if (number <= 0) { return fallback; }

        EnsureLocaliser();
        if (_localise == null) { return fallback; }

        var text = Lookup("Items/item_name_" + number);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    private static void EnsureLocaliser()
    {
        if (_localiseChecked) { return; }
        _localiseChecked = true;

        try
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp")
                ?.GetTypes().FirstOrDefault(t => t.Name == "LocalisationSystem");

            _localise = type?
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "Get" &&
                                     m.GetParameters().Length == 1 &&
                                     m.GetParameters()[0].ParameterType == typeof(string));

            if (_localise == null)
            {
                _log?.LogWarning(
                    "LocalisationSystem.Get(string) was not found, so the panel will show " +
                    "raw item keys such as itemTomato.");
            }
        }
        catch (Exception exception)
        {
            _log?.LogWarning($"Could not locate the localisation system: {exception.Message}");
        }
    }

    /// <summary>
    /// One lookup, with the miss recorded. Returns null when the game has nothing usable, which
    /// includes the case where it hands back another language's text: there is no way to tell
    /// that apart from a real translation, so it is kept and reported instead.
    /// </summary>
    private static string Lookup(string key)
    {
        try
        {
            var text = _localise.Invoke(null, new object[] { key }) as string;

            if (!string.IsNullOrEmpty(text) && text != key)
            {
                LogMiss(key, text, hit: true);
                return text;
            }

            LogMiss(key, text, hit: false);
        }
        catch (Exception exception)
        {
            _log?.LogDebug($"Localising \"{key}\" threw: {exception.Message}");
        }

        return null;
    }

    /// <summary>
    /// Records a name lookup outcome, once per key.
    ///
    /// The panel displayed a mix of Bulgarian, Spanish and Catalan, and the cause was a key the
    /// game does not have: it falls back to another language's entry rather than failing, so a
    /// missing translation is invisible unless it is written down. This makes it visible, and
    /// the same list is what the translation needs to be extended with.
    /// </summary>
    private static void LogMiss(string key, string text, bool hit)
    {
        if (_loggedKeys.Contains(key)) { return; }
        _loggedKeys.Add(key);

        if (hit)
        {
            _log?.LogDebug($"Name \"{key}\" -> \"{text}\"");
            return;
        }

        _log?.LogInfo(
            $"Name \"{key}\" has no entry the game can use" +
            (string.IsNullOrEmpty(text) ? "." : $", so the game fell back to \"{text}\".") +
            " The panel shows the key itself for this one.");
    }

    private static readonly System.Collections.Generic.HashSet<string> _loggedKeys =
        new System.Collections.Generic.HashSet<string>();

    /// <summary>
    /// Turns a key such as <c>itemAmberWort</c> into something a person can read, for when the
    /// game has no translation for it.
    /// </summary>
    private static string Tidy(string key)
    {
        if (string.IsNullOrEmpty(key)) { return key; }

        var text = key.StartsWith("item", StringComparison.OrdinalIgnoreCase) ? key.Substring(4) : key;
        if (text.Length == 0) { return key; }

        var builder = new StringBuilder();
        foreach (var character in text)
        {
            if (char.IsUpper(character) && builder.Length > 0) { builder.Append(' '); }
            builder.Append(builder.Length == 0 ? char.ToUpper(character) : character);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The recipes the panel should show, decided by the configured source.
    ///
    /// Kept as a list rather than a single recipe because the game's favourites list holds
    /// several at once — four were held in one probe run — and showing only one would throw
    /// away the thing that makes the favourites path better than the tracked one.
    /// </summary>
    private static List<PinnedRecipe> CurrentRecipes()
    {
        switch (RecipePinConfig.Source)
        {
            case RecipeSource.GameFavourites:
                return FavouritesReader.All();

            case RecipeSource.TrackedSelection:
                return SingleTracked();

            case RecipeSource.Both:
                // The favourites list is the one the game keeps, so it wins whenever it has
                // anything in it. The tracked selection is the fallback for a player who has
                // not starred anything.
                var favourites = FavouritesReader.All();
                return favourites.Count > 0 ? favourites : SingleTracked();
        }

        return new List<PinnedRecipe>();
    }

    /// <summary>The mod's own tracking, as a one-item list.</summary>
    private static List<PinnedRecipe> SingleTracked()
    {
        var result = new List<PinnedRecipe>();

        // While browsing, the panel follows the browse position instead of the pin, so the
        // player can see what they are stepping through.
        var id = Browsing ? SelectionTracker.LastSelectedId : PinStorage.CurrentId;
        if (id <= 0) { return result; }

        var recipe = RecipeReader.Resolve(id);
        if (recipe != null) { result.Add(recipe); }

        return result;
    }

    private static PinnedRecipe Current()
    {
        var list = CurrentRecipes();
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>
    /// True while the player is choosing which of the rendered recipes to pin. The panel then
    /// previews the choice rather than showing what is already pinned.
    /// </summary>
    internal static bool Browsing;

    /// <summary>
    /// Kept because callers use it after changing what should be shown. It no longer holds a
    /// cache: the favourites list is read fresh each time, since it is small and a cache would
    /// go stale exactly when the player clicks a star.
    /// </summary>
    internal static void InvalidateCache()
    {
    }

    /// <summary>
    /// Writes what each source currently holds. Called when the diagnostics setting is on.
    ///
    /// This is deliberately readable and deliberately separate from the panel: the question the
    /// diagnostic answers is "which source is right", and that is easier to judge from two
    /// labelled lists than from one drawing.
    /// </summary>
    internal static void LogSources()
    {
        if (!RecipePinConfig.Diagnostics || _log == null) { return; }

        var favourites = FavouritesReader.Ids();
        _log.LogInfo(
            $"[diag] favourites API found: {FavouritesReader.WasSearched}, " +
            $"ids: {(favourites.Count == 0 ? "(none)" : string.Join(", ", favourites))}");

        _log.LogInfo(
            $"[diag] tracked selection: {SelectionTracker.LastSelectedId}, " +
            $"hovered: {SelectionTracker.HoveredId}, " +
            $"rendered rows: {SelectionTracker.RenderedCount}, " +
            $"browsing: {Browsing}");

        _log.LogInfo(
            $"[diag] open windows: {WindowWatcher.LastOpenCount} " +
            $"(watcher found: {WindowWatcher.WasFound}), " +
            $"hidden while open: {RecipePinConfig.HideWhenWindowOpen}");

        _log.LogInfo($"[diag] configured source: {RecipePinConfig.Source}");
    }

    private void OnGUI()
    {
        try
        {
            // Hidden until a save is loaded, and hidden again when the player returns to the
            // main menu. Without this the panel stayed on top of the title screen after leaving
            // a game, which is the sort of thing that makes a mod feel unfinished.
            if (!GameplayActive()) { return; }

            // IMGUI draws over the game's canvas whatever the game is doing, so the panel has to
            // step aside itself when a window is open. The moment it is wanted is the moment one
            // closes: that is when the ingredients stop being on screen anywhere else.
            if (RecipePinConfig.HideWhenWindowOpen && WindowWatcher.AnyWindowOpen()) { return; }

            Draw();
        }
        catch (Exception exception)
        {
            // A panel that throws every frame is worse than no panel.
            _log?.LogWarning($"Recipe panel drawing failed; hiding it: {exception.Message}");
            enabled = false;
        }
    }

    private static string _lastScene;

    /// <summary>
    /// True once a save is loaded and the world is running.
    ///
    /// The scene name is used rather than a flag set by a hook, because it is the one thing the
    /// game cannot get wrong: the menu scenes are named, and the panel has no business being on
    /// screen in any of them. A cache of the last answer avoids a string comparison per frame.
    /// </summary>
    private static bool GameplayActive()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        if (scene != _lastScene)
        {
            _lastScene = scene;
        }

        if (string.IsNullOrEmpty(scene)) { return false; }

        // The three scenes seen in a real session were LoadingScene, Inicio and Gameplay. The
        // panel belongs in none of the first two.
        return scene.IndexOf("Loading", StringComparison.OrdinalIgnoreCase) < 0 &&
               scene.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) < 0 &&
               scene.IndexOf("Inicio", StringComparison.OrdinalIgnoreCase) < 0;
    }

    /// <summary>
    /// One drawn row, kept so clicks can be resolved against what was actually drawn.
    ///
    /// The first version worked the row out from arithmetic on the pointer's y position, which
    /// meant the only clickable thing was a recipe's name and getting to it was a matter of
    /// luck. Recording each row's rectangle as it is drawn makes the close button a button.
    /// </summary>
    private sealed class DrawnRow
    {
        internal Rect Rect;

        /// <summary>Set on a recipe's own row, so the close button knows what it closes.</summary>
        internal int RecipeId;

        internal bool IsCloseButton;
    }

    private static void Draw()
    {
        if (RecipePinConfig.HidePanel) { return; }

        var recipes = CurrentRecipes();
        if (recipes.Count == 0) { return; }

        // A line gets 1.6x its font size. The profiler clipped its own text by using less, and
        // the reason is that a font's ascent and descent alone exceed its point size.
        var fontSize = Math.Max(11, (int)(Screen.height * 0.0135f));
        var lineHeight = fontSize * 1.6f;
        var padding = Math.Max(6f, fontSize * 0.5f);
        var width = Math.Max(250f, Screen.width * 0.17f);

        // Four favourites fill a sensible amount of the screen. Beyond that the panel scrolls,
        // because a list that grows without limit would eventually cover the game it exists to
        // help with, and a hard cut would hide recipes the player deliberately marked.
        const int MaxShown = 4;

        // Drawn before the layout is built, because the wheel changes which recipes are shown.
        HandleScroll(recipes.Count, MaxShown);

        // Clamped in case the list shrank since the last scroll — removing the last recipe while
        // scrolled to the bottom would otherwise leave the panel pointing past the end.
        var maxOffset = Math.Max(0, recipes.Count - MaxShown);
        _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, maxOffset));

        var count = Math.Min(MaxShown, Math.Max(0, recipes.Count - _scrollOffset));
        var shown = recipes.GetRange(_scrollOffset, count);
        var hidden = recipes.Count - shown.Count;

        // The title bar is taller than a text line: the game gives its window titles room above
        // and below, and a one-line band was the reason the panel read as a slice of colour
        // rather than a heading.
        var titleBarHeight = lineHeight * 1.5f;

        var boxX = RecipePinConfig.PanelOnLeft ? RecipePinConfig.PanelMargin
            : Screen.width - width - RecipePinConfig.PanelMargin;

        // Built before drawing, because the click handler needs the same shapes the renderer
        // produced and building them twice would let the two drift apart.
        var layout = BuildLayout(shown, hidden, _scrollOffset, padding, lineHeight, titleBarHeight);

        var y = RecipePinConfig.PanelAtBottom
            ? Screen.height - layout.TotalHeight - RecipePinConfig.PanelMargin
            : RecipePinConfig.PanelMargin;

        var box = new Rect(boxX, y, width, layout.TotalHeight);
        layout.Box = box;

        DrawPanel(box, layout, padding, lineHeight, titleBarHeight, fontSize);

        // After the panel, so the thumb sits on top of the parchment rather than under it.
        DrawScrollbar(new Rect(box.x + 4f, box.y + titleBarHeight, box.width - 8f, box.height - titleBarHeight - 4f),
            layout.ShownCount, layout.ShownCount + layout.HiddenCount);

        HandleClick(layout);
    }

    /// <summary>
    /// The panel's shape before anything is drawn: which rows exist, how tall each is, and what
    /// each one means.
    /// </summary>
    private sealed class PanelLayout
    {
        internal Rect Box;
        internal readonly List<DrawnRow> Rows = new List<DrawnRow>();
        internal float TotalHeight;
        internal int HiddenCount;

        /// <summary>Index of the first recipe on screen, and how many are on it.</summary>
        internal int FirstShown;
        internal int ShownCount;

        /// <summary>Indices into Rows of the title bars, which are drawn in the gold band.</summary>
        internal readonly HashSet<int> TitleBarRows = new HashSet<int>();
    }

    private static PanelLayout BuildLayout(
        List<PinnedRecipe> recipes, int hiddenCount, int firstShown, float padding,
        float lineHeight, float titleBarHeight)
    {
        var layout = new PanelLayout
        {
            HiddenCount = hiddenCount,
            FirstShown = firstShown,
            ShownCount = recipes.Count
        };

        var bodyX = padding;
        var bodyWidth = Math.Max(80f, Screen.width * 0.17f - padding * 2);
        var cursor = padding;

        layout.Rows.Add(new DrawnRow
        {
            Rect = new Rect(bodyX, cursor, bodyWidth, titleBarHeight)
        });
        layout.TitleBarRows.Add(0);
        cursor += titleBarHeight;

        for (var i = 0; i < recipes.Count; i++)
        {
            var recipe = recipes[i];

            // A gap between recipes, so the eye can separate them without a divider line.
            if (i > 0) { cursor += lineHeight * 0.4f; }

            // Close button first, at the right of the recipe's own row. Small, but a square
            // target is far easier to hit than a line of text.
            var buttonSize = lineHeight * 0.85f;
            layout.Rows.Add(new DrawnRow
            {
                IsCloseButton = true,
                RecipeId = recipe.Id,
                Rect = new Rect(bodyX + bodyWidth - buttonSize, cursor, buttonSize, buttonSize)
            });

            layout.Rows.Add(new DrawnRow
            {
                IsCloseButton = false,
                RecipeId = recipe.Id,
                Rect = new Rect(bodyX, cursor, bodyWidth - buttonSize, lineHeight)
            });
            _rowText[layout.Rows[layout.Rows.Count - 1]] = RecipeTitle(recipe);
            cursor += lineHeight;

            foreach (var line in IngredientLines(recipe))
            {
                var row = new DrawnRow
                {
                    Rect = new Rect(bodyX + lineHeight * 0.5f, cursor, bodyWidth - lineHeight * 0.5f, lineHeight)
                };

                layout.Rows.Add(row);
                _rowText[row] = line;
                cursor += lineHeight;
            }
        }

        layout.TotalHeight = cursor + padding;
        return layout;
    }

    /// <summary>
    /// The name of what a recipe makes, which is the line the player recognises it by.
    /// </summary>
    internal static string RecipeTitle(PinnedRecipe recipe)
    {
        var output = !string.IsNullOrEmpty(recipe.OutputItemId)
            ? Localise(recipe.OutputItemId)
            : recipe.OutputItemNumber > 0
                ? LocaliseItemNumber(recipe.OutputItemNumber, $"Recipe {recipe.Id}")
                : $"Recipe {recipe.Id}";

        return recipe.OutputAmount > 1 ? $"{output}  x{recipe.OutputAmount}" : output;
    }

    /// <summary>
    /// What a recipe needs, one line each, with the amount first so the numbers line up.
    ///
    /// Separate from the title because the two are styled differently and laid out differently:
    /// the title sits beside the close button, the ingredients are indented under it.
    /// </summary>
    private static List<string> IngredientLines(PinnedRecipe recipe)
    {
        var lines = new List<string>();

        if (recipe.Ingredients.Count == 0)
        {
            lines.Add(Localise("None") ?? "None");
            return lines;
        }

        foreach (var ingredient in recipe.Ingredients)
        {
            // Three naming schemes, tried in the order the game tries them: a translation key, a
            // numeric id behind "Items/item_name_", or an ingredient group whose asset name
            // carries its key. Only when none applies does the panel fall back to the game's own
            // word for "any", which is a translated string rather than one written here.
            string name;
            if (!string.IsNullOrEmpty(ingredient.ItemId))
            {
                name = Localise(ingredient.ItemId);
            }
            else if (ingredient.ItemNumber > 0)
            {
                name = LocaliseItemNumber(ingredient.ItemNumber, null);
            }
            else if (ingredient.GroupNumber != 0)
            {
                name = LocaliseItemNumber(ingredient.GroupNumber, null);
            }
            else
            {
                name = null;
            }

            lines.Add($"{ingredient.Amount} x  {name ?? AnyWord()}");
        }

        return lines;
    }

    private static void DrawPanel(
        Rect box, PanelLayout layout, float padding, float lineHeight, float titleBarHeight, int fontSize)
    {
        // The game's own palette, sampled from a screenshot of its Day Stats window rather than
        // guessed at:
        //
        //   #EAD9BB  parchment, the body of every window
        //   #2E170D  the dark outline every window has
        //   #7C503D  the brown edge just inside that outline
        //   #9A6A3A  the title bar, darker than the parchment so text on it can be read
        //   #E1B057  the gold the game writes item names in
        //   #3A2414  the dark ink its body text uses
        Fill(box, new Color32(0x2E, 0x17, 0x0D, 0xFF));

        // A dark frame, a brown line inside it, then parchment. Those three steps are what give
        // the game's windows their thickness.
        Fill(new Rect(box.x + 3f, box.y + 3f, box.width - 6f, box.height - 6f),
            new Color32(0x7C, 0x50, 0x3D, 0xFF));

        var body = new Rect(box.x + 4f, box.y + 4f, box.width - 8f, box.height - 8f);
        Fill(body, new Color32(0xEA, 0xD9, 0xBB, 0xFF));

        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = fontSize,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            clipping = TextClipping.Clip,
        };

        var titleStyle = new GUIStyle(style) { alignment = TextAnchor.MiddleCenter };

        for (var i = 0; i < layout.Rows.Count; i++)
        {
            var row = layout.Rows[i];

            // Rows are positioned relative to the panel, so the box's own origin is added here.
            row.Rect = new Rect(row.Rect.x + box.x, row.Rect.y + box.y, row.Rect.width, row.Rect.height);

            if (layout.TitleBarRows.Contains(i))
            {
                // The title bar spans the panel's full inner width and carries the count, so it
                // reads as a heading rather than as the first item in a list.
                var bar = new Rect(body.x, row.Rect.y, body.width, titleBarHeight);
                Fill(bar, new Color32(0x9A, 0x6A, 0x3A, 0xFF));

                // The heading is asked of the game like every other string, so it arrives in the
                // player's language rather than being written here in one. "Recipes" is the
                // game's own word for this list.
                var heading = Localise("Recipes") ?? "Recipes";

                // When the list is longer than the panel, the heading says which part of it is
                // on screen. Without that the wheel would move the list with nothing to say
                // where it had got to.
                var title = layout.HiddenCount > 0
                    ? $"{heading}  +{layout.HiddenCount}"
                    : heading;

                if (layout.FirstShown > 0 || layout.HiddenCount > 0)
                {
                    title = $"{heading}  {layout.FirstShown + 1}-{layout.FirstShown + layout.ShownCount}"
                            + $"/{layout.FirstShown + layout.ShownCount + layout.HiddenCount}";
                }

                titleStyle.normal.textColor = new Color32(0xEA, 0xD9, 0xBB, 0xFF);
                GUI.Label(new Rect(bar.x, bar.y, bar.width, bar.height), title, titleStyle);
                continue;
            }

            if (row.IsCloseButton)
            {
                // A small square with an × on it. The first version made the recipe's name the
                // button, which meant aiming at a line of text; this is a shape.
                Fill(row.Rect, new Color32(0x8A, 0x3F, 0x3F, 0xFF));
                Fill(new Rect(row.Rect.x + 1f, row.Rect.y + 1f, row.Rect.width - 2f, row.Rect.height - 2f),
                    new Color32(0xD4, 0xA2, 0x5F, 0xFF));

                titleStyle.normal.textColor = new Color32(0x2E, 0x17, 0x0D, 0xFF);
                GUI.Label(row.Rect, "x", titleStyle);
                continue;
            }

            if (!_rowText.TryGetValue(row, out var text) || string.IsNullOrEmpty(text)) { continue; }

            // A recipe's own row is its name; ingredients are the body text under it.
            //
            // These are deliberately both dark. The name was gold before, and gold on parchment
            // is close enough in tone to disappear at a glance — which is exactly what happened.
            // The heading keeps the gold band, so there is still somewhere for the game's colour
            // to show without a name being lost against its own background.
            style.normal.textColor = row.RecipeId > 0
                ? new Color32(0x4A, 0x2C, 0x14, 0xFF)
                : new Color32(0x2E, 0x17, 0x0D, 0xFF);

            // Ingredient rows carry a visible marker, so a row that draws nothing can be told
            // apart from a row that draws the wrong thing.
            var label = row.RecipeId > 0 ? text : "\u2022 " + text;

            GUI.Label(row.Rect, label, style);
        }
    }

    /// <summary>Text for each row, filled while the layout is built.</summary>
    private static readonly Dictionary<DrawnRow, string> _rowText = new Dictionary<DrawnRow, string>();

    /// <summary>How many recipes the list is scrolled past. Zero shows the first ones.</summary>
    private static int _scrollOffset;

    /// <summary>
    /// Moves the visible window when the wheel is turned with the pointer over the panel.
    ///
    /// The wheel has to be read here rather than in Update because IMGUI is the only thing that
    /// knows where the pointer is and which window it is over, and it is also what lets the
    /// event be consumed so the game does not scroll something behind the panel at the same time.
    /// </summary>
    private static void HandleScroll(int total, int maxShown)
    {
        var e = Event.current;
        if (e == null || e.type != EventType.ScrollWheel) { return; }
        if (total <= maxShown) { return; }

        // Only while the pointer is inside the panel's column, so scrolling elsewhere in the
        // world is left alone.
        var x = RecipePinConfig.PanelOnLeft
            ? RecipePinConfig.PanelMargin
            : Screen.width - Math.Max(250f, Screen.width * 0.17f) - RecipePinConfig.PanelMargin;

        var width = Math.Max(250f, Screen.width * 0.17f);
        if (e.mousePosition.x < x || e.mousePosition.x > x + width) { return; }

        // A wheel notch moves one recipe. The sign is inverted because a wheel reports positive
        // delta when it is turned up, and turning up should move the list back towards the top.
        var step = e.delta.y > 0f ? -1 : 1;
        var next = Math.Max(0, Math.Min(total - maxShown, _scrollOffset + step));
        if (next == _scrollOffset) { return; }

        _scrollOffset = next;
        e.Use();
    }

    /// <summary>
    /// Draws a scrollbar down the panel's right edge, and only when there is something to
    /// scroll.
    ///
    /// Shown conditionally on purpose: a track next to a list that already fits says "there is
    /// more" when there is not. It is drawn as a plain thumb rather than a Unity scrollbar
    /// because the panel is IMGUI and mixing the two would mean a canvas for one control.
    /// </summary>
    private static void DrawScrollbar(Rect body, int shown, int total)
    {
        if (total <= shown) { return; }

        var trackWidth = Math.Max(6f, body.width * 0.04f);

        // Inset from the panel's own edge rather than flush with it. Drawn flush, the 3px dark
        // frame and the 4px body offset ate into the track and the thumb appeared clipped.
        var track = new Rect(
            body.xMax - trackWidth - 4f,
            body.y + 2f,
            trackWidth,
            Math.Max(20f, body.height - 6f));

        Fill(track, new Color32(0x7C, 0x50, 0x3D, 0xFF));

        // The thumb's height is its share of the list, and its position is that share of the
        // track. Both are clamped so a long list cannot produce a thumb smaller than a few
        // pixels, which would be unhittable and would look like a line rather than a handle.
        var share = (float)shown / total;
        var thumbHeight = Math.Max(18f, track.height * share);
        var travel = track.height - thumbHeight;
        var progress = total > shown ? (float)_scrollOffset / (total - shown) : 0f;
        var thumbY = track.y + travel * Math.Max(0f, Math.Min(1f, progress));

        Fill(new Rect(track.x + 1f, thumbY, track.width - 2f, thumbHeight),
            new Color32(0xD4, 0xA2, 0x5F, 0xFF));
    }
    /// <summary>
    /// Draws a solid rectangle of one colour.
    ///
    /// The texture is a single white pixel tinted by GUI.color, which is how the panel's
    /// background has always been drawn. A method because the frame needs several.
    /// </summary>
    private static void Fill(Rect rect, Color colour)
    {
        var previous = GUI.color;
        GUI.color = colour;
        GUI.DrawTexture(rect, Background());
        GUI.color = previous;
    }

    /// <summary>
    /// Acts on a click, using the rectangles the renderer recorded.
    ///
    /// The close button is the only clickable shape. Both mouse buttons are accepted: right-click
    /// is the natural gesture for "remove" and left-click is what most people try first, and
    /// refusing one of them would only be a puzzle.
    /// </summary>
    private static void HandleClick(PanelLayout layout)
    {
        var e = Event.current;
        if (e == null || e.type != EventType.MouseDown) { return; }

        foreach (var row in layout.Rows)
        {
            if (!row.IsCloseButton || !row.Rect.Contains(e.mousePosition)) { continue; }

            // Consumed so the click cannot also reach the game behind the panel, which would
            // open or close a window the player did not mean to touch.
            e.Use();
            FavouritesReader.Unpin(row.RecipeId);
            return;
        }
    }

    /// <summary>
    /// The panel's text, built from the pinned recipe. Kept separate from drawing so the same
    /// lines can be written to the log, which is how it is verified without a screenshot.
    /// </summary>
    internal static List<string> BuildLines(PinnedRecipe recipe)
    {
        var lines = new List<string>();

        var output = string.IsNullOrEmpty(recipe.OutputItemId) && recipe.OutputItemNumber > 0
            ? LocaliseItemNumber(recipe.OutputItemNumber, $"Recipe {recipe.Id}")
            : string.IsNullOrEmpty(recipe.OutputItemId)
                ? $"Recipe {recipe.Id}"
                : Localise(recipe.OutputItemId);

        lines.Add(recipe.OutputAmount > 1 ? $"{output}  x{recipe.OutputAmount}" : output);

        if (recipe.Ingredients.Count == 0)
        {
            lines.Add("No ingredients listed");
            return lines;
        }

        foreach (var ingredient in recipe.Ingredients)
        {
            // Three naming schemes, tried in the order the game tries them: a translation key, a
            // numeric id behind "Items/item_name_", or an ingredient group whose asset name
            // carries its key. Only when none of them applies does the panel fall back to the
            // game's own word for "any", which is a translated string rather than one written
            // here — the point being that every language is covered without this mod knowing
            // any of them.
            string name;
            if (!string.IsNullOrEmpty(ingredient.ItemId))
            {
                name = Localise(ingredient.ItemId);
            }
            else if (ingredient.ItemNumber > 0)
            {
                name = LocaliseItemNumber(ingredient.ItemNumber, null);
            }
            else if (ingredient.GroupNumber != 0)
            {
                name = LocaliseItemNumber(ingredient.GroupNumber, null);
            }
            else
            {
                name = null;
            }

            lines.Add($"  {ingredient.Amount} x  {name ?? AnyWord()}");
        }

        return lines;
    }

    /// <summary>
    /// The game's own word for "any", asked for by key so it arrives in the player's language.
    ///
    /// Borrowed rather than written here, and that is the whole point: a mod that hardcodes
    /// "any" has to be translated into every language the mod supports and will still be wrong
    /// for the next one. Asking the game for its existing "Any" entry costs one lookup and is
    /// correct everywhere the game is.
    ///
    /// Falls back to "Any" only if the game has no such entry, which would mean the key moved.
    /// </summary>
    private static string AnyWord()
    {
        EnsureLocaliser();
        if (_localise == null) { return "Any"; }

        return Lookup("Any") ?? "Any";
    }

    private static Texture2D Background()
    {
        if (_background == null)
        {
            _background = new Texture2D(1, 1);
            _background.SetPixel(0, 0, Color.white);
            _background.Apply();
        }

        return _background;
    }
}
