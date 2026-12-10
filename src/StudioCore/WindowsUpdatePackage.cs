using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace StreamSys32.Studio;

/// <summary>Bounded, Windows-safe extraction and release manifest validation.</summary>
public static class WindowsUpdatePackage
{
    public const string ArchiveName="Stream-sys32-Windows-x64.zip";
    public const string ManifestName="update-files.json";
    public const long MaxArchiveBytes=512L*1024*1024,MaxExpandedBytes=1024L*1024*1024;
    private static readonly string[] Required={"Desktop.exe","Desktop.dll","Desktop.deps.json","Desktop.runtimeconfig.json","StudioCore.dll"};
    public static string ParseChecksum(string text)
    {
        if(text.Length>65536)throw new InvalidDataException("Checksum list too large.");
        string? result=null;
        foreach(var raw in text.Split('\n'))
        {
            var line=raw.TrimEnd('\r');
            if(line.Length<66||!line[..64].All(Uri.IsHexDigit)||line[64]!=' '||line[65] is not (' ' or '*'))continue;
            if(line[66..]!=ArchiveName)continue;
            if(result!=null)throw new InvalidDataException("Duplicate Windows checksum.");
            result=line[..64].ToUpperInvariant();
        }
        return result??throw new InvalidDataException("Windows checksum missing.");
    }
    public static void VerifyHash(string file,string expected)
    {
        using var stream=File.OpenRead(file);
        if(stream.Length is <=0 or >MaxArchiveBytes)throw new InvalidDataException("Unexpected package size.");
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(stream)),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Update checksum mismatch.");
    }
    public static string RelativePath(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>220||value.Contains('\\')||value.StartsWith('/')||value.EndsWith('/'))
            throw new InvalidDataException("Invalid update file path.");
        foreach(var part in value.Split('/'))
        {
            if(part.Length==0||part is "." or ".."||part.EndsWith('.')||
               part.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('_' or '-' or '.')))
                throw new InvalidDataException("Unsafe update file path.");
            var stem=part.Split('.')[0].ToUpperInvariant();
            if(stem is "CON" or "PRN" or "AUX" or "NUL"||
               stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&char.IsAsciiDigit(stem[3]))
                throw new InvalidDataException("Reserved update file path.");
        }
        return value;
    }
    public static string Resolve(string root,string relative)
    {
        relative=RelativePath(relative);
        var full=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Update path outside root.");
        return full;
    }
    public static string[] ReadManifest(string root)
    {
        var path=Resolve(root,ManifestName);
        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("Manifest too large.");
        var files=JsonSerializer.Deserialize<string[]>(File.ReadAllText(path))??throw new InvalidDataException("Missing manifest.");
        if(files.Length is <5 or >4095)throw new InvalidDataException("Unexpected manifest size.");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase){ManifestName};
        foreach(var f in files)if(!seen.Add(RelativePath(f)))throw new InvalidDataException("Duplicate update file.");
        if(Required.Any(f=>!seen.Contains(f)))throw new InvalidDataException("Incomplete Windows package.");
        return files.Append(ManifestName).ToArray();
    }
    public static void Extract(string archive,string root,CancellationToken cancel)
    {
        if(Directory.Exists(root)||File.Exists(root))throw new IOException("Update staging already exists.");
        Directory.CreateDirectory(root);
        using var zip=ZipFile.OpenRead(archive);
        if(zip.Entries.Count is <5 or >8192)throw new InvalidDataException("Unexpected archive entry count.");
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded=0;
        foreach(var entry in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            bool dir=entry.FullName.EndsWith('/');
            var relative=RelativePath(dir?entry.FullName[..^1]:entry.FullName);
            int mode=(entry.ExternalAttributes>>16)&0xf000;
            if(mode is not (0 or 0x4000 or 0x8000)||(entry.ExternalAttributes&0x400)!=0)
                throw new InvalidDataException("Archive links and special files are not allowed.");
            var parts=relative.Split('/');
            for(int i=1;i<parts.Length;i++)
            {
                var parent=string.Join("/",parts.Take(i));
                if(files.Contains(parent))throw new InvalidDataException("Conflicting archive paths.");
                directories.Add(parent);
            }
            string target=Resolve(root,relative);
            if(dir)
            {
                if(files.Contains(relative)||entry.Length!=0)throw new InvalidDataException("Invalid directory entry.");
                directories.Add(relative);Directory.CreateDirectory(target);continue;
            }
            if(directories.Contains(relative)||!files.Add(relative))throw new InvalidDataException("Duplicate or conflicting archive path.");
            if(entry.Length<0||entry.Length>MaxArchiveBytes||expanded>MaxExpandedBytes-entry.Length)
                throw new InvalidDataException("Expanded update exceeds size limit.");
            expanded+=entry.Length;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input=entry.Open();
            using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            byte[] buffer=new byte[65536];long count=0;
            int read;
            while((read=input.Read(buffer,0,buffer.Length))!=0)
            {
                cancel.ThrowIfCancellationRequested();count+=read;
                if(count>entry.Length)throw new InvalidDataException("Invalid archive entry length.");
                output.Write(buffer,0,read);
            }
            if(count!=entry.Length)throw new InvalidDataException("Truncated archive entry.");
        }
        if(!files.SetEquals(ReadManifest(root)))throw new InvalidDataException("Archive does not match its file manifest.");
    }
}
