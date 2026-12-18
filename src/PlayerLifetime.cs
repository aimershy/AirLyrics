using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AirLyrics
{
    // A scheduled per-user app launch event creates the overlay. There is no idle watcher.
    internal sealed class PlayerLifetime
    {
        const string Family="AppleInc.AppleMusicWin_nzyj5cx40ttqa";
        const uint QueryLimited=0x1000;
        static readonly int session=Process.GetCurrentProcess().SessionId;
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights,bool inherit,int id);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackageFamilyName(IntPtr handle,ref uint length,StringBuilder family);
        public static bool IsOpen()
        {
            foreach(var p in Process.GetProcessesByName("AppleMusic")) {
                using(p) {
                    try {
                        if(p.SessionId!=session) continue;
                        IntPtr handle=OpenProcess(QueryLimited,false,p.Id);
                        if(handle==IntPtr.Zero) continue;
                        try {
                            uint cap=192;
                            var name=new StringBuilder((int)cap);
                            if(GetPackageFamilyName(handle,ref cap,name)==0 && string.Equals(name.ToString(),Family,StringComparison.OrdinalIgnoreCase))
                                return true;
                        } finally {CloseHandle(handle);}
                    } catch (InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
                }
            }
            return false;
        }
        readonly Func<bool> running;
        bool seen;
        int misses;
        public PlayerLifetime(Func<bool> probe=null)
        {
            running=probe??IsOpen;
            seen=running();
        }
        // Allow a cold launch and ignore a short gap when Apple Music replaces its process.
        public bool ShouldExit()
        {
            if(running()) {seen=true;misses=0;return false;}
            return ++misses >= (seen?3:18);
        }
    }
}
