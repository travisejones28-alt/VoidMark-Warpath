# VoidMark Warpath Kill Board tests. No dependencies: Windows PowerShell 5.1 or PowerShell 7 on Windows.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\KillBoard-Tests.ps1
# Fixture: tests\fixtures\killboard-accounts\<ACCOUNT>.lua (VoidMarkForever.lua for two accounts, made by
# tests\fixtures\make-killboard-fixture.py). The WoW layout (WTF\Account\*\SavedVariables) is built in a
# temp folder here: the repo must never hold a WTF or SavedVariables folder, because Warpath's self-update
# refuses any download containing one (that broke updates from 3.12.0 to 3.14.2).
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('vmw-killboard-'+[guid]::NewGuid().ToString('N'))
foreach($acct in @('ACCOUNT1','ACCOUNT2','EMPTYACC')) {
    $sv=[IO.Path]::Combine($fixture,'WTF','Account',$acct,'SavedVariables');[IO.Directory]::CreateDirectory($sv)|Out-Null
    $src=[IO.Path]::Combine($PSScriptRoot,'fixtures','killboard-accounts',$acct+'.lua')
    if([IO.File]::Exists($src)){[IO.File]::Copy($src,(Join-Path $sv 'VoidMarkForever.lua'))}
}
[IO.Directory]::CreateDirectory([IO.Path]::Combine($fixture,'Interface','AddOns'))|Out-Null
if(-not ('Warpath.KillBoard.KillData' -as [type])) {
    $refs=if($PSVersionTable.PSEdition -eq 'Core'){@('System.Windows.Forms','System.Drawing','System.Drawing.Primitives','System.Linq','System.Collections','System.Runtime','System.ComponentModel.Primitives','System.Threading.ThreadPool','System.Text.Encoding.Extensions')}else{@('System.Windows.Forms','System.Drawing','System.Core')}
    Add-Type -Path (Join-Path $repo 'Warpath.KillBoard.cs') -ReferencedAssemblies $refs
}
$script:passed=0;$script:failed=@()
function Assert-Equal($Expected,$Actual,[string]$Message){if($Expected -ne $Actual){throw ('Assert failed: '+$Message+' (expected '+$Expected+', got '+$Actual+')')}}
function Test-Case([string]$Name,[scriptblock]$Body) {
    try {& $Body;$script:passed++;Write-Host ('  ok    '+$Name) -ForegroundColor Green}
    catch {$script:failed+=$Name;Write-Host ('  FAIL  '+$Name+"`n        "+$_.Exception.Message+' @ line '+$_.InvocationInfo.ScriptLineNumber) -ForegroundColor Red}
}
$addOns=Join-Path (Join-Path $fixture 'Interface') 'AddOns'
$now=New-Object DateTime(2026,11,28,23,0,0,[DateTimeKind]::Utc)
$data=[Warpath.KillBoard.KillData]::Load($addOns)

