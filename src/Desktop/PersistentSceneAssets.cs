using System.IO;
using System.Security.Cryptography;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

// Persistent, content-addressed copies of user-selected media. Never delete the originals.
internal sealed class PersistentSceneAssets
{
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","scene-assets");
    internal bool Incomplete{get;private set;}
    private readonly Dictionary<string,string> copied=new(StringComparer.OrdinalIgnoreCase);
    internal string? Image(string? path,LayoutSource kind=LayoutSource.Image)
        =>Copy(path,p=>{LayoutMedia.Preview(p,kind);});
    internal string? Sound(string? path)
        =>Copy(path,p=>{using var test=SceneTransitionCue.Load(p,false,50);});
    private string? Copy(string? path,Action<string> validate)
    {
        if(path==null)return null;
        if(copied.TryGetValue(path,out var existing))return existing;
        string? temp=null;
        try
        {
            string full=Path.GetFullPath(path);
            if(!Path.IsPathFullyQualified(path)||full.StartsWith(@"\\",StringComparison.Ordinal)||full.Length>1024)
                throw new IOException();
            // Existing managed media need not be decoded again on each settings edit.
            if(full.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(full))
                return copied[path]=full;
            Directory.CreateDirectory(Root);
            string extension=Path.GetExtension(full).ToLowerInvariant();
            if(extension is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".wav"))throw new IOException();
            // Copy from a single handle, then validate and hash the exact bytes being persisted.
            temp=Path.Combine(Root,Guid.NewGuid().ToString("N")+extension);
            using(var input=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(input.Length is <8 or >LayoutMedia.MaxBytes)throw new IOException();
                using var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                input.CopyTo(output);
            }
            validate(temp);
            string hash;
            using(var input=File.OpenRead(temp))hash=Convert.ToHexString(SHA256.HashData(input));
            var folder=Path.Combine(Root,hash);
            Directory.CreateDirectory(folder);
            // Retain a readable filename in the scene editor.
            var target=Path.Combine(folder,Path.GetFileName(full));
            if(!File.Exists(target))File.Move(temp,target);
            return copied[path]=target;
        }
        catch
        {
            // Missing legacy assets must not erase or replace the existing scene configuration.
            Incomplete=true;return path;
        }
        finally{if(temp!=null)try{File.Delete(temp);}catch{}}
    }
    internal SceneLayouts Layouts(SceneLayouts layouts)
    {
        SceneLayout Rewrite(SceneLayout layout)=>layout with {Layers=layout.Layers.Select(layer=>
        {
            if(layer.Source is LayoutSource.Image or LayoutSource.Gif)return layer with {Path=Image(layer.Path,layer.Source)};
            if(layer.ImageBinding is {} b)
                return layer with {ImageBinding=b with {Assets=b.Assets.ToDictionary(kv=>kv.Key,kv=>Image(kv.Value)??kv.Value,StringComparer.Ordinal)}};
            return layer;
        }).ToArray()};
        return layouts with {Horizontal=Rewrite(layouts.Horizontal),Vertical=Rewrite(layouts.Vertical)};
    }
}
