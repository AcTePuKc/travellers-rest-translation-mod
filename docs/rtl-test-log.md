# Arabic RTL test log

This is the running record of the Arabic/RTL experiments. The order matters: do not repeat a failed approach unless the implementation has materially changed.

## Baseline and experiments

1. **I2 RTL formatting only**
   - Result: Arabic glyph shaping and visual RTL order were readable.
   - Limitation: the game's dialogue typewriter revealed text from left to right.
   - Reference: the short intro subtitle with the seated man is the good baseline screenshot.

2. **Initial `UseRtlTypewriterForArabic = true` implementation**
   - Result: no visible effect at first.
   - Cause: the nested Harmony target methods were not actually registered.
   - Do not treat this as a failed rendering approach; it was an unapplied patch.

3. **Explicit Harmony patch for `TypewriterUtility.StartTyping` and Febucci `TAnimPlayerBase.ShowText`**
   - Result: successful.
   - Arabic dialogue appears immediately with no misleading left-to-right typewriter effect.
   - Log confirmation: `RTL TextAnimator prefix intercepted dialogue typing.`
   - This is the current required typewriter fix.

4. **Set TMP `isRightToLeftText = true` after I2 formatting**
   - Result: failed.
   - Arabic characters became duplicated, overlapped, or visually corrupted.
   - Cause: TMP RTL processing was applied on top of text already formatted by I2.
   - Reverted in commit `22ecc89`.

5. **Experimental native TMP RTL mode**
   - Used logical Arabic text plus TMP's native RTL flag instead of I2 formatting.
   - Result: inconsistent. One intro text looked plausible, but another short dialogue was visibly broken and lost correct Arabic shaping.
   - Conclusion: not safe as a general solution.
   - Removed; do not re-enable.

6. **Experimental right alignment for RTL subtitles**
   - Setting: `AlignRtlSubtitlesRight = true`.
   - Implementation: keeps I2 formatting and the working instant-display typewriter fix, changing only TMP horizontal alignment for subtitles.
   - Status: **successful in the current gameplay test**.
   - Confirmed on: intro/map narration, carriage speech bubbles, carriage dialogue, multiline character dialogue, short one-line dialogue, and dialogue with formatting/punctuation.
   - The right-aligned subtitle layout is readable and visually preferable for Arabic. Keep this as the current subtitle baseline.

7. **Broader in-game UI test after the subtitle fix**
   - Result: the main Arabic subtitle/dialogue renderer remains correct across the tested scenes.
   - Separate remaining defects were found outside that renderer:
     - tutorial/help text can expose literal `[ControllerType=...]` markup;
     - tutorial/mail/notification text can expose literal `[PlayerGender=...]` markup.
   - These are tag-resolution issues in generic game UI text, not RTL shaping or subtitle alignment failures.
   - Do not change the winning subtitle path to fix them. Investigate the game's generic tag-resolution path separately.

## Current test order

1. Fully restart the game.
2. Test the initial intro/loading text.
3. Test the coach/Rosinant line.
4. Test the first Mai dialogue.
5. Compare the same lines with `AlignRtlSubtitlesRight = false` if the right-aligned version is not clearly better.
6. Only after those pass, test a longer multiline dialogue and a dialogue containing `[PlayerGender=...]`, punctuation, numbers, or game tags.

## Current known-good state

- `UseRtlTypewriterForArabic = true`
- I2 RTL formatting enabled for RTL translation files
- Explicit TypewriterUtility/TextAnimator interception enabled
- Native TMP RTL processing disabled/removed
- `AlignRtlSubtitlesRight = true` tested successfully for the main dialogue/subtitle renderer
- Baseline commits:
  - `311f5f4` — explicit Arabic dialogue typewriter interception
  - `22ecc89` — stable rebuild after reverting the broken TMP RTL experiment

## Current known issues to fix next

- Resolve `[PlayerGender=...]` in non-dialogue UI text while preserving the game's selected player gender.
- Resolve `[ControllerType=...]` and its nested `[Action=...]` markup in tutorial/help text using the game's actual input mapping.
- Re-test tutorial popup, mail/notification panel, intro skip prompt, and one normal dialogue after the generic UI fix.

