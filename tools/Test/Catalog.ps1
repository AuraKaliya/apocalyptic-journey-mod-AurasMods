# One declaration owns the selectable ID, its inputs, and the preparation it needs.
function New-TestCase {
    param([string]$Runner,[string]$Scope,[string]$Name,[string]$Kind,[string]$Inputs,
          [string]$Purpose,[string]$Packages='', [string]$Fixture='', [string]$Manual='', [ValidateSet('AuraTools','Terrias')][string]$Consumer)
    $paths = @($Inputs.Split(' ',[StringSplitOptions]::RemoveEmptyEntries))
    if ($Runner -notin 'Special','Manual','Foundation','Careers') { $paths += "src/tests/Infrastructure/$Runner/*" }
    [pscustomobject]@{
        Id=if($Scope.Split('.')[-1] -eq $Name){$Scope}else{"$Scope.$Name"}; Name=$Name; Scope=$Scope; Product=$Scope.Split('.')[0]; Type=$Kind
        Runner=$Runner; Inputs=$paths; Purpose=$Purpose
        Module=switch($Name){'morning'{'Terrias'} 'initial-roster'{'Terrias'} 'difficulties'{'Terrias'} 'card-studio'{'AuraTools'} 'unity-studio'{'AuraTools'} 'settings'{'AuraTools'} 'custom-start'{'AuraTools'} default{''}}
        Packages=@($Packages.Split(',', [StringSplitOptions]::RemoveEmptyEntries))
        Fixture=$Fixture; Manual=$Manual; Consumer=$Consumer
    }
}

