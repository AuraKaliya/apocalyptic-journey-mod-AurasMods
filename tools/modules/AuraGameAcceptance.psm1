Set-StrictMode -Version Latest
function Assert-AuraGameProbeReport {
    param([string]$Scenario,[object]$Report)
    if(-not $Report.success){throw "Native $Scenario scenario failed; inspect its report and player log."}
    switch($Scenario){
        'toolbox' {
            if(@($Report.expected).Count -eq 0 -or @($Report.cases).Count -eq 0 -or -not $Report.renderedPixels){throw 'Empty toolbox coverage.'}
            if(@($Report.expected|Where-Object {$_ -notin $Report.exercised}).Count){throw 'Production settings pages were not exercised.'}
            if($Report.expandedRelicGroups -lt 1 -or @($Report.expected|Where-Object {$_ -notin $Report.reopenedPages}).Count){throw 'Missing expand/reopen coverage.'}
            foreach($id in $Report.expected){foreach($width in @(1600,1280,922,1024,1920)){
                if(@($Report.cases|Where-Object {$_.id -eq $id -and $_.width -eq $width}).Count -ne 1){throw "Missing/duplicate resolution case: $id/$width"}
            }}
        }
        'workshop' {
            if(@($Report.cases).Count -ne 3 -or @($Report.detailWorkspaces).Count -ne 3 -or $Report.loadedStates -le 0){throw 'Incomplete workshop cases.'}
            foreach($name in @('legacyDescription','scaledNodeText','inputEditing','percentInputs','trialRemoved','stateEditing','guideNavigation','pristineDraftLifecycle','toolboxRestored','reopened')){
                if(-not $Report.$name){throw "Workshop postcondition missing: $name"}
            }
        }
        'skins' {
            if(@($Report.checks).Count -eq 0){throw 'Native checks are empty.'}
            $required=@('each form remembers independently','selection survives runtime reload','battle transform excluded: career_4','battle transform excluded: career_13',
                'instance A selected appearance','instance B remains native','drawer restores this form only','transform drawer is hidden')
            foreach($group in @(@('career_1','career_17'),@('career_5','career_11'),@('career_7','career_10'),@('career_6','career_12','career_18'))){
                foreach($target in $group){foreach($source in $group|Where-Object {$_ -ne $target}){
                    $required+=("$target selects $source","$target preview decodes: $source","$target avatar decodes: $source")
                }}
            }
            if(@($required|Where-Object {$_ -notin $Report.checks}).Count){throw 'Missing required skin steps.'}
            foreach($width in @(1600,1024,922)){
                $case=@($Report.uiCases|Where-Object width -eq $width)
                if($case.Count -ne 1 -or $case[0].textCount -lt 5 -or -not $case[0].fontAndBounds -or -not $case[0].previewWhite -or
                    -not(Test-Path -LiteralPath $case[0].file -PathType Leaf)){throw "Missing skin UI evidence: $width"}
            }
        }
        'archive' {
            $required=@('shared storage is isolated','native saves are isolated','native preparation Listen does not create an archive',
                'native committed Listen creates one archive','duplicate native Listen reuses the archive',
                'native save selection and Listen resume the same record','replacement adventure has its own archive',
                'native settlement UI finalizes the actual defeat result','post-settlement save deletion cannot replace defeat with abandonment',
                'career_17 decodes through Unity image loading','career_18 decodes through Unity image loading',
                'production feast page renders visible pixels through URP','native return pauses archive while Time.timeScale zero still counts',
                'main-menu time does not grow the archive','SaveInfo.Delete finalizes the old save after another save was selected')
            if(@($required|Where-Object {$_ -notin $Report.checks}).Count){throw 'Missing required archive steps.'}
        }
        default {throw "Unknown game scenario: $Scenario"}
    }
}
function Get-AuraAcceptanceProfileDigest {
    param([string]$Root)
    if(-not(Test-Path -LiteralPath $Root -PathType Container)){return 'missing'}
    $files=[IO.Directory]::GetFiles($Root,'*',[IO.SearchOption]::AllDirectories)
    [Array]::Sort($files,[StringComparer]::Ordinal)
    $inventory=@($files|ForEach-Object {$_.Substring($Root.Length)+'='+(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash}) -join "`n"
    $sha=[Security.Cryptography.SHA256]::Create()
    try{return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($inventory))).Replace('-','')}
    finally{$sha.Dispose()}
}
Export-ModuleMember -Function Assert-AuraGameProbeReport,Get-AuraAcceptanceProfileDigest
