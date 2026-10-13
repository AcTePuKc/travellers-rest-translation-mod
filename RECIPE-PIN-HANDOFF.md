# Handoff: the game already persists recipe favourites

From: a DSH session outside this workspace (2026-10-13).
Method: decompiled `Assembly-CSharp.dll` from the installed game with `ilspycmd`.
Nothing in this workspace was modified; only the files listed in section 3 were added.

Game build inspected:
`F:\SteamLibrary\steamapps\common\Travellers Rest\Windows\TravellersRest_Data\Managed\Assembly-CSharp.dll`
(Mono, not IL2CPP — plain managed assembly, 17.2 MB, 4154 classes.)

---

## 1. The game already has a persisted favourite list for recipes

Public API on `RecipesManager`:

```csharp
public static void       AddFavoriteRecipe(int id)
public static void       RemoveFavoriteRecipe(int id)
public static List<int>  GetFavoriteRecipes()
public static bool       IsFavoriteRecipe(Recipe recipe)
```

Persistence is owned by the game, inside `SaveData`:

```csharp
private int[] favoriteRecipesId;                                        // field

favoriteRecipesId = RecipesManager.GetFavoriteRecipes().ToArray();      // on save

if (favoriteRecipesId != null)                                         // on load
    for (int i = 0; i < favoriteRecipesId.Length; i++)
        RecipesManager.AddFavoriteRecipe(favoriteRecipesId[i]);
```

The backing store is a `static List<int>` on a name-mangled holder class;
`GetFavoriteRecipes()` returns it directly.

There is also existing UI surface in `RecipesBookUI`:
`public bool favoriteListOpen`, `public Sprite favoriteSprite`,
`public void FocusFavorite()`, `public bool FavoriteTabFocused()`.

### Why this matters for `PinStorage.cs`

`PinStorage.cs` documents a deliberate choice: keep pins in the BepInEx config because
"the game's save format is a hazard: an earlier investigation found the game rewriting
saves in ways that lose data written by mods."

That hazard applies to a mod writing **into the save file**. It does not apply to this
path: `AddFavoriteRecipe()` only changes game state, and the game serialises it itself as
`favoriteRecipesId`. The mod never touches save bytes.

=> If save-level persistence is ever wanted, this is the safe vehicle for it, and it
   requires no save-format work at all.

   The current config-based storage remains a reasonable choice if pins must survive
   independently of a save slot, or if "pin" is meant to be a different concept from
   the game's "favourite".

Caveat, not verified: that `favoriteRecipesId` round-trips in every save mode
(co-op / online saves, `SaveData` subclasses). A loaded-save probe is worth doing
before depending on it. I only read the code, I did not run the game.

---

## 2. The current Harmony reflection approach is correct — keep it

`SelectionTracker.cs` resolves its patch targets like this:

```csharp
internal static MethodBase Enter() => SlotType()
    ?.GetMethod("OnPointerEnter", BindingFlags.Public | BindingFlags.Instance);
```

Verified against the decompiled assembly:

```csharp
public class SlotUI : UIBehaviour, ISubmitHandler, IEventSystemHandler,
    IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler,
    IPointerExitHandler, ISelectHandler, IDeselectHandler, IBeginDragHandler,
    IDragHandler, IEndDragHandler, IDropHandler

public void OnPointerExit(PointerEventData ...)     // line ~1214
public void OnPointerEnter(PointerEventData ...)    // line ~1460
public void OnPointerDown(PointerEventData ...)
public void OnPointerUp(PointerEventData ...)
```

`OnPointerEnter` / `OnPointerExit` are Unity interface implementations. The interface
contract fixes those names, so the obfuscator cannot rename them, and resolving them by
name is stable across game updates.

One detail worth knowing: they are declared on the **base** `SlotUI`, not on
`SlotUIRecipe`. `GetMethod` without `DeclaredOnly` finds inherited public members, so the
current code works — but a later refactor that adds `BindingFlags.DeclaredOnly` would
break it silently. The `[HarmonyPrepare]` guards already degrade gracefully if that
happens, which is the right pattern.

### The general rule for this game

| Kind of member | Names | Stability |
|---|---|---|
| Public members, interface implementations | real (`OnPointerEnter`, `classesTabUI`) | stable |
| `[SerializeField] private` fields | real (Unity serialisation needs them) | stable, usable as anchors |
| Private / internal members | mangled (`LMNGIIDFOCE`, `DGEFCAAAIKM`, `KABLGJNLAOD`) | reshuffled by updates |

Never patch or reflect on a mangled name. `RecipesBookUI.categoriesTabUI` is an example of
a `[SerializeField] private` field that kept its real name.

---

## 3. Assets added to this workspace

```
_decompiled-types.txt                all 4154 class names — index for navigation
_decompiled/RecipesBookUI.cs          736 lines — favourite UI surface
_decompiled/RecipesManager.cs        1422 lines — favourites API + recipe unlock logic
_decompiled/RecipeList.cs            1885 lines
_decompiled/SlotUI.cs                       — the OnPointer* handlers
_decompiled/SlotUIRecipe.cs
_decompiled/RecentRecipeSave.cs     10257 lines — whole SaveData, incl. favoriteRecipesId
```

These are untracked. Add them to `.gitignore` or delete them, whichever you prefer.

Regenerate or extend any of them with:

```powershell
ilspycmd -l c "<game>\Windows\TravellersRest_Data\Managed\Assembly-CSharp.dll"   # all classes
ilspycmd -t RecipesManager <dll>                    # one type
ilspycmd -t 'Outer+Inner' <dll>                     # nested types use +, not /
ilspycmd -o out -p <dll>                            # whole compilable project
```

`ilspycmd` 11.1.0 is installed as a global dotnet tool.
