using System.Windows;
using System.Windows.Controls;

namespace AuraFoundationTrainer.ControlCenter;

internal sealed class TrainerWorkflow
{
    internal readonly StackPanel[] Panels = new StackPanel[6];
    internal readonly ScrollViewer[] Scrolls = new ScrollViewer[6];
    internal StackPanel Data => Panels[0];
    internal StackPanel Subjects => Panels[1];
    internal StackPanel Learning => Panels[2];
    internal StackPanel Plan => Panels[3];
    internal StackPanel Resources => Panels[4];
    internal StackPanel Review => Panels[5];
    internal StackPanel Footer { get; } = new();
    internal UIElement View { get; }
    internal ListBox Navigation { get; }

    internal TrainerWorkflow()
    {
        var root = new DockPanel();
        DockPanel.SetDock(Footer, Dock.Bottom);
        root.Children.Add(Footer);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(174) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var navigation = Navigation = new ListBox { Margin = new Thickness(0, 0, 16, 0), Background = TrainerTheme.Surface };
        var content = new Grid();
        Grid.SetColumn(content, 1);
        body.Children.Add(navigation);
        body.Children.Add(content);
        string[] titles = { "数据来源", "训练对象", "模型与学习", "训练计划", "效率与资源", "评估与发布" };
        string[] descriptions =
        {
            "导入游戏导出的基础数据，检查版本、来源和训练支持范围。",
            "选择本次训练的角色、使魔和奖励卡包。缺少机制支持的内容会在数据来源中说明。",
            "设置模型结构与学习方法。这些参数会固定到本次任务，修改用于下次启动。",
            "安排课程、样本规模和复现种子；续训与开始操作固定在下方。",
            "根据机器和可用时间选择并发、计算后端与内存预算。自动配置和手动上限会随任务保存。",
            "设置验证与发布标准，查看上次结果或选择检查点。训练损失不代表实战效果。"
        };
        for (var i = 0; i < Panels.Length; i++)
        {
            navigation.Items.Add(new ListBoxItem
            {
                Content = $"{i + 1}  {titles[i]}", Padding = new Thickness(12, 16, 8, 16),
                Foreground = TrainerTheme.Text
            });
            var panel = new StackPanel { Margin = new Thickness(4, 0, 16, 16), MaxWidth = 940 };
            panel.Children.Add(new TextBlock
            {
                Text = titles[i], FontSize = 22, FontWeight = FontWeights.SemiBold,
                Foreground = TrainerTheme.Text, Margin = new Thickness(0, 0, 0, 10)
            });
            panel.Children.Add(new TextBlock
            {
                Text = descriptions[i], TextWrapping = TextWrapping.Wrap, Foreground = TrainerTheme.Muted,
                Margin = new Thickness(0, 0, 0, 18)
            });
            Panels[i] = panel;
            Scrolls[i] = new ScrollViewer
            {
                Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            content.Children.Add(Scrolls[i]);
        }
        navigation.SelectionChanged += (_, _) =>
        {
            for (var i = 0; i < Scrolls.Length; i++)
                Scrolls[i].Visibility = i == navigation.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        };
        navigation.SelectedIndex = 0;
        root.Children.Add(body);
        View = root;
    }

    internal Panel Field(string key) => Panels[TrainerWorkflowFields.Section(key)];
}
