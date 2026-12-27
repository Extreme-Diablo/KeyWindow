using System;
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
        internal ActivityLog(string statePath) { this.statePath=statePath; }

        internal void Write(string action,string detail)
        {
            if(statePath==null)return; // A standalone test window has no installation state.
            try{
                var now=DateTimeOffset.Now;
                string dir=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(statePath)),"log");
                Directory.CreateDirectory(dir);
                string file=Path.Combine(dir,now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+".log");
                string line=now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz",CultureInfo.InvariantCulture)+
                    " ["+action+"] "+detail.Replace('\r',' ').Replace('\n',' ')+"\n";
                File.AppendAllText(file,line,Utf8);
            }catch(Exception e){
                // A locked log or a read-only installation must not interrupt key release or recovery.
                Trace.WriteLine("KeyWindow log: "+e.Message);
            }
        }
    }
}
