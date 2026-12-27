param([Parameter(Mandatory)][string]$Sandbox)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../../tools/Verification/ContentOwnership/Rules.ps1"
Initialize-ContentScanner

function Assert-OwnershipRejection([string]$Expected, [scriptblock]$Action) {
    try { & $Action }
    catch {
        if (!$_.Exception.Message.Contains($Expected)) { throw }
        return
    }
    throw "Expected content ownership rejection: $Expected"
}

function Get-Probe([string]$Role, [string]$Code) {
    [Aura.Verification.ContentScanner]::Scan($Role,@('Probes/Nebula.cs'),@($Code))
}

# Unseen names, no reference to a particular test character or product module.
$probes = @(
    @('Core','ProviderKey','class C { bool F(string source) => source == "Terrias"; }'),
    @('Core','ProviderKey','class C { bool F(string provider) => provider == "Nebula"; }'),
    @('AuraTools','ProviderKey','class C { bool F(string providerId) => "AnotherPack" != providerId; }'),
    @('AuraTools','ProviderKey','class C { int F(string provider) => provider switch { "Ocean" => 1, _ => 0 }; }'),
    @('Core','ProviderKey','class C { bool F(string provider) => provider.Equals("Nebula"); }'),
    @('Core','ProviderKey','class C { const string Brand="Ocean"; bool F(string provider) => string.Equals(Brand, provider); }'),
    @('AuraTools','ProviderKey','class C { bool F(string provider) => provider is "Game" or "Nebula"; }'),
    @('Core','ProviderKey','class C { string F() => @"AuraTools/Hidden.Ownership"; }'),
    @('Core','ProviderKey','class C { string F() => "Terr" + "ias/Hidden"; }'),
    @('Core','ProviderKey','class C { const string prefix="Aura"; bool F(string s) => s == prefix + "Tools"; }'),
    @('Core','ProviderEnum','enum Origin { Game, Terrias, Others }'),
    @('Core','PackageSetting','class C { void F(){ game.TryGetModOwnConfiguration(root, out var cfg); } }'),
    @('AuraTools','ProviderKey','class C { string id = $"Terrias_{id}"; }'),
    @('AuraTools','ProviderKey','class C { string id = "field:Nebula/Rule"; }'),
    @('AuraTools','ProviderKey','class C { string id = @"Terrias\Config"; }'),
    @('AuraTools','ToolPublication','namespace Aura.Core.Api.Presentation { interface IScenes{ void Register(string x); } class C { void F(IScenes scenes){ scenes.Register("new"); } } }'),
    @('AuraTools','ToolPublication','class C { void F(){ api?.RegisterContent(value); } }'),
    @('AuraTools','ToolPublication','class C { void F(){ api.RegisterPresentation(value); } }'),
    @('AuraTools','ToolPublication','class C { void F(){ api.RegisterScenePresets(key); } }'),
    @('AuraTools','ToolDefinition','class SceneTemplate {} class C { SceneTemplate value=new(); }'),
    @('AuraTools','ToolDefinition','class C { object F() => new CardVisualMapping("Nebula", null, null); }'),
    @('Terrias','ProviderKey','class C { const string Other = "AuraTools/Foreign"; }'),
    @('Terrias','ModDataPath','class C { const string Path = @"root\mOdSdAtA\private"; }'),
    @('Terrias','ModFileIO','using IO = System.IO.File; class C { string F() => IO.ReadAllText("p"); }'),
    @('AuraTools','ModFileIO','using static System.IO.Directory; class C { void F() { CreateDirectory("p"); } }'),
    @('AuraTools','ModFileIO','using static System.IO.File; class C { System.Func<string,string> read = ReadAllText; }'),
    @('AuraTools','ModFileIO','class C { object F() => new System.IO.StreamWriter("p"); }'),
    @('AuraTools','ModFileIO','class C { object F() => new System.IO.FileSystemWatcher("."); }'),
    @('Terrias','ModFileIO','class C { void F(string p){ System.IO.File.WriteAllText(p,"v"); } }')
)
foreach ($api in 'RegisterLibrary','RegisterLibraryJson','RegisterScenePortrait','RegisterBattleOpening','RegisterNotation','RegisterRouteStory') {
    $probes+=,@('AuraTools','ToolPublication',"class C { void F() { module.$api(value); } }")
}
foreach ($symbol in 'NETSTANDARD2_1','DEBUG','RELEASE') {
    $src=("#if $symbol",'class D { string Read() => System.IO.File.ReadAllText("p"); }','#endif') -join [Environment]::NewLine
    $probes+=,@('Terrias','ModFileIO',$src)
}
foreach ($probe in $probes) {
    $found = @(Get-Probe $probe[0] $probe[2])
    if ($probe[1] -notin $found.Rule) { throw "Undetected $($probe[1]) in $($probe[2])" }
}
Assert-ContentSourceIssues @(Get-Probe Core 'class C { /* source == "Terrias" */ string Name(string provider) => provider; }') @()
Assert-ContentSourceIssues @(Get-Probe AuraTools 'class C { bool F(string provider,string selected) => provider == selected || provider == "Game"; string Caption() => "Ocean"; }') @()
Assert-ContentSourceIssues @(Get-Probe AuraTools 'class C { int RegisterContent; bool IsEmpty() => RegisterContent==0; }') @()
Assert-ContentSourceIssues @(Get-Probe AuraTools 'class C { void RegisterLibrary(){} void F() => RegisterLibrary(); }') @()
$providerContract='namespace Aura.Core.Api.Hosting { public readonly struct ProviderId { public ProviderId(string value) {} } }'
foreach ($role in 'Core','AuraTools') {
    foreach ($declaration in 'new ProviderId("Orchid")','new("Or" + "chid")') {
        $sample='using Aura.Core.Api.Hosting; class C { ProviderId value='+$declaration+'; }'
        $hits=@([Aura.Verification.ContentScanner]::Scan($role,@('Test.cs'),@($sample),@($providerContract)))
        if('ProviderKey' -notin $hits.Rule){throw "Fixed ProviderId missed in $role"}
    }
    $sample='using Aura.Core.Api.Hosting; class C { ProviderId F(string input)=>new(input); ProviderId game=new("Game"); }'
    Assert-ContentSourceIssues @([Aura.Verification.ContentScanner]::Scan($role,@('Test.cs'),@($sample),@($providerContract))) @()
}
$strategy='using Aura.Core.Api.Combat; class Tool { void F(IAutoBattleApi api){ api.Register("x", d => d.Candidates[0].Id); } }'
$contracts=@(Get-Content -Raw -Encoding UTF8 -LiteralPath "$PSScriptRoot/../../Core/Public/Combat/AutoBattle.cs")
$strategyIssues=[Aura.Verification.ContentScanner]::Scan('AuraTools',@('Strategy.cs'),@($strategy),$contracts)
Assert-ContentSourceIssues $strategyIssues @()
Assert-ContentSourceIssues @(Get-Probe Terrias 'class C { void F(){ api.RegisterResource(new ResourceDescriptor("Terrias_New")); } }') @()
Assert-ContentSourceIssues @(Get-Probe AuraTools 'using System.IO; class C {
    class File { public static string ReadAllText() => "ok"; }
    void F(){ var caption = File.ReadAllText(); var reader = new StreamReader(new MemoryStream());
       media.GetPresentationChoices(scope, slot, subject); settings.RegisterSetting(field); }
}') @()

