param(
    [string]$GameDir = 'F:\SteamLibrary\steamapps\common\Travellers Rest\Windows'
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot '../src/TravellersRestTranslationMod/RtlRichText.cs')
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $GameDir 'TravellersRest_Data/Managed/Assembly-CSharp-firstpass.dll'))
$method = $assembly.GetType('I2.Loc.LocalizationManager').GetMethod('ApplyRTLfix', [type[]]@([string], [int], [bool]))
$helper = ([AppDomain]::CurrentDomain.GetAssemblies() | ForEach-Object { $_.GetType('TravellersRestTranslationMod.RtlRichText') } | Where-Object { $_ })[0]
$format = [Func[string,string]] { param($text) $method.Invoke($null, @($text, 0, $true)) }
$cases = @(
    @{ Name = 'ESC surrounded by Arabic'; Text = 'مرحبا <color=red>ESC</color> هنا'; Span = '<color=red>ESC</color>' },
    @{ Name = 'Multiword keyboard label'; Text = 'اضغط <color=red>Left Shift</color> هنا'; Span = '<color=red>Left Shift</color>' },
    @{ Name = 'Grey Arabic aside'; Text = 'مرحبا <color=grey>النار</color> هنا'; Span = ('<color=grey>' + $format.Invoke('النار') + '</color>') },
    @{ Name = 'Coach nested size and grey aside'; Text = 'أقصد… بإمعان النظر يبدو أن لها سحرًا خاصًا… طابع ريفي، هذا هو! لا شيء لا يمكن إصلاحه بلمسة جيدة من الطلاء! <size=80%> <color=#808080>(أو بإضرام النار فيها…)</color></size>'; Span = '<size=80%><color=#808080>'; ColoredText = 'أو بإضرام النار فيها' },
    @{ Name = 'Multiple colors'; Text = 'مرحبا <color=grey>النار</color> هنا <color=red>ESC</color>'; Span = '<color=red>ESC</color>' },
    @{ Name = 'Nested link and color'; Text = 'مرحبا <link="https://discord.gg/test"><color=blue>Discord</color></link> هنا'; Span = '<link="https://discord.gg/test"><color=blue>Discord</color></link>' },
    @{ Name = 'Nested emphasis'; Text = 'مرحبا <b><color=red>ESC</color></b> هنا'; Span = '<b><color=red>ESC</color></b>' },
    @{ Name = 'Plain text'; Text = 'مرحبا هنا'; Span = $format.Invoke('مرحبا هنا') },
    @{ Name = 'Seed growing seasons template'; Text = 'قابلة للزراعة خلال {0} و{1}.'; Span = '{0}'; Arguments = @('{0}', '{1}'); Order = @('{1}', '{0}') },
    @{ Name = 'Seed bonus yield template'; Text = 'فرصة لمحصول إضافي في {0}.'; Span = '{0}'; Arguments = @('{0}') },
    @{ Name = 'Three season template'; Text = 'قابلة للزراعة خلال {0} و{1} و{2}.'; Span = '{2}'; Arguments = @('{0}', '{1}', '{2}'); Order = @('{2}', '{1}', '{0}') },
    @{ Name = 'Growth days template'; Text = 'تحتاج إلى {0} أيام حتى تنمو.'; Span = '{0}'; Arguments = @('{0}') },
    @{ Name = 'Colored formatted argument'; Text = 'مرحبا <color=red>{0:N2}</color> هنا {1}.'; Span = '<color=red>{0:N2}</color>'; Arguments = @('{0:N2}', '{1}') },
    @{ Name = 'Named argument'; Text = 'مرحبا {PlayerName} هنا'; Span = '{PlayerName}'; Arguments = @('{PlayerName}') },
    @{ Name = 'Escaped literal braces'; Text = 'مرحبا {{0}} هنا'; Span = '{{0}}'; Arguments = @('{{0}}') },
    @{ Name = 'Multiline colors'; Text = "مرحبا <color=red>ESC</color>`nاضغط <color=grey>النار</color> هنا"; Span = '<color=red>ESC</color>' }
)
foreach ($case in $cases) {
    $outputText = $helper.GetMethod('Format').Invoke($null, @($case.Text, $format))
    if ($outputText -match '@@|[\uE000-\uF8FF]' -or !$outputText.Contains($case.Span)) {
        throw "FAIL $($case.Name): $outputText"
    }
    if ($case.ColoredText) {
        $colored = [regex]::Match($outputText, '<color=[^>]+>(.*?)</color>').Groups[1].Value
        if (!$colored.Contains($format.Invoke($case.ColoredText))) { throw "Wrong colored span: $outputText" }
    }
    foreach ($argument in $case.Arguments) {
        if ([regex]::Matches($outputText, [regex]::Escape($argument)).Count -ne 1) { throw "Lost or duplicated argument: $outputText" }
    }
    $previous = -1
    foreach ($argument in $case.Order) {
        $position = $outputText.IndexOf($argument)
        if ($position -le $previous) { throw "Arguments swapped identity/order: $outputText" }
        $previous = $position
    }
    $stack = [Collections.Generic.Stack[string]]::new()
    foreach ($tag in [regex]::Matches($outputText, '<(/?)([a-z]+)[^>]*>')) {
        if ($tag.Groups[1].Value -eq '/') {
            if ($stack.Count -eq 0 -or $stack.Pop() -ne $tag.Groups[2].Value) { throw "Unbalanced tags: $outputText" }
        } else { $stack.Push($tag.Groups[2].Value) }
    }
    if ($stack.Count -ne 0) { throw "Unclosed tags: $outputText" }
    Write-Output "PASS $($case.Name)"
}

# Match the tooltip workflow: translate the template, then insert separately
# localized, colored seasons. Never shape the assembled visual string twice.
$spring = $helper.GetMethod('Format').Invoke($null, @('<color=#18650E>الربيع</color>', $format))
$summer = $helper.GetMethod('Format').Invoke($null, @('<color=#A87700>الصيف</color>', $format))
$template = $helper.GetMethod('Format').Invoke($null, @('قابلة للزراعة خلال {0} و{1}.', $format))
$assembled = $template.Replace('{0}', $spring).Replace('{1}', $summer)
if ($assembled -match '@@|[\uE000-\uF8FF]|\{[01]\}' -or !$assembled.Contains($spring) -or !$assembled.Contains($summer)) {
    throw "Seed tooltip substitution failed: $assembled"
}
if ($assembled.IndexOf($summer) -ge $assembled.IndexOf($spring)) { throw 'Season argument identities were reversed' }
Write-Output 'PASS assembled colored seed tooltip'