## 2026-10-18: rich-text marker regression

- Confirmed by inspecting and invoking the installed game's I2 `ApplyRTLfix`: it replaces markup with `@@` + a character starting at codepoint 40000 + `@@`, then restores tags by swapping adjacent indices. Mixed Arabic/Latin text can split those markers; nested size/color tags can be paired incorrectly.
- Earlier attribution of these markers to the game-tag resolver was incorrect. Moving action coloring after that resolver did not fix the RTL stage.
- Added `RtlRichText` to protect angle-bracket tags with unique guarded markers, track matching names/nesting, and restore opening/closing tags according to their visual boundary order.
- Removed global regex coloring of ordinary letters and punctuation. Only resolved Action tags receive fallback colors.
- `scripts/test-rtl-rich-text.ps1` runs against the installed I2 library: nine cases pass, including ESC, Left Shift, the coach's nested size/grey aside, multiple colors, nested Discord link, and multiline markup.
- Build succeeded and deployed DLL hash matches. In-game retest is still required. Automatic line wrapping order and unshaped speech bubbles remain separate unresolved issues; these tests do not establish their correctness.

## 2026-10-18: wrapped lines and speech bubbles (candidate fix)

- Added a TMP pre-render layout adjustment for Arabic presentation-form text: reverse soft-wrapped line geometry within each paragraph, preserving explicit line breaks and variable line heights. Both TextMeshPro and TextMeshProUGUI are covered.
- Added RTL formatting after StandardBarkUI.Bark, with a guard against formatting already-shaped text twice. The actual in-game bubble path still needs visual confirmation.
- Four synthetic layout tests pass: soft wrapping, explicit paragraph breaks, unchanged Latin text, and unequal line heights. All nine rich-text regression cases still pass.
- Release build succeeds without warnings/errors; deployed and built DLL hashes match. These checks do not replace an in-game test.
- Retest after a full restart: the short speech bubble, Mai's multiline dialogue, and the sleep tutorial. Confirm sentence beginnings appear above their continuations, colors remain confined to their intended spans, and no marker text appears.
- Shake/bounce handling was not restored in this change. Animation effects remain a separate task.

## 2026-10-19: dialogue geometry capture path

- User screenshots confirm shaped speech bubbles, but dialogue lines still reversed; the sleep tutorial's line order improved while short lines remained left-aligned.
- Inspection of the installed assemblies identifies the missed path: TextAnimator._ApplyTextToCharacters calls TMP.GetTextInfo, which generates geometry with DontRender. TMP invokes OnPreRenderText only in Render mode, so the previous callback never adjusted the geometry cached by TextAnimator.
- Added GenerateTextMesh postfix handling for DontRender on both TMP implementations, before the animator captures vertices. Added an already-reversed baseline guard for repeated/recursive passes.
- Short wrapped lines now share their paragraph's right edge. This adjusts geometry, not the logical wrapping algorithm; full in-game verification remains necessary.
- Six layout checks and nine rich-text checks pass. The new horizontal test initially failed because PowerShell modified a copy of a nested Vector2 value; assigning that value back corrected the test fixture.
- Release build: zero warnings/errors. Built and deployed DLL SHA256: BF2E882B53954A39095C0DD0323ACFF747CFB21547976463C72C3CE2F4410F8D.
- Pending full-restart retest: Mai's long dialogue begins at the top, sleep tutorial short line aligns right, colors and bubbles remain intact. Animation behavior is unchanged.

## 2026-10-19: width-aware word wrapping (candidate)

