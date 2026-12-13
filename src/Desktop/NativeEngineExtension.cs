using System.IO;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamSys32.Desktop;

internal sealed record NativeEngineInstall(string Version,string Hash,string Dll);
internal static class NativeEngineExtension
{
    private const string DllName="SYS32.NativeEngine.dll", ManifestName="manifest.json", NoticeName="THIRD_PARTY_NOTICES.md", AmfLicenseName="AMF-LICENSE.txt";
    private const int MaxDll=24*1024*1024;
    private static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Stream-sys32","extensions","native-engine");
    private static string Active=>Path.Combine(Root,"active");
    private static bool Hex(string s)=>s.Length==64&&s.All(Uri.IsHexDigit);
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    // One version table for both package validation and DLL numeric ABI validation.
    internal static int VersionCode(string? version)=>version switch
    {
        "0.1.0"=>100,"0.1.1"=>101,"0.1.2"=>102,"0.1.3"=>103,"0.1.4"=>104,
        "0.2.0"=>200,"0.2.1"=>201,"0.2.2"=>202,"0.2.3"=>203,"0.2.4"=>204,"0.2.5"=>205,"0.2.6"=>206,"0.2.7"=>207,"0.2.8"=>208,_=>-1
    };
    internal static (string Version,string Hash) Manifest(byte[] bytes)
    {
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4});
        var m=doc.RootElement;
        if(m.ValueKind!=JsonValueKind.Object||m.EnumerateObject().Count()!=6||m.GetProperty("id").GetString()!="sys32.native-engine"||
            m.GetProperty("abi").GetInt32()!=1||m.GetProperty("architecture").GetString()!="win-x64"||m.GetProperty("dll").GetString()!=DllName)
            throw new InvalidDataException("Not a compatible SYS32 Native Engine ABI 1 Windows x64 package.");
        var version=m.GetProperty("version").GetString()??"";
        var hash=m.GetProperty("sha256").GetString()??"";
        if(VersionCode(version)<0||!Hex(hash))
            throw new InvalidDataException("Unsupported native engine version or hash.");
        return(version,hash.ToLowerInvariant());
    }
    private static byte[] Read(ZipArchiveEntry e,int limit)
    {
        if(e.Length<=0||e.Length>limit)throw new InvalidDataException("Extension entry exceeds size limit.");
        using var stream=e.Open();
        var data=new byte[checked((int)e.Length)];stream.ReadExactly(data);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Extension entry size mismatch.");
        return data;
    }
    private static void CheckDll(byte[] bytes,string hash)
    {
        if(!string.Equals(Hash(bytes),hash,StringComparison.Ordinal))throw new InvalidDataException("DLL checksum mismatch.");
        using var pe=new PEReader(new MemoryStream(bytes,false));
        if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64||
            (pe.PEHeaders.CoffHeader.Characteristics&Characteristics.Dll)==0||pe.PEHeaders.PEHeader?.Magic!=PEMagic.PE32Plus)
            throw new InvalidDataException("Expected a native Windows x64 DLL.");
    }
    // Strict root-only allowlist: AMD adds a license, not an executable dependency.
    internal static void ValidateArchiveEntries(ZipArchive archive)
    {
        var entries=archive.Entries.ToArray();
        if(entries.Length is <2 or >4||entries.Select(e=>e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Length||
            entries.Any(e=>e.FullName is not (DllName or ManifestName or NoticeName or AmfLicenseName)))
            throw new InvalidDataException("Unexpected extension ZIP entries. Import the inner SYS32-Native-Engine versioned ZIP, not a GitHub Actions artifact wrapper or source ZIP.");
        if(archive.GetEntry(ManifestName)==null||archive.GetEntry(DllName)==null)
            throw new InvalidDataException("Native engine manifest or DLL missing.");
        foreach(var entry in entries)
        {
            int limit=entry.FullName==DllName?MaxDll:entry.FullName==ManifestName?8192:65536;
            if(entry.Length<=0||entry.Length>limit)
                throw new InvalidDataException("Extension entry exceeds size limit.");
        }
    }
    internal static NativeEngineInstall Install(string zip)
    {
        if(!Environment.Is64BitProcess)throw new PlatformNotSupportedException("Native engine requires Windows x64.");
        using var input=new FileStream(zip,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length<=0||input.Length>32*1024*1024)throw new InvalidDataException("Extension ZIP is too large.");
        using var archive=new ZipArchive(input,ZipArchiveMode.Read);
        ValidateArchiveEntries(archive);
        var manifest=Read(archive.GetEntry(ManifestName)??throw new InvalidDataException("Manifest missing."),8192);
        var info=Manifest(manifest);
        var bytes=Read(archive.GetEntry(DllName)??throw new InvalidDataException("DLL missing."),MaxDll);
        CheckDll(bytes,info.Hash);
        var notice=archive.GetEntry(NoticeName) is {} n?Read(n,65536):null;
        var amfLicense=archive.GetEntry(AmfLicenseName) is {} a?Read(a,65536):null;
        Directory.CreateDirectory(Root);
        var folder=Path.Combine(Root,info.Hash);
        var temp=Path.Combine(Root,"staging-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string pointer=Path.Combine(Root,"active-"+Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(Path.Combine(temp,DllName),bytes);
            File.WriteAllBytes(Path.Combine(temp,ManifestName),manifest);
            if(notice!=null)File.WriteAllBytes(Path.Combine(temp,NoticeName),notice);
            if(amfLicense!=null)File.WriteAllBytes(Path.Combine(temp,AmfLicenseName),amfLicense);
            if(!Directory.Exists(folder))Directory.Move(temp,folder);
            else CheckDll(ReadDll(Path.Combine(folder,DllName)),info.Hash);
            File.WriteAllText(pointer,info.Hash);
            File.Move(pointer,Active,true);
            return new(info.Version,info.Hash,Path.Combine(folder,DllName));
        }
        finally {try{if(Directory.Exists(temp))Directory.Delete(temp,true);}catch{} try{File.Delete(pointer);}catch{}}
    }
    private static byte[] ReadDll(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length<=0||stream.Length>MaxDll)throw new InvalidDataException("Invalid installed DLL size.");
        var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return bytes;
    }
    internal static NativeEngineInstall? Installed()
    {
        if(!File.Exists(Active))return null;
        if(new FileInfo(Active).Length>128)throw new InvalidDataException("Invalid active extension.");
        var hash=File.ReadAllText(Active).Trim();
        if(!Hex(hash))throw new InvalidDataException("Invalid active extension.");
        hash=hash.ToLowerInvariant();
        var folder=Path.Combine(Root,hash);
        var manifest=Path.Combine(folder,ManifestName);
        if(new FileInfo(manifest).Length>8192)throw new InvalidDataException("Invalid installed manifest.");
        var info=Manifest(File.ReadAllBytes(manifest));
        if(info.Hash!=hash)throw new InvalidDataException("Installed manifest checksum mismatch.");
        var dll=Path.Combine(folder,DllName);
        CheckDll(ReadDll(dll),hash);
        return new(info.Version,hash,dll);
    }
    internal static void Remove()
    {
        // Deactivate atomically before attempting cleanup; no arbitrary folder deletion.
        NativeEngineInstall? current=null;
        try{current=Installed();}catch{} // A damaged package must still be deactivatable.
        File.Delete(Active);
        if(current!=null)try{Directory.Delete(Path.GetDirectoryName(current.Dll)!,true);}catch{}
    }
    internal static void Validate(NativeEngineInstall install)=>CheckDll(ReadDll(install.Dll),install.Hash);
}

