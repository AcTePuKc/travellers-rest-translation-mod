using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using I2.Loc;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace TravellersRestTranslationMod;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "actepukc.travellersrest.translation";
    public const string PluginName = "Travellers Rest Translation Loader";
    public const string PluginVersion = "0.1.4";

    private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> CategoryLabels = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly HashSet<string> ObservedTerms = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> ObservedSubtitles = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> ObservedFormattedTexts = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<int> ObservedItemIds = new HashSet<int>();
    private static ManualLogSource log;
    private static ConfigEntry<bool> enableTranslationOverrides;
    private static ConfigEntry<string> translationFile;
    private static ConfigEntry<bool> dumpObservedTerms;
    private static ConfigEntry<bool> dumpDialogueDatabase;
    private static ConfigEntry<string> dumpFile;
    private static ConfigEntry<bool> dumpObservedItems;
    private static ConfigEntry<string> itemDumpFile;
    private static ConfigEntry<float> tutorialPanelWidthIncrease;
    private static ConfigEntry<string> categoryLabelsFile;
    private static ConfigEntry<bool> useBuiltInDayStatsTimeUnits;
    private static ConfigEntry<bool> useRtlTypewriterForArabic;
    private static ConfigEntry<bool> alignRtlSubtitlesRight;
    private static bool activeTranslationUsesRtlFormatting;
    private static bool rtlFixLookupComplete;
    private static Func<string, int, bool, string> rtlFixMethod;
    private static bool gameTagResolverLookupComplete;
    private static MethodInfo gameTagResolverMethod;
    private static bool genericUiTagFallbackLogged;
    private static bool rtlTypewriterUtilityLogged;
    private static bool rtlTextAnimatorLogged;
    private static string dumpPath;
    private static string itemDumpPath;
    private static string dialogueDatabaseDumpPath;
    private static bool dialogueDatabaseDumped;
    private static int databaseProbeCount;

    private void Awake()
    {
        log = Logger;
        enableTranslationOverrides = Config.Bind("General", "EnableTranslationOverrides", true, "Apply labels.txt translations to the game.");
        translationFile = Config.Bind("General", "TranslationFile", "labels.txt", "Translation file inside the plugin translations folder.");
        dumpObservedTerms = Config.Bind("Debug", "DumpObservedTerms", false, "Write every localization term requested by the game to a runtime dump.");
        dumpDialogueDatabase = Config.Bind("Debug", "DumpDialogueDatabase", false, "Write the complete Dialogue System database once after it loads.");
        dumpFile = Config.Bind("Debug", "DumpFile", "runtime-labels.txt", "Runtime dump filename inside the plugin translations folder.");
        dumpObservedItems = Config.Bind("Debug", "DumpObservedItems", false, "Write item IDs and names when the game resolves an item name.");
        itemDumpFile = Config.Bind("Debug", "ItemDumpFile", "runtime-items.txt", "Runtime item dump filename inside the plugin translations folder.");
        tutorialPanelWidthIncrease = Config.Bind("UI", "TutorialPanelWidthIncrease", 80f, "Extra width for tutorial popups, without shrinking the text.");
        categoryLabelsFile = Config.Bind("General", "CategoryLabelsFile", "category-labels.bg.txt", "Optional fixed labels for employee category tabs.");
        useBuiltInDayStatsTimeUnits = Config.Bind("UI", "UseBuiltInDayStatsTimeUnits", true, "Read hForHours and mForMins from the game's currently selected language.");
        useRtlTypewriterForArabic = Config.Bind("UI", "UseRtlTypewriterForArabic", true, "Use an RTL-safe dialogue mode for Arabic and other RTL translations by showing completed text immediately.");
        alignRtlSubtitlesRight = Config.Bind("UI", "AlignRtlSubtitlesRight", false, "Experimental: right-align Arabic and other RTL dialogue subtitles while keeping the game's I2 text formatting.");
        activeTranslationUsesRtlFormatting = IsRtlTranslationFile(translationFile.Value);

        var pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
        var translationsDir = Path.Combine(pluginDir, "translations");
        var labelsPath = Path.Combine(translationsDir, translationFile.Value);
        dumpPath = Path.Combine(translationsDir, dumpFile.Value);
        itemDumpPath = Path.Combine(translationsDir, itemDumpFile.Value);
        dialogueDatabaseDumpPath = Path.Combine(translationsDir, "runtime-dialogue-database.txt");
        LoadLabels(labelsPath);
        LoadCategoryLabels(Path.Combine(translationsDir, categoryLabelsFile.Value));
        PrepareRuntimeDump();
        PrepareItemDump();
        log.LogInfo($"Observed localization dump enabled: {dumpObservedTerms.Value}");
        StartCoroutine(DumpDialogueDatabaseWhenReady());
        log.LogInfo($"Dialogue database dump enabled: {dumpDialogueDatabase.Value}");

        var harmony = new Harmony(PluginGuid);
        harmony.PatchAll(typeof(Plugin));
        PatchRtlTypewriterMethods(harmony);
        PatchDayStatsMethods(harmony);
        log.LogInfo($"{PluginName} {PluginVersion} loaded with {Labels.Count} labels");
        log.LogInfo($"Labels path: {labelsPath}");
        log.LogInfo($"RTL formatting enabled for selected translation: {activeTranslationUsesRtlFormatting}");
    }

    private void Update()
    {
        if (dumpDialogueDatabase.Value && !dialogueDatabaseDumped)
        {
            TryDumpDialogueDatabase();
        }
    }

    private static void LoadLabels(string path)
    {
        Labels.Clear();
        if (!File.Exists(path))
        {
            log.LogWarning($"Translation file not found: {path}");
            return;
        }

        foreach (var rawLine in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = rawLine.TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#") || line.StartsWith("//"))
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line.Substring(0, separator);
            var value = DecodeValue(line.Substring(separator + 1));
            if (key.Length > 0 && value.Length > 0)
            {
                Labels[key] = value;
            }
        }
    }

    private static void LoadCategoryLabels(string path)
    {
        CategoryLabels.Clear();
        if (!File.Exists(path))
        {
            log.LogInfo($"Category label file not found; gendered category labels remain unchanged: {path}");
            return;
        }

        foreach (var rawLine in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith("//"))
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line.Substring(0, separator).Trim();
            var value = line.Substring(separator + 1).Trim();
            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(value))
            {
                CategoryLabels[key] = DecodeValue(value);
            }
        }

        log.LogInfo($"Loaded fixed category labels: {CategoryLabels.Count}");
    }

    private static string DecodeValue(string value)
    {
        return value
            .Replace("\\r\\n", "\n")
            .Replace("\\n", "\n")
            .Replace("\\r", "\r")
            .Replace("\\t", "\t");
    }

    private static bool IsRtlTranslationFile(string path)
    {
        var fileName = Path.GetFileNameWithoutExtension(path ?? string.Empty);
        var separator = fileName.LastIndexOf('.');
        if (separator < 0 || separator == fileName.Length - 1)
        {
            return false;
        }

        var languageCode = fileName.Substring(separator + 1);
        return string.Equals(languageCode, "ar", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(languageCode, "fa", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(languageCode, "he", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(languageCode, "ur", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveGenericUiTags(string value)
    {
        if (string.IsNullOrEmpty(value) ||
            !ContainsGenericGameTags(value))
        {
            return value;
        }

        // Resolve the translation's branch tags before the game's own helper
        // sees them. In some generic UI paths that helper replaces the less
        // common tags (NPC/employee genders and SinglePlayer) with @@...@@
        // markers when the surrounding UI state is not initialized yet.
        var fallbackValue = ResolveFallbackRichTextTags(ResolveFallbackGameTags(value));

        try
        {
            if (!gameTagResolverLookupComplete)
            {
                gameTagResolverLookupComplete = true;
                var inputUtilsType = AccessTools.TypeByName("InputUtils");
                gameTagResolverMethod = AccessTools.Method(
                    inputUtilsType,
                    "JNBIICKAGCP",
                    new[] { typeof(int), typeof(string), typeof(bool) });
                log.LogInfo(gameTagResolverMethod == null
                    ? "Generic UI game-tag resolver was not found."
                    : "Generic UI game-tag resolver found; PlayerGender/ControllerType tags will use the game's resolver.");
            }

            if (gameTagResolverMethod == null)
            {
                return fallbackValue;
            }

            // Feed the game's resolver our cleaned value. This keeps the
            // keyboard/controller fallback reliable while still allowing the
            // game to turn tags such as [Red=...] into rich-text colors.
            var resolved = gameTagResolverMethod.Invoke(null, new object[] { 0, fallbackValue, false }) as string;
            if (!string.IsNullOrEmpty(resolved) &&
                resolved.IndexOf("@@", StringComparison.Ordinal) < 0)
            {
                return ResolveFallbackGameTags(resolved);
            }

            return fallbackValue;
        }
        catch (Exception exception)
        {
            if (!genericUiTagFallbackLogged)
            {
                genericUiTagFallbackLogged = true;
                log.LogWarning($"Game tag resolver was unavailable for this UI state; using the PlayerGender fallback: {exception.GetBaseException().Message}");
            }

            return fallbackValue;
        }
    }

    private static bool ContainsGenericGameTags(string value)
    {
        return value.IndexOf("[PlayerGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[NPCGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[BartenderGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[BouncerGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[HouseKeeperGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[WaiterGender", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[SinglePlayer", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[ControllerType", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[Action", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[Red", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[Brown", StringComparison.Ordinal) >= 0 ||
            value.IndexOf("[Grey", StringComparison.Ordinal) >= 0;
    }

    private static string ResolveFallbackGameTags(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (value.IndexOf("[PlayerGender", StringComparison.Ordinal) >= 0)
        {
            var female = IsCurrentPlayerFemale();
            value = Regex.Replace(
                value,
                @"\[PlayerGender\s*[:=]\s*([^\[\]]*)\]",
                match =>
                {
                    var choices = match.Groups[1].Value.Split(new[] { '/' }, 2);
                    if (choices.Length < 2)
                    {
                        return match.Value;
                    }

                    return choices[female ? 1 : 0];
                });
        }

        // These branches are used by generic tutorial/help/pop-up text. The
        // first branch is the safe default for NPC/staff gender tags when the
        // game has not exposed the relevant actor state to this hook yet.
        value = Regex.Replace(
            value,
            @"\[(?:NPCGender|BartenderGender|BouncerGender|HouseKeeperGender|WaiterGender|SinglePlayer)\s*[:=]\s*([^\[\]]*)\]",
            match => match.Groups[1].Value.Split(new[] { '/' }, 2)[0]);

        // ControllerType and Action tags are sometimes written with ':' and
        // sometimes with '='. They can also contain nested tags, so a simple
        // regex cannot reliably find their closing bracket. Resolve the
        // outer tag while preserving the readable keyboard branch.
        value = ReplaceNestedGameTag(value, "ControllerType", SelectKeyboardControllerBranch);
        value = ReplaceNestedGameTag(value, "Action", content =>
        {
            var label = ResolveFallbackActionName(content);
            return string.Equals(label, content.Trim(), StringComparison.Ordinal)
                ? label : $"<color=#9F253D>{label}</color>";
        });

        return value;
    }

    private static string ResolveFallbackRichTextTags(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        // Normalize bracket colors to TMP markup before RTL processing.
        // Red matches the translation's existing emphasis; Brown and Grey
        // are fallback palette values, not verified game palette constants.
        value = ReplaceNestedGameTag(value, "Red", content =>
            $"<color=#9F253D>{ResolveFallbackGameTags(content)}</color>");
        value = ReplaceNestedGameTag(value, "Brown", content =>
            $"<color=#8B5A3C>{ResolveFallbackGameTags(content)}</color>");
        value = ReplaceNestedGameTag(value, "Grey", content =>
            $"<color=#808080>{ResolveFallbackGameTags(content)}</color>");
        return value;
    }

    private static string ResolveFallbackActionName(string content)
    {
        var action = content.Trim();
        switch (action)
        {
            case "WASD":
                // I2 reverses the Latin run while applying Arabic bidi. Feed
                // it the inverse so the player sees W / S / A / D.
                return "D / A / S / W";
            case "SprintHoldAction":
                return "Left Shift";
            case "Interact":
            case "UIInteract":
                return "E";
            case "Select":
            case "UIAddRemove":
                return "Q";
            case "OpenInventory":
                return "I";
            case "Pause":
                return "ESC";
            case "BuildMode":
                return "B";
            case "Start":
                return "Enter";
            case "Objective":
                return "?";
            default:
                return action;
        }
    }

    private static string ReplaceNestedGameTag(string value, string tagName, Func<string, string> replacement)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var prefix = "[" + tagName;
        var cursor = 0;
        while (cursor < value.Length)
        {
            var start = value.IndexOf(prefix, cursor, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            var afterName = start + prefix.Length;
            if (afterName >= value.Length ||
                (value[afterName] != ':' && value[afterName] != '=' && !char.IsWhiteSpace(value[afterName])))
            {
                cursor = afterName;
                continue;
            }

            var openingEnd = value.IndexOfAny(new[] { ':', '=' }, afterName);
            if (openingEnd < 0)
            {
                break;
            }

            var depth = 1;
            var end = openingEnd + 1;
            while (end < value.Length && depth > 0)
            {
                if (value[end] == '[')
                {
                    depth++;
                }
                else if (value[end] == ']')
                {
                    depth--;
                }
                end++;
            }

            if (depth != 0)
            {
                break;
            }

            var content = value.Substring(openingEnd + 1, end - openingEnd - 2);
            var resolved = replacement(content);
            value = value.Substring(0, start) + resolved + value.Substring(end);
            cursor = start + resolved.Length;
        }

        return value;
    }

    private static string SelectKeyboardControllerBranch(string content)
    {
        var branch = SplitTopLevel(content, ',');
        if (branch.Length > 1)
        {
            return ResolveFallbackGameTags(branch[0]);
        }

        branch = SplitTopLevel(content, '/');
        return ResolveFallbackGameTags(branch[0]);
    }

    private static string[] SplitTopLevel(string value, char separator)
    {
        var depth = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '[')
            {
                depth++;
            }
            else if (value[index] == ']')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (value[index] == separator && depth == 0)
            {
                return new[] { value.Substring(0, index), value.Substring(index + 1) };
            }
        }

        return new[] { value };
    }

    private static bool IsCurrentPlayerFemale()
    {
        try
        {
            var gameManagerType = AccessTools.TypeByName("GameManager");
            var gameManager = AccessTools.Property(gameManagerType, "HMHAOHPJKFK")?.GetValue(null, null);
            var saveData = AccessTools.Property(gameManagerType, "JGBEDDOMBFH")?.GetValue(gameManager, null);
            var characterSave = AccessTools.Field(saveData?.GetType(), "characterSave")?.GetValue(saveData);
            var gender = AccessTools.Field(characterSave?.GetType(), "gender")?.GetValue(characterSave);
            return string.Equals(gender?.ToString(), "Female", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // The first choice is the game's male branch, which is also the
            // safe default while a save is still loading.
            return false;
        }
    }

    private static string ApplyRtlFormatting(string value)
    {
        if (!activeTranslationUsesRtlFormatting || string.IsNullOrEmpty(value))
        {
            return value;
        }

        try
        {
            // Travellers Rest ships I2 Localization's Arabic shaping and bidi
            // implementation. Resolve it once and reuse it for every label.
            if (!rtlFixLookupComplete)
            {
                rtlFixLookupComplete = true;
                var localizationType = AccessTools.TypeByName("I2.Loc.LocalizationManager");
                var method = AccessTools.Method(localizationType, "ApplyRTLfix", new[] { typeof(string), typeof(int), typeof(bool) });
                if (method != null)
                {
                    rtlFixMethod = (Func<string, int, bool, string>)Delegate.CreateDelegate(
                        typeof(Func<string, int, bool, string>), method);
                    log.LogInfo("I2 RTL formatter found; Arabic translation formatting is enabled.");
                }
                else
                {
                    log.LogWarning("I2 RTL formatter was not found; Arabic text will use the game's default formatting.");
                }
            }

            var fixedValue = rtlFixMethod == null ? value :
                RtlRichText.Format(value, text => rtlFixMethod(text, 0, true));
            return string.IsNullOrEmpty(fixedValue) ? value : fixedValue;
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not apply RTL formatting: {exception.Message}");
            return value;
        }
    }

    [ThreadStatic] private static bool measuringRtlText;

    // Shared by TextMeshProUGUI, TextMeshPro, SetText and GetTextInfo.
    // Work before TMP builds character indices and before TextAnimator caches
    // them, not by moving vertices after layout has already happened.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(TMP_Text), "PopulateTextBackingArray", new[] { typeof(string), typeof(int), typeof(int) })]
    private static void TMP_PopulateTextBackingArray_Prefix(TMP_Text __instance,
        ref string sourceText, ref int start, ref int length)
    {
        if (measuringRtlText || !activeTranslationUsesRtlFormatting || string.IsNullOrEmpty(sourceText) ||
            start != 0 || length != sourceText.Length || !__instance.enableWordWrapping ||
            !Regex.IsMatch(sourceText, @"[\uFB50-\uFDFF\uFE70-\uFEFF]")) return;
        float margins = __instance.margin.x + __instance.margin.z;
        float width = __instance.rectTransform.rect.width - margins;
        if (width <= 1 || __instance.font == null) return;
        try
        {
            measuringRtlText = true;
            string wrapped = RtlWordWrap.Wrap(sourceText, width - 0.5f,
                candidate => __instance.GetPreferredValues(candidate, float.PositiveInfinity, float.PositiveInfinity).x - margins);
            sourceText = wrapped;
            length = wrapped.Length;
            // Do not change centered buttons, names or other one-line labels.
            if (wrapped.IndexOf('\n') >= 0)
                __instance.horizontalAlignment = HorizontalAlignmentOptions.Right;
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not wrap Arabic text: {exception.Message}");
        }
        finally { measuringRtlText = false; }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.StandardUIResponseButton), "set_text")]
    private static void StandardUIResponseButton_Text_Prefix(ref string value)
    {
        if (activeTranslationUsesRtlFormatting && !string.IsNullOrEmpty(value) &&
            Regex.IsMatch(value, @"[\u0600-\u06FF]") && !Regex.IsMatch(value, @"[\uFB50-\uFDFF\uFE70-\uFEFF]"))
            value = ApplyRtlFormatting(ResolveFallbackRichTextTags(ResolveFallbackGameTags(value)));
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.StandardBarkUI), "Bark")]
    private static void StandardBarkUI_Bark_Postfix(PixelCrushers.DialogueSystem.StandardBarkUI __instance)
    {
        if (!activeTranslationUsesRtlFormatting || __instance?.barkText == null) return;
        var text = __instance.barkText.text;
        // A reused subtitle can already be shaped; do not reverse it twice.
        if (string.IsNullOrEmpty(text) || Regex.IsMatch(text, @"[\uFB50-\uFDFF\uFE70-\uFEFF]")) return;
        __instance.barkText.text = ApplyRtlFormatting(
            ResolveFallbackRichTextTags(ResolveFallbackGameTags(text)));
    }

    private static string EncodeValue(string value)
    {
        return (value ?? string.Empty)
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r")
            .Replace("\t", "\\t");
    }

    private static void PrepareRuntimeDump()
    {
        ObservedTerms.Clear();
        ObservedSubtitles.Clear();
        ObservedFormattedTexts.Clear();
        if (!dumpObservedTerms.Value)
        {
            return;
        }

        var directory = Path.GetDirectoryName(dumpPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(
            dumpPath,
            "# Runtime localization terms observed by Travellers Rest Translation Loader\n" +
            "# This file is regenerated when the game starts with DumpObservedTerms enabled.\n",
            new UTF8Encoding(false));
        log.LogInfo($"Runtime localization dump enabled: {dumpPath}");
    }

    private static void PrepareItemDump()
    {
        ObservedItemIds.Clear();
        if (!dumpObservedItems.Value)
        {
            return;
        }

        var directory = Path.GetDirectoryName(itemDumpPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(
            itemDumpPath,
            "# Runtime item dump from Travellers Rest Translation Loader\n" +
            "# Enable Debug/DumpObservedItems in the BepInEx config, then open or hover items in-game.\n" +
            "# id\tlocalization key\tasset name\tnameId\tdisplayed name\n",
            new UTF8Encoding(false));
        log.LogInfo($"Runtime item dump enabled: {itemDumpPath}");
    }

    private static void DumpObservedItem(Item item, string displayedName)
    {
        if (!dumpObservedItems.Value || item == null)
        {
            return;
        }

        var idField = AccessTools.Field(typeof(Item), "id");
        if (idField == null)
        {
            return;
        }

        var id = (int)idField.GetValue(item);
        if (!ObservedItemIds.Add(id))
        {
            return;
        }

        try
        {
            var line = string.Join("\t", new[]
            {
                id.ToString(),
                $"Items/item_name_{id}",
                EncodeValue(item.name),
                EncodeValue(item.nameId),
                EncodeValue(displayedName)
            });
            File.AppendAllText(itemDumpPath, line + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write runtime item dump: {exception.Message}");
        }
    }

    private IEnumerator DumpDialogueDatabaseWhenReady()
    {
        if (!dumpDialogueDatabase.Value)
        {
            yield break;
        }

        for (var attempt = 0; attempt < 300 && !dialogueDatabaseDumped; attempt++)
        {
            if (TryDumpDialogueDatabase())
            {
                yield break;
            }

            yield return null;
        }

        if (!dialogueDatabaseDumped)
        {
            log.LogWarning("Dialogue System database was not ready for the full runtime dump.");
        }
    }

    private static bool TryDumpDialogueDatabase()
    {
        try
        {
            var managerType = typeof(PixelCrushers.DialogueSystem.DialogueManager);
            var hasInstance = (bool)(managerType.GetProperty("hasInstance")?.GetValue(null, null) ?? false);
            var database = managerType.GetProperty("masterDatabase")?.GetValue(null, null);
            if (database == null)
            {
                var databases = UnityEngine.Resources.FindObjectsOfTypeAll<PixelCrushers.DialogueSystem.DialogueDatabase>();
                if (databaseProbeCount++ % 120 == 0)
                {
                    log.LogInfo($"Dialogue database resource probe: found {databases.Length} database asset(s).");
                }

                if (databases.Length > 0)
                {
                    database = databases[0];
                }
            }
            if (databaseProbeCount++ % 120 == 0)
            {
                log.LogInfo($"Dialogue database probe: hasInstance={hasInstance}, masterDatabase={(database == null ? "null" : database.GetType().FullName)}");
            }
            if (!hasInstance || database == null)
            {
                return false;
            }

            var databaseType = database.GetType();
            var conversations = databaseType.GetField("conversations", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(database) as IEnumerable;
            if (conversations == null)
            {
                log.LogWarning("Dialogue database probe: conversations field was not found or was null.");
                return false;
            }

            var output = new StringBuilder();
            output.AppendLine("# Full Dialogue System database dump");
            output.AppendLine("# Generated once after the master database became available.");
            var conversationCount = 0;
            var entryCount = 0;

            foreach (var conversation in conversations)
            {
                var conversationType = conversation.GetType();
                var title = conversationType.GetProperty("Title")?.GetValue(conversation, null)?.ToString() ?? string.Empty;
                var conversationId = conversationType.GetField("id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(conversation)?.ToString() ?? string.Empty;
                var entries = conversationType.GetField("dialogueEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(conversation) as IEnumerable;
                conversationCount++;
                output.AppendLine($"\n# Conversation={EncodeValue(title)}");
                output.AppendLine($"# ConversationId={EncodeValue(conversationId)}");

                if (entries == null)
                {
                    continue;
                }

                foreach (var entry in entries)
                {
                    var entryType = entry.GetType();
                    var entryId = entryType.GetField("id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(entry)?.ToString() ?? string.Empty;
                    var dialogueText = entryType.GetProperty("DialogueText")?.GetValue(entry, null)?.ToString() ?? string.Empty;
                    var localizedText = entryType.GetProperty("currentLocalizedDialogueText")?.GetValue(entry, null)?.ToString() ?? string.Empty;
                    output.AppendLine($"# EntryId={EncodeValue(entryId)}");
                    output.AppendLine($"# Key=Conversation/{EncodeValue(title)}/Entry/{EncodeValue(entryId)}/Dialogue Text");
                    output.AppendLine($"# DialogueText={EncodeValue(dialogueText)}");
                    output.AppendLine($"# LocalizedDialogueText={EncodeValue(localizedText)}");
                    entryCount++;
                }
            }

            File.WriteAllText(dialogueDatabaseDumpPath, output.ToString(), new UTF8Encoding(false));
            dialogueDatabaseDumped = true;
            log.LogInfo($"Full Dialogue System database dump written: {conversationCount} conversations, {entryCount} entries.");
            return true;
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write full Dialogue System database dump: {exception.Message}");
            return false;
        }
    }

    private static void DumpObservedTerm(string term, string value)
    {
        if (!dumpObservedTerms.Value || !ObservedTerms.Add(term))
        {
            return;
        }

        try
        {
            File.AppendAllText(
                dumpPath,
                $"{term}={EncodeValue(value)}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write runtime localization dump: {exception.Message}");
        }
    }

    private static void DumpObservedSubtitle(string hook, PixelCrushers.DialogueSystem.Subtitle subtitle)
    {
        if (!dumpObservedTerms.Value || subtitle == null)
        {
            return;
        }

        var entryTag = subtitle.entrytag ?? string.Empty;
        var conversationTitle = GetSubtitleConversationTitle(subtitle);
        var canonicalConversationTitle = NormalizeConversationTitle(conversationTitle);
        var entryId = subtitle.dialogueEntry?.id.ToString() ?? string.Empty;
        var resolvedTerm = string.IsNullOrEmpty(canonicalConversationTitle) || string.IsNullOrEmpty(entryId)
            ? string.Empty
            : $"Conversation/{canonicalConversationTitle}/Entry/{entryId}/Dialogue Text";
        var rawText = subtitle.formattedText?.text ?? string.Empty;
        var dialogueText = subtitle.dialogueEntry?.currentDialogueText ?? string.Empty;
        var localizedText = subtitle.dialogueEntry?.currentLocalizedDialogueText ?? string.Empty;
        var signature = $"{hook}\n{entryTag}\n{rawText}\n{dialogueText}\n{localizedText}";
        if (!ObservedSubtitles.Add(signature))
        {
            return;
        }

        try
        {
            var block =
                $"\n# Subtitle hook: {hook}\n" +
                $"# EntryTag={EncodeValue(entryTag)}\n" +
                $"# ConversationTitle={EncodeValue(conversationTitle)}\n" +
                $"# DialogueEntryId={EncodeValue(entryId)}\n" +
                $"# ResolvedTerm={EncodeValue(resolvedTerm)}\n" +
                $"# Speaker={EncodeValue(subtitle.speakerInfo?.Name)}\n" +
                $"# RawText={EncodeValue(rawText)}\n" +
                $"# DialogueText={EncodeValue(dialogueText)}\n" +
                $"# LocalizedDialogueText={EncodeValue(localizedText)}\n";
            File.AppendAllText(dumpPath, block, new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write runtime subtitle dump: {exception.Message}");
        }
    }

    private static void ApplySubtitleTranslation(PixelCrushers.DialogueSystem.Subtitle subtitle)
    {
        if (!enableTranslationOverrides.Value || subtitle?.formattedText == null || subtitle.dialogueEntry == null)
        {
            return;
        }

        var conversationTitle = GetSubtitleConversationTitle(subtitle);
        var canonicalConversationTitle = NormalizeConversationTitle(conversationTitle);
        if (string.IsNullOrEmpty(canonicalConversationTitle))
        {
            return;
        }

        var term = $"Conversation/{canonicalConversationTitle}/Entry/{subtitle.dialogueEntry.id}/Dialogue Text";
        if (Labels.TryGetValue(term, out var replacement))
        {
            log.LogInfo($"Dialogue translation matched: {term}");
            // Keep Dialogue System tags logical until it resolves gender and
            // other dynamic values. RTL formatting happens on the final UI text.
            var dialogueReplacement = activeTranslationUsesRtlFormatting
                ? ResolveFallbackRichTextTags(ResolveFallbackGameTags(replacement))
                : replacement;
            subtitle.dialogueEntry.currentLocalizedDialogueText = dialogueReplacement;
            subtitle.formattedText = PixelCrushers.DialogueSystem.FormattedText.Parse(dialogueReplacement, null);
        }
    }

    private static void ApplyResponseTranslation(PixelCrushers.DialogueSystem.Response response)
    {
        var entry = response?.destinationEntry;
        if (!enableTranslationOverrides.Value || entry == null)
        {
            return;
        }

        var conversationTitle = GetConversationTitle(entry.conversationID);
        var canonicalConversationTitle = NormalizeConversationTitle(conversationTitle);
        if (string.IsNullOrEmpty(canonicalConversationTitle))
        {
            return;
        }

        var term = $"Conversation/{canonicalConversationTitle}/Entry/{entry.id}/Dialogue Text";
        if (Labels.TryGetValue(term, out var replacement))
        {
            log.LogInfo($"Response translation matched: {term}");
            response.formattedText = PixelCrushers.DialogueSystem.FormattedText.Parse(replacement, null);
        }
    }

    private static string NormalizeConversationTitle(string conversationTitle)
    {
        return string.IsNullOrEmpty(conversationTitle)
            ? string.Empty
            : conversationTitle.Replace('/', '.');
    }

    private static string GetSubtitleConversationTitle(PixelCrushers.DialogueSystem.Subtitle subtitle)
    {
        var conversationTitle = subtitle?.activeConversationRecord?.conversationTitle;
        if (!string.IsNullOrEmpty(conversationTitle))
        {
            return conversationTitle;
        }

        var dialogueEntry = subtitle?.dialogueEntry;
        if (dialogueEntry == null)
        {
            return string.Empty;
        }

        try
        {
            return GetConversationTitle(dialogueEntry.conversationID);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string GetConversationTitle(int conversationId)
    {
        return PixelCrushers.DialogueSystem.DialogueManager.masterDatabase
            ?.GetConversation(conversationId)
            ?.Title ?? string.Empty;
    }

    private static void ApplyTranslationOverride(string term, ref string result, bool resolveGenericUiTags = false)
    {
        if (enableTranslationOverrides.Value && TryGetCategoryLabelOverride(term, out var categoryReplacement))
        {
            result = resolveGenericUiTags ? ResolveGenericUiTags(categoryReplacement) : categoryReplacement;
            result = ApplyRtlFormatting(result);
            DumpObservedTerm(term, result);
            return;
        }

        var useBuiltInDayStatsTerm = useBuiltInDayStatsTimeUnits.Value &&
            (string.Equals(term, "hForHours", StringComparison.Ordinal) || string.Equals(term, "mForMins", StringComparison.Ordinal));
        if (enableTranslationOverrides.Value && !useBuiltInDayStatsTerm && TryGetLabelOverride(term, out var replacement))
        {
            result = resolveGenericUiTags ? ResolveGenericUiTags(replacement) : replacement;
            result = ApplyRtlFormatting(result);
        }

        DumpObservedTerm(term, result);
    }

    private static bool TryGetCategoryLabelOverride(string term, out string replacement)
    {
        replacement = null;
        if (!CategoryLabels.TryGetValue(term, out replacement))
        {
            return false;
        }

        // Category tooltips call LocalisationSystem.Get from TabUI. The
        // profession UI uses GetStringWithTags elsewhere, so it keeps the
        // gender-aware ...Gender path untouched.
        return Environment.StackTrace.IndexOf("TabUI", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool TryGetLabelOverride(string term, out string replacement)
    {
        if (Labels.TryGetValue(term, out replacement))
        {
            return true;
        }

        // Runtime perk lookups include the Perks/ sheet prefix, while the
        // generated labels file stores these keys without that prefix.
        if (term.StartsWith("Perks/", StringComparison.Ordinal) &&
            Labels.TryGetValue(term.Substring("Perks/".Length), out replacement))
        {
            return true;
        }

        replacement = null;
        return false;
    }

    private static bool TryGetActorDisplayName(string actorName, out string replacement)
    {
        replacement = null;
        if (!enableTranslationOverrides.Value || string.IsNullOrEmpty(actorName))
        {
            return false;
        }

        // The database currently uses Mai, while some UI data spells the
        // same actor as Mei. Keep this compatibility alias local to names.
        if (string.Equals(actorName, "MEI", StringComparison.OrdinalIgnoreCase))
        {
            actorName = "Mai";
        }

        var exactKey = $"Actor/{actorName}/Display Name";
        if (Labels.TryGetValue(exactKey, out replacement))
        {
            return true;
        }

        // Dialogue System actor names are case-sensitive at runtime, while the
        // I2 export may preserve a different casing. Match only the actor key.
        foreach (var pair in Labels)
        {
            if (pair.Key.StartsWith("Actor/", StringComparison.Ordinal) &&
                pair.Key.EndsWith("/Display Name", StringComparison.Ordinal) &&
                string.Equals(pair.Key.Substring(6, pair.Key.Length - 6 - "/Display Name".Length), actorName, StringComparison.OrdinalIgnoreCase))
            {
                replacement = pair.Value;
                return true;
            }
        }

        return false;
    }

    private static void ApplySpeakerDisplayName(PixelCrushers.DialogueSystem.Subtitle subtitle, PixelCrushers.DialogueSystem.StandardUISubtitlePanel panel = null)
    {
        var speakerInfo = subtitle?.speakerInfo;
        if (speakerInfo == null)
        {
            return;
        }

        if (!TryGetActorDisplayName(speakerInfo.nameInDatabase, out var replacement) &&
            !TryGetActorDisplayName(speakerInfo.Name, out replacement))
        {
            return;
        }

        speakerInfo.Name = replacement;
        if (panel?.portraitName != null)
        {
            panel.portraitName.text = replacement;
        }
    }

    private static void ApplySubtitlePanelRtlFormatting(PixelCrushers.DialogueSystem.StandardUISubtitlePanel panel)
    {
        if (!activeTranslationUsesRtlFormatting || panel?.subtitleText == null)
        {
            return;
        }

        // This is intentionally applied after SetSubtitleTextContent has
        // resolved [PlayerGender=...], [SinglePlayer=...], and other tags.
        var renderedText = panel.subtitleText.text;
        if (!string.IsNullOrEmpty(renderedText))
        {
            // TextAnimator normally consumes these tags. If the RTL-safe
            // immediate-display path bypasses that parser, do not expose a
            // literal closing tag to the player.
            renderedText = StripResidualAnimationTags(renderedText);
            panel.subtitleText.text = ApplyRtlFormatting(renderedText);
            var textMeshPro = panel.subtitleText.textMeshProUGUI;
            if (alignRtlSubtitlesRight.Value && textMeshPro != null)
            {
                textMeshPro.horizontalAlignment = HorizontalAlignmentOptions.Right;
                log.LogInfo("Experimental right-aligned RTL subtitle layout applied.");
            }
        }
    }

    private static string StripResidualAnimationTags(string value)
    {
        return Regex.Replace(
            value ?? string.Empty,
            @"</?(?:shake|bounce)(?:\s+[^>]*)?>",
            string.Empty,
            RegexOptions.IgnoreCase);
    }

    private static void ConfigureSubtitlePanelRtlTypewriter(PixelCrushers.DialogueSystem.StandardUISubtitlePanel panel)
    {
        if (!activeTranslationUsesRtlFormatting || !useRtlTypewriterForArabic.Value || panel == null)
        {
            return;
        }

        try
        {
            var typewriter = panel.GetTypewriter();
            if (typewriter == null)
            {
                return;
            }

            var rightToLeftField = AccessTools.Field(typewriter.GetType(), "rightToLeft");
            if (rightToLeftField != null)
            {
                rightToLeftField.SetValue(typewriter, true);
            }
            else
            {
                log.LogWarning("The dialogue typewriter has no rightToLeft field; Arabic text will use the default typing direction.");
            }
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not configure the Arabic dialogue typewriter: {exception.Message}");
        }
    }

    private static class RtlTypewriterUtilityPatch
    {
        internal static MethodBase TargetMethod()
        {
            var method = AccessTools.Method(
                typeof(PixelCrushers.DialogueSystem.TypewriterUtility),
                "StartTyping",
                new[] { typeof(PixelCrushers.UITextField), typeof(string), typeof(int) });
            log?.LogInfo($"RTL TypewriterUtility target: {(method == null ? "NOT FOUND" : method.FullDescription())}");
            return method;
        }

        private static bool Prefix(PixelCrushers.UITextField textField, string text)
        {
            if (!activeTranslationUsesRtlFormatting || !useRtlTypewriterForArabic.Value || textField == null)
            {
                return true;
            }

            if (!rtlTypewriterUtilityLogged)
            {
                rtlTypewriterUtilityLogged = true;
                log.LogInfo("RTL TypewriterUtility prefix intercepted dialogue typing.");
            }

            try
            {
                // This common entry point is used by both Unity UI and
                // TextMeshPro typewriters. The game's TextMeshPro effect does
                // not implement rightToLeft, so leave the formatted text
                // visible instead of starting a misleading LTR coroutine.
                textField.text = text ?? string.Empty;
                return false;
            }
            catch (Exception exception)
            {
                log.LogWarning($"Could not use the RTL-safe TextMeshPro dialogue mode: {exception.Message}");
                return true;
            }
        }
    }

    private static class RtlTextAnimatorPatch
    {
        internal static MethodBase TargetMethod()
        {
            var runtimeAssembly = FindOrLoadAssembly("Febucci.TextAnimator.Runtime");
            var playerType = runtimeAssembly?.GetType("Febucci.UI.TextAnimatorPlayer")
                ?? runtimeAssembly?.GetType("Febucci.UI.Core.TAnimPlayerBase")
                ?? AccessTools.TypeByName("Febucci.UI.TextAnimatorPlayer")
                ?? AccessTools.TypeByName("Febucci.UI.Core.TAnimPlayerBase");
            var method = AccessTools.Method(playerType, "ShowText", new[] { typeof(string) });
            log?.LogInfo($"RTL TextAnimator target: {(method == null ? "NOT FOUND" : method.FullDescription())}");
            return method;
        }

        private static bool Prefix(object __instance, string text)
        {
            if (!activeTranslationUsesRtlFormatting || !useRtlTypewriterForArabic.Value || __instance == null)
            {
                return true;
            }

            if (!rtlTextAnimatorLogged)
            {
                rtlTextAnimatorLogged = true;
                log.LogInfo("RTL TextAnimator prefix intercepted dialogue typing.");
            }

            try
            {
                // TextAnimator is a separate typewriter system used by the
                // game's dialogue panel. Its ShowText method starts its own
                // coroutine, so bypass it and ask TextAnimator to show the
                // already formatted text immediately.
                var playerType = AccessTools.TypeByName("Febucci.UI.Core.TAnimPlayerBase") ?? __instance.GetType();
                var animatorProperty = AccessTools.Property(playerType, "textAnimator");
                var animatorField = AccessTools.Field(playerType, "textAnimator");
                var animator = animatorProperty?.GetValue(__instance, null) ?? animatorField?.GetValue(__instance);
                if (animator == null)
                {
                    return true;
                }

                var animatorType = animator.GetType();
                var setText = AccessTools.Method(animatorType, "SetText", new[] { typeof(string), typeof(bool) });
                setText?.Invoke(animator, new object[] { text ?? string.Empty, false });
                AccessTools.Property(animatorType, "firstVisibleCharacter")?.SetValue(animator, 0, null);
                return false;
            }
            catch (Exception exception)
            {
                log.LogWarning($"Could not use the RTL-safe TextAnimator dialogue mode: {exception.Message}");
                return true;
            }
        }
    }

    private static void PatchRtlTypewriterMethods(Harmony harmony)
    {
        PatchRtlMethod(
            harmony,
            "TypewriterUtility",
            RtlTypewriterUtilityPatch.TargetMethod(),
            AccessTools.Method(typeof(RtlTypewriterUtilityPatch), "Prefix"));
        PatchRtlMethod(
            harmony,
            "TextAnimator",
            RtlTextAnimatorPatch.TargetMethod(),
            AccessTools.Method(typeof(RtlTextAnimatorPatch), "Prefix"));
    }

    private static void PatchRtlMethod(Harmony harmony, string name, MethodBase target, MethodInfo prefix)
    {
        if (target == null || prefix == null)
        {
            log.LogWarning($"RTL {name} patch was not applied because its target or prefix was missing.");
            return;
        }

        try
        {
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
            log.LogInfo($"RTL {name} patch applied explicitly.");
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not apply RTL {name} patch: {exception.Message}");
        }
    }

    private static Assembly FindOrLoadAssembly(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal))
            {
                return assembly;
            }
        }

        try
        {
            return Assembly.Load(name);
        }
        catch (Exception exception)
        {
            log?.LogWarning($"Could not load {name}: {exception.Message}");
            return null;
        }
    }

    private static readonly Dictionary<int, float> TutorialPanelBaseWidths = new Dictionary<int, float>();

    private static void WidenTutorialPanel(TutorialManagerBase instance)
    {
        if (instance == null || tutorialPanelWidthIncrease.Value <= 0f)
        {
            return;
        }

        var fieldNames = new[] { "tutorialPanelRectTransform", "contentRectTransform" };
        foreach (var fieldName in fieldNames)
        {
            var field = AccessTools.Field(typeof(TutorialManagerBase), fieldName);
            var rect = field?.GetValue(instance) as RectTransform;
            if (rect == null)
            {
                continue;
            }

            var id = rect.GetInstanceID();
            if (!TutorialPanelBaseWidths.ContainsKey(id))
            {
                TutorialPanelBaseWidths[id] = rect.rect.width;
            }

            var targetWidth = TutorialPanelBaseWidths[id] + tutorialPanelWidthIncrease.Value;
            if (Math.Abs(rect.rect.width - targetWidth) > 0.5f)
            {
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, targetWidth);
            }
        }
    }

    private static string TranslateDayStatsTimeUnits(string value)
    {
        if ((!enableTranslationOverrides.Value && !useBuiltInDayStatsTimeUnits.Value) || string.IsNullOrEmpty(value))
        {
            return value;
        }

        var hourSuffix = GetDayStatsTimeUnit("hForHours", "h.");
        var minuteSuffix = GetDayStatsTimeUnit("mForMins", "min.");

        if (!string.IsNullOrEmpty(hourSuffix))
        {
            value = value.Replace(" h.", " " + hourSuffix);
        }

        if (!string.IsNullOrEmpty(minuteSuffix))
        {
            value = value.Replace(" min.", " " + minuteSuffix);
        }

        return value;
    }

    private static string GetDayStatsTimeUnit(string term, string fallback)
    {
        if (useBuiltInDayStatsTimeUnits.Value)
        {
            try
            {
                var builtInValue = LocalisationSystem.Get(term);
                if (!string.IsNullOrEmpty(builtInValue) && builtInValue != "- ")
                {
                    return builtInValue;
                }
            }
            catch (Exception exception)
            {
                log.LogDebug($"Could not read built-in Day Stats time unit '{term}': {exception.Message}");
            }
        }

        return Labels.TryGetValue(term, out var localizedValue) && !string.IsNullOrEmpty(localizedValue)
            ? localizedValue
            : fallback;
    }

    private static void PatchDayStatsMethods(Harmony harmony)
    {
        var formatterMethod = AccessTools.Method(typeof(DayStatsUI), "GNOLIEGGIKD", new[] { typeof(int) });
        if (formatterMethod != null)
        {
            harmony.Patch(formatterMethod, postfix: new HarmonyMethod(typeof(Plugin), nameof(DayStatsFormatterPostfix)));
            log.LogInfo($"Explicit Day Stats formatter patch applied: {formatterMethod.FullDescription()}");
        }
        else
        {
            log.LogWarning("Explicit Day Stats formatter patch target not found: GNOLIEGGIKD");
        }
    }

    private static void DayStatsFormatterPostfix(ref string __result)
    {
        __result = TranslateDayStatsTimeUnits(__result);
    }

    private static void DumpFormattedTextParse(string rawText, PixelCrushers.DialogueSystem.FormattedText parsedText)
    {
        if (!dumpObservedTerms.Value || string.IsNullOrEmpty(rawText))
        {
            return;
        }

        var parsed = parsedText?.text ?? string.Empty;
        var signature = $"{rawText}\n{parsed}";
        if (!ObservedFormattedTexts.Add(signature))
        {
            return;
        }

        try
        {
            var block =
                "\n# FormattedText.Parse\n" +
                $"# RawText={EncodeValue(rawText)}\n" +
                $"# ParsedText={EncodeValue(parsed)}\n";
            File.AppendAllText(dumpPath, block, new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write formatted-text trace: {exception.Message}");
        }
    }

    private static void DumpDialogueEntryLookup(string conversationName, int entryId, PixelCrushers.DialogueSystem.DialogueEntry entry)
    {
        if (!dumpObservedTerms.Value)
        {
            return;
        }

        try
        {
            var dialogueText = entry?.currentDialogueText ?? string.Empty;
            var localizedText = entry?.currentLocalizedDialogueText ?? string.Empty;
            var block =
                "\n# DialogueEntry lookup\n" +
                $"# ConversationName={EncodeValue(conversationName ?? string.Empty)}\n" +
                $"# RequestedEntryId={entryId}\n" +
                $"# ResultEntryId={entry?.id.ToString() ?? string.Empty}\n" +
                $"# DialogueText={EncodeValue(dialogueText)}\n" +
                $"# LocalizedDialogueText={EncodeValue(localizedText)}\n";
            File.AppendAllText(dumpPath, block, new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            log.LogWarning($"Could not write dialogue-entry trace: {exception.Message}");
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TutorialManagerBase), "Awake")]
    private static void TutorialManagerBase_Awake_Postfix(TutorialManagerBase __instance)
    {
        WidenTutorialPanel(__instance);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TutorialManagerBase), "ShowPopUp")]
    private static void TutorialManagerBase_ShowPopUp_Postfix(TutorialManagerBase __instance)
    {
        WidenTutorialPanel(__instance);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TutorialManagerBase), "set_Maximised")]
    private static void TutorialManagerBase_SetMaximised_Postfix(TutorialManagerBase __instance)
    {
        WidenTutorialPanel(__instance);
    }

    [HarmonyPatch]
    private static class DialogueNPCBase_DisplayNamePatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(DialogueNPCBase), "CGBEDKLELDM");
        }

        private static void Postfix(object __0, ref string __result)
        {
            if (__0 == null)
            {
                return;
            }

            var actorName = __0.GetType().GetProperty("Name")?.GetValue(__0, null)?.ToString();
            if (TryGetActorDisplayName(actorName, out var replacement))
            {
                __result = replacement;
            }
        }
    }

    [HarmonyPatch]
    private static class DayStatsUI_TimeFormatterPatch
    {
        private static MethodBase TargetMethod()
        {
            var method = AccessTools.Method(typeof(DayStatsUI), "GNOLIEGGIKD", new[] { typeof(int) });
            log?.LogInfo($"Day Stats formatter target: {(method == null ? "NOT FOUND" : method.FullDescription())}");
            return method;
        }

        private static void Postfix(ref string __result)
        {
            __result = TranslateDayStatsTimeUnits(__result);
        }
    }

    [HarmonyPatch]
    private static class Item_DisplayNamePatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(Item), "LBKLMOIPKBB", new[] { typeof(bool), typeof(string) });
        }

        private static void Postfix(Item __instance, ref string __result)
        {
            DumpObservedItem(__instance, __result);
        }
    }


    [HarmonyPostfix]
    [HarmonyPatch(typeof(LocalizationManager), nameof(LocalizationManager.GetTranslation))]
    private static void LocalizationManager_GetTranslation_Postfix(string Term, ref string __result)
    {
        if (string.IsNullOrEmpty(Term))
        {
            return;
        }

        ApplyTranslationOverride(Term, ref __result, true);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.FormattedText), nameof(PixelCrushers.DialogueSystem.FormattedText.Parse))]
    private static void FormattedText_Parse_Postfix(string rawText, PixelCrushers.DialogueSystem.FormattedText __result)
    {
        DumpFormattedTextParse(rawText, __result);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DialogueNPCBase), nameof(DialogueNPCBase.GetDialogueEntryFromDatabase))]
    private static void DialogueNPCBase_GetDialogueEntryFromDatabase_Postfix(
        string __0,
        int __1,
        PixelCrushers.DialogueSystem.DialogueEntry __result)
    {
        DumpDialogueEntryLookup(__0, __1, __result);
    }


    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.UILocalizationManager), nameof(PixelCrushers.UILocalizationManager.GetLocalizedText))]
    private static void UILocalizationManager_GetLocalizedText_Postfix(string __0, ref string __result)
    {
        if (string.IsNullOrEmpty(__0))
        {
            return;
        }

        ApplyTranslationOverride(__0, ref __result, true);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.DialogueManager), nameof(PixelCrushers.DialogueSystem.DialogueManager.GetLocalizedText))]
    private static void DialogueManager_GetLocalizedText_Postfix(string __0, ref string __result)
    {
        if (!string.IsNullOrEmpty(__0))
        {
            ApplyTranslationOverride(__0, ref __result);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.DialogueSystemController), nameof(PixelCrushers.DialogueSystem.DialogueSystemController.GetLocalizedText))]
    private static void DialogueSystemController_GetLocalizedText_Postfix(string __0, ref string __result)
    {
        if (!string.IsNullOrEmpty(__0))
        {
            ApplyTranslationOverride(__0, ref __result);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.LocalizedTextTable), "GetText")]
    private static void LocalizedTextTable_GetText_Postfix(string __0, ref string __result)
    {
        if (!string.IsNullOrEmpty(__0))
        {
            ApplyTranslationOverride(__0, ref __result);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.AbstractDialogueUI), nameof(PixelCrushers.DialogueSystem.AbstractDialogueUI.ShowSubtitle))]
    private static void AbstractDialogueUI_ShowSubtitle_Postfix(PixelCrushers.DialogueSystem.Subtitle __0)
    {
        DumpObservedSubtitle("AbstractDialogueUI.ShowSubtitle", __0);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.StandardUISubtitlePanel), "SetSubtitleTextContent")]
    private static void StandardUISubtitlePanel_SetSubtitleTextContent_Postfix(PixelCrushers.DialogueSystem.StandardUISubtitlePanel __instance)
    {
        ApplySubtitleTranslation(__instance?.currentSubtitle);
        ApplySpeakerDisplayName(__instance?.currentSubtitle, __instance);
        ApplySubtitlePanelRtlFormatting(__instance);
        DumpObservedSubtitle("StandardUISubtitlePanel.SetSubtitleTextContent", __instance?.currentSubtitle);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.StandardUISubtitlePanel), "SetSubtitleTextContent")]
    private static void StandardUISubtitlePanel_SetSubtitleTextContent_Prefix(PixelCrushers.DialogueSystem.StandardUISubtitlePanel __instance)
    {
        // Set this before the game starts its typing coroutine.
        ConfigureSubtitlePanelRtlTypewriter(__instance);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DialogueNPCBase), nameof(DialogueNPCBase.GetSubtitleFromDatabase))]
    private static void DialogueNPCBase_GetSubtitleFromDatabase_Postfix(PixelCrushers.DialogueSystem.Subtitle __result)
    {
        ApplySubtitleTranslation(__result);
        DumpObservedSubtitle("DialogueNPCBase.GetSubtitleFromDatabase", __result);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DialogueNPCBase), "OnConversationLine")]
    private static void DialogueNPCBase_OnConversationLine_Prefix(PixelCrushers.DialogueSystem.Subtitle __0)
    {
        ApplySubtitleTranslation(__0);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(DialogueNPCBase), "OnConversationLine")]
    private static void DialogueNPCBase_OnConversationLine_Postfix(PixelCrushers.DialogueSystem.Subtitle __0)
    {
        ApplySubtitleTranslation(__0);
        DumpObservedSubtitle("DialogueNPCBase.OnConversationLine", __0);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.BarkController), "Bark",
        new[]
        {
            typeof(PixelCrushers.DialogueSystem.Subtitle),
            typeof(UnityEngine.Transform),
            typeof(UnityEngine.Transform),
            typeof(PixelCrushers.DialogueSystem.IBarkUI)
        })]
    private static void BarkController_Bark_Prefix(PixelCrushers.DialogueSystem.Subtitle __0)
    {
        log.LogInfo($"Bark hook reached: {__0?.dialogueEntry?.conversationID}:{__0?.dialogueEntry?.id}");
        ApplySubtitleTranslation(__0);
        DumpObservedSubtitle("BarkController.Bark", __0);
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.BarkController), "Bark",
        new[]
        {
            typeof(PixelCrushers.DialogueSystem.Subtitle),
            typeof(bool)
        })]
    private static void BarkController_BarkSubtitle_Prefix(PixelCrushers.DialogueSystem.Subtitle __0)
    {
        log.LogInfo($"Bark subtitle hook reached: {__0?.dialogueEntry?.conversationID}:{__0?.dialogueEntry?.id}");
        ApplySubtitleTranslation(__0);
        DumpObservedSubtitle("BarkController.Bark(Subtitle)", __0);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PixelCrushers.DialogueSystem.ConversationModel), "GetState",
        new[]
        {
            typeof(PixelCrushers.DialogueSystem.DialogueEntry),
            typeof(bool),
            typeof(bool),
            typeof(bool)
        })]
    private static void ConversationModel_GetState_Postfix(PixelCrushers.DialogueSystem.ConversationState __result)
    {
        if (__result?.subtitle != null)
        {
            log.LogInfo($"Conversation state hook reached: {__result.subtitle.dialogueEntry?.conversationID}:{__result.subtitle.dialogueEntry?.id}");
            ApplySubtitleTranslation(__result.subtitle);
            DumpObservedSubtitle("ConversationModel.GetState", __result.subtitle);

            if (__result.npcResponses != null)
            {
                foreach (var response in __result.npcResponses)
                {
                    ApplyResponseTranslation(response);
                }
            }

            if (__result.pcResponses != null)
            {
                foreach (var response in __result.pcResponses)
                {
                    ApplyResponseTranslation(response);
                }
            }
        }
    }
}
