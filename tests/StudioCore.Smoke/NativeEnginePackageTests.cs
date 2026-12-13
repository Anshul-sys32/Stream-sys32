using System.Text.Json;
using System.IO.Compression;
using StreamSys32.Desktop;

internal static class NativeEnginePackageTests
{
    internal static void Run()
    {
        var versions=new[]{"0.1.0","0.1.1","0.1.2","0.1.3","0.1.4","0.2.0","0.2.1","0.2.2","0.2.3","0.2.4","0.2.5","0.2.6","0.2.7","0.2.8"};
        var codes=new[]{100,101,102,103,104,200,201,202,203,204,205,206,207,208};
        var hash=new string('a',64);
        byte[] Manifest(string version,string checksum,int abi=1,string architecture="win-x64")=>
            JsonSerializer.SerializeToUtf8Bytes(new{id="sys32.native-engine",version,abi,architecture,dll="SYS32.NativeEngine.dll",sha256=checksum});
        for(int i=0;i<versions.Length;i++)
        {
            var parsed=NativeEngineExtension.Manifest(Manifest(versions[i],hash));
            if(parsed.Version!=versions[i]||parsed.Hash!=hash||NativeEngineExtension.VersionCode(versions[i])!=codes[i])
                throw new Exception("Native engine package and DLL version policy mismatch.");
        }
        foreach(var invalid in new[]{Manifest("0.2.8",hash),Manifest("0.2.3","bad"),Manifest("0.2.3",hash,2),Manifest("0.2.3",hash,1,"win-arm64")})
        {
            try{NativeEngineExtension.Manifest(invalid);throw new Exception("Invalid native manifest accepted.");}
            catch(InvalidDataException){}
        }
        if(NativeEngineExtension.VersionCode("0.2.9")!=-1)throw new Exception("Unknown ABI version accepted.");
        CheckArchiveEntries();
        Console.WriteLine("Native engine package compatibility tests passed (0.2.8 / ABI 1 / version 208).");
    }

    private static void CheckArchiveEntries()
    {
        const string dll="SYS32.NativeEngine.dll", manifest="manifest.json", notice="THIRD_PARTY_NOTICES.md", amf="AMF-LICENSE.txt";
        void Check(bool valid,params (string Name,int Size)[] entries)
        {
            using var stream=new MemoryStream();
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                foreach(var entry in entries)
                {
                    using var output=zip.CreateEntry(entry.Name).Open();
                    output.Write(new byte[entry.Size]);
                }
            stream.Position=0;
            using var read=new ZipArchive(stream,ZipArchiveMode.Read,true);
            try{NativeEngineExtension.ValidateArchiveEntries(read);}
            catch(InvalidDataException) when(!valid){return;}
            if(!valid)throw new Exception("Invalid native ZIP entry list accepted.");
        }
        Check(true,(dll,1),(manifest,1));
        Check(true,(dll,1),(manifest,1),(notice,1));
        Check(true,(dll,1),(manifest,1),(notice,1),(amf,1));
        Check(false,(dll,1),(manifest,1),(notice,1),(amf,65537));
        Check(false,(dll,1),(manifest,1),(amf,0));
        Check(false,(dll,1),(manifest,1),("amf-license.txt",1));
        Check(false,(dll,1),(manifest,1),(amf,1),(amf,1));
        Check(false,(dll,1),(manifest,1),("nested/AMF-LICENSE.txt",1));
        Check(false,(dll,1),(manifest,1),("../AMF-LICENSE.txt",1));
        Check(false,(dll,1),(manifest,1),("amfrt64.dll",1));
        Check(false,(dll,1),(amf,1));
        Check(false,("SYS32-Native-Engine-0.2.3-win-x64.zip",1),("SYS32-Native-Engine-0.2.3-win-x64.zip.sha256",1));
    }
}
