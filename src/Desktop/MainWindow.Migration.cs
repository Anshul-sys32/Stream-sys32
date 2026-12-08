using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private static string ReadMigrationFile(string path)
    {
        if(new FileInfo(path).Length>1_048_576) throw new ArgumentException("Export exceeds the 1 MiB migration limit.");
        return File.ReadAllText(path);
    }
    private StreamingProfile MigrationBaseline()
    {
        int bitrate=int.TryParse(Bitrate.Text,out var b)&&b is >=500 and <=25000?b:4500;
        int fps=int.TryParse(FpsValue.Text,out int f)&&ExperimentalCapture.ValidOutputFps(f)?f:60;
        return new StreamingProfile(1,"desktop",ComboText(Encoder),bitrate,fps,AudioDevice.Text.Trim(),Array.Empty<ProfileOutput>());
    }
    private void ImportObsProfile(object sender,RoutedEventArgs e)
    {
        if(session is not null) return;
        var picker=new OpenFileDialog { Title="Choose exported OBS basic.ini", Filter="OBS profile (basic.ini)|basic.ini|INI files (*.ini)|*.ini" };
        if(picker.ShowDialog(this)!=true) return;
        try
        {
            var folder=Path.GetDirectoryName(picker.FileName)!;
            string? Optional(string filename)
            {
                var path=Path.Combine(folder,filename);
                return File.Exists(path)?ReadMigrationFile(path):null;
            }
            ShowMigration(ExternalProfile.Obs(ReadMigrationFile(picker.FileName),Optional("service.json"),Optional("streamEncoder.json"),MigrationBaseline()));
        }
        catch { MessageBox.Show(this,"Could not read a supported OBS profile. Select basic.ini inside an exported profile directory. Original files and current settings were not changed.","Import OBS profile"); }
    }
    private void ImportMeldSession(object sender,RoutedEventArgs e)
    {
        if(session is not null) return;
        var picker=new OpenFileDialog {Title="Choose exported Meld session",Filter="Meld session (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true) return;
        try { ShowMigration(ExternalProfile.Meld(ReadMigrationFile(picker.FileName),MigrationBaseline())); }
        catch { MessageBox.Show(this,"This Meld export does not contain recognizable supported settings, or is too large. No changes were applied. Only compatible native settings can be imported; scene rendering is not available yet.","Import Meld session"); }
    }
    private void ShowMigration(MigrationPlan plan)
    {
        var profile=plan.Profile;
        string summary=$"{plan.Source}\n\nPlanned video bitrate: {profile.BitrateKbps} kbps\nFrame rate: {profile.Fps} fps\nEncoder: {profile.Encoder}\nNew destination rows: {profile.Outputs.Count} (disabled until reviewed)\n\n";
        summary+=string.Join("\n\n",plan.Notes);
        summary+="\n\nApply supported quality settings and append imported destinations? Stream-sys32 will capture independently. Existing destinations, credentials and network settings will remain unchanged.";
        if(MessageBox.Show(this,summary,"Review profile migration",MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes) return;
        if(rows.Count+profile.Outputs.Count>16)
        {
            MessageBox.Show(this,"Remove unused destinations first. Migration would exceed the 16-output limit.","Profile migration");
            return;
        }
        for(int i=0;i<Encoder.Items.Count;i++)
            if((Encoder.Items[i] as ComboBoxItem)?.Content?.ToString()==profile.Encoder) Encoder.SelectedIndex=i;
        Bitrate.Text=profile.BitrateKbps.ToString();
        FpsValue.Text=profile.Fps.ToString();
        foreach(var output in profile.Outputs)
        {
            AddRow(output.Label,output.Server);
            var row=rows[^1];
            row.Format.SelectedIndex=output.Vertical?1:0;
            row.Enabled.IsChecked=false;
        }
        Log("External profile migration applied. Imported outputs are disabled until reviewed; source files unchanged.");
        MessageBox.Show(this,"Supported settings imported. Review new destinations, enter stream keys and enable the ones you want. Use Export profile to save a portable Stream-sys32 profile.","Profile migration");
    }
}