internal sealed partial class NativeEngineModule : IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    private static extern IntPtr LoadLibraryExW(string file,IntPtr reserved,uint flags);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int IntCall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr OpenCall(IntPtr hwnd,int width,int height,int borderless);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadCall(IntPtr capture,[Out]byte[] bytes,int length,out int age);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CloseCall(IntPtr capture);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AudioOpen();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AudioMix(IntPtr mixer,[In]byte[] game,[In]byte[] mic,[Out]byte[] output,int frames,float gg,float mg);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvencApiCall(out uint major,out uint minor);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AmfVersionCall(out ulong version);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvencTestCall(int width,int height,int fps,int kbps,[Out]byte[] bytes,int capacity,out int length,out int stage,out int error);
    private IntPtr module,capture,audio;
    private readonly bool MultiVendor,ResilientEngine,RecomposeEngine,BufferedAudioEngine,SelectableAudioEngine;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AudioBackendOpen(int backend,int adapter);
    internal bool HasBufferedAudio=>BufferedAudioEngine;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AudioSubmit(IntPtr mixer,[In]byte[] game,[In]byte[] mic,int frames,float gg,float mg,long sequence);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AudioRead(IntPtr mixer,long sequence,[Out]byte[] output);
    private AudioSubmit? audioSubmit;
    private AudioRead? audioRead;
    private AudioMix? audioMix;
    private CloseCall? audioClose;
    private readonly IntCall probe,stage,error,borderless;
    private readonly OpenCall open;
    private readonly ReadCall read;
    private readonly CloseCall close;
    private T Export<T>(string name) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module,name));
    internal NativeEngineModule(NativeEngineInstall install)
    {
        MultiVendor=install.Version is "0.2.4" or "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";ResilientEngine=install.Version is "0.2.5" or "0.2.6" or "0.2.7" or "0.2.8";RecomposeEngine=install.Version is "0.2.6" or "0.2.7" or "0.2.8";BufferedAudioEngine=install.Version is "0.2.7" or "0.2.8";SelectableAudioEngine=install.Version=="0.2.8";
        NativeEngineExtension.Validate(install);
        // Only this absolute DLL and Windows system directories may resolve imports.
        module=LoadLibraryExW(install.Dll,IntPtr.Zero,0x900);
        if(module==IntPtr.Zero)throw new IOException("Native extension load failed: "+Marshal.GetLastWin32Error());
        try
        {
            if(Export<IntCall>("ss32_native_abi")()!=1||Export<IntCall>("ss32_native_version")()!=NativeEngineExtension.VersionCode(install.Version))
                throw new InvalidDataException("Native extension ABI/version mismatch.");
            probe=Export<IntCall>("ss32_gpu_probe");stage=Export<IntCall>("ss32_gpu_last_stage");error=Export<IntCall>("ss32_gpu_last_error");
            borderless=Export<IntCall>("ss32_gpu_request_borderless");
            open=Export<OpenCall>("ss32_native_open_i420");read=Export<ReadCall>("ss32_gpu_read");close=Export<CloseCall>("ss32_gpu_close");
        }
        catch{FreeLibrary(module);module=IntPtr.Zero;throw;}
    }
    internal string TestAmfRuntime()
    {
        if(!NativeLibrary.TryGetExport(module,"ss32_amf_runtime_version",out var address))
            return "AMD AMF runtime query export unavailable.";
        int rc=Marshal.GetDelegateForFunctionPointer<AmfVersionCall>(address)(out ulong version);
        return rc==1?$"AMD AMF runtime detected (0x{version:X16}). Runtime query only; hardware encode not tested. Use the private engine Run-AmfProbe.ps1 in a separate Windows PowerShell 5.1 or PowerShell 7 process for RX 9060 XT validation.":$"AMD AMF runtime unavailable or query failed ({rc}). Check AMD Adrenalin driver installation. Hardware encode not tested.";
    }
    internal string TestNativeCodecs()
    {
        if(MultiVendor&&Export<IntCall>("ss32_gpu_preferred_vendor")()==0x1002)
        {
            var test=Export<NvencTestCall>("ss32_amf_test");var bytes=new byte[4*1024*1024];
            var timer=System.Diagnostics.Stopwatch.StartNew();
            int result=test(1920,1080,60,4500,bytes,bytes.Length,out int length,out int stage,out int error);
            timer.Stop();NativeDiagnosticLog.Write("codec.amf.encode",result,length,stage,error,timer.Elapsed.TotalMilliseconds);
            bool amfAac=Export<IntCall>("ss32_aac_self_test")()==1;
            NativeDiagnosticLog.Write("codec.aac.test",amfAac?1:0);
            return (result==1&&length>0?$"AMD AMF 1080p60 synthetic H.264: {length} bytes; {timer.Elapsed.TotalMilliseconds:F1} ms including initialization.":$"AMD AMF hardware test failed: stage {stage}, status {error}.")+"\nNative AAC synthetic encode: "+(amfAac?"passed":"failed or unavailable");
        }
        int driver=Export<NvencApiCall>("ss32_nvenc_max_api")(out uint major,out uint minor);
        string nvenc=driver==1?$"NVIDIA driver API {major}.{minor} (API query only; hardware encode not tested)":driver==0?"NVIDIA driver API not found":"NVIDIA driver API query failed";
        NativeDiagnosticLog.Write("codec.nvenc.api",driver,major,minor);
        string hardware="NVENC synthetic test export unavailable in this package.";
        if(NativeLibrary.TryGetExport(module,"ss32_nvenc_test",out var address))
        {
            var test=Marshal.GetDelegateForFunctionPointer<NvencTestCall>(address);
            var bytes=new byte[4*1024*1024];
            var timer=System.Diagnostics.Stopwatch.StartNew();
            int result=test(1920,1080,60,4500,bytes,bytes.Length,out int length,out int stage,out int error);
            timer.Stop();NativeDiagnosticLog.Write("codec.nvenc.encode",result,length,stage,error,timer.Elapsed.TotalMilliseconds);
            hardware=result==1&&length>0?$"NVENC 1080p60 synthetic GPU texture: {length} encoded bytes; {timer.Elapsed.TotalMilliseconds:F1} ms including initialization.":$"NVENC hardware test failed: stage {stage}, status {error}.";
        }
        bool aac=Export<IntCall>("ss32_aac_self_test")()==1;
        NativeDiagnosticLog.Write("codec.aac.test",aac?1:0);
        return nvenc.Replace(" (API query only; hardware encode not tested)","")+"\n"+hardware+"\nNative AAC synthetic encode: "+(aac?"passed":"failed or unavailable");
    }
    internal void OpenAudio(int backend=2,int adapter=0)
    {
        if(audio!=IntPtr.Zero)throw new InvalidOperationException("GPU audio is already open.");
        if(SelectableAudioEngine)
        {
            if(backend is <1 or >3 || adapter is <0 or >2 || (backend!=1&&adapter!=0))throw new ArgumentException("Invalid audio backend selection.");
            audioSubmit=Export<AudioSubmit>("ss32_audio_backend_submit");audioRead=Export<AudioRead>("ss32_audio_backend_read");audioClose=Export<CloseCall>("ss32_audio_backend_close");
            audio=Export<AudioBackendOpen>("ss32_audio_backend_open")(backend,adapter);
            if(audio==IntPtr.Zero)throw new IOException("Selected audio backend is unavailable; choose another backend before starting.");
            return;
        }
        if(backend!=2||adapter!=0)throw new IOException("Selectable audio requires native engine v0.2.8.");
        audioMix=Export<AudioMix>(ResilientEngine?"ss32_audio_mix_bounded":"ss32_audio_mix");audioClose=Export<CloseCall>("ss32_audio_close");
        if(BufferedAudioEngine){audioSubmit=Export<AudioSubmit>("ss32_audio_submit");audioRead=Export<AudioRead>("ss32_audio_read");}
        audio=Export<AudioOpen>("ss32_audio_open")();
        if(audio==IntPtr.Zero)throw new IOException("Hardware GPU audio mixer could not initialize.");
    }
    internal bool SubmitAudio(byte[] game,byte[] mic,int frames,float gg,float mg,long sequence)
    {
        int rc=audioSubmit!(audio,game,mic,frames,gg,mg,sequence);if(rc==2)return false;if(rc!=1)throw new IOException("GPU audio submission failed.");return true;
    }
    internal bool ReadAudio(long sequence,byte[] output)
    {
        int rc=audioRead!(audio,sequence,output);if(rc==2){Array.Clear(output);return false;}if(rc!=1)throw new IOException("GPU audio readback failed.");return true;
    }
    internal bool MixAudio(byte[] game,byte[] mic,byte[] output,int frames,float gg,float mg)
    {
        if(audio==IntPtr.Zero||audioMix==null||game.Length!=3840||mic.Length!=3840||output.Length!=3840)throw new IOException("GPU audio mix failed.");
        int result=audioMix(audio,game,mic,output,frames,gg,mg);
        if(ResilientEngine&&result==2){Array.Clear(output);return false;}
        if(result!=1)throw new IOException("GPU audio mix failed.");return true;
    }
    internal bool Probe()=>probe()==1;
    internal bool Borderless()=>borderless()==1;
    internal void Open(IntPtr hwnd,int width,int height,bool noBorder)
    {
        capture=open(hwnd,width,height,noBorder?1:0);
        if(capture==IntPtr.Zero)throw new COMException("Native engine open failed at stage "+stage(),error());
    }
    internal int Read(byte[] bytes,out int age)=>read(capture,bytes,bytes.Length,out age);
    internal int Error()=>error();
    public void Dispose()
    {
        if(audio!=IntPtr.Zero){audioClose!(audio);audio=IntPtr.Zero;}
        if(capture!=IntPtr.Zero){close(capture);capture=IntPtr.Zero;}
        if(module!=IntPtr.Zero){FreeLibrary(module);module=IntPtr.Zero;}
    }
}