# Review records are tied to a file, operation and multiplicity, independent of formatting.
$code='class C { void F(){ api.RegisterResource(icon); } }'
$once=@(Get-Probe AuraTools $code)
$entry=@{status='trusted';reason='tool icon';file=$once[0].Path;sites=@($once[0].Key)}
Assert-ContentSourceIssues @(Get-Probe AuraTools ($code.Replace('icon',' /* format */ icon'))) @($entry)
Assert-OwnershipRejection 'ToolPublication' { Assert-ContentSourceIssues @(Get-Probe AuraTools ($code.Replace('icon','theme'))) @($entry) }
Assert-OwnershipRejection 'ToolPublication' { Assert-ContentSourceIssues @(Get-Probe AuraTools ($code.Replace('icon);','icon); api.RegisterResource(icon);'))) @($entry) }
Assert-OwnershipRejection 'Obsolete' { Assert-ContentSourceIssues @() @($entry) }
Assert-OwnershipRejection 'Tool directory' { Assert-ToolDirectoryValue @{data=@(@{key='field:Terrias/Fixed'})} }
Assert-OwnershipRejection 'Tool directory' { Assert-ToolDirectoryValue @{groups=@(@{entry='tool:Nebula/New'})} }
Assert-OwnershipRejection 'Tool directory' { Assert-ToolDirectoryValue @{icon='Nebula/Custom'} }
Assert-ToolDirectoryValue @{items=@(@{key='field:AuraTools/Config';title='Terrias';entry='tool:Core/Help'})}

# Keep the call unchanged and change only the content supplied by its upstream members.
function Get-TemplateProbe([string]$Subject) {
    $text='class Editor { static string[] Layouts={"'+$Subject+'"}; string Example(){return "'+$Subject+'";} void Use(){ Show(Layouts,Example()); } }'
    [Aura.Verification.ContentScanner]::Scan('AuraTools',@('Test.cs'),@($text),@(),@('Test.cs#Layouts','Test.cs#Example'))
}
$templates=@(Get-TemplateProbe 'Cloud')
if ($templates.Count -ne 2) { throw 'Expected both template data and template builder checks' }
$known=@{status='trusted';reason='reviewed fixture';file='Test.cs';sites=$templates.Key}
Assert-OwnershipRejection 'ToolDeclaration' { Assert-ContentSourceIssues @(Get-TemplateProbe 'Ocean') @($known) }