Write-Host 'VoidMark Warpath Kill Board tests'
Test-Case 'both accounts read, synced kills counted once, older undated kills merged' {
    Assert-Equal '' $data.Error 'no read errors'
    Assert-Equal 2 $data.Accounts 'accounts with VoidMark Forever data'
    Assert-Equal 9 $data.Events.Count 'kills after removing synced copies'
    Assert-Equal 8 $data.LegacyKills 'older kills without dates'
    Assert-Equal 3 $data.Deaths.Count 'deaths from both accounts'
}
Test-Case 'week starts Tuesday 15:00 UTC' {
    $epoch=New-Object DateTime(1970,1,1,0,0,0,[DateTimeKind]::Utc)
    Assert-Equal (New-Object DateTime(2026,11,24,15,0,0,[DateTimeKind]::Utc)) ($epoch.AddSeconds([Warpath.KillBoard.Stats]::WeekStart($now))) 'this week'
    Assert-Equal (New-Object DateTime(2026,11,17,15,0,0,[DateTimeKind]::Utc)) ($epoch.AddSeconds([Warpath.KillBoard.Stats]::WeekStart((New-Object DateTime(2026,11,24,14,59,0,[DateTimeKind]::Utc))))) 'a minute before reset'
}
Test-Case 'this week: kills, unique, deaths, K/D, streak and highlights' {
    $w=[Warpath.KillBoard.Stats]::Build($data,$true,$now)
    Assert-Equal 7 $w.Kills 'kills'
    Assert-Equal 5 $w.Unique 'unique (BRIGHTBLADE = Brightblade)'
    Assert-Equal 2 $w.Deaths 'deaths'
    Assert-Equal '3.50' $w.KD 'K/D'
    Assert-Equal 4 $w.BestStreak 'kills without dying'
    Assert-Equal 'Stranglethorn Vale' $w.TopZone 'hot zone'
    Assert-Equal 'Brightblade' $w.FavoriteTarget 'favorite target'
    Assert-Equal 3 $w.FavoriteTargetKills 'favorite target kills'
    Assert-Equal 3 $w.BestDayKills 'best day'
}
Test-Case 'this week: one row per character, most kills first' {
    $w=[Warpath.KillBoard.Stats]::Build($data,$true,$now)
    Assert-Equal 2 $w.Characters.Count 'characters'
    Assert-Equal 'Voidmark Soulreaver' $w.Characters[0].Name 'first (full name)'
    Assert-Equal 5 $w.Characters[0].Kills 'Soulreaver kills'
    Assert-Equal 3 $w.Characters[0].Unique 'Soulreaver unique'
    Assert-Equal 'Voidmark Shadowstep' $w.Characters[1].Name 'second'
    Assert-Equal 'Hillsbrad Foothills' $w.Characters[1].TopZone 'Shadowstep zone'
}
Test-Case 'all time: older kills in the total, no K/D (deaths only kept 2 weeks)' {
    $a=[Warpath.KillBoard.Stats]::Build($data,$false,$now)
    Assert-Equal 9 $a.Kills 'dated kills'
    Assert-Equal 17 $a.TotalKills 'total'
    Assert-Equal 6 $a.Unique 'unique'
    Assert-Equal '—' $a.KD 'no K/D'
    Assert-Equal 4 $a.BestStreak 'streak over the last 2 weeks'
}
Test-Case 'accented names, escapes and comments read correctly' {
    Assert-Equal 1 @($data.Events | Where-Object {$_.Victim -eq 'Ashvéil'}).Count 'accented victim'
    $vars=[Warpath.KillBoard.Lua]::ParseFile("X = {`n`t`"a`", -- [1]`n`t[`"b`"] = `"q\`"\\\n\65`",`n`tc = 0x10,`n`t[3] = -2.5e1,`n`t{ true, false }, -- [2]`n}`nY = nil`n")
    $x=$vars['X']
    Assert-Equal 'a' $x[[double]1] 'array value'
    Assert-Equal ("q`"\`nA") $x['b'] 'escapes'
    Assert-Equal 16 $x['c'] 'hex'
    Assert-Equal (-25) $x[[double]3] 'exponent'
    Assert-Equal $true $x[[double]2][[double]1] 'nested'
}
Test-Case 'missing WoW folder shows nothing instead of failing; a half-written file is an error' {
    Assert-Equal 0 ([Warpath.KillBoard.KillData]::Load((Join-Path $fixture 'nope\Interface\AddOns'))).Accounts 'missing folder'
    $threw=$false;try{[void][Warpath.KillBoard.Lua]::ParseFile('X = { ["a"] = ')}catch{$threw=$true}
    Assert-Equal $true $threw 'truncated file'
}
Test-Case 'shared board answer: ranks, you, unknown deaths' {
    $json='{"ok":true,"weekOf":"2026-11-24","players":{"week":3,"allTime":3},"week":[{"rank":1,"name":"Tytus Ironjaw","kills":300,"unique":120,"deaths":9,"streak":3,"zone":"Duskwood"},{"rank":2,"name":"Voidmark Soulreaver","kills":243,"unique":186,"deaths":18,"streak":161,"zone":"Duskwood"}],"allTime":[{"rank":1,"name":"Voidmark Soulreaver","kills":9000,"unique":5000,"deaths":null,"streak":161,"zone":""}],"me":{"week":{"rank":2,"name":"Voidmark Soulreaver","kills":243,"unique":186,"deaths":18,"streak":161,"zone":"Duskwood"},"allTime":{"rank":1,"name":"Voidmark Soulreaver","kills":9000,"unique":5000,"deaths":null,"streak":161,"zone":""}}}'
    $b=[Warpath.KillBoard.SharedBoard]::FromJson($json)
    Assert-Equal 3 $b.PlayersWeek 'players'
    Assert-Equal 'Tytus Ironjaw' $b.Week[0].Name 'first'
    Assert-Equal $false $b.Week[0].IsYou 'first is not you'
    Assert-Equal $true $b.Week[1].IsYou 'you'
    Assert-Equal '13.50' $b.Week[1].KD 'K/D'
    Assert-Equal '—' $b.AllTime[0].KD 'no all-time deaths'
    Assert-Equal 2 $b.MeWeek.Rank 'my rank'
    Assert-Equal $null ([Warpath.KillBoard.SharedBoard]::FromJson('{"ok":false}')) 'error answer'
}
try{[IO.Directory]::Delete($fixture,$true)}catch{}
Write-Host ''
if($script:failed.Count){Write-Host ($script:failed.Count.ToString()+' failed, '+$script:passed+' passed') -ForegroundColor Red;exit 1}
Write-Host ('All '+$script:passed+' Kill Board tests passed') -ForegroundColor Green
