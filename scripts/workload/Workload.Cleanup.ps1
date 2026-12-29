# Shared handle primitive. Package scratch collection never invokes the
# separate, explicit workload evidence collector.
function Initialize-WorkloadCleanupLease {
    if('JueMingR.WorkloadDeleteLease' -as [type]){return}
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace JueMingR {
 public sealed class WorkloadDeleteLease : IDisposable {
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Info info);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, byte[] info, uint size);
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref Disposition info, uint size);
  [StructLayout(LayoutKind.Sequential)] struct Info {
   public uint attributes, creationLow, creationHigh, accessLow, accessHigh, writeLow, writeHigh, volume, sizeHigh, sizeLow, links, indexHigh, indexLow;
  }
  [StructLayout(LayoutKind.Sequential)] struct Disposition { public byte delete; }
  readonly SafeFileHandle handle; readonly bool removable;
  public long Length {get; private set;}
  public string Identity {get; private set;}
  // The original explicit evidence collector keeps its own policy.
  public WorkloadDeleteLease(string path, bool directory, bool removable) : this(path,directory,removable,false) {}
  public WorkloadDeleteLease(string path, bool directory, bool removable, bool scratch) {
   this.removable=removable;
   handle=CreateFile(path, directory ? (removable ? 0x10081u : 0x81u) : (removable ? 0x80010000u : 0x80000000u),
    directory ? 3u : 1u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero);
   if(handle.IsInvalid){int error=Marshal.GetLastWin32Error();handle.Dispose();throw new Win32Exception(error, "Cannot lease cleanup object: "+path);}
   Info info;
   if(!GetFileInformationByHandle(handle,out info) || (info.attributes & 0x400u)!=0 || ((info.attributes & 0x10u)!=0)!=directory){handle.Dispose();throw new InvalidOperationException("Cleanup object changed or is reparse: "+path);}
   // The default stream's digest cannot vouch for another link or named
   // stream. Refuse ambiguous files and unsupported file systems.
   if(scratch && (!directory || removable)) {
    byte[] streams=new byte[256];
    bool ok=GetFileInformationByHandleEx(handle,7,streams,(uint)streams.Length);
    // NTFS returns ERROR_HANDLE_EOF when a directory has no data streams.
    bool plain=directory ? (!ok && Marshal.GetLastWin32Error()==38)
      : (ok && info.links==1 && BitConverter.ToUInt32(streams,0)==0 && BitConverter.ToUInt32(streams,4)==14 &&
         System.Text.Encoding.Unicode.GetString(streams,24,14)=="::$DATA" && (!removable || (info.attributes & 1u)==0));
    if(!plain) {
     handle.Dispose();throw new InvalidOperationException("Not a private ordinary cleanup file: "+path);
    }
   }
   Length=((long)info.sizeHigh<<32)|info.sizeLow;
   Identity=String.Format("{0:X8}{1:X8}{2:X8}{3:X8}{4:X8}",info.volume,info.indexHigh,info.indexLow,info.creationHigh,info.creationLow);
   if(!directory)Identity+=String.Format("{0:X8}{1:X8}",info.writeHigh,info.writeLow);
  }
  // Borrow without closing the original handle. Reopening the path could
  // observe a replacement or conflict with our own delete access.
  FileStream Reader() {
   var reader=new FileStream(new SafeFileHandle(handle.DangerousGetHandle(),false),FileAccess.Read);
   reader.Position=0; return reader;
  }
  public string SHA256() {
   using(var reader=Reader())
   using(var digest=System.Security.Cryptography.SHA256.Create())
    return BitConverter.ToString(digest.ComputeHash(reader)).Replace("-","");
  }
  public string ReadText() {
   using(var reader=new StreamReader(Reader(),new System.Text.UTF8Encoding(false,true)))return reader.ReadToEnd();
  }
  public void DeleteOwnedObject() {
   if(!removable)throw new InvalidOperationException("Protected cleanup ancestor");
   var value=new Disposition{delete=1};
   if(!SetFileInformationByHandle(handle,4,ref value,1))throw new Win32Exception(Marshal.GetLastWin32Error(),"Cleanup disposition refused");
  }
  public void Dispose(){handle.Dispose();}
 }
}
'@
}