function Test-ProjectProbe([string]$Owner,[string]$Path,[xml]$Doc) {
    Assert-ProjectInputs $Sandbox $Path $Owner $Path $Doc
}
$toolsProject='src/Mods/AuraTools/AuraTools.Runtime.csproj'
$coreProject='src/Core/Aura.Core.csproj'
Assert-OwnershipRejection 'Foreign product input' {
    Test-ProjectProbe AuraTools $toolsProject '<Project><ItemGroup><Compile Include="$(MSBuildProjectDirectory)/../Terrias/Other.cs"/></ItemGroup></Project>'
}
Assert-OwnershipRejection 'Foreign product input' {
    Test-ProjectProbe Core $coreProject '<Project><ItemGroup><EmbeddedResource Include="../resource/Terrias/Card.png"/></ItemGroup></Project>'
}
Assert-OwnershipRejection 'Foreign product input' {
    Test-ProjectProbe Core $coreProject '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup><Compile Include="../Mods/Terrias/Card.cs"/></ItemGroup></Project>'
}
Assert-OwnershipRejection 'Unresolved build input' {
    Test-ProjectProbe Core $coreProject '<Project><ItemGroup><Compile Include="$(OtherRoot)/Unknown.cs"/></ItemGroup></Project>'
}
Assert-OwnershipRejection 'Foreign knowledge source' {
    Test-ProjectProbe Core $coreProject '<Project><PropertyGroup><KnowledgeSource>Terrias</KnowledgeSource></PropertyGroup></Project>'
}
Test-ProjectProbe Core $coreProject '<Project><ItemGroup><Compile Include="$(MSBuildProjectDirectory)/Local.cs"/></ItemGroup></Project>'

$empty=@{mediaModules=@{};mediaFiles=@{}}
function New-ProductProbe([string]$Product,[string]$File) {
    $path="src/resource/$Product/$File"
    $source=Join-Path $Sandbox $path
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($source))
    [IO.File]::WriteAllText($source,'asset')
    @{ productId=$Product; modules=@(@{id='Runtime';assembly="Runtime/$Product.Runtime.dll";entryType="$Product.Entry"})
       resources=@(@{source=$path;target=$File}) }
}
$theme=New-ProductProbe Terrias 'Resources/Media/Nebula/one.png'
$theme.resources[0].registeredBy='Runtime'
Assert-ProductContent $Sandbox Terrias $theme $empty
$theme.resources[0].registeredBy='Missing'
Assert-OwnershipRejection 'Unknown registering module' { Assert-ProductContent $Sandbox Terrias $theme $empty }
$theme.resources[0].registeredBy='Runtime'
Assert-ContentResourcePath 'Resources/Two words/image.png'
foreach ($bad in 'ModsData/AuraCore/config.json','Resources/moddata/x','Drafts/cache','Resources/../Icon.png','Resources\unsafe',
    'Resources/ModsData./config.json','Resources/ Drafts/cache','Resources/folder /x.bin') {
    $theme.resources[0].target=$bad
    Assert-OwnershipRejection 'Invalid or private' { Assert-ProductContent $Sandbox Terrias $theme $empty }
}
$theme.resources[0].target='Resources/Nebula.png'
$theme.resources[0].source='src/resource/AuraTools/Icon.png'
Assert-OwnershipRejection 'Foreign resource source' { Assert-ProductContent $Sandbox Terrias $theme $empty }
$tool=New-ProductProbe AuraTools 'Icon.png'
Assert-ProductContent $Sandbox AuraTools $tool $empty
$tool.modules[0].id='Bundled.Nebula'
Assert-OwnershipRejection 'Unexpected tool content module' { Assert-ProductContent $Sandbox AuraTools $tool $empty }
$tool=New-ProductProbe AuraTools 'Resources/Media/Nebula/one.png'
Assert-OwnershipRejection 'Theme content' { Assert-ProductContent $Sandbox AuraTools $tool $empty }
$row=$tool.resources[0]
$row.target='Resources/GUI/Icons/one.png'
Assert-OwnershipRejection 'Theme content' { Assert-ProductContent $Sandbox AuraTools $tool $empty }
# Host startup is a two-step contract. Early settings registration has no game catalog yet.
function Get-HostCalls([string]$File,[string]$Method) {
    $source=Get-Content -LiteralPath (Join-Path $PSScriptRoot "../../Core/Hosting/Modules/$File.cs") -Raw -Encoding utf8
    $root=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source).GetRoot()
    $member=@($root.DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and $_.Identifier.ValueText -eq $Method
    })
    if($member.Count -ne 1){throw "Missing or ambiguous startup method $Method"}
    $member[0].DescendantNodes() | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] } |
        ForEach-Object { $_.Expression.ToString() }
}
$startCalls=@(Get-HostCalls ModuleRound StartModules)
$nativeIndex=[array]::LastIndexOf($startCalls,'services.Content.AttachNative')
if($nativeIndex -lt 0 -or [array]::IndexOf($startCalls,'services.AttachCombat') -le $nativeIndex){
    throw 'The native workshop must start after the game content catalog is attached.'
}
$combatCalls=@(Get-HostCalls RoundServices AttachCombat)
if(@($combatCalls | Where-Object { $_ -eq 'Workshop.AttachNativeEmoji' }).Count -ne 1){
    throw 'Attach the native emoji presenter once during game startup.'
}

Write-Output 'Ownership counterexamples and allowed tool, provider and storage paths verified.'
