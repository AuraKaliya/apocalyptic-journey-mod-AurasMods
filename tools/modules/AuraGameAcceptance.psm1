Set-StrictMode -Version Latest
function Assert-AuraGameProbeReport {
    param([string]$Scenario,[object]$Report)
    if(-not $Report.success){throw "Native $Scenario scenario failed; inspect its report and player log."}
    switch($Scenario){
        { $_ -like 'chosen-*' } {
            $required=@('chosen mode attaches both choices on natural entry',
                'chosen mode renames the existing module without changing its persisted identity',
                'partner pool contains every enabled unlocked selectable companion exactly once',
                'chosen mode keeps concrete selections unchanged before start',
                'random companion does not change selected origins',
                'chosen mode ready and duplicate synchronization do not draw',
                'chosen final retry preserves both committed results',
                'native initialization applies exactly one selected companion blessing',
                'content owner retains the chosen familiar and cleans only its technical placeholder',
                'native initialization does not retain unselected companion blessings',
                'duplicate synchronization neither rerolls choices nor duplicates companion effects')
            if($Report.details.chosenMode.randomPartner){$required+=@('reselecting only the partner preserves the committed role',
                'partner question preserves native origin-control positions')}
            if($Scenario -notlike '*network'){$required+='one switch disables and clears both random choices'}
            if($Scenario -like '*network' -and $Report.details.chosenMode.peer -eq 'host'){
                $required+="host receives the guest's actual character and committed companion outcome"
                if($Scenario -eq 'chosen-mixed-network'){$required+='unsupported random intent blocks native start instead of silently choosing a default'}
            }
            foreach($step in $required){if($step -notin $Report.checks){throw "Missing chosen-mode evidence: $step"}}
        }
        { $_ -in @('random-role','random-role-network') } {
            $required=@('question selection keeps the native career unchanged before host start',
                'natural role-ready selector entry creates the random tile without rebuilding careers',
                'reopening the native selector preserves exactly one random tile',
                'random role icon participates in the native character row',
                'random selection uses the correct native art for its surface: filled hexagonal avatar',
                'random selection uses the correct native art for its surface: large character illustration',
                'large illustration crop aligns with the viewport and stays behind the avatar rail',
                'random selection uses the correct native art for its surface: static small illustration',
                'random selection uses the correct native art for its surface: preparation lobby',
                'selection corner contains exactly one static small illustration',
                'lobby static silhouette uses Amelia dimensions and native slot orientation',
                'direct and every career-to-question transition match native Amelia ground placement',
                'random pool contains every enabled unlocked selectable career exactly once',
                'random pool includes enabled registered mod careers',
                'independent random sampling covers the full pool and permits consecutive repeats',
                'ordinary role synchronization before host start does not draw',
                'native adventure uses the original resolved role after retry',
                'duplicate native role synchronization never rerolls the result')
            if($Report.details.randomRole.peer -eq 'client'){
                $required+=@('guest ready and unready do not reveal a character','guest reveals only after the host starts',
                    'cancelled network start retains the guest result')
            }else{
                $required+=@('failed start retains the first draw without entering adventure','start retry does not reroll the host character')
                if($Scenario -eq 'random-role-network'){$required+='host stores the exact role revealed by the remote client'}
                else{$required+=@('disabling random role removes its native selection tile','native start exception preserves the draw and restores retry')}
            }
            foreach($step in $required){if($step -notin $Report.checks){throw "Missing random-role evidence: $step"}}
            if($Report.details.randomRole.draws -ne 1 -or -not $Report.details.randomRole.started -or
                $Report.details.randomRole.role -ne $Report.details.randomRole.nativeCareer){throw 'Random-role final state is inconsistent.'}
        }
        { $_ -in @('localization','localization-solar','localization-endless') } {
            if ('details' -notin $Report.PSObject.Properties.Name -or
                'localizationSurfaces' -notin $Report.details.PSObject.Properties.Name) { throw 'Missing localization surfaces.' }
            $surfaces = $Report.details.localizationSurfaces
            $surfaceNames = @($surfaces.PSObject.Properties | ForEach-Object { $_.Name })
            $required = switch($Scenario) {
                'localization' {
                    if ('localizationExpectedModules' -notin $Report.details.PSObject.Properties.Name -or
                        @($Report.details.localizationExpectedModules).Count -eq 0) { throw 'Missing localization module inventory.' }
                    @('Terrias_SolarMemoryMode','Terrias_EndlessSeaMode','toolbox-home','spirit-warehouse',
                        'spirit-training','spirit-artifacts','spirit-artifact-details','familiar-blessings') + @($Report.details.localizationExpectedModules)
                }
                'localization-solar' { @('solar-starting-deck','solar-origins','solar-blessings') }
                'localization-endless' { @('endless-introduction') }
            }
            foreach($name in $required){
                if ($name -notin $surfaceNames -or @($surfaces.$name).Count -eq 0 -or
                    ('English text on '+$name) -notin $Report.checks) { throw "Missing localization evidence: $name" }
            }
            $postconditions = switch($Scenario) {
                'localization' { @('mode title updates after changing language twice','English artifact equip control commits its operation') }
                'localization-solar' { @('English preparation grants the actual blessing quota') }
                'localization-endless' { @('English theme applies the complete starting deck') }
            }
            foreach($step in $postconditions){if($step -notin $Report.checks){throw "Missing localization postcondition: $step"}}
        }
        'spirit' {
            foreach($step in @('battle opening creates exactly one deployment card',
                'summoned Spirit has an authoritative execution route','native owner map registers the Spirit exactly once',
                'native Spirit intent pools contain only equipped abilities',
                'native withdraw returns exactly one Spirit card to hand','returned card preserves health and shield',
                'returned card preserves mana and cooldowns','returned card preserves passive counters','returned card preserves live buff stacks',
                'returned card summons the same Spirit again','resummoned Spirit preserves health and shield',
                'resummoned Spirit preserves mana and cooldowns','resummoned Spirit preserves passive counters','resummoned Spirit preserves live buff stacks',
                'full hand and duplicate withdraw messages still return one card',
                'full-hand return stays pending without leaking a card into the draw pile',
                'playing a card drains the pending return without advancing the turn',
                'death and late snapshots do not refund or resurrect a Spirit',
                'Spirit death releases its actor and visual proxy without native death VFX',
                'retirement observer failure cannot interrupt final gameplay cleanup',
                'transient Spirit cards never modify the adventure deck',
                'next battle creates a fresh zero-cost deployment card','previous-battle replies cannot grant cards in the new battle')){
                if($step -notin $Report.checks){throw "Missing Spirit native evidence: $step"}
            }
        }
        'masquerade' {
            $ids=@('initial','trace','smile','faces','sorrow','switch','encore','borrow','other','cleanse','gild','change','unity','staff')
            foreach($id in $ids){
                foreach($step in @('native card identity: ','native pack membership: ','native CSV init route: ','managed use delegate bound: ','native icon decodes: ')){
                    if(($step+$id) -notin $Report.checks){throw "Missing native masquerade case: $step$id"}
                }
            }
            foreach($step in @('native pack is discoverable','native record query is initialized','selection preserves read-only base data','menu context cannot mutate battle state')){
                if($step -notin $Report.checks){throw "Missing masquerade boundary: $step"}
            }
            foreach($step in @('native faces keyword gains one layer before record','record samples after native payment',
                'native buff exchange restores both previously omitted buffs','buff exchange changes the actual damage modifier',
                'native selection commits the chosen record and one keyword layer','native disk save reload preserves the adventure payload',
                'active dispel immediately closes record reads','active dispel clears the saved payload',
                'generated staff carries burnout and no self-generating keyword','playing the staff burns it without producing another copy',
                'unity transforms hand cards into clean native attack cards','unity transforms both draw and discard zones',
                'unity fills to the native hand limit including queued cards','unity leaves adventure card objects unchanged',
                'next native battle restores aspects and records','next native battle uses the original adventure deck',
                'aspects native icon is 32 pixels','record tooltip contains compact data without the old explanations',
                'native combat UI renders visible pixels through URP','legacy card migration adds keywords and preserves existing tags',
                'migration does not undo later deliberate keyword removal','legacy card draws with the migrated native keyword',
                'initial records without granting shield','unity uses rarity three',
                'smile records current vitality and grows only its maxima','faces records and grows positive and negative buff stacks',
                'gild grows both recorded vitality fields by ten percent','gild grows all recorded positive buffs and leaves negatives unchanged',
                'cleanse updates the negative minimum without changing the live buff',
                'borrow draws two cards in addition to its generated staff','sorrow draws the recorded mana maximum through native draw',
                'change raises maximum health and applies exact recorded vitality','change preserves mana and buffs outside its selected fields',
                'change draws two cards in addition to its generated staff','lower health exchange never reduces the increased maximum',
                'failed state transaction rolls back vitality and permanent maximum health',
                'unity applies its full health peak and raises permanent maximum health','unity preserves the ordinary record while applying extrema',
                'unity inherits the cleansed negative minimum','native disk save reload preserves increased maximum health',
                'next native battle retains increased maximum health')){
                if($step -notin $Report.checks){throw "Missing masquerade gameplay evidence: $step"}
            }
        }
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
            foreach($name in @('legacyDescription','scaledNodeText','inputEditing','percentInputs','trialRemoved','stateEditing','guideNavigation','pristineDraftLifecycle','libraryRecovery','toolboxRestored','reopened')){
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
        { $_ -in @('content','roles-wuna','roles-loneer','roles-columbina','roles-olimya','settings','mode-solar','mode-endless','replay','replay-legacy','tools-runtime','rewards-feast','solar-bosses','starter-matrix','starter-default','normal-campaign','solar-campaign','solar-campaign-key','endless-campaign','solar-legacy-settlement','dimensional-mechanics','spirit-management') } {
            if(@($Report.checks).Count -eq 0 -or -not $Report.scenario -or $Report.error){throw 'Empty or invalid single-player native report.'}
            $required = switch($Scenario) {
                'content' { @('all 100 current Terrias cards load in the native catalog','all 58 current Terrias buffs load in the native catalog','all 18 current Terrias relics load in the native catalog','all 6 current Terrias packs load in the native catalog') }
                'settings' { @('native preset apply restores three module settings','native preset duplicate creates an independent document','native preset preflight rejects an unsupported reader requirement','production settings use the isolated game data root') }
                'mode-solar' { @('native Solar Memory launcher selects its semantic mode','native Solar Memory preparation grants the declared blessing quota','native disk save retains Solar Memory mode identity') }
                'mode-endless' { @('native Endless launcher selects its semantic mode','native disk save retains Endless mode identity','native Endless challenge starts the next battle after teardown') }
                'replay' { @('real native battle seals a Ready replay document','native recording preserves every observed sound as immutable sampled audio','native recording contains independently readable non-silent source sounds','native replay seeks forward','native replay seeks backward','native video export commits a verified MP4','recorded replay reopens after export','a native battle starts after replay and export teardown') }
                'replay-legacy' { @('historical fixture contains an unrecoverable clip-name-only audio reference','historical incomplete sounds fail preflight with an explicit re-recording requirement','historical audio rejection preserves the original sealed recording bytes','native battle remains usable after historical audio preflight rejection') }
                'tools-runtime' { @('native starter configuration changes the actual adventure deck','native portable safe box opens the production storage window','native model runtime loads the selected model for active play','native autonomous decision commits a legal action','native automatic battle releases its battle session') }
                'rewards-feast' { @('native feast applies each food effect exactly once','native damage completes the battle and reaches victory rewards','native reward refresh replaces all three production card choices','native refreshed reward grants exactly one adventure card') }
                'solar-bosses' { @('native Solar boss completes its enemy action cycle: Terrias_terrias_level_orbit_mirror_array','native Solar boss completes its enemy action cycle: Terrias_terrias_level_second_sun_last_day','native Solar boss completes its enemy action cycle: Terrias_terrias_level_saint_wuna') }
                'starter-matrix' { if($Report.details.restartPending){@('native role-specific starter preserves ordered duplicate cards: career_1','native disk save keeps the final configured starter: career_1','first native battle keeps the final configured starter: career_1')}else{@('native role-specific starter preserves ordered duplicate cards: career_1','native role-specific starter preserves ordered duplicate cards: career_17','native disk save keeps the final configured starter: career_17','first native battle keeps the final configured starter: career_17')} }
                'starter-default' { if($Report.details.restartPending){@('disabled custom starter preserves native default initialization')}else{@('disabled custom starter preserves native default initialization','empty custom starter produces the same native default deck')} }
                { $_ -in @('normal-campaign','solar-campaign','solar-campaign-key','endless-campaign') } { @(('native campaign reaches successful settlement: '+$Scenario),('native campaign wins actual routed battles: '+$Scenario),('native campaign settlement state persists to disk: '+$Scenario)) }
                'solar-legacy-settlement' { @('native Solar legacy terminal state settles before stale map indices are materialized') }
                'dimensional-mechanics' { @('native polymorph changes the effective combat role','native projection registers a real allied combat status','native heart-change controls the selected actual enemy','native projection and heart-change complete their actual turn cycle','native battle teardown clears projection and heart-change ownership','next native battle starts without prior dimensional state') }
                'spirit-management' { @('native warehouse removal commits the default party change','native warehouse add and active selection persist the same Spirit identity','persisted Spirit training view contains the equipped intent','native Spirit warehouse reopens with its persisted active selection','native battle deployment consumes the stored Spirit training and party configuration','managed Spirit releases its live battle state after teardown') }
                default { $role = $Scenario.Substring('roles-'.Length); @(('native battle uses the selected role: '+$role),('native disk save reload retains the role: '+$role),('next native battle restores the role: '+$role)) }
            }
            foreach($step in $required){if($step -notin $Report.checks){throw "Missing single-player gameplay evidence: $step"}}
            if($Scenario -eq 'settings' -and -not $Report.details.restartPending){
                foreach($step in @('native settings survive a real game process restart','native preset survives a real game process restart')){
                    if($step -notin $Report.checks){throw "Missing restart evidence: $step"}
                }
            }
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
function Get-AuraGameProbeInputs {
    param([string]$RepositoryRoot,[string[]]$Projects)
    $root=[IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\','/')
    $directories=@($Projects|ForEach-Object {Split-Path -Parent (Join-Path $root $_)})
    $directories+=Join-Path $root 'tools/GameAcceptance'
    $files=@($directories|Sort-Object -Unique|ForEach-Object {
        Get-ChildItem -LiteralPath $_ -Recurse -File|Where-Object {
            $_.FullName -notmatch '[\\/](bin|obj|__pycache__)[\\/]' -and $_.Extension -in @('.cs','.csproj','.props','.targets','.py')
        }
    }|Sort-Object FullName -Unique)
    return @($files|ForEach-Object {[ordered]@{path=$_.FullName.Substring($root.Length+1).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
}
Export-ModuleMember -Function Assert-AuraGameProbeReport,Get-AuraAcceptanceProfileDigest,Get-AuraGameProbeInputs
