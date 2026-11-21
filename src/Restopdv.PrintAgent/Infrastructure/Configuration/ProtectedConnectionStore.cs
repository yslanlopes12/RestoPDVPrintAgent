using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
namespace Restopdv.PrintAgent.Infrastructure.Configuration;

/// <summary>DPAPI CurrentUser; a credencial e o diário nunca são gravados em texto puro.</summary>
public sealed class ProtectedConnectionStore : IConnectionStore
{
    private readonly string _path;
    private readonly object _sync=new();
    public ProtectedConnectionStore(string? path=null) { _path=path??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Restopdv.PrintAgent","connection.bin"); }
    public AgentConnection? Load()
    {
        lock(_sync)
        {
            if (!File.Exists(_path)) return null;
            if (new FileInfo(_path).Length>1024*1024) throw new InvalidDataException("Arquivo protegido excede o limite.");
            var plain=Protect(File.ReadAllBytes(_path),false);
            try { return JsonSerializer.Deserialize<AgentConnection>(plain)??throw new InvalidDataException("Vínculo protegido inválido."); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }
    public void Save(AgentConnection connection)
    {
        lock(_sync)
        {
            var plain=JsonSerializer.SerializeToUtf8Bytes(connection);
            try
            {
                var encrypted=Protect(plain,true);
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if(File.Exists(_path) && Load()?.EstacaoId!=connection.EstacaoId)
                    File.Copy(_path,_path+".previous",true);
                var temp=_path+".tmp";
                using(var file=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)) { file.Write(encrypted); file.Flush(true); }
                File.Move(temp,_path,true);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }
    internal static byte[] Protect(byte[] bytes,bool encrypt)
    {
        var input=new Blob{Size=bytes.Length,Data=Marshal.AllocHGlobal(bytes.Length)};
        Blob output=default;
        try
        {
            Marshal.Copy(bytes,0,input.Data,bytes.Length);
            // UI_FORBIDDEN sem LOCAL_MACHINE: somente este usuário Windows.
            var ok=encrypt ? CryptProtectData(ref input,null,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output)
                : CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
            if(!ok) throw new Win32Exception(Marshal.GetLastWin32Error(),"Não foi possível acessar o vínculo protegido deste usuário Windows.");
            var result=new byte[output.Size]; Marshal.Copy(output.Data,result,0,result.Length); return result;
        }
        finally
        {
            for(var i=0;i<input.Size;i++) Marshal.WriteByte(input.Data,i,0);
            Marshal.FreeHGlobal(input.Data);
            if(output.Data!=IntPtr.Zero) { for(var i=0;i<output.Size;i++) Marshal.WriteByte(output.Data,i,0); LocalFree(output.Data); }
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input,string? description,IntPtr entropy,IntPtr reserved,IntPtr prompt,uint flags,out Blob output);
    [DllImport("crypt32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,uint flags,out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}
