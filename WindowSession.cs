using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeyWindow
{
    // Portable per-installation state. Keep this separate from INPUT's keyboard profiles.
    internal sealed class WindowSession
    {
        const string Header="KeyWindow/1";
        const string AutoParkFlag="AutoPark=1";
        const string NativeMinimizeFlag="NativeMinimize=1";
        internal Point Position;
        internal string LastIni;
        internal bool AutoPark;
        internal bool NativeMinimize;
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;

        static string StateDirectory(string file)
        {
            return Path.GetDirectoryName(Path.GetFullPath(file));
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

        static string StoredIni(string file,string ini)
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
            if(lines.Length<4 || lines.Length>6 || lines[0]!=Header ||
                !int.TryParse(lines[1],NumberStyles.Integer,Invariant,out x) ||
                !int.TryParse(lines[2],NumberStyles.Integer,Invariant,out y) ||
                Math.Abs((long)x)>10000000 || Math.Abs((long)y)>10000000)
                throw new InvalidDataException();
            var session=new WindowSession{ Position=new Point(x,y), LastIni=ResolveIni(file,lines[3]) };
            for(int i=4;i<lines.Length;i++)
            {
                if(lines[i]==AutoParkFlag && !session.AutoPark)session.AutoPark=true;
                else if(lines[i]==NativeMinimizeFlag && !session.NativeMinimize)session.NativeMinimize=true;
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
                File.WriteAllLines(temp,lines,new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
