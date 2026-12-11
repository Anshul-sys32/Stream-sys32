using System.Text.Json;
using StreamSys32.Desktop;

internal static class NativeEnginePackageTests
{
    internal static void Run()
    {
        var versions=new[]{"0.1.0","0.1.1","0.1.2","0.1.3","0.1.4","0.2.0","0.2.1","0.2.2","0.2.3"};
        var codes=new[]{100,101,102,103,104,200,201,202,203};
        var hash=new string('a',64);
        byte[] Manifest(string version,string checksum,int abi=1,string architecture="win-x64")=>
            JsonSerializer.SerializeToUtf8Bytes(new{id="sys32.native-engine",version,abi,architecture,dll="SYS32.NativeEngine.dll",sha256=checksum});
        for(int i=0;i<versions.Length;i++)
        {
            var parsed=NativeEngineExtension.Manifest(Manifest(versions[i],hash));
            if(parsed.Version!=versions[i]||parsed.Hash!=hash||NativeEngineExtension.VersionCode(versions[i])!=codes[i])
                throw new Exception("Native engine package and DLL version policy mismatch.");
        }
        foreach(var invalid in new[]{Manifest("0.2.4",hash),Manifest("0.2.3","bad"),Manifest("0.2.3",hash,2),Manifest("0.2.3",hash,1,"win-arm64")})
        {
            try{NativeEngineExtension.Manifest(invalid);throw new Exception("Invalid native manifest accepted.");}
            catch(InvalidDataException){}
        }
        if(NativeEngineExtension.VersionCode("0.2.4")!=-1)throw new Exception("Unknown ABI version accepted.");
        Console.WriteLine("Native engine package compatibility tests passed (0.2.3 / ABI 1 / version 203).");
    }
}
