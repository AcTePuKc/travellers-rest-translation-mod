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
