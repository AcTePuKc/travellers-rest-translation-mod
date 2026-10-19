$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot '../src/TravellersRestTranslationMod/RtlWordWrap.cs')
$helper = ([AppDomain]::CurrentDomain.GetAssemblies() | ForEach-Object { $_.GetType('TravellersRestTranslationMod.RtlWordWrap') } | Where-Object { $_ })[0]
$method = $helper.GetMethod('Wrap')
$measure = [Func[string,single]] { param($s) return [single]([regex]::Replace($s, '<[^>]+>', '').Length) }
function Wrap([string]$s, [single]$width) { return $method.Invoke($null, @($s, $width, $measure)) }
function Check($name, $actual, $expected) {
    if ($actual -cne $expected) { throw "$name`nExpected: $expected`nActual: $actual" }
    Write-Output "PASS $name"
}
$a = [string][char]0xFE8D
# Visual order: last word at the left; first word at the right.
$inputText = "${a}1 ${a}2 ${a}3 ${a}4 ${a}5"
Check 'pack from reading start, not leftover-first' (Wrap $inputText 8) "${a}3 ${a}4 ${a}5`n${a}1 ${a}2"
Check 'wider field reflows' (Wrap $inputText 11) "${a}2 ${a}3 ${a}4 ${a}5`n${a}1"
Check 'single line unchanged' (Wrap $inputText 100) $inputText
Check 'TextAnimator empty noparse sentinel' (Wrap "<noparse></noparse>$inputText" 8) "${a}3 ${a}4 ${a}5`n${a}1 ${a}2"
Check 'Latin-only text unchanged' (Wrap 'Left Shift and ESC' 4) 'Left Shift and ESC'
Check 'Latin word stays intact' (Wrap "${a}1 ESC ${a}2" 6) "ESC ${a}2`n${a}1"
Check 'hard breaks and blank paragraphs' (Wrap "${a}1 ${a}2`n`n${a}3 ${a}4" 2) "${a}2`n${a}1`n`n${a}4`n${a}3"
Check 'overwide word remains intact' (Wrap "${a}1234567 ${a}2" 3) "${a}2`n${a}1234567"
Check 'color reopened across lines' (Wrap "<color=red>${a}1 ${a}2 ${a}3</color>" 5) "<color=red>${a}2 ${a}3</color>`n<color=red>${a}1</color>"
Check 'nested size and color preserved' (Wrap "<size=80%><color=grey>${a}1 ${a}2</color></size>" 2) "<size=80%><color=grey>${a}2</color></size>`n<size=80%><color=grey>${a}1</color></size>"
Check 'unknown control markup left intact' (Wrap "<pos=20>${a}1 ${a}2" 2) "<pos=20>${a}1 ${a}2"
Check 'color ends before unrelated word' (Wrap "${a}1 <color=red>${a}2</color> ${a}3" 5) "<color=red>${a}2</color> ${a}3`n${a}1"
$measure = [Func[string,single]] { param($s)
    $plain = [regex]::Replace($s, '<[^>]+>', '')
    return [single]($plain.Length * $(if ($s.Contains('<size=200%>')) { 2 } else { 1 }))
}
Check 'measurer receives size markup' (Wrap "<size=200%>${a}1 ${a}2</size>" 6) "<size=200%>${a}2</size>`n<size=200%>${a}1</size>"
