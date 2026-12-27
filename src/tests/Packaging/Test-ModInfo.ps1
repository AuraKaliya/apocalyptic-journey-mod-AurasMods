#requires -Version 7.2
param([Parameter(Mandatory)][string]$Sandbox)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../../..").ProviderPath
$fixture = Join-Path $Sandbox 'ModInfo'
if (Test-Path -LiteralPath $fixture) { throw "Expected a new fixture $fixture" }
$scripts = [IO.Directory]::CreateDirectory("$fixture/tools/Packaging").FullName
$export = Join-Path $scripts 'Export-ModInfo.ps1'
$changes = Join-Path $scripts 'Get-ModChanges.ps1'
Copy-Item -LiteralPath "$root/tools/Packaging/Export-ModInfo.ps1","$root/tools/Packaging/Get-ModChanges.ps1" -Destination $scripts
$docs = [IO.Directory]::CreateDirectory("$fixture/docs/构建发布/MOD信息").FullName
function Expect-ModInfoError([scriptblock]$Action, [string]$Expected) {
    try { $null = & $Action } catch {
        if ($_.Exception.Message.Contains($Expected)) { return }
        throw
    }
    throw "Expected rejection containing $Expected"
}
function Read-Preview([string]$Name) { [IO.File]::ReadAllText("$fixture/build/ModInfo/$product/$Name.txt") }

$ids = @{Terrias='3741157062'; AuraTools='3748337068'}
foreach ($product in $ids.Keys) {
    $source = "$root/src/Mods/$product/Package"
    $package = [IO.Directory]::CreateDirectory("$fixture/src/Mods/$product/Package").FullName
    Copy-Item -LiteralPath "$source/Product.json","$source/ModConfig.template.json","$source/.workshop-id" -Destination $package
    Copy-Item -LiteralPath "$root/docs/构建发布/MOD信息/$product" -Destination $docs -Recurse
    $result = & $export -Product $product
    $config = Get-Content -LiteralPath "$package/ModConfig.template.json" -Raw | ConvertFrom-Json
    $page = Read-Preview 'Steam发布页面'
    if ($result.WorkshopId -cne $ids[$product] -or !$page.Contains("/changelog/$($ids[$product])]") -or
        $result.DescriptionBytes -ne (Get-Item -LiteralPath "$($result.Output)/Steam发布页面.txt").Length -or
        $result.RemainingBytes -ne 7999 - $result.DescriptionBytes -or
        (Read-Preview '游戏内概要') -cne $config.ModDescription) { throw "Wrong Workshop item, size or summary for $product" }
    # The actual release history is never used as test data.
    $record = @{product=$product; workshopId=$ids[$product]; workshopTitle=$product; releases=@()}
    $record | ConvertTo-Json | Set-Content -LiteralPath "$docs/$product/发布记录.json"
}

$product = 'Terrias'
$marker = "$fixture/src/Mods/$product/Package/.workshop-id"
$originalMarker = [IO.File]::ReadAllBytes($marker)
try {
    [IO.File]::WriteAllText($marker,$ids.AuraTools)
    Expect-ModInfoError { & $export -Product $product } '工坊条目'
} finally { [IO.File]::WriteAllBytes($marker,$originalMarker) }
$version = (Get-Content -LiteralPath "$fixture/src/Mods/$product/Package/Product.json" -Raw | ConvertFrom-Json).productVersion
$intro = "$docs/$product/内容介绍.md"
$news = "$docs/$product/版本更新公告.md"
[IO.File]::WriteAllText($intro, "# 名称`n`n## 内容`n正文`n## 反馈`n联系")
Expect-ModInfoError { & $export -Product $product } '开篇'
$copy = "# 名称`r`n开篇`r`n## Mod信息`r`n- 【甲】内容一`r`n- 【乙】内容二`r`n`r`n## 使用说明`r`n- 【入口】打开`r`n`r`n## 问题反馈`r`n联系"
[IO.File]::WriteAllText($intro, $copy)
[IO.File]::WriteAllText($news, "# 本期`n## 本期看点`n- 短稿`n## 完整公告`n- 完整稿")
$result = & $export -Product $product -Version $version -Date '2026-01-02'
$page = Read-Preview 'Steam发布页面'
$note = Read-Preview 'Steam更新说明'
if ($page -notlike "*开篇*【v$version】*2026-01-02*· 短稿*【Mod信息】*【使用说明】*【问题反馈】*联系" -or $page.Contains('完整稿') -or
    !$page.Contains("[list]`r`n[*]【甲】内容一`r`n[*]【乙】内容二`r`n[/list]") -or
    !$page.Contains("[list]`r`n[*]【入口】打开`r`n[/list]") -or [IO.File]::ReadAllText($intro) -cne $copy -or
    !$note.Contains('· 完整稿') -or $note -match '短稿|Mod信息|\[list\]') { throw 'Incorrect copy or Workshop list formatting' }
