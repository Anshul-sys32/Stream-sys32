using System.Windows;
using System.Windows.Controls;
namespace StreamSys32.Desktop;
public partial class App : Application
{
    // The installer and uninstaller must not replace files while any app or staged updater is alive.
    private System.Threading.Mutex? installerGuard;
    protected override void OnExit(ExitEventArgs e)
    {
        installerGuard?.Dispose();
        base.OnExit(e);
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        installerGuard=new System.Threading.Mutex(false,@"Local\Stream-sys32-InstallerGuard");
        if(e.Args.Length==2&&e.Args[0]=="--verify-cef-reuse")
        {
            try{Shutdown(CefBrowserRuntime.ReuseSaved(e.Args[1],System.IO.Path.Combine(AppContext.BaseDirectory,"cef-client"))?0:1);}
            catch{Shutdown(1);}
            return;
        }
        if(e.Args.Length==1&&e.Args[0]=="--verify-studio-layout")
        {
            try{var test=new MainWindow();test.VerifyStudioWorkspace();test.Close();Shutdown(0);}
            catch(Exception error){try{System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ss32-studio-layout-error.txt"),error.ToString());}catch{}Shutdown(1);}
            return;
        }
        if(e.Args.Length==1&&e.Args[0]=="--verify-package")
        {
            try
            {
                var root=AppContext.BaseDirectory;
                WindowsUpdater.ValidateStage(root,WindowsUpdater.CurrentVersion);
                if(StreamSys32.Studio.WindowsUpdatePackage.ReadManifest(root).Any(f=>!System.IO.File.Exists(StreamSys32.Studio.WindowsUpdatePackage.Resolve(root,f))))throw new System.IO.IOException();
                Shutdown(0);
            }
            catch{Shutdown(1);}
            return;
        }
        if(e.Args.Length==2&&e.Args[0]=="--apply-update")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var status=new TextBlock{Text="Preparing update…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
            var panel=new StackPanel{Margin=new Thickness(20)};
            panel.Children.Add(new TextBlock{Text="Updating Stream-sys32",FontSize=22,FontWeight=FontWeights.SemiBold});
            panel.Children.Add(status);
            panel.Children.Add(new ProgressBar{Height=8,IsIndeterminate=true});
            panel.Children.Add(new TextBlock{Text="Please do not close the installer while application files are being replaced.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)});
            var installer=new Window{Title="Stream-sys32 update",Width=440,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,Content=panel};
            bool finished=false;
            installer.Closing+=(_,args)=>{if(!finished)args.Cancel=true;};
            installer.Loaded+=async (_,_) =>
            {
                int result=1;
                try{result=await Task.Run(()=>WindowsUpdater.Apply(e.Args[1],message=>Dispatcher.BeginInvoke(new Action(()=>status.Text=message))));}
                finally{finished=true;Shutdown(result);}
            };
            installer.Show();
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
                try{WindowsUpdater.Acknowledge(e.Args[1],helperPid);InstallerRegistration.RefreshVersion();}
                catch{Shutdown(1);}
            }
        }
        else{InstallerRegistration.RefreshVersion();_=Task.Run(WindowsUpdater.CleanupCompleted);}
        if(e.Args.Length==1&&e.Args[0]=="--installer-first-run")
        {
            window.ContentRendered+=FirstRun;
            async void FirstRun(object? sender,EventArgs args)
            {
                window.ContentRendered-=FirstRun;
                await window.PrepareInstallerMediaAsync();
            }
        }
        window.Show();
    }
}
