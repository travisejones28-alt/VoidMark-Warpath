# VoidMark Warpath price feed tests. Disposable folders under %TEMP% only.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\PriceFeed-Tests.ps1
# If a Lua 5.1 interpreter (lua5.1 / lua51 / lua) is on PATH, the generated file is also loaded in it.
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(-not $env:APPDATA){$env:APPDATA=[IO.Path]::GetTempPath()}
. (Join-Path $repo 'Warpath.Core.ps1')
. (Join-Path $repo 'Warpath.PriceFeed.ps1')
$sandbox=Join-Path ([IO.Path]::GetTempPath()) ('warpath-feed-tests-'+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($sandbox)|Out-Null
$script:passed=0;$script:failed=@()
function Assert-True($c,[string]$m){if(-not $c){throw ('Assert failed: '+$m)}}
function Assert-Equal($e,$a,[string]$m){if($e -ne $a){throw ('Assert failed: '+$m+' (expected '+$e+', got '+$a+')')}}
function J {param([string[]]$Parts) $p=$Parts[0];foreach($x in $Parts[1..($Parts.Count-1)]){$p=Join-Path $p $x};$p}
function Write-File([string]$Path,[string]$Text){[IO.Directory]::CreateDirectory((Split-Path $Path -Parent))|Out-Null;[IO.File]::WriteAllText($Path,$Text)}
function Set-Old([string]$Path){[IO.File]::SetLastWriteTimeUtc($Path,[DateTime]::UtcNow.AddMinutes(-1))}
# Saved data the way WoW writes it (tabs, ["key"] = value, list items with -- [n]).
function New-SavedText([string]$Account,[string]$Economy,[string[]]$Rows,[long]$SavedAt) {
    $t="VoidMarkMarketDB = {`n`t[`"economies`"] = {`n`t`t[`"x`"] = {`n`t`t`t[`"market`"] = {`n`t`t`t},`n`t`t},`n`t},`n}`n"
    $t+="VoidMarkMarketFeedOut = {`n`t[`"economies`"] = {`n`t`t[`""+$Economy+"`"] = {`n`t`t`t[`"rows`"] = {`n"
    $n=0;foreach($r in $Rows){$n++;$t+="`t`t`t`t`""+$r+"`", -- ["+$n+"]`n"}
    $t+="`t`t`t},`n`t`t`t[`"savedAt`"] = "+$SavedAt+",`n`t`t`t[`"economy`"] = `""+$Economy+"`",`n`t`t`t[`"scanAt`"] = "+($SavedAt-60)+",`n`t`t},`n`t},`n"
    $t+="`t[`"account`"] = `""+$Account+"`",`n`t[`"version`"] = 2,`n`t[`"savedAt`"] = "+$SavedAt+",`n}`nTaliaaTradeBetaDB = nil`n"
    $t
}
function New-FakeForever {
    $g=J @($script:case,'World of Warcraft','_forever_')
    $addons=J @($g,'Interface','AddOns')
    Write-File (J @($addons,'VoidMarkMarket','VoidMarkMarket.toc')) "## Interface: 16001`n## Title: VoidMark Market`n"
    $script:addons=$addons;$g
}
function Set-Account([string]$Game,[string]$Name,[string]$Text) {
    $f=J @($Game,'WTF','Account',$Name,'SavedVariables','VoidMarkMarket.lua');Write-File $f $Text;Set-Old $f;$f
}
function Test-Case([string]$Name,[scriptblock]$Body) {
    $script:case=Join-Path $sandbox ('case-'+[guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($script:case)|Out-Null
    try {& $Body;$script:passed++;Write-Host ('  ok    '+$Name) -ForegroundColor Green}
    catch {$script:failed+=$Name;Write-Host ('  FAIL  '+$Name+"`n        "+$_.Exception.Message+' @ line '+$_.InvocationInfo.ScriptLineNumber) -ForegroundColor Red}
}
$econ='CAMWOWUS2Realm8PvP|Horde'
Write-Host 'VoidMark Warpath price feed tests'

Test-Case 'reads only clean rows and fields from the saved block' {
    $text=New-SavedText 'acct-1' $econ @('P,92010,1764000000,5000,6000,60,7','P,92011:s5:l60:p0,1764000000,100,0,0,0','P,1,2,3,4,5,6\"); os.exit() --','X,1,2','P,92012,abc,1,0,0,0') 1764000100
    $b=@(ConvertFrom-PriceFeedOut $text)
    Assert-Equal 1 $b.Count 'one realm/faction block'
    Assert-Equal 'acct-1' $b[0].account 'account tag'
    Assert-Equal $econ $b[0].economy 'economy'
    Assert-Equal 1764000100 $b[0].savedAt 'saved at'
    Assert-Equal 2 $b[0].rows.Count 'only the two clean rows'
    Assert-Equal 0 @(ConvertFrom-PriceFeedOut 'VoidMarkMarketDB = {}').Count 'no feed block'
    Assert-Equal 0 @(ConvertFrom-PriceFeedOut ((New-SavedText 'acct-1' $econ @('P,1,1,1,0,0,0') 5).Replace('["version"] = 2','["version"] = 1'))).Count 'old version ignored'
    Assert-Equal 0 @(ConvertFrom-PriceFeedOut (New-SavedText 'bad"tag' $econ @('P,1,1,1,0,0,0') 5)).Count 'bad account tag'
    Assert-Equal 0 @(ConvertFrom-PriceFeedOut (New-SavedText 'acct-1' 'Realm\"|Horde' @('P,1,1,1,0,0,0') 5)).Count 'bad economy'
}

Test-Case 'one account: nothing to share, nothing written' {
    $g=New-FakeForever
    [void](Set-Account $g 'ACCOUNT1' (New-SavedText 'acct-1' $econ @('P,92010,1764000000,5000,6000,60,7') 1764000100))
    Assert-Equal '' (Update-PriceFeed $script:addons @{}) 'no feed for one account'
    Assert-True (-not [IO.Directory]::Exists((J @($script:addons,'VoidMarkPriceFeed')))) 'no folder'
}

Test-Case 'no Market installed: does nothing' {
    $g=J @($script:case,'World of Warcraft','_forever_');$addons=J @($g,'Interface','AddOns');[IO.Directory]::CreateDirectory($addons)|Out-Null
    [void](Set-Account $g 'ACCOUNT1' (New-SavedText 'acct-1' $econ @('P,1,1,1,0,0,0') 5))
    [void](Set-Account $g 'ACCOUNT2' (New-SavedText 'acct-2' $econ @('P,2,1,1,0,0,0') 6))
    Assert-Equal '' (Update-PriceFeed $addons @{}) 'skipped'
}

Test-Case 'two accounts: writes the feed addon; unchanged data is not rewritten; WTF is never written' {
    $g=New-FakeForever
    $f1=Set-Account $g 'ACCOUNT1' (New-SavedText 'acct-1' $econ @('P,92010,1764000000,5000,6000,60,7') 1764000100)
    $f2=Set-Account $g 'ACCOUNT2' (New-SavedText 'acct-2' $econ @('P,92020,1764000200,300,0,0,22','P,92021,1764000200,301,0,0,1') 1764000300)
    $before=@{};foreach($f in @($f1,$f2)){$before[$f]=[IO.File]::ReadAllText($f)+'|'+(New-Object IO.FileInfo $f).LastWriteTimeUtc.Ticks}
    $state=@{}
    $r=Update-PriceFeed $script:addons $state
    Assert-True ($r -match '2 accounts, 3 prices') $r
    $dir=J @($script:addons,'VoidMarkPriceFeed')
    $toc=[IO.File]::ReadAllText((J @($dir,'VoidMarkPriceFeed.toc')))
    Assert-True ($toc -match '(?m)^## Interface: 16001$' -and $toc -match '(?m)^Prices\.lua$') $toc
    $lua=[IO.File]::ReadAllText((J @($dir,'Prices.lua')))
    Assert-True ($lua -match 'account="acct-1"' -and $lua -match 'account="acct-2"' -and $lua -match '"P,92021,1764000200,301,0,0,1"') 'both accounts in the feed'
    foreach($f in @($f1,$f2)){Assert-Equal $before[$f] ([IO.File]::ReadAllText($f)+'|'+(New-Object IO.FileInfo $f).LastWriteTimeUtc.Ticks) 'saved data untouched'}
    Assert-Equal '' (Update-PriceFeed $script:addons $state) 'same files: nothing to do'
    $stamp=(New-Object IO.FileInfo (J @($dir,'Prices.lua'))).LastWriteTimeUtc
    Assert-Equal '' (Update-PriceFeed $script:addons @{}) 'same content: not rewritten'
    Assert-Equal $stamp (New-Object IO.FileInfo (J @($dir,'Prices.lua'))).LastWriteTimeUtc 'file kept'
    # A file WoW is still writing (just changed) waits for the next check.
    [IO.File]::WriteAllText($f2,(New-SavedText 'acct-2' $econ @('P,92020,1764009999,299,0,0,5') 1764010000))
    Assert-Equal '' (Update-PriceFeed $script:addons $state) 'waits while fresh'
    Set-Old $f2
    Assert-True ((Update-PriceFeed $script:addons $state) -match '2 accounts, 2 prices') 'picked up once settled'
    # The same account copied into two WTF folders: the newest copy wins.
    [void](Set-Account $g 'COPY' (New-SavedText 'acct-2' $econ @('P,1,1,1,0,0,0') 5))
    [void](Update-PriceFeed $script:addons @{})
    $lua=[IO.File]::ReadAllText((J @($dir,'Prices.lua')))
    Assert-True ($lua -match '"P,92020,1764009999,299,0,0,5"' -and $lua -notmatch '"P,1,1,1,0,0,0"') 'newest copy kept'
}

Test-Case 'a file that cannot be read is retried, not dropped' {
    $g=New-FakeForever
    $f1=Set-Account $g 'ACCOUNT1' (New-SavedText 'acct-1' $econ @('P,1,1764000000,1,0,0,1') 1764000100)
    [void](Set-Account $g 'ACCOUNT2' (New-SavedText 'acct-2' $econ @('P,2,1764000000,1,0,0,1') 1764000100))
    $state=@{}
    $lock=[IO.File]::Open($f1,'Open','ReadWrite','None')
    try{$r=Update-PriceFeed $script:addons $state}finally{$lock.Dispose()}
    if($IsLinux -or $IsMacOS){$r=''}   # file locks are advisory there; the retry path is what matters on Windows
    Assert-Equal '' $r 'nothing written while a file is locked'
    Assert-True ((Update-PriceFeed $script:addons $state) -match '2 accounts') 'written on the next check'
}

Test-Case 'big feeds are split into small Lua functions' {
    $rows=@();for($i=1;$i -le 9001;$i++){$rows+=('P,'+(100000+$i)+',1764000000,1,0,0,1')}
    $lua=New-PriceFeedLua @([pscustomobject]@{account='a';economy=$econ;savedAt=5;scanAt=1;rows=(New-Object System.Collections.Generic.List[string] (,[string[]]$rows))})
    Assert-Equal 3 ([regex]::Matches($lua,'\(function\(\)')).Count 'three chunks of up to 4000'
}

Test-Case 'the generated file runs in Lua 5.1 and gives Market exactly the rows' {
    $lua=$null;foreach($n in 'lua5.1','lua51','lua'){$c=Get-Command $n -ErrorAction SilentlyContinue;if($c){$lua=$c.Source;break}}
    if(-not $lua){Write-Host '        (no Lua 5.1 on PATH: skipped)';return}
    $g=New-FakeForever
    $rows=@();for($i=1;$i -le 4500;$i++){$rows+=('P,'+(200000+$i)+':s-3,1764000000,'+$i+',0,0,1')}
    [void](Set-Account $g 'ACCOUNT1' (New-SavedText 'acct-1' $econ $rows 1764000100))
    [void](Set-Account $g 'ACCOUNT2' (New-SavedText 'acct-2' $econ @('P,9,1764000000,1,0,0,1') 1764000300))
    [void](Update-PriceFeed $script:addons @{})
    $file=J @($script:addons,'VoidMarkPriceFeed','Prices.lua')
    $check=J @($script:case,'check.lua')
    [IO.File]::WriteAllText($check,'dofile(arg[1]);local n=0;for _,b in ipairs(VoidMarkPriceFeed) do n=n+#b.rows end;io.write(#VoidMarkPriceFeed," ",n," ",VoidMarkPriceFeed[1].rows[4500])')
    $out=(& $lua $check $file) -join ' '
    Assert-Equal '2 4501 P,204500:s-3,1764000000,4500,0,0,1' $out.Trim() 'loaded in Lua'
}

try{[IO.Directory]::Delete($sandbox,$true)}catch{}
Write-Host ([string]$script:passed+' passed, '+$script:failed.Count+' failed')
if($script:failed.Count -gt 0){exit 1}
