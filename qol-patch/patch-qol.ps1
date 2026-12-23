<#
.SYNOPSIS
  Makes the installed Quality of Life mod's Deposit All follow the Stash Affinities rules.

.DESCRIPTION
  QoL's Deposit All picks tabs itself. This adds one step in front of its choice, in Mods\Binaries\qol\QolStash.cs: the tabs
  the rules give the item (GameEvents.StashDepositTabs, as for a Ctrl+click). An item no rule takes, or whose tabs are full,
  goes where QoL sends it. Items on QoL's keep list and contraband stay in the inventory.

  Run it again after QoL is updated or reinstalled. If QoL's code has changed too much, nothing is written.
  Works in Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
  .\patch-qol.ps1 -LocalExile D:\Games\LocalExile\LocalExile-Dev
.EXAMPLE
  .\patch-qol.ps1 -LocalExile D:\Games\LocalExile\LocalExile-Dev -Remove
#>
param([Parameter(Mandatory)][string]$LocalExile, [switch]$Remove)
$ErrorActionPreference = 'Stop'

$LocalExile = $LocalExile.TrimEnd('"', '\', '/')
if ($LocalExile.Contains('"')) { throw 'Give -LocalExile without a backslash at its end.' }
$mods = Join-Path $LocalExile 'Mods\Binaries'
$file = Join-Path $mods 'qol\QolStash.cs'
if (-not (Test-Path -LiteralPath $file)) { throw "Quality of Life is not installed there: no $file." }
if (-not $Remove -and -not (Test-Path -LiteralPath (Join-Path $mods 'stashaffinities\mod.json'))) {
    throw "Stash Affinities is not installed in $mods; install it first."
}
# .NET's file methods take a relative path from the process's folder, not from PowerShell's location.
$file = (Resolve-Path -LiteralPath $file).ProviderPath

# Each block goes right before its anchor, which must be in the file exactly once.
$edits = @(
    @{
        Anchor = @'
        int moved = 0, left = 0;
        var where = new Dictionary<string, int>();
        var candidates = items.Items(Main).ToList();
'@
        Block  = @'
        // <stash-affinities> The tab shown when it was asked for: each deposit changes the stash's last tab.
        tabOverride = ResolveTab(stash, tabOverride);
        // </stash-affinities>
'@
    },
    @{
        Anchor = @'
            // The Allflame league's Chart Locker (the Sovereign's deck) holds charts and Dead Man's Sulphur, in tabs of its own.
            if (await IntoChartLocker(player, it, type))
'@
        Block  = @'
            // <stash-affinities> The tabs a mod's rules give the item come first, as for a Ctrl + click.
            string? ruleTab = null;
            foreach (var (first, _) in GameEvents.DepositTabsFor(player, stash, it.Item))
            {
                // Not onto a special tab's crafting slot, where CtrlClickToStash puts what the tab does not hold.
                if (!stash.IsShownTab(first) || (!stash.Holds(first, it.Item) && stash.FreeAnySlot(first, it.Item) is not null)) continue;
                await Game.CtrlClickToStash(player, first, it.Id, "qol deposit all (a mod's tab for it)");
                if (items.RowOf(it.Id) is not null) continue;
                ruleTab = stash.NameOf(first);
                break;
            }
            if (ruleTab is not null)
            {
                moved++;
                where[ruleTab] = where.GetValueOrDefault(ruleTab) + 1;
                continue;
            }
            // </stash-affinities>
'@
    }
)

$bytes = [System.IO.File]::ReadAllBytes($file)
$bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
$text = [System.IO.File]::ReadAllText($file)
$newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
$clean = [regex]::Replace($text, '(?s)[ \t]*// <stash-affinities>(?:(?!<stash-affinities>).)*?// </stash-affinities>\r?\n', '')
if ($clean.Contains('stash-affinities>')) {
    throw 'An earlier patch in this file was edited or damaged. Nothing was changed. Reinstall Quality of Life, then run this again.'
}
if ($Remove) {
    if ($clean -eq $text) { Write-Host 'QoL is not patched; nothing to do.'; return }
    $result = $clean
} else {
    $result = $clean
    foreach ($edit in $edits) {
        $anchor = ($edit.Anchor -replace "`r`n", "`n") -replace "`n", $newline
        $block = (($edit.Block -replace "`r`n", "`n") -replace "`n", $newline) + $newline
        $at = $result.IndexOf($anchor, [StringComparison]::Ordinal)
        if ($at -lt 0 -or $result.IndexOf($anchor, $at + 1, [StringComparison]::Ordinal) -ge 0) {
            throw "This version of QoL's Deposit All is not the one this patch was made for (2.0.5). Nothing was changed."
        }
        $result = $result.Insert($at, $block)
    }
    if ($result -eq $text) { Write-Host 'QoL is already patched; nothing to do.'; return }
}

# Written beside Mods\Binaries and swapped in whole, so a failure leaves QoL's file as it was.
$new = Join-Path (Split-Path (Split-Path (Split-Path $file))) 'patch-qol.tmp'
try {
    [System.IO.File]::WriteAllText($new, $result, (New-Object System.Text.UTF8Encoding $bom))
    [System.IO.File]::Replace($new, $file, [NullString]::Value)
} catch {
    throw "Could not write $file, so nothing was changed: $($_.Exception.GetBaseException().Message)"
} finally {
    # Kept if the swap ever left QoL's file missing: it is then the only copy.
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $new -Force -ErrorAction SilentlyContinue }
}
$done = if ($Remove) { "Removed the patch from $file." } else { "Patched $file. Deposit All now follows the Stash Affinities rules." }
Write-Host "$done A running LocalExile reloads QoL by itself."
