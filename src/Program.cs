using System;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly:AssemblyTitle("轻词 · Apple Music 桌面歌词")]
[assembly:AssemblyProduct("轻词 AirLyrics")]
[assembly:AssemblyVersion("1.10.5.0")]

namespace AirLyrics
{
    static class Program
    {
        [STAThread] static void Main(string[] args)
        {
            using var single=new Mutex(true,@"Local\AirLyrics.One.827f13a7",out bool first);
            using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AirLyrics.Show.827f13a7");
            bool automatic=Array.IndexOf(args,"--follow")>=0;
            if(!first) { if(!automatic)show.Set(); return; }
            if(automatic) {
                // A Task Scheduler event can arrive before the packaged process is fully registered.
                int attempts=0;
                while(!PlayerLifetime.IsOpen()) {
                    if(++attempts>24)return;
                    Thread.Sleep(250);
                }
            }
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            var window=new Overlay(false,automatic);
            var handle=ThreadPool.RegisterWaitForSingleObject(show,(s,t)=>{
                if(!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(window.Restore));
            },null,Timeout.Infinite,false);
            try { app.Run(window); }
            finally { handle.Unregister(null); single.ReleaseMutex(); }
        }
    }
}