- Screenshots confirmed corrected dialogue reading order, but leftover-first wrapping remained (a single opening word above full lines). Response buttons still showed unshaped Arabic.
- Retired the GenerateTextMesh geometry-adjustment hooks. The old RtlLineLayout helper is no longer called by the plugin.
- Added RtlWordWrap: takes shaped visual-order paragraphs, packs whole words from the reading-start/right edge, preserves visual order within each output line, and closes/reopens supported rich-text spans at line boundaries. Explicit paragraph breaks are retained.
- Hooked the shared TMP PopulateTextBackingArray(string,int,int) input path, including SetText and GetTextInfo. Candidate widths use the component's GetPreferredValues with a re-entry guard; usable width comes from its rectangle minus horizontal margins. One-line labels retain their alignment; multiline output is right-aligned.
- Added shaping before StandardUIResponseButton.set_text. No character name, translation key, or particular dialogue is hardcoded.
- Thirteen pure wrapping tests and nine installed-I2 rich-text regression tests pass. Release build succeeds with zero warnings/errors. Deployed DLL hash matches the build: AB7E6EFF1A1E61AFDA33B34E15C628AD2043EA619081E73DE3DA3B5BAD8DE295.
- Not yet verified in Unity: actual TMP font measurement/state interactions, auto-sized or dynamically resized fields, and the response-button runtime path. Unknown control markup falls back unchanged; a single overwide word is left to TMP's overflow policy. This is not a replacement Unicode bidi implementation.
- Restart and test narration, coach, Mai, tutorial popups and dialogue choices; compare at more than one UI width if possible. Shake/wiggle remains out of scope for this pass.

## 2026-10-19: seed tooltip format arguments

- New screenshots show coherent wrapped dialogue and preserved red/grey spans, but seed descriptions still contain @@ markers.
- Reproduced the exact failure outside Unity with the installed I2 formatter and our helper: `CultivableDuringTwoMonths` loses `{0}` and leaves a marker; `BetterDuringOneMonth` loses its sole `{0}`. I2Utils.FindNextTag recognizes braces as tags, not only angle markup, and the old paired-index restoration corrupts those independent arguments.
- Extended RtlRichText's existing guarded-token protection to brace arguments (including format specifiers, names and escaped braces). They restore atomically without participating in opening/closing tag pairing. No wrapping or dialogue hooks changed.
- Seventeen rich-text/template tests pass against installed I2, including assembling a tooltip from separately localized colored spring/summer values; thirteen word-wrap tests also pass. Release build has zero warnings/errors.
- Built/deployed DLL SHA256 matches: A9AA8371C9294ACEC00A4D3729D0F5D9E377B23066F2AF8637CDC588F15E8CF8.
- Still requires full-restart in-game confirmation of seed seasons, bonus season, growth-day number, and a normal dialogue. Do not infer that all dynamic tooltip paths are verified.

## 2026-10-19: new-quest toast layout candidate

- User screenshots confirm seed placeholder repair. New-quest toast wraps almost every word separately and overflows its fixed frame.
- Installed QuestHighlightElement.ShowNewQuestAvailable sets a fixed 54-unit height and rebuilds its parent layout. TMP preferred width uses fontSizeMax when auto-sizing is enabled; whether that is the triggering cause in this prefab is not runtime-verified.
- Added an Arabic-only postfix for that notification method: direct-child label stretches across the existing frame with 8-unit padding, uses its current font size without auto-shrink, and expands the frame to preferred text height. Unknown hierarchy/invalid width is skipped with a warning. No changes to notification duration, shared wrapping, dialogues or shake/wiggle.
- Release build succeeds with zero warnings/errors; all 30 existing rich-text/wrapping tests pass under PowerShell 7. Initial Windows PowerShell 5 test invocation failed due to its older Add-Type compiler and UTF-8 handling; rerunning with pwsh succeeded.
- These tests do not instantiate the Unity toast. Pending restart/in-game validation: new quest header and title fit within the border, remain readable, and neighboring notifications still stack correctly. Check BepInEx log if the guarded layout is skipped.

### Follow-up: toast remained narrow

- User screenshot still shows one-word lines. LogOutput.log contains the explicit layout-skipped warning, so the previous candidate did not execute its sizing changes. The screenshot alone did not establish that its frame changes had worked.
- Replaced the direct-child requirement with a descendant check and panel-to-label-parent coordinate conversion. Wait one frame for opening layout; fit only the referenced notification label, leaving intermediate containers intact. Disable label-only preferred-size fitting/layout participation and redundant margins, then force reparse from original text at the new width. Keep duration and shared dialogue hooks unchanged.
- Added applied-width, panel dimensions and line-count logging, plus detailed skip diagnostics. Build and 30 existing regression tests pass; these do not validate Unity geometry. Still needs restart and screenshot of a new-quest toast, including stacking and any button hint.
