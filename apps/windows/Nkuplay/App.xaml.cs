using Microsoft.UI.Xaml;

namespace Nkuplay;

public partial class App : Application
{
    private MainWindow? window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new MainWindow();
        window.Activate();
        // “打开方式”和命令行：`Nkuplay.exe 视频文件` 启动后直接播放它。
        var files = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToList();
        if (files.Count > 0)
        {
            window.Open(Path.GetFullPath(files[0]));
        }
    }
}
