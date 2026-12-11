#requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [string]$Python
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$dir="$root/outputs/capability-study"
[void][IO.Directory]::CreateDirectory($dir)
if(!$Python){
    $Python='D:/ThirdLibrary/Python/cpython-3.13.9-windows-x86_64-none/python.exe'
    if(!(Test-Path -LiteralPath $Python)){ $Python=(Get-Command python -ErrorAction Stop).Source }
}
# Roslyn is bundled with pwsh. Capture direct declarations including all overloads and original Hook IDs.
$rows=foreach($file in (Get-ChildItem "$root/src/Core/Public" -Recurse -Filter *.cs -File|sort-object FullName)){
 $tree=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName))
 $path=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
 foreach($d in $tree.GetRoot().DescendantNodes()){
  $isInterface=$d -is [Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax]
  $isPoints=$d -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $d.Identifier.Text.EndsWith('Points')
  if(!($isInterface -or $isPoints) -or !($d.Modifiers.Text -contains 'public')){continue}
  $ns=($d.Ancestors()|?{$_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax]}|select -First 1).Name.ToString()
  $members=foreach($m in $d.Members){
   if($isPoints -and $m.Modifiers.Text -notcontains 'public'){continue}
   if($m -is [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]){$id=$m.Declaration.Variables[0].Identifier.Text}else{$id=$m.Identifier.Text}
   [ordered]@{id=$id;signature=($m.ToString() -replace '\s+',' ').Trim();line=1+$m.GetLocation().GetLineSpan().StartLinePosition.Line;kind=$m.Kind().ToString().Replace('Declaration','')}
  }
  [ordered]@{id=$d.Identifier.Text;ns=$ns;kind=$(if($isPoints){'point'}else{'interface'});path=$path;line=1+$d.GetLocation().GetLineSpan().StartLinePosition.Line;members=@($members)}
 }
}
$s=Get-Content "$root/src/Core/Hosting/Modules/ModuleSession.cs" -Raw
$services=foreach($m in [regex]::Matches(($s -split 'private static readonly Dictionary<string, Type> Capabilities')[1].Split('};')[0],'\[(?:"([^"]+)"|(LifecycleCapability))\]\s*=\s*typeof\(([^)]+)\)')){
 [ordered]@{key=$(if($m.Groups[1].Success){$m.Groups[1].Value}else{'Hosting.ModuleLifecycle'});type=$m.Groups[3].Value}
}
$bin="$root/build/bin/Aura.Core/$Configuration/netstandard2.1"
[void][Reflection.Assembly]::LoadFrom("$bin/Aura.Core.Api.dll")
$core=[Reflection.Assembly]::LoadFrom("$bin/Aura.Core.dll")
$nodes=$core.GetType('Aura.Core.Workshop.Graph.BlueprintPalette',$true).GetField('Catalog','Static,NonPublic').GetValue($null)
$flags=[Reflection.BindingFlags]'Static,NonPublic,Public'
$contracts=@($core.GetType('Aura.Core.Framework.Capabilities.GameBindings',$true).GetMethod('Describe',$flags).Invoke($null,@()))
# Read only the two locally built product assemblies. Never inspect installed workshop packages.
foreach($product in 'Terrias','AuraTools'){
    $assembly=[Reflection.Assembly]::LoadFrom("$root/build/bin/$product.Runtime/$Configuration/netstandard2.1/$product.Runtime.dll")
    if($assembly.GetName().Version -ne $core.GetName().Version){throw "Rebuild $product for this Core version."}
    $types=foreach($file in Get-ChildItem "$root/src/Mods/$product" -Recurse -Filter *.cs -File){
        $source=[IO.File]::ReadAllText($file.FullName)
        if(!$source.Contains('CapabilityDescriptor')){continue}
        $tree=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
        foreach($field in $tree.GetRoot().DescendantNodes()){
            if($field -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax] -or
                $field.Declaration.Type.ToString() -notmatch '(^|\.)CapabilityDescriptor$'){continue}
            $ns=($field.Ancestors()|Where-Object {$_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax]}|Select-Object -First 1).Name
            "$ns.$($field.Parent.Identifier.Text)"
        }
    }
    foreach($name in ($types|Sort-Object -Unique)){
        foreach($field in $assembly.GetType($name,$true).GetFields($flags)){
            if($field.FieldType.FullName -ne 'Aura.Core.Api.Capabilities.CapabilityDescriptor'){continue}
            $spec=$field.GetValue($null)
            if($spec.Key.Provider -cne $product){throw "Wrong provider in $name"}
            $contracts+=$spec
        }
    }
}
$bindings=foreach($spec in $contracts){
    [ordered]@{
        id=$spec.Key.Id; major=$spec.Key.Major; domain=$spec.Domain.ToString()
        title=$spec.Title; level=[int]$spec.Level; implementation=$spec.Implementation.ToString()
        visibility=$spec.Visibility.ToString(); effects=$spec.Effects.ToString()
        input=$spec.Key.Input.ToString(); output=$spec.Key.Output.ToString()
        source=$spec.Source.Id; sourceMajor=$spec.Source.Major
    }
}
$sourceFile="$dir/sources.json"
[ordered]@{version=$core.GetName().Version.ToString();services=@($services);sdk=@($rows);nodes=@($nodes);bindings=@($bindings)} |
    ConvertTo-Json -Depth 15 -EnumsAsStrings | Set-Content -Encoding utf8NoBOM $sourceFile
& $Python -B "$PSScriptRoot/build_catalog.py"
if($LASTEXITCODE -ne 0){throw 'Capability catalog generation failed.'}
