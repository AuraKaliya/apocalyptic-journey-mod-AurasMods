using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;

internal static class Program
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] args)
    {
        var repo = Path.GetFullPath(args[0]);
        var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        var fixture = Path.Combine(output, "fixture-data");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var errors = new List<string>();
        var captures = new List<object>();
        object? importedChoices = null;
        app.Startup += async (_, _) =>
        {
            Window? window = null;
            try
            {
                var type = Assembly.Load("AuraFoundationTrainer.ControlCenter").GetType("AuraFoundationTrainer.ControlCenter.MainWindow", true)!;
                Window Open()
                {
                    var value = (Window)Activator.CreateInstance(type, Members, null,
                        new object[] { new[] { "--mod-root", Path.Combine(repo, "AuraToolsExp"), "--data-root", fixture } }, null)!;
                    value.WindowStartupLocation = WindowStartupLocation.Manual;
                    value.Left = -18000; value.Top = -18000;
                    value.ShowActivated = false; value.ShowInTaskbar = false;
                    value.Show();
                    return value;
                }
                window = Open();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (args.Length > 2)
                {
                    type.GetMethod("ImportTrainingDataFile", Members)!.Invoke(window, new object[] { Path.GetFullPath(args[2]) });
                    var catalog = type.GetField("gameSubjectCatalog", Members)!.GetValue(window)!;
                    int Count(string property) => ((System.Collections.IList)catalog.GetType().GetProperty(property)!.GetValue(catalog)!).Count;
                    if (Count("Roles") == 0 || Count("Familiars") == 0 || Count("CardPacks") == 0)
                        throw new InvalidOperationException("The real-game fixture did not produce usable training choices.");
                    importedChoices = new { roles = Count("Roles"), familiars = Count("Familiars"), cardPacks = Count("CardPacks") };
                    var importedSettings = type.GetField("settings", Members)!.GetValue(window)!;
                    var stored = (string)importedSettings.GetType().GetProperty("TrainingDataPath")!.GetValue(importedSettings)!;
                    var bytes = File.ReadAllBytes(stored);
                    try
                    {
                        File.AppendAllText(stored, "\n");
                        try
                        {
                            type.GetMethod("ValidateTrainingDataSelection", Members)!.Invoke(window, null);
                            throw new InvalidOperationException("Changed data snapshot was accepted.");
                        }
                        catch (TargetInvocationException error) when (error.InnerException?.Message.Contains("基础数据已变化") == true) { }
                    }
                    finally
                    {
                        File.WriteAllBytes(stored, bytes);
                        type.GetMethod("LoadTrainingData", Members)!.Invoke(window, null);
                        type.GetMethod("ApplyGameSubjectToUi", Members)!.Invoke(window, null);
                    }
                }
                var workflow = type.GetField("workflow", Members)!.GetValue(window)!;
                var scrolls = (ScrollViewer[])workflow.GetType().GetField("Scrolls", Members)!.GetValue(workflow)!;
                var navigation = (ListBox)workflow.GetType().GetProperty("Navigation", Members)!.GetValue(workflow)!;
                if (scrolls.Length != 6) throw new InvalidOperationException("Expected six workflow sections.");
                foreach (var size in new[] { (1280d, 900d), (960d, 720d) })
                {
                    window.Width = size.Item1; window.Height = size.Item2;
                    for (var index = 0; index < scrolls.Length; index++)
                    {
                        navigation.SelectedIndex = index;
                        window.UpdateLayout();
                        await Dispatcher.Yield(DispatcherPriority.Render);
                        var content = (FrameworkElement)window.Content;
                        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(content);
                        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        var file = Path.Combine(output, $"workflow-{index + 1}-{size.Item1:0}x{size.Item2:0}.png");
                        using (var stream = File.Create(file)) encoder.Save(stream);
                        captures.Add(new { section = index + 1, width = size.Item1, height = size.Item2, file, contentWidth = scrolls[index].ViewportWidth });
                    }
                }
                var mode = (ComboBox)type.GetField("resourceMode", Members)!.GetValue(window)!;
                var inputs = (Dictionary<string, TextBox>)type.GetField("inputs", Members)!.GetValue(window)!;
                mode.SelectedIndex = 1;
                inputs["MaximumDegreeOfParallelism"].Text = "2";
                inputs["ModelTrainingParallelism"].Text = "1";
                type.GetMethod("PullSettingsFromUi", Members)!.Invoke(window, null);
                CheckBudget(type, window);
                window.Close();
                window = Open();
                CheckBudget(type, window);
                window.Close(); window = null;
            }
            catch (Exception error) { errors.Add(error.ToString()); }
            finally
            {
                if (window != null) { try { window.Close(); } catch (Exception error) { errors.Add(error.ToString()); } }
                File.WriteAllText(Path.Combine(output, "report.json"), JsonConvert.SerializeObject(new
                {
                    success = errors.Count == 0, evidence = "Production WPF UI rendered offscreen; isolated settings; no training started",
                    captures, resourceChoiceRoundTrip = errors.Count == 0,
                    gameExportImport = args.Length > 2 && errors.Count == 0, changedSnapshotRejected = args.Length > 2 && errors.Count == 0,
                    importedChoices, errors
                }, Formatting.Indented));
                app.Shutdown(errors.Count == 0 ? 0 : 1);
            }
        };
        var exit = app.Run();
        Console.WriteLine($"Trainer UI: {captures.Count} captures; {errors.Count} errors. {Path.Combine(output, "report.json")}");
        foreach (var error in errors) Console.WriteLine(error);
        return exit;
    }

    private static void CheckBudget(Type type, Window window)
    {
        var settings = type.GetField("settings", Members)!.GetValue(window)!;
        var parameters = settings.GetType().GetProperty("Parameters")!.GetValue(settings)!;
        var parameterType = parameters.GetType();
        if ((string)parameterType.GetProperty("ParallelismProfile")!.GetValue(parameters)! != "custom"
            || (int)parameterType.GetProperty("MaximumDegreeOfParallelism")!.GetValue(parameters)! != 2
            || (int)parameterType.GetProperty("ModelTrainingParallelism")!.GetValue(parameters)! != 1)
            throw new InvalidOperationException("User resource choices were overwritten.");
    }
}
