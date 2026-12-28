using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeyWindow
{
    // Run transitions only. Never write from the keyboard sender or on every timer tick.
    internal sealed class ActivityLog
    {
        static readonly Encoding Utf8=new UTF8Encoding(false);
        readonly string statePath;
        readonly Queue<string> pending=new Queue<string>();
        bool writing;
        internal ActivityLog(string statePath) { this.statePath=statePath; }

        internal void Write(string action,string detail)
        {
            if(statePath==null)return; // A standalone test window has no installation state.
            // The UI and the update worker share one file. Never hold the queue
            // lock during disk IO or wait for a write already in progress.
            lock(pending){
                pending.Enqueue(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz",CultureInfo.InvariantCulture)+
                    " ["+action+"] "+(detail ?? "").Replace('\r',' ').Replace('\n',' ')+"\n");
                if(writing)return;
                writing=true;
            }
            while(true){
                string line;
                lock(pending){
                    if(pending.Count==0){writing=false;return;}
                    line=pending.Dequeue();
                }
                try{
                    string dir=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(statePath)),"log");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir,line.Substring(0,10)+".log"),line,Utf8);
                }catch(Exception e){
                    // A locked log or a read-only installation must not interrupt key release or recovery.
                    Trace.WriteLine("KeyWindow log: "+e.Message);
                }
            }
        }
    }
}