Expect-ModInfoError { & $export -Product $product -Version 'invalid' } '产品版本'

# One UTF-8 byte of headroom remains for the terminator, including CRLF and link markup.
[IO.File]::WriteAllText($news, "# 本期`n## 本期看点`n## 完整公告`n一条修复")
$result = & $export -Product $product
if ((Read-Preview 'Steam发布页面') -notlike '*一条修复*' -or (Read-Preview 'Steam更新说明') -notlike '*一条修复*') {
    throw 'Short announcement fallback failed'
}
$room = $result.RemainingBytes
[IO.File]::AppendAllText($intro, ('字' * [math]::Floor($room / 3)) + ('a' * ($room % 3)))
$boundary = & $export -Product $product -WarningAction SilentlyContinue
if ($boundary.DescriptionBytes -ne 7999 -or $boundary.RemainingBytes -ne 0) { throw 'Byte budget mismatch' }
$lastGood = Read-Preview 'Steam发布页面'
[IO.File]::AppendAllText($intro, 'a')
Expect-ModInfoError { & $export -Product $product } '8000'
if ((Read-Preview 'Steam发布页面') -cne $lastGood) { throw 'Oversize page overwrote the previous export' }

# Use an isolated Git history with two different release points and one shared change.
function Invoke-FixtureGit {
    $result = & git -C $fixture -c user.name=Fixture -c user.email=fixture@example.invalid @args
    if ($LASTEXITCODE) { throw "Fixture Git failed for $($args[0])" }
    $result
}
Invoke-FixtureGit init -q --object-format=sha1
if (!(Test-Path -LiteralPath "$fixture/.git" -PathType Container)) { throw 'Missing isolated repository' }
$tree = Invoke-FixtureGit write-tree
$first = Invoke-FixtureGit commit-tree $tree -m 'before'
$middle = Invoke-FixtureGit commit-tree $tree -p $first -m 'intermediate' -m '提交正文'
$end = Invoke-FixtureGit commit-tree $tree -p $middle -m 'shared'
if ((& $changes -Product Terrias -Target $end -WarningAction SilentlyContinue) -match 'intermediate|shared') {
    throw 'First release incorrectly imported Git history'
}
foreach ($product in $ids.Keys) {
    $recordPath = "$docs/$product/发布记录.json"
    $record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json
    $base = if ($product -eq 'Terrias') { $first } else { $middle }
    $record.releases = @(@{version='1.0.0'; commit=$base; publishedAt='2026-01-01T10:00:00+08:00'})
    $record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $recordPath
    $original = [IO.File]::ReadAllText($recordPath)
    $same = & $changes -Product $product -Target $base -WarningAction SilentlyContinue
    if ($same -match '^commit ') { throw "Reused the previously published commit for $product" }
    $log = (& $changes -Product $product -Target $end -WarningAction SilentlyContinue) -join "`n"
    if ($log.Contains('before') -or !$log.Contains('shared') -or
        $log.Contains('提交正文') -ne ($product -eq 'Terrias') -or [IO.File]::ReadAllText($recordPath) -cne $original) {
        throw "Incorrect release range for $product"
    }
}
Expect-ModInfoError { & $changes -Product AuraTools -Target $first -WarningAction SilentlyContinue } '祖先'
