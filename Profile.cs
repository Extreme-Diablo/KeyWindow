using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed class KeyRule
    {
        internal Keys Key;
        internal bool Hold, Pause;
        internal int Slot, Interval, Delay, RandomMs, PressMs=0;
    }

    internal sealed class SequenceStep
    {
        internal Keys Key;
        internal int WaitMs;
    }

    internal sealed class KeySequence
    {
        internal int Slot, Type;
        internal Keys Trigger;
        internal List<SequenceStep> Steps = new List<SequenceStep>();
    }

    internal sealed class Profile
    {
        internal bool ConvertedSequenceHold;
        internal string Name, Window, ImportWarning;
        internal Keys Start;
        internal List<Keys> ExtraStarts = new List<Keys>();
        internal IEnumerable<Keys> StartKeys
        {
            get
            {
                yield return Start;
                foreach (Keys extra in ExtraStarts) yield return extra;
            }
        }
        internal List<Keys> Stops = new List<Keys>(), Pauses = new List<Keys>();
        internal List<KeyRule> Rules = new List<KeyRule>(), DisabledRules = new List<KeyRule>();
        internal List<KeySequence> Sequences = new List<KeySequence>();
        internal bool RandomEnabled=true;
        const string CurrentFormat="2";
        string format=CurrentFormat;
        internal bool IsLegacy { get { return format==""; } }
        internal string SourceEncoding { get; private set; }
        internal string FormatName { get { return IsLegacy ? "INPUT" : "KeyWindow v"+format; } }
        internal int MinPress = 30, MaxPress = 90;
        const int MaxTime = 86400000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static Profile Empty()
        {
            var p = new Profile { Name="새 파일", Window="디아블로 IV", Start=Keys.F1 };
            p.Stops.Add(Keys.F2);
            return p;
        }

        // Use the Win32 spelling when it is different from a WinForms key name.
        static readonly Dictionary<Keys,string> VkNames = new Dictionary<Keys,string> {
            {Keys.ShiftKey,"SHIFT"}, {Keys.ControlKey,"CONTROL"}, {Keys.Menu,"MENU"},
            {Keys.LControlKey,"LCONTROL"}, {Keys.RControlKey,"RCONTROL"},
            {Keys.LShiftKey,"LSHIFT"}, {Keys.RShiftKey,"RSHIFT"},
            {Keys.Capital,"CAPITAL"}, {Keys.Return,"RETURN"}, {Keys.Prior,"PRIOR"}, {Keys.Next,"NEXT"},
            {Keys.Snapshot,"SNAPSHOT"}, {Keys.HangulMode,"HANGUL"}, {Keys.HanjaMode,"HANJA"},
            {Keys.Oem1,"OEM_1"}, {Keys.Oemplus,"OEM_PLUS"}, {Keys.Oemcomma,"OEM_COMMA"},
            {Keys.OemMinus,"OEM_MINUS"}, {Keys.OemPeriod,"OEM_PERIOD"}, {Keys.Oem2,"OEM_2"},
            {Keys.Oem3,"OEM_3"}, {Keys.Oem4,"OEM_4"}, {Keys.Oem5,"OEM_5"},
            {Keys.Oem6,"OEM_6"}, {Keys.Oem7,"OEM_7"}, {Keys.Oem8,"OEM_8"}, {Keys.Oem102,"OEM_102"},
            {Keys.IMEConvert,"CONVERT"}, {Keys.IMENonconvert,"NONCONVERT"}, {Keys.IMEAccept,"ACCEPT"},
            {Keys.IMEModeChange,"MODECHANGE"}, {Keys.JunjaMode,"JUNJA"}, {Keys.FinalMode,"FINAL"},
            {Keys.BrowserBack,"BROWSER_BACK"}, {Keys.BrowserForward,"BROWSER_FORWARD"},
            {Keys.BrowserRefresh,"BROWSER_REFRESH"}, {Keys.BrowserStop,"BROWSER_STOP"},
            {Keys.BrowserSearch,"BROWSER_SEARCH"}, {Keys.BrowserFavorites,"BROWSER_FAVORITES"},
            {Keys.BrowserHome,"BROWSER_HOME"}, {Keys.VolumeMute,"VOLUME_MUTE"},
            {Keys.VolumeDown,"VOLUME_DOWN"}, {Keys.VolumeUp,"VOLUME_UP"},
            {Keys.MediaNextTrack,"MEDIA_NEXT_TRACK"}, {Keys.MediaPreviousTrack,"MEDIA_PREV_TRACK"},
            {Keys.MediaStop,"MEDIA_STOP"}, {Keys.MediaPlayPause,"MEDIA_PLAY_PAUSE"},
            {Keys.LaunchMail,"LAUNCH_MAIL"}, {Keys.SelectMedia,"LAUNCH_MEDIA_SELECT"},
            {Keys.LaunchApplication1,"LAUNCH_APP1"}, {Keys.LaunchApplication2,"LAUNCH_APP2"},
            {Keys.OemClear,"OEM_CLEAR"}
        };
        static readonly Dictionary<Keys,string> Labels = new Dictionary<Keys,string> {
            {Keys.LButton,"마우스 왼쪽 버튼"}, {Keys.RButton,"마우스 오른쪽 버튼"}, {Keys.MButton,"마우스 가운데 버튼"},
            {Keys.XButton1,"마우스 측면 버튼 1"}, {Keys.XButton2,"마우스 측면 버튼 2"},
            {Keys.None,""}, {Keys.ControlKey,"Ctrl"}, {Keys.Menu,"Alt"}, {Keys.ShiftKey,"Shift"},
            {Keys.LControlKey,"LCtrl"}, {Keys.RControlKey,"RCtrl"}, {Keys.LMenu,"LAlt"}, {Keys.RMenu,"RAlt"},
            {Keys.LShiftKey,"LShift"}, {Keys.RShiftKey,"RShift"}, {Keys.Escape,"Esc"},
            {Keys.Back,"Backspace"}, {Keys.Return,"Enter"}, {Keys.Prior,"PageUp"}, {Keys.Next,"PageDown"},
            {Keys.Capital,"CapsLock"}, {Keys.Scroll,"ScrollLock"}, {Keys.Snapshot,"PrintScreen"},
            {Keys.HangulMode,"한/영"}, {Keys.HanjaMode,"한자"},
            {Keys.Oem1,";"}, {Keys.Oemplus,"="}, {Keys.Oemcomma,","}, {Keys.OemMinus,"-"},
            {Keys.OemPeriod,"."}, {Keys.Oem2,"/"}, {Keys.Oem4,"["}, {Keys.Oem5,"\\"},
            {Keys.Oem6,"]"}, {Keys.Oem7,"'"}, {Keys.Oem3,"\u0060"},
            {Keys.Multiply,"Num *"}, {Keys.Add,"Num +"}, {Keys.Subtract,"Num -"},
            {Keys.Divide,"Num /"}, {Keys.Decimal,"Num ."}
        };
        // Keep legacy spelling and VK serialization independent from the compact editor labels.
        static readonly Dictionary<Keys,string> ShortLabels = new Dictionary<Keys,string> {
            {Keys.LButton,"LMB"}, {Keys.RButton,"RMB"}, {Keys.MButton,"MMB"}, {Keys.XButton1,"X1"}, {Keys.XButton2,"X2"},
            {Keys.ShiftKey,"SHFT"}, {Keys.ControlKey,"CTRL"}, {Keys.Menu,"ALT"},
            {Keys.LShiftKey,"LSHFT"}, {Keys.RShiftKey,"RSHFT"},
            {Keys.LControlKey,"LCTRL"}, {Keys.RControlKey,"RCTRL"}, {Keys.LMenu,"LALT"}, {Keys.RMenu,"RALT"},
            {Keys.Back,"Bksp"}, {Keys.Clear,"Clr"}, {Keys.Return,"Ent"}, {Keys.Space,"Spc"},
            {Keys.Prior,"PgUp"}, {Keys.Next,"PgDn"}, {Keys.Insert,"Ins"}, {Keys.Delete,"Del"},
            {Keys.Left,"←"}, {Keys.Up,"↑"}, {Keys.Right,"→"}, {Keys.Down,"↓"},
            {Keys.Capital,"Caps"}, {Keys.Scroll,"ScrL"}, {Keys.NumLock,"NumL"},
            {Keys.Snapshot,"PrtS"}, {Keys.Print,"Prnt"}, {Keys.Pause,"Paus"},
            {Keys.Select,"Sel"}, {Keys.Execute,"Exec"}, {Keys.Sleep,"Slp"},
            {Keys.Multiply,"Num*"}, {Keys.Add,"Num+"}, {Keys.Subtract,"Num-"},
            {Keys.Divide,"Num/"}, {Keys.Decimal,"Num."}, {Keys.Separator,"Num,"},
            {Keys.BrowserBack,"B←"}, {Keys.BrowserForward,"B→"}, {Keys.BrowserRefresh,"BRld"},
            {Keys.BrowserStop,"BStp"}, {Keys.BrowserSearch,"Find"}, {Keys.BrowserFavorites,"Fav"},
            {Keys.BrowserHome,"BHm"}, {Keys.VolumeMute,"Mute"}, {Keys.VolumeDown,"Vol-"},
            {Keys.VolumeUp,"Vol+"}, {Keys.MediaNextTrack,"M→"}, {Keys.MediaPreviousTrack,"M←"},
            {Keys.MediaStop,"MStp"}, {Keys.MediaPlayPause,"MPlay"}, {Keys.LaunchMail,"Mail"},
            {Keys.SelectMedia,"Med"}, {Keys.LaunchApplication1,"App1"}, {Keys.LaunchApplication2,"App2"},
            {Keys.JunjaMode,"Jun"}, {Keys.FinalMode,"Fin"}, {Keys.IMEConvert,"Conv"},
            {Keys.IMENonconvert,"NCnv"}, {Keys.IMEAccept,"IAcp"}, {Keys.IMEModeChange,"IMod"},
            {Keys.Oem102,"O102"}, {Keys.OemClear,"OClr"}, {Keys.Crsel,"CSel"}, {Keys.Exsel,"ESel"},
            {Keys.EraseEof,"EOF"}
        };
        static readonly Dictionary<string,Keys> KeyCodes = BuildKeyCodes();
        internal static bool IsMouse(Keys k)
        {
            return k==Keys.LButton || k==Keys.RButton || k==Keys.MButton || k==Keys.XButton1 || k==Keys.XButton2;
        }
        internal static bool IsSupported(Keys k)
        {
            if (IsMouse(k)) return true;
            // Real single-key VKs only. Reject undefined codes, modifier masks and chords.
            return k>=Keys.Back && k<=Keys.OemClear && k!=Keys.LineFeed && k!=Keys.ProcessKey &&
                k!=Keys.Packet && k!=Keys.NoName && Enum.IsDefined(typeof(Keys),k);
        }
        internal static string FullKeyName(Keys k)
        {
            if (k>=Keys.D0 && k<=Keys.D9) return ((int)k-(int)Keys.D0).ToString(Inv);
            string label;
            return Labels.TryGetValue(k,out label) ? label : k.ToString();
        }
        internal static string KeyName(Keys k)
        {
            if(k>=Keys.NumPad0 && k<=Keys.NumPad9)return "Num"+((int)k-(int)Keys.NumPad0).ToString(Inv);
            string label;
            return ShortLabels.TryGetValue(k,out label) ? label : FullKeyName(k);
        }
        internal static string KeyCode(Keys k)
        {
            if (k==Keys.None) return "";
            if ((k>=Keys.D0 && k<=Keys.D9) || (k>=Keys.A && k<=Keys.Z)) return FullKeyName(k);
            string code;
            return "VK_" + (VkNames.TryGetValue(k,out code) ? code : k.ToString().ToUpperInvariant());
        }
        static Dictionary<string,Keys> BuildKeyCodes()
        {
            var codes = new Dictionary<string,Keys>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in Enum.GetNames(typeof(Keys)))
            {
                var key=(Keys)Enum.Parse(typeof(Keys),name);
                if (!IsSupported(key)) continue;
                codes[name]=key;
                codes[FullKeyName(key)]=key;
                codes[KeyName(key)]=key;
                codes[KeyCode(key)]=key;
                codes["VK_"+name]=key;
                string vk;
                if (VkNames.TryGetValue(key,out vk)) codes[vk]=key;
            }
            return codes;
        }
        internal static Keys ParseKey(string raw)
        {
            Keys key;
            if (raw!=null && KeyCodes.TryGetValue(raw.Trim(),out key)) return key;
            throw new InvalidDataException("지원하지 않는 키입니다. " + raw);
        }

        // A generic modifier overlaps its individual left/right variants.
        internal static Keys Family(Keys key)
        {
            switch (key)
            {
                case Keys.LControlKey: case Keys.RControlKey: return Keys.ControlKey;
                case Keys.LShiftKey: case Keys.RShiftKey: return Keys.ShiftKey;
                case Keys.LMenu: case Keys.RMenu: return Keys.Menu;
                default: return key;
            }
        }
        internal static bool Overlaps(Keys a, Keys b)
        {
            return a!=Keys.None && b!=Keys.None && (a==b || Family(a)==b || Family(b)==a);
        }
        static void CheckKey(Keys k, string role, Dictionary<Keys,string> used=null)
        {
            if (!IsSupported(k)) throw new InvalidDataException(role+"에 키보드 키나 마우스 버튼을 지정하세요.");
            if (used==null) return;
            foreach (var other in used)
                if (Overlaps(k,other.Key))
                    throw new InvalidDataException(role+"의 "+KeyName(k)+" 키가 "+other.Value+"와 중복됩니다.");
            used.Add(k,role);
        }
        static void Range(int n, int low, int high, string label)
        {
            if(n<low || n>high)
                throw new InvalidDataException(label+" 값은 "+low+" ~ "+high+" 범위여야 합니다.");
        }
        // Slot zero is for programmatically added rows. Reserve all explicit rows before assigning it.
        static T[] Rows<T>(IEnumerable<T> items, int count, Func<T,int> slot, string label) where T:class
        {
            var rows=new T[count];
            var pending=new List<T>();
            foreach (T item in items)
            {
                if (item==null) throw new InvalidDataException(label+" 항목이 비어 있습니다.");
                int index=slot(item);
                if (index==0) { pending.Add(item); continue; }
                Range(index,1,count,label+" 행");
                if (rows[index-1]!=null) throw new InvalidDataException(label+" "+index+"행이 중복됩니다.");
                rows[index-1]=item;
            }
            foreach (T item in pending)
            {
                int index=Array.IndexOf(rows,null);
                if (index<0) throw new InvalidDataException(label+"는 최대 "+count+"개입니다.");
                rows[index]=item;
            }
            return rows;
        }
        internal KeyRule[] RuleRows() { return Rows(Rules.Concat(DisabledRules),9,r=>r.Slot,"동작 키"); }
        internal KeySequence[] SequenceRows() { return Rows(Sequences,4,s=>s.Slot,"연속키"); }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Window) || Window.Length>512 || Window.Any(char.IsControl))
                throw new InvalidDataException("대상 창 이름을 확인하세요.");
            Range(MinPress,0,10000,"최소 누름 시간");
            Range(MaxPress,MinPress,10000,"최대 누름 시간");
            Range(ExtraStarts.Count,0,4,"추가 시작 키 개수");
            Range(Stops.Count,1,12,"종료 키 개수");
            Range(Pauses.Count,0,5,"일시 멈춤 키 개수");
            var controls=new Dictionary<Keys,string>();
            // A shared start/stop key toggles the run in legacy INPUT profiles.
            CheckKey(Start,"시작 키 1",Stops.Contains(Start) ? null : controls);
            for (int i=0;i<Stops.Count;i++) CheckKey(Stops[i],"종료 키 "+(i+1),controls);
            for (int i=0;i<ExtraStarts.Count;i++) CheckKey(ExtraStarts[i],"시작 키 "+(i+2),controls);
            for (int i=0;i<Pauses.Count;i++) CheckKey(Pauses[i],"일시 멈춤 키 "+(i+1),controls);
            var sequences=SequenceRows();
            for (int i=0;i<sequences.Length;i++)
                if (sequences[i]!=null) CheckKey(sequences[i].Trigger,"연속키 "+(i+1)+" 실행 키");
            var rows=RuleRows();
            for (int i=0;i<rows.Length;i++)
            {
                KeyRule r=rows[i];
                if (r==null) continue;
                string label="동작 키 "+(i+1);
                bool disabled=DisabledRules.Contains(r);
                CheckKey(r.Key,label);
                Range(r.Interval,(disabled || r.Hold) ? 0 : 1,MaxTime,label+" 반복 시간");
                Range(r.Delay,0,MaxTime,label+" 지연 시간");
                Range(r.RandomMs,0,MaxTime,label+" 랜덤 시간");
                Range(r.PressMs,0,10000,label+" 누름 시간");
            }
            for (int i=0;i<sequences.Length;i++)
            {
                KeySequence s=sequences[i];
                if (s==null) continue;
                string label="연속키 "+(i+1);
                if (s.Type!=0 && s.Type!=2)throw new InvalidDataException(label+" 동작 타입은 반복 또는 해제만 가능합니다.");
                Range(s.Steps.Count,1,32,label+" 단계 수");
                for (int j=0;j<s.Steps.Count;j++)
                {
                    SequenceStep step=s.Steps[j];
                    string row=label+"의 "+(j+1)+"단계";
                    if (step==null) throw new InvalidDataException(row+"에 키를 지정하세요.");
                    CheckKey(step.Key,row);
                    Range(step.WaitMs,0,MaxTime,row+" 대기 시간");
                }
            }
        }

        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        // UTF-32 LE and UTF-16 LE share the first two bytes. Match the longest BOM first.
        static readonly Encoding[] MarkedEncodings={
            new UTF32Encoding(false,true,true),new UTF32Encoding(true,true,true),
            new UTF8Encoding(true,true),new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true)
        };
        static string Decode(string path,out string name)
        {
            if (new FileInfo(path).Length > 256 * 1024)
                throw new InvalidDataException("설정 파일이 너무 큽니다.");
            byte[] bytes=File.ReadAllBytes(path);
            Encoding encoding=Utf8;
            int offset=0;
            foreach(var candidate in MarkedEncodings){
                var bom=candidate.GetPreamble();
                if(!bytes.Take(bom.Length).SequenceEqual(bom))continue;
                encoding=candidate;
                offset=bom.Length;
                break;
            }
            // Honor an explicit BOM even on invalid input. Only unmarked text can fall back to CP949.
            try{
                string text;
                try{
                    text=encoding.GetString(bytes,offset,bytes.Length-offset);
                }catch(DecoderFallbackException){
                    if(offset!=0)throw;
                    encoding=Encoding.GetEncoding(949,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                    text=encoding.GetString(bytes);
                }
                if(text.IndexOf('\0')>=0)throw new InvalidDataException("설정 파일에 잘못된 문자가 있습니다.");
                name=encoding.CodePage==949 ? "CP949" : encoding.WebName.ToUpperInvariant();
                return text;
            }catch(DecoderFallbackException e){
                throw new InvalidDataException("설정 파일의 문자 인코딩을 확인하세요.",e);
            }
        }

        // Parse all profile sections from the same snapshot. INPUT.ini supplies delays only.
        static Dictionary<string,Dictionary<string,string>> Sections(string path,bool system,out string encoding)
        {
            var sections=new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string,string> entries=null;
            using (var reader = new StringReader(Decode(path,out encoding)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    if (line[0] == '[')
                    {
                        string section=line.ToUpperInvariant();
                        entries=null;
                        if(system && section!="[SYSTEM]")continue;
                        if(!system && section=="[SYSTEM]")
                            throw new InvalidDataException("시스템 설정 파일은 키 프로필로 사용할 수 없습니다.");
                        if(sections.ContainsKey(section))throw new InvalidDataException("중복 설정 구역이 있습니다. "+line);
                        sections[section]=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                        if(system || section=="[SETTING]" || section=="[KEYWINDOW]")entries=sections[section];
                        continue;
                    }
                    if (entries==null) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 1) throw new InvalidDataException("잘못된 설정 줄이 있습니다.");
                    string key = line.Substring(0, eq).Trim();
                    if (entries.ContainsKey(key)) throw new InvalidDataException("중복 설정 항목이 있습니다.");
                    entries.Add(key, line.Substring(eq + 1).Trim());
                }
            }
            return sections;
        }

        static string Get(Dictionary<string, string> data, string key)
        {
            string value;
            return data.TryGetValue(key, out value) ? value : "";
        }

        static int Number(Dictionary<string, string> data, string key, int low, int high, int fallback)
        {
            int n;
            if (!data.ContainsKey(key)) return fallback;
            if (!int.TryParse(data[key], NumberStyles.None, CultureInfo.InvariantCulture, out n)
                || n < low || n > high)
                throw new InvalidDataException(key + " 값은 " + low + " ~ " + high + " 범위여야 합니다.");
            return n;
        }

        static void CheckLegacyOptions(Dictionary<string,string> data, List<string> omitted)
        {
            bool boost=false, area=false, logOutput=false;
            foreach (var entry in data)
            {
                string key = entry.Key.ToUpperInvariant();
                if (entry.Value.Length == 0) continue;
                if (key.StartsWith("KEYBOOST") || key.StartsWith("KEYSKILLBOOST")
                    || ((key.StartsWith("CHECKSTARTBOOST") || key.StartsWith("TIMESKILLBOOST") ||
                        key.StartsWith("TIMESKILLRANDOMBOOST")) && entry.Value!="0"))
                { boost=true; continue; }
                if (key.StartsWith("CLICKPASS")) { area=true; continue; }
                if (key=="ENABLELOGOUT" && entry.Value!="0") { logOutput=true; continue; }
                if (key.StartsWith("KEY") && !Regex.IsMatch(key, @"^KEY(START|SKILL[1-9]|STOP(0[1-9]|1[0-2])|PAUSE[1-5])$"))
                    throw new InvalidDataException("지원하지 않는 키 설정입니다. " + entry.Key);
            }
            if (boost) omitted.Add("단일 키 제외");
            if (area) omitted.Add("마우스 영역 제외");
            if (logOutput) omitted.Add("INPUT 로그 출력 설정 제외");
        }

        internal static Profile Read(string path)
        {
            path=Path.GetFullPath(path);
            string encoding;
            var sections=Sections(path,false,out encoding);
            Dictionary<string,string> d,ext;
            if(!sections.TryGetValue("[KEYWINDOW]",out ext))
                ext=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string version=Get(ext,"FormatVersion");
            bool native=version==CurrentFormat;
            if(sections.ContainsKey("[KEYWINDOW]") && !native && version!="1")
                throw new InvalidDataException("지원하지 않는 KeyWindow 파일 버전입니다.");
            var omitted=new List<string>();
            if(native){
                if(sections.Count!=1)throw new InvalidDataException("KeyWindow 전용 파일에는 [KeyWindow] 구역만 사용할 수 있습니다.");
                d=ext;
            }else{
                if(!sections.TryGetValue("[SETTING]",out d))
                    throw new InvalidDataException("키 프로필이 아닌 설정 파일입니다.");
                CheckLegacyOptions(d,omitted);
            }
            var p=new Profile { Name=Path.GetFileNameWithoutExtension(path), Window=Get(d,"Window"),
                format=version,SourceEncoding=encoding };
            if (p.Window.Length==0 || Get(d,"KeyStart").Length==0)
                throw new InvalidDataException("대상 창과 시작 키가 지정된 설정 파일이 필요합니다.");
            if (p.IsLegacy)
            {
                string system=Path.Combine(Path.GetDirectoryName(path),"INPUT.ini");
                Dictionary<string,string> sys;
                if (File.Exists(system) && Sections(system,true,out encoding).TryGetValue("[SYSTEM]",out sys))
                {
                    p.MinPress=Number(sys,"KeyUpDelayMin",0,10000,p.MinPress);
                    p.MaxPress=Number(sys,"KeyUpDelayMax",p.MinPress,10000,Math.Max(p.MaxPress,p.MinPress));
                }
            }
            else
            {
                const string common=@"FORMATVERSION|MINPRESS|MAXPRESS|EXTRASTART[2-5]|TRIGGER[1-4]|SEQUENCETYPE[1-4]|STEPS[1-4]|PRESSMS[1-9]";
                const string controls=@"WINDOW|KEYSTART|KEYSTOP(0[1-9]|1[0-2])|KEYPAUSE[1-5]|USERANDOM|(KEYSKILL|TYPESKILL|SKIPSKILL|TIMESKILL(DELAY|RANDOM)?)[1-9]";
                string valid="^("+common+"|"+(native ? controls : "BACKGROUNDTRIGGERS")+")$";
                foreach (string key in ext.Keys)
                    if (!Regex.IsMatch(key.ToUpperInvariant(),valid))
                        throw new InvalidDataException("알 수 없는 KeyWindow 설정입니다. "+key);
                p.MinPress=Number(ext,"MinPress",0,10000,p.MinPress);
                p.MaxPress=Number(ext,"MaxPress",p.MinPress,10000,Math.Max(p.MaxPress,p.MinPress));
                for (int i=2;i<=5;i++)
                {
                    string start=Get(ext,"ExtraStart"+i);
                    if (start!="") p.ExtraStarts.Add(ParseKey(start));
                }
                for (int i=1;i<=4;i++)
                {
                    string trigger=Get(ext,"Trigger"+i), steps=Get(ext,"Steps"+i);
                    int type=Number(ext,"SequenceType"+i,0,2,0);
                    // Keep the original wire values. Never turn a retired hold into an endless loop.
                    if (type==1){type=2;p.ConvertedSequenceHold=true;}
                    if (trigger=="" && steps=="" && type==0) continue;
                    if (trigger=="" || steps=="") throw new InvalidDataException("연속키 "+i+"의 실행 키와 단계를 모두 지정하세요.");
                    var seq=new KeySequence { Slot=i, Type=type, Trigger=ParseKey(trigger) };
                    foreach (string token in steps.Split(','))
                    {
                        int ms;
                        string[] pair=token.Split(':');
                        if (pair.Length!=2 || !int.TryParse(pair[1].Trim(),NumberStyles.None,Inv,out ms))
                            throw new InvalidDataException("연속키 "+i+"의 단계 형식을 확인하세요.");
                        seq.Steps.Add(new SequenceStep { Key=ParseKey(pair[0]), WaitMs=ms });
                    }
                    p.Sequences.Add(seq);
                }
            }
            p.Start=ParseKey(d["KeyStart"]);
            for (int i=1;i<=12;i++)
            {
                string stop=Get(d,"KeyStop"+i.ToString("00",Inv));
                if (stop!="") p.Stops.Add(ParseKey(stop));
            }
            for (int i=1;i<=5;i++)
            {
                string pause=Get(d,"KeyPause"+i);
                if (pause!="") p.Pauses.Add(ParseKey(pause));
            }
            p.RandomEnabled=Number(d,"UseRandom",0,1,0)==1;
            for (int i=1;i<=9;i++)
            {
                string value=Get(d,"KeySkill"+i);
                if (value=="") continue;
                int type=Number(d,"TypeSkill"+i,0,2,0);
                var r=new KeyRule {
                    Slot=i, Key=ParseKey(value), Hold=type==1, Pause=Number(d,"SkipSkill"+i,0,1,0)==1,
                    Interval=Number(d,"TimeSkill"+i,0,MaxTime,0), Delay=Number(d,"TimeSkillDelay"+i,0,MaxTime,0),
                    RandomMs=Number(d,"TimeSkillRandom"+i,0,MaxTime,0), PressMs=Number(ext,"PressMs"+i,0,10000,0)
                };
                if (type==2) p.DisabledRules.Add(r);
                else p.Rules.Add(r);
            }
            if (omitted.Count>0)p.ImportWarning=string.Join(", ",omitted);
            p.Validate();
            return p;
        }

        internal string Serialize()
        {
            var data=new StringBuilder();
            data.Append("[KeyWindow]\nFormatVersion=").Append(CurrentFormat).Append('\n');
            Action<string,string> write=(key,value)=>data.Append(key).Append('=').Append(value).Append('\n');
            write("Window",Window.Trim());
            write("KeyStart",KeyCode(Start));
            for(int i=0;i<ExtraStarts.Count;i++)write("ExtraStart"+(i+2),KeyCode(ExtraStarts[i]));
            for(int i=0;i<Stops.Count;i++)write("KeyStop"+(i+1).ToString("00",Inv),KeyCode(Stops[i]));
            for(int i=0;i<Pauses.Count;i++)write("KeyPause"+(i+1),KeyCode(Pauses[i]));
            write("UseRandom",RandomEnabled ? "1" : "0");
            write("MinPress",MinPress.ToString(Inv));
            write("MaxPress",MaxPress.ToString(Inv));
            var rows=RuleRows();
            for(int i=0;i<rows.Length;i++){
                KeyRule r=rows[i];
                if(r==null)continue;
                string slot=(i+1).ToString(Inv);
                write("KeySkill"+slot,KeyCode(r.Key));
                write("TypeSkill"+slot,DisabledRules.Contains(r) ? "2" : r.Hold ? "1" : "0");
                if(r.Pause)write("SkipSkill"+slot,"1");
                if(r.Interval!=0)write("TimeSkill"+slot,r.Interval.ToString(Inv));
                if(r.Delay!=0)write("TimeSkillDelay"+slot,r.Delay.ToString(Inv));
                if(r.RandomMs!=0)write("TimeSkillRandom"+slot,r.RandomMs.ToString(Inv));
                if(r.PressMs!=0)write("PressMs"+slot,r.PressMs.ToString(Inv));
            }
            var sequences=SequenceRows();
            for (int i=1;i<=sequences.Length;i++)
            {
                KeySequence s=sequences[i-1];
                if (s==null) continue;
                write("Trigger"+i,KeyCode(s.Trigger));
                write("SequenceType"+i,s.Type.ToString(Inv));
                write("Steps"+i,string.Join(",",s.Steps.Select(step=>KeyCode(step.Key)+":"+step.WaitMs.ToString(Inv))));
            }
            return data.ToString();
        }

        static string BackupPath(string path)
        {
            string backup=path+".bak";
            for(int n=1;File.Exists(backup) || Directory.Exists(backup);n++)
                backup=path+"."+n.ToString(Inv)+".bak";
            return backup;
        }

        internal string Save(string path)
        {
            Validate();
            path=Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path),".ini",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("확장자가 .ini인 파일을 지정하세요.");
            if (string.Equals(Path.GetFileName(path),"INPUT.ini",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("기존 INPUT의 시스템 설정 파일은 덮어쓸 수 없습니다. 다른 이름을 지정하세요.");
            bool replace=File.Exists(path);
            // Save As can target a different profile. Back up the actual destination on conversion.
            string backup=null;
            if(replace && new FileInfo(path).Length!=0 && Read(path).format!=CurrentFormat)
                backup=BackupPath(path);
            string temp=Path.Combine(Path.GetDirectoryName(path),".KeyWindow-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try
            {
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    var bytes=Utf8.GetBytes(Serialize());
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                if (replace) File.Replace(temp,path,backup);
                else File.Move(temp,path);
            }
            finally { if (created && File.Exists(temp)) File.Delete(temp); }
            Name=Path.GetFileNameWithoutExtension(path);
            format=CurrentFormat;
            SourceEncoding="UTF-8";
            ImportWarning=null;
            ConvertedSequenceHold=false;
            return backup;
        }
    }
}
