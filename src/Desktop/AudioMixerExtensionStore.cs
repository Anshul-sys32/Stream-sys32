using System.IO;
using System.Text.Json;

namespace StreamSys32.Desktop;

// Missing state represents migration of the existing built-in mixer, not a new download.
// An uninstall tombstone prevents application upgrades from silently reinstalling it.
internal sealed record AudioMixerExtensionState(int Version=1,bool Installed=true,int GameGainDb=0,int MicGainDb=0,bool ShowInLiveControls=true)
{
    internal static AudioMixerExtensionState Defaults=>new();
    internal static AudioMixerExtensionState Uninstalled=>new(1,false,0,0,false);
}

internal static class AudioMixerExtensionStore
{
    private static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","audio-mixer");
    private static string Settings(string? root)=>Path.Combine(root??Root,"settings.json");
    private static void Validate(AudioMixerExtensionState p)
    {
        if(p.Version!=1||p.GameGainDb is < -30 or >20||p.MicGainDb is < -30 or >20)
            throw new InvalidDataException("Unsupported audio mixer settings.");
    }
    internal static AudioMixerExtensionState Load(string? root=null)
    {
        string path=Settings(root);
        if(!File.Exists(path))return AudioMixerExtensionState.Defaults;
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <2 or >8192)throw new InvalidDataException("Invalid audio mixer preferences.");
        var state=JsonSerializer.Deserialize<AudioMixerExtensionState>(input)??throw new InvalidDataException("Invalid audio mixer preferences.");
        Validate(state);return state.Installed?state:AudioMixerExtensionState.Uninstalled;
    }
    internal static void Save(AudioMixerExtensionState p,string? root=null)
    {
        Validate(p);
        string directory=root??Root;
        Directory.CreateDirectory(directory);
        string temp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(p));
            File.Move(temp,Settings(root),true);
        }
        finally{try{File.Delete(temp);}catch{}}
    }
}
