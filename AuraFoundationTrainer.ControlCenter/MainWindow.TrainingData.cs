using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AuraCombatSimulation.Shared;
using AuraCombatAi.Shared;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraFoundationTrainer.ControlCenter;

internal sealed partial class MainWindow
{
    private TrainerWorkflow workflow = null!;
    private CombatTrainingDataCatalog? importedTrainingData;
    private string trainingDataError = "";
    private TextBlock trainingDataStatus = null!;
    private TextBox trainingDataDetails = null!;
    private ComboBox resourceMode = null!;

    private void BuildResourceBudgetControls(Panel panel)
    {
        var row = NewRow();
        row.Children.Add(Label("资源配置", 240));
        resourceMode = new ComboBox
        {
            Width = 180, Height = 30, ItemsSource = new[] { "自动", "手动上限" }, SelectedIndex = 0
        };
        row.Children.Add(resourceMode);
        panel.Children.Add(row);
        AddNumber(panel, "MaximumDegreeOfParallelism", "冒险并发上限（手动）", 1, CombatFoundationParallelismProtocol.MaximumSupportedParallelism);
        AddNumber(panel, "ModelTrainingParallelism", "模型学习 CPU 并行度", 1, CombatFoundationParallelismProtocol.MaximumSupportedParallelism);
        AddToggle(panel, "EnableMemoryCapacityParallelism", "根据可用内存收缩并发");
        resourceMode.SelectionChanged += (_, _) => inputs["MaximumDegreeOfParallelism"].IsEnabled = resourceMode.SelectedIndex == 1;
        inputs["MaximumDegreeOfParallelism"].IsEnabled = false;
        Hint(panel, $"本机逻辑处理器 {Environment.ProcessorCount}。参数修改用于下次启动；当前任务使用已保存的任务快照。");
    }

    private void ReadResourceBudget(CombatFoundationTrainingParameters parameters)
    {
        parameters.ParallelismProfile = resourceMode.SelectedIndex == 0
            ? CombatFoundationExecutionProfileNames.Auto : CombatFoundationExecutionProfileNames.Custom;
        parameters.MaximumDegreeOfParallelism = resourceMode.SelectedIndex == 0
            ? 0 : Int("MaximumDegreeOfParallelism");
        parameters.ModelTrainingParallelism = Int("ModelTrainingParallelism");
        parameters.EnableMemoryCapacityParallelism = Toggle("EnableMemoryCapacityParallelism");
    }

    private void ApplyResourceBudget(CombatFoundationTrainingParameters parameters)
    {
        resourceMode.SelectedIndex = parameters.ParallelismProfile == CombatFoundationExecutionProfileNames.Auto ? 0 : 1;
        Set("MaximumDegreeOfParallelism", Math.Max(1, parameters.MaximumDegreeOfParallelism));
        Set("ModelTrainingParallelism", parameters.ModelTrainingParallelism);
        SetToggle("EnableMemoryCapacityParallelism", parameters.EnableMemoryCapacityParallelism);
    }