function Get-TestCatalog {
    $both='Terrias,AuraTools'
    $hostCases=[ordered]@{
        'original-handshake'='正式包在宿主未确认时停止激活'
        'single-terrias'='仅 Terrias 的入口与生命周期'
        'single-auratools'='仅 AuraTools 的入口与生命周期'
        dual='两个入口共享一份运行时'
        'dual-reverse'='反向加载时共享运行时'
        reload='重载释放旧注册'; 'host-reject'='宿主拒绝单个模块'
        versions='选择可用的高版本'; incompatible='拒绝不兼容的 API'
        generation='防止宽泛版本区间接纳已断代的提供者'
        restart='换版需重新启动'; 'native-tables'='原生表的归属与生命周期'
        'native-latched'='原生表已被使用时需重开进程'
        'failed-highest'='最高版本装载失败'
        'subset-after-update'='更新后可复用的模块子集'
        'subset-higher-changed'='更新改变高版本候选'
        'subset-native-dependent'='原生表依赖保持一致'
        'subset-module-dependent'='模块依赖保持一致'
        'subset-tampered'='子集资源发生变化'
        'subset-native-table-changed'='重载时原生表发生变化'
        'subset-strict-existing'='严格复核既有模块'
        'damaged-auratools'='隔离损坏的工具包'; 'damaged-terrias'='隔离损坏的内容包'
        'missing-resource'='缺少已发布资源'; runtime='运行时服务契约'
    }
    foreach ($key in $hostCases.Keys) {
        $fixture=if($key -like 'subset-*' -or $key -in 'versions','incompatible','restart','failed-highest','damaged-auratools','damaged-terrias'){'Higher'}
            elseif($key -eq 'original-handshake'){'Original'}else{'Lifecycle'}
        $inputPaths=switch -Wildcard ($key) {
            'generation' {'src/Core/Hosting/ApiGeneration.cs src/Core/Hosting/Modules/PackageManifest.cs src/Core/Hosting/Bootstrap/BootstrapPackage.cs';break}
            'runtime' {'src/Core/Hosting/Modules/* src/tests/Core/Hosting/*';break}
            'single-terrias' {'tools/Test/Lifecycle.ps1 tools/Test/Fixtures.ps1 src/Mods/Terrias/Entry/* src/Core/Hosting/Bootstrap/*';break}
            'single-auratools' {'tools/Test/Lifecycle.ps1 tools/Test/Fixtures.ps1 src/Mods/AuraTools/Entry/* src/Core/Hosting/Bootstrap/*';break}
            'dual*' {'src/Core/Hosting/Bootstrap/* src/Core/Public/Hosting/*';break}
            'native-*' {'src/Core/Hosting/*Table*';break}
            'subset-*' {'src/Core/Hosting/*Reload* src/Core/Hosting/*Subset*';break}
            default {'src/Core/Hosting/Bootstrap/*'}
        }
        $required=switch ($key) {'single-terrias' {'Terrias'} 'single-auratools' {'AuraTools'} default {$both}}
        New-TestCase Hosting Core.Hosting $key Contract "$inputPaths src/tests/Packaging/StartupRuntimeFixture.cs" $hostCases[$key] $required $fixture
    }
    New-TestCase Foundation Foundation.Storage files Unit 'src/tests/Foundation/Aura.Foundation.Tests.csproj src/Foundation/Storage/AtomicFileStore.cs src/Foundation/Storage/FileFingerprint.cs src/tests/Foundation/Storage/*' '原子覆盖、摘要、编码与路径边界'
    New-TestCase Runtime Core.State state-and-scopes Contract 'src/Core/State/*Scope* src/Core/State/*State* src/Core/Public/State/* src/tests/Core/State/StateContractChecks.cs' '状态修订、释放、所有权'
    New-TestCase Runtime Core.Scheduling scheduler Performance 'src/Core/GUI/Rendering/SelectionArtworkView.cs src/Core/*FrameQueue* src/Core/*FrameWork.cs src/Core/Hosting/Modules/ModuleRound.cs src/Core/Presentation/Media/*Resource* src/tests/Core/State/RuntimeExperienceChecks.cs' '虚拟时钟下的预算、取消、缓存与数据目录'
    New-TestCase Runtime Core.Resources resource-lifetime Contract 'src/Core/GUI/Runtime/DisplayPool.cs src/Core/GUI/Runtime/ArtworkHistory.cs src/Core/GUI/Runtime/RetainedTiles.cs src/Core/GUI/Rendering/SelectionArtworkView.cs src/Core/Presentation/Media/Resources/* src/Core/Presentation/Media/NativeMediaPlayer.cs src/Core/Presentation/ViewMedia.cs src/Core/Presentation/Media/Orbits/NativeOrbitMaterials.cs src/Core/Presentation/Media/Notation/NotationGraphic.cs src/Core/Content/Catalog/ContentCatalog.cs src/tests/Core/State/ResourceLifetimeChecks.cs' '资源共享、取消、换版、失败重试和最终释放'
    New-TestCase Runtime Core.Random random Unit 'src/Core/*Random* src/Core/*Sampling* src/tests/Core/State/StateContractChecks.cs' '随机预览、取消、权重及失败'
    New-TestCase Runtime Core.Registration registration Contract 'src/Core/Registration/* src/Core/Public/Registration/* src/tests/Core/Registration/*' '注册、更新、冲突、依赖环与释放'
    $files='src/Core/State/Files/* src/Core/State/Transactions/* src/Core/Public/Files/* src/Core/Public/Operations/* src/tests/Core/Transactions/*'
    New-TestCase Runtime Core.Persistence transactions Contract $files '操作幂等、文件、预设及修订'
    New-TestCase Runtime Core.Persistence recovery Flow $files '中断后在新进程恢复同一次操作'
    foreach ($order in 'provider','provider-reverse') {
        New-TestCase Runtime Integration.Providers $order Integration 'src/tests/Fixtures/Providers/* src/tests/Integration/* src/Core/Hosting/Modules/* src/Core/Public/Hosting/*' '双提供者的实际注册和跨模块协作' $both Providers
    }
    New-TestCase Content Core.Content content Contract 'src/Core/Hosting/ReviewedHost.cs src/Core/Adventure/Modes/OpeningNativeRole.cs src/Core/Adventure/Modes/ModeSaveFilter.cs src/Core/Content/* src/Core/Presentation/Media/Resources/NativeMediaSource.cs src/Core/Public/Content/* src/Core/Public/Presentation/MediaContracts.cs src/Core/Presentation/Media/Media*.cs src/tests/Core/Content/*' '内容、候选、资源发布与冲突'
    New-TestCase Content Core.Settings settings Contract 'src/Core/Settings/* src/Core/Public/Settings/* src/Mods/AuraTools/*Settings* src/Mods/AuraTools/Presentation/ToolPreferences.cs src/Mods/AuraTools/Presentation/PresetFiles.cs src/Mods/AuraTools/Presentation/MediaPanel*.cs src/tests/Core/Presentation/MediaRestorationChecks.cs src/tests/Core/Presentation/VisualMediaChecks.cs src/Core/Presentation/Media/CardMaterialPlans.cs src/Core/Public/Presentation/VisualStyle.cs src/Core/Workshop/PersonalPictures.cs src/Core/Public/Content/ResourceUsage.cs src/Core/Presentation/Media/Media*.cs src/tests/Core/Settings/*' '设置覆盖、玩家档案及修订'
    New-TestCase Content Core.GUI views-and-input Contract 'src/tests/Core/Presentation/MediaRestorationChecks.cs src/Core/Presentation/ViewHost.cs src/Core/Presentation/Pixel* src/Core/Presentation/UnityViewHost.cs src/Core/Presentation/*Choice* src/Core/Presentation/Library/* src/Core/Public/Presentation/* src/tests/Core/Presentation/PresentationContractChecks.cs' '窗口、选择、焦点和释放'
    New-TestCase Content Core.GUI gui GUI 'src/Mods/Terrias/Companions/*Pages.cs src/Mods/Terrias/Companions/*Archive.cs src/Mods/Terrias/Companions/*Equipment*.cs src/Mods/Terrias/Companions/ArtifactInventoryPanel.cs src/Core/Public/Presentation/ArchiveInteraction.cs src/Mods/AuraTools/Presentation/*Panel.cs src/Mods/AuraTools/Presentation/*Workspace.cs src/Mods/AuraTools/Presentation/Lobby*.cs src/Core/Presentation/Room*.cs src/Core/Adventure/Modes/*Panel.cs src/Core/GUI/* src/Core/Content/Catalog/PublishedSprites.cs src/Core/Content/Catalog/NativeCardViews.cs src/Core/Content/Catalog/GameContentBoundary.cs src/Core/Presentation/Library/* src/tests/Core/Presentation/GuiResourceChecks.cs src/Core/Presentation/UnityViewHost.cs src/Core/Presentation/ViewMedia.cs src/Core/Public/GUI/* src/Core/Public/Presentation/MediaContracts.cs src/Core/Presentation/Media/* src/Mods/Terrias/Companions/SpiritMap.cs src/tests/Core/Presentation/GuiContractChecks.cs' '控件操作、敌人头像接入和窗口释放'
    foreach ($order in 'packages','packages-reverse') {
        New-TestCase Content Integration.Content $order Integration 'src/tests/Fixtures/Atlas/* src/Core/Content/Resources/* src/Mods/*/Package/Product.json src/Mods/AuraTools/Presentation/Bundled* src/resource/UnityProject/Assets/AuraTools/GUI/Icons/* src/Mods/Terrias/Presentation/*.cs src/resource/Terrias/Resources/Characters/* src/Core/Public/Content/ResourceUsage.cs src/tests/Core/Content/ContentTableFixture.cs' '真实模块与两个提供者的内容发布' $both Atlas
    }
    foreach ($product in 'Terrias','AuraTools') {
        New-TestCase Content "$product.Hosting" $product Integration "src/Mods/$product/$($product)Module.cs src/Mods/$product/Package/*" '单独加载正式模块，使用离线原生表边界' $product Original
    }
    New-TestCase Content Terrias.Careers.Morning morning Business 'src/tests/Terrias/Careers/Morning/* src/Mods/Terrias/*Morning* src/Core/Combat/*Guidance* src/Core/Combat/Cards/*Cost*' '晨星续步、指引实体与费用'
    New-TestCase Content Terrias.Adventure difficulties Contract 'src/Core/Combat/Careers/Difficulty* src/Core/Combat/Careers/NativeDifficulties.cs src/Core/Public/Combat/Difficulties/* src/Mods/Terrias/Adventure/NativeDifficulties.cs src/Mods/Terrias/Adventure/AbyssalShock.cs src/tests/Terrias/Adventure/DifficultyChecks.cs' '日落远征与深渊震荡的正式注册、冲突、更新和撤销'
    New-TestCase Content Core.Combat.Automation automation Business 'src/Core/Combat/Auto* src/Core/Public/Combat/Auto* src/tests/Terrias/Careers/Morning/GuidanceAndStrategy.cs' '自动战斗选择、失败反馈与重选'
    $studio='src/Core/Workshop/* src/Core/Public/Workshop/* src/Core/GUI/Rendering/CardProofView.cs src/Core/Public/Presentation/CardProof.cs src/Core/Public/GUI/Studio.cs src/Core/Presentation/Diagram* src/Core/Public/Presentation/ViewDiagram.cs src/resource/UnityProject/Assets/Core/GUI/StudioLayout.cs src/resource/UnityProject/Assets/Core/GUI/Diagram*.cs* src/Core/Public/GUI/DiagramControls.cs src/Mods/AuraTools/Presentation/CardStudio* src/Mods/AuraTools/Presentation/Workshop* src/Mods/AuraTools/Tools/Settings/Directory.json src/tests/AuraTools/Workshop/* src/Core/Presentation/Pixel* src/Core/Public/Presentation/ViewContracts.cs src/Mods/AuraTools/Tools/Settings/ToolCards.cs src/resource/UnityProject/Assets/Core/GUI/ToolCardSurface.cs'
    $studio+=' src/Mods/AuraTools/Presentation/StudioArtwork* src/resource/UnityProject/Assets/Core/GUI/StudioFinishing.cs* src/resource/UnityProject/Assets/Core/GUI/StudioCollection.cs* src/Foundation/Storage/WindowsFilePicker.cs'
    $studio+=' src/Mods/AuraTools/Presentation/Emoji*.cs src/resource/UnityProject/Assets/Core/GUI/FrameStrip.cs* src/tests/Core/Presentation/VisualMediaChecks.cs src/Core/Public/Presentation/ViewBitmap.cs'
    New-TestCase Content AuraTools.Workshop card-studio Flow "$studio src/Core/State/Files/NativeProfileFile.cs" '从设置进入工坊，核对蓝图、说明、裁剪、像素、素材资格、确认与制卡回执'
    $studio+=' src/resource/UnityProject/Assets/Editor/GUI/FinishingPreview.cs* src/resource/AuraTools/GUI/Masters/CardStudio/Finishing/VoidStudy.png'
    $studio+=' src/resource/UnityProject/Assets/Core/GUI/Detail*.cs* src/resource/UnityProject/Assets/Editor/GUI/Detail*.cs* src/Core/Public/GUI/DetailPages.cs src/Core/GUI/Rendering/DetailWindows.cs src/resource/Core/GUI/Masters/DetailWindows/ArtSheet.json src/resource/Core/GUI/Sources/DetailWindows/*.png'
    $opening='src/resource/UnityProject/Assets/AuraTools/GUI/Opening*.cs* src/resource/UnityProject/Assets/Core/GUI/OpeningEquipment.cs* src/resource/UnityProject/Assets/Core/GUI/Inventory*.cs*'
    $opening+=' src/resource/UnityProject/Assets/Core/GUI/CardDisplay.cs* src/resource/UnityProject/Assets/Preview/HostReference.cs* src/Core/GUI/Rendering/CardLayers.cs src/Core/Content/Catalog/HostContentAccess.cs'
    New-TestCase Content AuraTools.Workshop unity-studio GUI "$studio $opening src/resource/UnityProject/Assets/Editor/GUI/Opening*.cs* src/Mods/AuraTools/Presentation/OrdinaryStart* src/Mods/AuraTools/Tools/Settings/* src/Mods/AuraTools/Presentation/MediaPanel*.cs src/tests/Core/Settings/ResourcePanelChecks.cs src/tests/Core/Presentation/MediaRestorationChecks.cs src/resource/UnityProject/Assets/Editor/GUI/*Preview.cs src/resource/UnityProject/Assets/Editor/GUI/Showcase* src/resource/UnityProject/Assets/Editor/GUI/PresetGuide.cs src/resource/UnityProject/Assets/Editor/ComponentGallery.cs src/resource/UnityProject/Assets/Preview/Components/*Showcase* src/resource/UnityProject/Assets/Preview/ComponentPreview.cs tools/Build/Build-Gui.ps1" '从实际注册视图生成工坊、功能卡片、角色与素材大窗样张，核对自定义开局四页、图形、交互和自适应布局' '' Editor
    New-TestCase Content AuraTools.Settings custom-start Flow "$opening src/Core/*/Files/PlayerJsonExport.cs src/Core/Public/Adventure/Modes/ConfiguredStart* src/Core/Public/Adventure/Modes/OrdinaryStart* src/Mods/AuraTools/*Start* src/Mods/AuraTools/*Preset* src/tests/AuraTools/Settings/* src/Core/Adventure/Modes/Configured* src/Core/Adventure/Modes/OrdinaryStartCatalog.cs" '自定义开局编辑器、个人预设、导入导出、草稿与启程校验'
    New-TestCase Content Terrias.CardPacks.MoreDimensions dimensions Business 'src/Core/Combat/Careers/CareerForms.cs src/Core/Combat/Careers/*CareerForm*.cs src/Core/Combat/Careers/OriginMilestone*.cs src/Core/Content/Catalog/RoleArtwork.cs src/Mods/Terrias/Companions/Dimension* src/Core/Adventure/Modes/Expedition* src/Core/Companions/*Capture* src/tests/Terrias/CardPacks/* src/resource/Terrias/*/Card/*.csv' '五张正式牌、模板隔离、捕获形态及冻结奖励' $both Atlas
    New-TestCase Content Terrias.GUI portrait GUI 'src/Core/Presentation/Media/Resources/NativeSpriteFrames.cs src/Core/Content/Catalog/RoleArtwork.cs src/Core/Presentation/*Portrait* src/Mods/*/*Portrait* src/Mods/Terrias/Presentation/PublishedTerriasMedia.cs src/Core/Public/Presentation/*Appearance* src/Core/Public/Presentation/LibraryArchive.cs src/Core/Public/Content/ResourceUsage.cs src/Core/Presentation/Library/* src/Mods/Terrias/Companions/*Archive* src/Mods/Terrias/Companions/SpiritMap.cs src/Mods/Terrias/Presentation/Witch* src/Core/Presentation/Media/MediaService.cs src/tests/Terrias/GUI/*' '角色立绘、皮肤切换、选角语音与降级' $both Atlas
    New-TestCase Networking Core.Installation workshop-install Flow 'src/Core/*VerifiedPackage* src/Core/*WorkshopStartupWindow*' '更新、中断、重开与保护个人资料' Terrias
    New-TestCase Networking Core.Networking actions Contract 'src/Core/Networking/* src/Core/Public/Networking/* src/tests/Core/Networking/*' '主机裁决、重复消息、断线与恢复'
    New-TestCase Networking Core.Networking consistency Integration 'src/Core/Public/Content/ResourceUsage.cs src/Core/Content/Resources/ResourceCatalog.cs src/Core/*Consistency* src/Core/*WorkshopStartupDecision.cs src/Core/*Package* src/Core/*Room* src/tests/Core/NetworkConsistency/*' '多人版本、发布物与房间一致性' Terrias
    foreach ($kind in 'Rewards','Inventory') {
        $sources="src/Core/$kind/* src/Core/Public/$kind/* src/tests/Core/$kind/*"
        New-TestCase Economy "Core.$kind" ($kind.ToLowerInvariant()) Contract $sources '归属、候选、领取或转移与重复提交'
        New-TestCase Economy "Core.$kind" ($kind.ToLowerInvariant()+'-recovery') Flow $sources '独立进程重开后验证实际到账'
    }
    New-TestCase Economy Core.Inventory vault-meal Business 'src/Mods/AuraTools/Presentation/AdventurePanel.cs src/Core/*Meal* src/Core/*Vault* src/Mods/AuraTools/*Meal* src/tests/Core/Inventory/MapMealChecks.cs' '同次批量进餐、停用与保险箱个体' -Consumer AuraTools
    New-TestCase Economy Core.Shop shop Flow 'src/Mods/AuraTools/Presentation/AdventurePanel.cs src/Core/Shop/* src/Core/Presentation/Media/Resources/NativeMediaSource.cs src/Core/GUI/Rendering/MarketRenderer.cs src/Core/Public/Shop/* src/Mods/Terrias/Adventure/DimensionMarketModule.cs src/tests/Core/Shop/*' '报价、交易、冻结、异常恢复与分页' -Consumer AuraTools
    New-TestCase Combat Core.Combat.Cards cards Contract 'src/Core/GUI/Rendering/CardPicker.cs src/Core/Combat/Cards/* src/Core/Public/Combat/Cards/* src/tests/Core/CombatCards/* src/Core/Combat/Careers/*Selection* src/Core/Combat/Careers/ProjectedCareerCards.cs src/Core/Combat/Careers/PhysicalHandTags.cs src/Core/Combat/Careers/CareerPartyHands.cs src/Core/Combat/Careers/OpeningHandBenefits.cs src/Core/Combat/Careers/CareerBoardTurn.cs src/Core/Content/Catalog/NativeCardViews.cs' '卡牌身份、词条、选择、支付、牌区和生成'
    New-TestCase Combat Core.Combat.Effects effects Contract 'src/Core/Combat/Effects/* src/Core/Public/Combat/Effects/* src/tests/Core/CombatEffects/*' '实际伤害、免疫、治疗、层数与归属'
    New-TestCase Combat Core.Combat.Simulation simulation Unit 'src/Mods/AuraTools/Presentation/BattlePreviewPanel.cs src/Mods/AuraTools/Presentation/ReplayAnalysis.cs src/Core/*Simulation* src/Core/Combat/Effects/NativeCombatHost.cs src/tests/Core/Simulation/*' '不可变的战斗快照及推演' -Consumer AuraTools
    New-TestCase Adventure Core.Adventure.Map nodes Contract 'src/Core/Adventure/Map/* src/Core/Public/Adventure/Map/* src/tests/Core/AdventureMap/*' '节点修改、准备和推进'
    New-TestCase Adventure Core.Adventure.Events events Flow 'src/Core/Adventure/Events/* src/Core/Public/Adventure/Events/* src/tests/Core/AdventureEvents/*' '事件选择、协作及恢复'
    New-TestCase Adventure Core.Adventure.Modes modes Contract 'src/resource/UnityProject/Assets/Core/GUI/OpeningEquipment.cs* src/Core/Adventure/Modes/* src/Core/Public/Adventure/Modes/* src/Mods/Terrias/Adventure/*Abyss* src/Mods/Terrias/Adventure/Endless* src/Mods/Terrias/Adventure/Solar* src/tests/Core/AdventureModes/*' '模式注册、开局与快照'
    New-TestCase Adventure Core.GUI menu GUI 'src/Core/*Menu* src/Core/*Dialog* src/Core/*GuiControls* src/tests/Core/AdventureModes/MenuPresentationChecks.cs' '菜单四语文案、设置行与替换确认'
    New-TestCase Adventure Core.Adventure.Shared shared Integration 'src/Mods/AuraTools/Presentation/AdventurePanel.cs src/Core/*SharedInventory* src/tests/Core/SharedInventory/*' '共享资产、主机切换与资格' -Consumer AuraTools
    New-TestCase Companions Core.Companions.Projection projection Contract 'src/Core/Content/Catalog/RoleArtwork.cs src/Core/Companions/Projection/* src/Core/Public/Companions/*Projection* src/tests/Core/CompanionProjection/* src/Core/Public/Combat/Careers/*' '队友归属、控制权、召唤幂等与退场'
    New-TestCase Companions Terrias.Companions initial-roster Flow 'src/Core/Companions/Projection/InitialRoster.cs src/Mods/Terrias/Companions/SpiritProgression.cs src/Mods/Terrias/Companions/SpiritGrowthCatalog.cs src/Mods/Terrias/Companions/SpiritIntents.cs src/resource/Terrias/Configuration.json src/resource/Terrias/Resources/Companions/spirit-*.json src/tests/Core/CompanionCollection/InitialRosterChecks.cs' '新档首次发放、同档重开与关闭配置'
    New-TestCase Companions Core.Companions.Collection collection Flow 'src/Core/Companions/Collection/* src/Core/Presentation/Media/Resources/NativeSpriteFrames.cs src/Core/Public/Companions/Collection/* src/tests/Core/CompanionCollection/*Collection* src/Core/Content/Catalog/AdventureContent.cs' '入库、归属、收藏与恢复'
    New-TestCase Companions Core.Companions.Training departure Business 'src/Mods/Terrias/Companions/SpiritTrainingPages.cs src/Core/Companions/Training/* src/Core/Companions/Familiars/* src/Core/Public/Companions/Familiars/* src/Mods/Terrias/Companions/*Familiar* src/tests/Core/CompanionCollection/FamiliarDepartureChecks.cs' '使魔出发、培养与行动'
    New-TestCase Companions Terrias.Companions equipment Business 'src/Mods/Terrias/Companions/Equipment*.cs src/Mods/Terrias/Companions/ArtifactInventoryPanel.cs src/Core/Companions/*Artifact* src/Mods/Terrias/Companions/SpiritArtifact* src/resource/Terrias/*spirit-artifacts* src/tests/Core/CompanionCollection/ArtifactBattleChecks.cs' '正式圣遗物资源和战斗结算' Terrias
    New-TestCase Services Core.Workshop workshop Flow 'src/Core/Workshop/* src/Core/Content/Catalog/PublishedWorkCards.cs src/Core/Presentation/Media/Resources/NativeMediaSource.cs src/Core/Public/Workshop/* src/Mods/AuraTools/Presentation/Workshop* src/tests/Core/Workshop/*' '作品草稿、发布、预览、效果与收藏' -Consumer AuraTools
    New-TestCase Services Core.Wallets wallets Contract 'src/Core/State/Files/NativeProfileFile.cs src/Core/Adventure/Modes/OpeningNativeRole.cs src/Core/Adventure/Wallets/* src/Core/Public/Adventure/Wallets/* src/tests/Core/Wallets/* src/Core/Combat/Careers/*Gold*' '金币与真理实值、凭据和重试'
    New-TestCase Services Core.Records records Flow 'src/Core/Hosting/ReviewedHost.cs src/resource/AuraTools/Resources/Encoder/* src/Mods/AuraTools/Presentation/Lobby*.cs src/Mods/AuraTools/Presentation/BattlePreviewPanel.cs src/Core/Presentation/Media/Resources/NativeMediaSource.cs src/Core/Content/Catalog/PublishedSprites.cs src/Core/Content/Catalog/PublishedWorkCards.cs src/Core/Content/Catalog/RoleArtwork.cs src/Core/Records/* src/Core/Public/Records/* src/Mods/AuraTools/Presentation/*Record* src/Mods/AuraTools/Presentation/Replay* src/Core/Replay/* src/tests/Core/Records/* src/tests/Core/RecordsReplay/* src/Mods/AuraTools/Tools/Records/DamageHistoryScore.cs' '伤害统计、记录、当前格式回放和分析' -Consumer AuraTools
    New-TestCase Services Core.Diagnostics diagnostics Contract 'src/Mods/AuraTools/Presentation/DiagnosticPanel.cs src/Core/Diagnostics/* src/Core/Public/Diagnostics/* src/tests/Core/Diagnostics/*' '日志开关、过载、轮转与保留' -Consumer AuraTools
    $career='src/Core/Public/Combat/Careers/* src/Core/Combat/Careers/CareerRuleService.cs src/Core/Combat/Careers/NativeCareerTurn.cs src/tests/Terrias/Careers/Aura.Careers.Tests.csproj src/tests/Terrias/Careers/Program.cs'
    New-TestCase Careers Terrias.CardPacks.Masquerade masquerade Business "$career src/tests/Terrias/Careers/Masquerade.cs src/tests/Terrias/Careers/Registration.cs src/tests/Terrias/Careers/Turn.cs src/Mods/Terrias/Masquerade/ThousandSelves.cs src/Mods/Terrias/Masquerade/MasqueradeIds.cs src/Core/Combat/Careers/CareerRecordTurn.cs src/Core/Combat/Careers/PhysicalHandTags.cs" '千面与诸我按实际标签结算'
    New-TestCase Careers Terrias.Careers.Wuna wuna Business "$career src/tests/Terrias/Careers/Wuna.cs src/tests/Terrias/Careers/Registration.cs src/tests/Terrias/Careers/Turn.cs src/Mods/Terrias/Roles/*Solar* src/Core/Combat/*Burn* src/Core/Combat/Careers/*Status* src/Core/Combat/Careers/*Round* src/Core/Combat/Careers/PhysicalHandTags.cs src/Core/Combat/Careers/CareerPartyHands.cs src/Core/Combat/Cards/PhysicalTagView.cs src/Core/Combat/Cards/NativeCardProperties.cs" '白曜圣祷、全场灼烧、余烬、日耀与实际消耗'
    New-TestCase Careers Terrias.Careers.Columbina columbina Business "$career src/tests/Terrias/Careers/Columbina.cs src/tests/Terrias/Careers/Registration.cs src/tests/Terrias/Careers/Turn.cs src/tests/Terrias/Careers/ReactionEngine.cs src/Mods/Terrias/Roles/*Moon* src/Core/Companions/Elements/* src/resource/Terrias/*spirit-reactions* src/Core/Combat/Careers/*Field* src/Core/Combat/Careers/*Rank* src/Core/Combat/Careers/*Progression*" '领域、月髓、获得及入手'
    New-TestCase Careers Terrias.Careers.Olimya olimya Business "$career src/tests/Terrias/Careers/Olimya.cs src/tests/Terrias/Careers/Registration.cs src/tests/Terrias/Careers/Turn.cs src/Mods/Terrias/Roles/*Gold* src/Core/Combat/Careers/*Trade* src/Core/Combat/Careers/*Wallet* src/Core/Adventure/Wallets/*" '真实收支、赌注和分段结算'
    New-TestCase Careers Terrias.Careers.Elements elements Business "$career src/tests/Terrias/Careers/Elements.cs src/tests/Terrias/Careers/ReactionEngine.cs src/Core/Companions/Elements/* src/resource/Terrias/*spirit-reactions* src/Mods/Terrias/Companions/SpiritIntents.cs src/Core/Combat/Careers/CareerReactions.cs" '职业、精灵共用反应表和结算'
    New-TestCase Special Architecture dependencies Architecture 'src/Core/*.csproj src/Mods/*.csproj src/Foundation/*.csproj src/Core/*AssemblyInfo.cs Directory.Build.props AuraMods.sln tools/Build/Entry.targets src/tests/Architecture/*' '正式工程依赖、测试隔离和引用边界'
    New-TestCase Special Infrastructure runner Unit 'tools/Test/* src/tests/Infrastructure/Runner/* src/tests/Performance/* tools/Verification/Invoke-UnityMono* tools/Verification/Get-VerificationSdk*' '选择、状态判定、超时与清理保护'
    New-TestCase Special Packaging release Packaging 'tools/Packaging/* tools/Build/Build.ps1 tools/Verification/Test-ModPackage.ps1 src/tests/Packaging/* src/Mods/*/Package/*' '包修复、异常与发布资源原件' $both
    New-TestCase Special Packaging experience Resources 'tools/Verification/Test-ExperiencePackage.ps1 src/resource/Terrias/*/Card/*.csv src/resource/Terrias/*/EnchTag/*' '卡包、文本、火漆、立绘及共用程序集' $both
    New-TestCase Special Terrias.Resources live2d Resources 'src/resource/Terrias/*Live2D/* tools/Build/WunaPortrait/* tools/Verification/Test-WunaPortrait.py tools/Verification/WunaSeams.py src/Mods/Terrias/Presentation/WunaPortrait.cs' '乌娜待机曲线、网格翻折、分层归属、接缝与视线' Terrias
    $common='src/resource/UnityProject/Assets/Core/GUI/Common* src/resource/UnityProject/Assets/Core/GUI/DetailLayout.cs* src/resource/UnityProject/Assets/Core/GUI/ToolCardSurface.cs* src/resource/UnityProject/Assets/Core/GUI/StudioLayout.cs* src/resource/UnityProject/Assets/Core/GUI/DiagramPaletteStyle.cs* src/resource/UnityProject/Assets/Editor/GUI* src/resource/UnityProject/Assets/Preview/Components* src/resource/Core/GUI/Manifests/Common.json src/resource/Core/GUI/Bundles/core-common.bundle src/Core/GUI/Rendering/CommonBindings.g.cs'
    $common+=' src/resource/Core/GUI/Masters/Common/ArtSheet.json src/resource/Core/GUI/Sources/Common/*.png'
    $common+=' src/resource/UnityProject/Assets/Core/GUI/Detail*.cs* src/resource/Core/GUI/Masters/DetailWindows/ArtSheet.json src/resource/Core/GUI/Sources/DetailWindows/*.png'
    $common+=' src/resource/Core/GUI/Masters/ToolCards/ArtSheet.json src/resource/Core/GUI/Sources/ToolCards/*.png src/resource/AuraTools/GUI/Sources/ToolCards/*.png src/resource/UnityProject/Assets/AuraTools/GUI/Icons/*.png* src/Mods/AuraTools/Presentation/BundledGuiIcons.cs'
    $common+=' src/resource/Core/GUI/Masters/CardDisplay/Components.json src/resource/Core/GUI/Sources/CardDisplay/*.png src/resource/UnityProject/Assets/Core/GUI/CardDisplay.cs*'
    New-TestCase Special Core.GUI components Resources "$common src/Core/Content/Catalog/ContentCatalog.cs src/Mods/*/Package/Product.json src/tests/Core/Presentation/ComponentPackage.ps1" '通用组件命名、槽位、绑定与双包原件' $both
    New-TestCase Special Core.Resources unity-resources GUI 'src/Core/Presentation/Media/Resources/* src/resource/UnityProject/Assets/Editor/MediaResourceChecks.cs* tools/Build/Build-Gui.ps1' 'Unity 编辑器加载当前 Core 验证纹理采样、共享与销毁' '' Editor
    New-TestCase Special Core.GUI unity-components GUI "$common tools/Build/Build-Gui.ps1 src/resource/UnityProject/ProjectSettings/* src/resource/UnityProject/Packages/*" 'Unity 重载通用组件并检查展示场景与生成件' '' Editor
    New-TestCase Special Core.Content host-reference Contract 'src/Core/Hosting/ReviewedHost.cs tools/Build/Read-GameCode.ps1 tools/Build/Read-GameAssets.ps1 tools/Build/Save-GameObjects.ps1 src/resource/UnityProject/Assets/Preview/HostReference.cs*' '核对本机游戏输入与已导出的源码、IL、资源及序列化索引'
    New-TestCase Special Core.GUI unity GUI 'src/resource/UnityProject/Assets/Preview/* src/resource/UnityProject/Assets/*Library* src/resource/UnityProject/Assets/Editor/Archive* src/resource/UnityProject/Assets/Editor/ComponentGallery* src/resource/UnityProject/Assets/Editor/*Book* src/resource/UnityProject/ProjectSettings/* src/resource/UnityProject/Packages/* src/resource/Core/GUI/Bundles/librarysearch.bundle tools/Build/Build-Gui.ps1' 'Unity 编辑器重新加载书卷组件和资源' '' Editor
    New-TestCase Manual Integration.GUI game-ui GUI 'src/Core/Presentation/* src/Core/GUI/* src/Mods/*/Presentation/* src/Mods/AuraTools/Tools/Settings/* src/Mods/Terrias/Companions/SpiritMap.cs src/resource/Terrias/*Live2D/*' '实机首屏、遮挡、焦点与返回' '' '' '需游戏实机确认'
    New-TestCase Manual Integration.Performance frame-time Performance 'src/Core/Hosting/* src/Core/Presentation/* src/Core/Combat/*Native* src/tests/Performance/*' '原生、单装、双装的冷启动与反复进入' '' '' '需同场景帧耗时记录'
    New-TestCase Manual Integration.Networking game-room Integration 'src/Core/Networking/* src/Core/Combat/Careers/*Trade*' '真实房间内掉线、重连、双方实值' '' '' '需双端实机确认'
}
