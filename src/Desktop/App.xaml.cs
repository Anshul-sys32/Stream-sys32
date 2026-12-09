using System.Windows;
namespace StreamSys32.Desktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args.Length==2&&e.Args[0]=="--apply-update")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Shutdown(WindowsUpdater.Apply(e.Args[1]));
            return;
        }
        var window=new MainWindow();
        MainWindow=window;
        if(e.Args.Length==3&&e.Args[0]=="--update-ready"&&int.TryParse(e.Args[2],out int helperPid))
        {
            window.ContentRendered+=Ready;
            void Ready(object? sender,EventArgs args)
            {
                window.ContentRendered-=Ready;
                try{WindowsUpdater.Acknowledge(e.Args[1],helperPid);}
                catch{Shutdown(1);}
            }
        }
        else _=Task.Run(WindowsUpdater.CleanupCompleted);
        window.Show();
    }
}
