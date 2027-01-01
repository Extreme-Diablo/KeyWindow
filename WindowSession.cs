using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KeyWindow
{
    internal enum AppStyle { System, Light, Dark }

    // Portable per-installation state. Keep this separate from INPUT's keyboard profiles.
    internal sealed class WindowSession
    {
        const string Header="KeyWindow/1";
        const string AutoParkFlag="AutoPark=1";
        const string NativeMinimizeFlag="NativeMinimize=1";
        const string RecentPrefix="Recent=";
        const string ReturnPrefix="ReturnKey=";
        const string HudPrefix="Hud=";
        internal const int RecentLimit=8;
        // null is a pre-history session. An empty list was explicitly cleared.
        internal List<string> RecentFiles;
        internal Point Position;
        internal string LastIni;
        internal bool AutoPark;
        internal bool NativeMinimize;
        internal AppStyle Style;
        internal Keys ReturnKey=Keys.T;
        internal HudSettings Hud=new HudSettings();
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;

        static string StateDirectory(string file)
        {
            return Path.GetDirectoryName(Path.GetFullPath(file));
        }

        internal static string Example(string file)
        {
            return Path.Combine(StateDirectory(file),"ini","연속키예제.ini");
        }

        static string ReadIni(string file,string stored)
        {
            string path=ResolveIni(file,stored);
            // Preserve edited copies and same-named profiles in other directories.
            if(path==null || !string.Equals(path,Path.Combine(StateDirectory(file),"ini","연속키 예제.ini"),
                StringComparison.OrdinalIgnoreCase) || File.Exists(path))return path;
            string current=Example(file);
            return File.Exists(current) ? current : path;
        }

        // The editor always uses a full path. A shortcut's working directory
        // must not affect where a stored relative path is resolved.
        static string ResolveIni(string file,string ini)
        {
            if(string.IsNullOrEmpty(ini))return null;
            if(!string.Equals(Path.GetExtension(ini),".ini",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            if(!Path.IsPathRooted(ini))
                return Path.GetFullPath(Path.Combine(StateDirectory(file),ini));
            // Accept canonical paths from previous builds, but not C:file.ini or \file.ini.
            if(!string.Equals(Path.GetFullPath(ini),ini,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            return ini;
        }

        internal static string StoredIni(string file,string ini)
        {
            string full=ResolveIni(file,ini);
            if(full==null)return "";
            string folder=StateDirectory(file);
            string root=Path.GetPathRoot(folder);
            if(!string.Equals(root,Path.GetPathRoot(full),StringComparison.OrdinalIgnoreCase))
                return full;

            // .NET Framework has no Path.GetRelativePath. Work with literal path
            // components so names containing '#' or '%' are never URI-decoded.
            var separators=new[]{Path.DirectorySeparatorChar};
            var from=folder.Substring(root.Length).Split(separators,StringSplitOptions.RemoveEmptyEntries);
            var to=full.Substring(root.Length).Split(separators,StringSplitOptions.RemoveEmptyEntries);
            int common=0;
            while(common<from.Length && common<to.Length-1 &&
                  string.Equals(from[common],to[common],StringComparison.OrdinalIgnoreCase))common++;
            var result=new StringBuilder();
            for(int i=common;i<from.Length;i++)result.Append(@"..\");
            return result.Append(string.Join(@"\",to,common,to.Length-common)).ToString();
        }

        internal static WindowSession Read(string file)
        {
            if(!File.Exists(file))return null;
            if(new FileInfo(file).Length>64*1024)throw new InvalidDataException();
            var lines=File.ReadAllLines(file,new UTF8Encoding(false,true));
            int x,y;
            if(lines.Length<4 || lines.Length>9+RecentLimit || lines[0]!=Header ||
                !int.TryParse(lines[1],NumberStyles.Integer,Invariant,out x) ||
                !int.TryParse(lines[2],NumberStyles.Integer,Invariant,out y) ||
                Math.Abs((long)x)>10000000 || Math.Abs((long)y)>10000000)
                throw new InvalidDataException();
            var session=new WindowSession{ Position=new Point(x,y), LastIni=ReadIni(file,lines[3]) };
            bool hasStyle=false,hasReturn=false,hasHud=false;
            for(int i=4;i<lines.Length;i++)
            {
                if(lines[i]==AutoParkFlag && !session.AutoPark)session.AutoPark=true;
                else if(lines[i]==NativeMinimizeFlag && !session.NativeMinimize)session.NativeMinimize=true;
                else if(!hasHud && lines[i].StartsWith(HudPrefix,StringComparison.Ordinal)){
                    hasHud=true;
                    session.Hud=HudSettings.Parse(lines[i].Substring(HudPrefix.Length));
                }
                else if(!hasReturn && lines[i].StartsWith(ReturnPrefix,StringComparison.Ordinal))
                {
                    hasReturn=true;
                    string code=lines[i].Substring(ReturnPrefix.Length);
                    if(code=="Off")session.ReturnKey=Keys.None;
                    else{
                        session.ReturnKey=Profile.ParseKey(code);
                        if(!Profile.IsSupported(session.ReturnKey))throw new InvalidDataException();
                    }
                }
                else if(lines[i].StartsWith(RecentPrefix,StringComparison.Ordinal))
                {
                    string item=ReadIni(file,lines[i].Substring(RecentPrefix.Length));
                    if(session.RecentFiles==null)session.RecentFiles=new List<string>();
                    else if(item==null || session.RecentFiles.Count==0 || session.RecentFiles.Count>=RecentLimit)
                        throw new InvalidDataException();
                    if(item!=null && !session.RecentFiles.Exists(p=>string.Equals(p,item,StringComparison.OrdinalIgnoreCase)))
                        session.RecentFiles.Add(item);
                }
                else if(!hasStyle && lines[i].StartsWith("Style=",StringComparison.Ordinal))
                {
                    hasStyle=true;
                    switch(lines[i]){
                        case "Style=Light": session.Style=AppStyle.Light; break;
                        case "Style=Dark": session.Style=AppStyle.Dark; break;
                        case "Style=System": session.Style=AppStyle.System; break;
                        default: throw new InvalidDataException();
                    }
                }
                else throw new InvalidDataException();
            }
            return session;
        }

        internal static Point Fit(Point position,Size size,Rectangle work)
        {
            int x=Math.Max(work.Left,Math.Min(position.X,work.Right-size.Width));
            int y=Math.Max(work.Top,Math.Min(position.Y,work.Bottom-size.Height));
            return new Point(x,y);
        }

        internal void Save(string file)
        {
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                var lines=new List<string>{Header, Position.X.ToString(Invariant), Position.Y.ToString(Invariant),
                    StoredIni(file,LastIni)};
                if(AutoPark)lines.Add(AutoParkFlag);
                if(NativeMinimize)lines.Add(NativeMinimizeFlag);
                if(Style!=AppStyle.System)lines.Add("Style="+Style);
                if(ReturnKey!=Keys.T)lines.Add(ReturnPrefix+(ReturnKey==Keys.None ? "Off" : Profile.KeyCode(ReturnKey)));
                if(Hud.Serialize()!=new HudSettings().Serialize())lines.Add(HudPrefix+Hud.Serialize());
                if(RecentFiles!=null){
                    if(RecentFiles.Count==0)lines.Add(RecentPrefix);
                    foreach(string recent in RecentFiles)lines.Add(RecentPrefix+StoredIni(file,recent));
                }
                File.WriteAllLines(temp,lines,new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