    private void BuildTrainingDataControls(Panel panel)
    {
        panel.Children.Add(Section("游戏基础数据"));
        var actions = NewRow();
        actions.Children.Add(ActionButton("导入游戏数据", ImportTrainingData, TrainerButtonTone.Primary));
        actions.Children.Add(ActionButton("使用随包目录", () =>
        {
            if (IsWorkerRunning()) { MessageBox.Show(this, "请在当前任务结束后切换数据来源。"); return; }
            try { CommitTrainingData("", ""); LoadTrainingData(); ApplyGameSubjectToUi(); }
            catch (Exception error) { MessageBox.Show(this, error.Message, "数据来源未更改"); }
        }));
        panel.Children.Add(actions);
        trainingDataStatus = Hint(panel, "");
        trainingDataDetails = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 120, MaxHeight = 260, Margin = new Thickness(0, 8, 0, 12)
        };
        panel.Children.Add(trainingDataDetails);
    }

    private static (CombatTrainingDataSnapshot Snapshot, string Hash, string Json) ReadTrainingData(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length < 2 || file.Length > 64L * 1024 * 1024)
            throw new InvalidDataException("基础数据不存在或超过 64 MiB。");
        var bytes = File.ReadAllBytes(path);
        var json = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var document = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        var snapshot = document.ToObject<CombatTrainingDataSnapshot>() ?? throw new InvalidDataException("基础数据为空。");
        return (snapshot, Convert.ToHexString(SHA256.HashData(bytes)), json);
    }

    private void ImportTrainingData()
    {
        if (IsWorkerRunning()) { MessageBox.Show(this, "请在当前任务结束后切换数据来源。"); return; }
        var picker = new OpenFileDialog { Filter = "游戏基础数据|*.json", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            ImportTrainingDataFile(picker.FileName);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "无法导入基础数据", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportTrainingDataFile(string path)
    {
            if (IsWorkerRunning()) throw new InvalidOperationException("请在当前任务结束后切换数据来源。");
            var input = ReadTrainingData(path);
            var parsed = CombatTrainingDataCatalog.Build(input.Snapshot, LoadGameSubjectCatalog(settings.ModRoot));
            var directory = Path.Combine(Path.GetDirectoryName(SettingsPath(settings.DataRoot))!, "training-inputs");
            Directory.CreateDirectory(directory);
            var stored = Path.Combine(directory, input.Hash + ".json");
            // Keep the exact imported bytes so the receipt and subsequent hash verification agree.
            if (!File.Exists(stored)) File.Copy(path, stored);
            if (!ReadTrainingData(stored).Hash.Equals(input.Hash, StringComparison.Ordinal))
                throw new InvalidDataException("数据副本校验失败，未替换当前配置。");
            CommitTrainingData(stored, input.Hash);
            importedTrainingData = parsed;
            trainingDataError = "";
            gameSubjectCatalog = parsed.Catalog;
            gameSubjectCatalog.ResolveReferences(settings.GameSubject);
            ApplyGameSubjectToUi();
            RefreshTrainingDataStatus();
    }

    private void CommitTrainingData(string path, string hash)
    {
        var previousPath = settings.TrainingDataPath;
        var previousHash = settings.TrainingDataSha256;
        settings.TrainingDataPath = path;
        settings.TrainingDataSha256 = hash;
        try { SaveSettings(throwOnError: true); }
        catch
        {
            settings.TrainingDataPath = previousPath;
            settings.TrainingDataSha256 = previousHash;
            throw;
        }
    }

    private void LoadTrainingData()
    {
        importedTrainingData = null;
        trainingDataError = "";
        gameSubjectCatalog = LoadGameSubjectCatalog(settings.ModRoot);
        if (!string.IsNullOrWhiteSpace(settings.TrainingDataPath))
        {
            try
            {
                var input = ReadTrainingData(settings.TrainingDataPath);
                if (!input.Hash.Equals(settings.TrainingDataSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("基础数据已变化，请重新导入以建立新的任务快照。");
                importedTrainingData = CombatTrainingDataCatalog.Build(input.Snapshot, gameSubjectCatalog);
                gameSubjectCatalog = importedTrainingData.Catalog;
            }
            catch (Exception error)
            {
                trainingDataError = error.Message;
                gameSubjectCatalog = new CombatGameSubjectCatalog();
            }
        }
        RefreshTrainingDataStatus();
    }

    private void RefreshTrainingDataStatus()
    {
        if (trainingDataStatus == null) return;
        trainingDataStatus.Text = trainingDataError.Length > 0 ? trainingDataError
            : importedTrainingData == null ? "当前使用随包训练目录；可导入游戏数据以更新候选范围。"
            : $"游戏 {gameSubjectCatalog.GameBuild} · 可训练角色 {gameSubjectCatalog.Roles.Count} · 使魔 {gameSubjectCatalog.Familiars.Count} · 卡包 {gameSubjectCatalog.CardPacks.Count}";
        trainingDataStatus.Foreground = trainingDataError.Length > 0 ? TrainerTheme.Warning : TrainerTheme.Text;
        trainingDataDetails.Text = importedTrainingData == null ? ""
            : string.Join(Environment.NewLine, importedTrainingData.Candidates.Select(item =>
                $"{(item.Supported ? "可选" : "待支持")} · {item.DisplayName} · {KindName(item.Kind)} · {OwnerName(item.OwnerModId)}\n{item.Reason}"));
        trainingDataDetails.Visibility = importedTrainingData == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ValidateTrainingDataSelection()
    {
        // Re-read at job creation; a changed or deleted snapshot must never silently use bundled data.
        LoadTrainingData();
        if (trainingDataError.Length > 0) throw new InvalidOperationException(trainingDataError);
        importedTrainingData?.ValidateSelection(settings.GameSubject);
        gameSubjectCatalog.ResolveReferences(settings.GameSubject);
    }

    private static string KindName(string kind) => kind switch
        { "Career" => "角色", "Partner" => "使魔", "CardPack" => "卡包", _ => kind };

    private static string OwnerName(string owner) => owner == "BaseGame" || owner == "Witch"
        ? "游戏本体" : string.IsNullOrWhiteSpace(owner) ? "来源未提供" : owner;
}
