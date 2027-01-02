using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows.Forms;
using KeyWindow;

class Test
{
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
    static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Unexpectedly accepted "+label);
    }

    static string NativeText(string path)
    {
        string text=new UTF8Encoding(false,true).GetString(File.ReadAllBytes(path));
        Check(text.StartsWith("[KeyWindow]\nFormatVersion=2\n",StringComparison.Ordinal) &&
            !text.Contains('\r') && text.EndsWith("\n",StringComparison.Ordinal) && !text.Contains("\n["),
            "single KeyWindow v2 section, strict UTF-8 without BOM and LF");
        Check(!text.Contains("Boost") && !text.Contains("ClickPass") && !text.Contains("EnableLogOut") &&
            !text.Contains("BackgroundTriggers") && !text.Contains("=\n"),"omit INPUT options and empty assignments");
        return text;
    }

    static void Original(string original, string path)
    {
        Profile p=Profile.Read(original), q=TestProfiles.WithRules();
        Check(p.Name==Path.GetFileNameWithoutExtension(original) && p.Window==q.Window &&
            p.MinPress==q.MinPress && p.MaxPress==q.MaxPress,"legacy values");
        Check(p.Start==q.Start && p.Stops.SequenceEqual(q.Stops) && p.Pauses.SequenceEqual(q.Pauses)
            && p.Rules.Count==q.Rules.Count && p.RandomEnabled && p.IsLegacy,"legacy controls");
        for (int i=0;i<p.Rules.Count;i++)
        {
            KeyRule a=p.Rules[i], b=q.Rules[i];
            Check(a.Key==b.Key && a.Pause==b.Pause && a.Delay==b.Delay && a.Slot==i+1,"legacy row");
            if (a.Key==Keys.D4)
            {
                Check(a.Hold && a.PressMs==0 && a.Interval==200 && a.RandomMs==50,"original D4 settings");
                Check(b.Hold && b.Pause && b.Interval==a.Interval && b.RandomMs==a.RandomMs && b.PressMs==0,"default D4 hold");
            }
            else Check(a.Hold==b.Hold && a.Interval==b.Interval && a.RandomMs==b.RandomMs && a.PressMs==b.PressMs,"legacy timing");
        }
        p.Save(path);
        NativeText(path);
        Check(!p.IsLegacy && !Profile.Read(path).IsLegacy,"version after saving");
        Console.WriteLine("PASS original INPUT profile, D4 hold and KeyWindow UTF-8 output");
    }
    static void Fixtures(string path)
    {
        const string text="[SETTING]\nWindow=Example\nKeyStart=VK_F1\nKeyStop01=VK_F2\nKeySkill1=1\nTimeSkill1=500\n";
        File.WriteAllText(path,text+"KeySkill2=4\nTypeSkill2=0\nTimeSkill2=100\n",Encoding.UTF8);
        KeyRule repeat=Profile.Read(path).Rules.Single(r=>r.Key==Keys.D4);
        Check(!repeat.Hold && repeat.Interval==100,"Explicit D4 repeat");
        foreach (string extra in new[]{"KeyPause1=Ctrl+A","KeyPause5=VK_F2",
            "TimeSkillDelay1=-1","KeyStart=1","TypeSkill1=3","KeySkill10=E","KeyPause6=I",
            "[KeyWindow]\nFormatVersion=1\nTrigger1=B\nSteps1=A:100\nSequenceType1=3","KeyPause1=VK_CONTROL\nKeyPause2=VK_LCONTROL",
            "[KeyWindow]\nFormatVersion=2","[KeyWindow]\nFormatVersion=1\nTrigger1=F6", "[KeyWindow]\nFormatVersion=1\nSteps1=A:5",
            "[KeyWindow]\nFormatVersion=1\nTrigger3=F5\nSteps3=A:-1","[KeyWindow]\nFormatVersion=1\nTrigger5=F7"})
        {
            File.WriteAllText(path,text+extra,Encoding.UTF8);
            Reject(()=>Profile.Read(path),extra);
        }
        File.WriteAllText(path,text+"KeyPause1=VK_NUMPAD1\nKeyPause2=VK_LEFT\nKeyPause3=VK_D2\nKeyPause4=VK_A\nKeyPause5=VK_CONTROL",Encoding.Unicode);
        Profile p=Profile.Read(path);
        Check(p.Pauses.SequenceEqual(new[]{Keys.NumPad1,Keys.Left,Keys.D2,Keys.A,Keys.ControlKey}),"VK and UTF16");
        File.WriteAllText(path,text+"TypeSkill7=2\nKeySkill7=VK_LBUTTON\nTimeSkill7=200\n",Encoding.Unicode);
        var first=File.ReadAllBytes(path);
        p=Profile.Read(path);
        Check(p.DisabledRules.Single().Key==Keys.LButton && p.Rules.Count==1,"disabled mouse not an action");
        p.Save(path);
        Check(first.SequenceEqual(File.ReadAllBytes(path+".bak")),"back up INPUT even with no omitted options");
        p=Profile.Read(path);
        Check(p.DisabledRules.Single().Slot==7 && p.DisabledRules[0].Interval==200,"legacy disabled details");
        p.Rules.Add(p.DisabledRules[0]);
        p.DisabledRules.Clear();
        p.Save(path);
        Check(Profile.Read(path).Rules.Single(r=>r.Slot==7).Key==Keys.LButton,"enable an old mouse row");
        Check(first.SequenceEqual(File.ReadAllBytes(path+".bak")) && !File.Exists(path+".1.bak"),
            "repeated native saves leave the original backup alone");
        string imported=text.Replace("VK_F1","VK_XBUTTON1").Replace("VK_F2","VK_XBUTTON2")
            +"KeyPause3=VK_LBUTTON\nKeySkill2=VK_RBUTTON\nTypeSkill2=1\nKeySkillBoost3=F\nClickPass1=area\nEnableLogOut=1\n";
        File.WriteAllText(path,imported,Encoding.Unicode);
        var second=File.ReadAllBytes(path);
        p=Profile.Read(path);
        Check(p.IsLegacy && p.ImportWarning!=null && p.ImportWarning.Contains("단일 키 제외") &&
            p.ImportWarning.Contains("마우스 영역 제외") && p.ImportWarning.Contains("INPUT 로그 출력 설정 제외") &&
            p.Start==Keys.XButton1 && p.Stops.Single()==Keys.XButton2 && p.Pauses.Single()==Keys.LButton &&
            p.Rules.Single(r=>r.Slot==2).Key==Keys.RButton && p.DisabledRules.Count==0,"legacy omissions preserve buttons");
        p.Save(path);
        Check(first.SequenceEqual(File.ReadAllBytes(path+".bak")) && second.SequenceEqual(File.ReadAllBytes(path+".1.bak")),
            "an occupied backup name preserves both distinct INPUT originals");
        NativeText(path);
        var converted=Profile.Read(path);
        Check(!p.IsLegacy && p.ImportWarning==null && !converted.IsLegacy && converted.ImportWarning==null &&
            converted.Pauses.Single()==Keys.LButton && converted.Rules.Single(r=>r.Slot==2).Key==Keys.RButton,
            "unsupported options are dropped once, supported buttons survive");
        File.Delete(path);
        Console.WriteLine("PASS legacy disabled rows, unsupported option import, VK names and invalid inputs");
    }
    static void MouseButtonsRoundTrip(string path)
    {
        var buttons=new[]{Keys.LButton,Keys.RButton,Keys.MButton,Keys.XButton1,Keys.XButton2};
        Check(buttons.All(Profile.IsMouse) && buttons.All(Profile.IsSupported) &&
            buttons.Select(Profile.KeyName).SequenceEqual(new[]{"LMB","RMB","MMB","X1","X2"}),"mouse labels");
        Check(!Profile.IsMouse(Keys.D1) && !Profile.IsMouse(Keys.Cancel) && !Profile.IsSupported(Keys.Cancel) &&
            !Profile.IsSupported(Keys.Control|Keys.RButton) && Profile.ParseKey("1")==Keys.D1,"mouse and keyboard VK boundaries");
        File.WriteAllText(path,"[SETTING]\nWindow=Example\nKeyStart=VK_XBUTTON1\nKeyStop01=VK_XBUTTON2\n"+
            "KeyPause1=VK_MBUTTON\nKeySkill1=VK_RBUTTON\nTypeSkill1=1\nKeySkill2=VK_LBUTTON\nTimeSkill2=350\n",Encoding.Unicode);
        var p=Profile.Read(path);
        Check(p.IsLegacy && p.ImportWarning==null && p.Rules.Count==2 && p.DisabledRules.Count==0,"legacy mouse import");
        p.ExtraStarts.Add(Keys.LButton);
        var seq=new KeySequence { Trigger=Keys.RButton };
        seq.Steps.Add(new SequenceStep { Key=Keys.A, WaitMs=100 });
        seq.Steps.Add(new SequenceStep { Key=Keys.MButton, WaitMs=200 });
        p.Sequences.Add(seq);
        p.Save(path);
        string text=NativeText(path);
        Check(text.Contains("ExtraStart2=VK_LBUTTON") && text.Contains("Trigger1=VK_RBUTTON") &&
            text.Contains("Steps1=A:100,VK_MBUTTON:200"),"stable mouse VK names");
        var q=Profile.Read(path);
        Check(!q.IsLegacy && q.ImportWarning==null && q.Start==Keys.XButton1 && q.ExtraStarts.Single()==Keys.LButton &&
            q.Stops.Single()==Keys.XButton2 && q.Pauses.Single()==Keys.MButton && q.Rules[0].Key==Keys.RButton &&
            q.Rules[0].Hold && q.Rules[1].Key==Keys.LButton && !q.Rules[1].Hold && q.Rules[1].Interval==350 &&
            q.Sequences.Single().Trigger==Keys.RButton && q.Sequences[0].Steps[1].Key==Keys.MButton,"native mouse round-trip");
        q.Pauses.Add(Keys.XButton2);
        Reject(q.Validate,"mouse pause duplicates stop");
        Console.WriteLine("PASS mouse buttons in INPUT controls, rules, extra starts, sequences and duplicate checks");
    }
    static void InputEncodings(string folder)
    {
        const string title="디아블로 IV 한글 창";
        const string input="[SETTING]\r\nKeyStart=VK_F1\r\nKeyStop01=VK_F2\r\nWindow="+title;
        var korean=Encoding.GetEncoding(949,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        foreach(var encoding in new[]{Encoding.Unicode,Encoding.BigEndianUnicode,new UTF8Encoding(true),new UTF8Encoding(false),korean})
        {
            byte[] bom=encoding.GetPreamble();
            string label=encoding.CodePage+"-"+bom.Length;
            string path=Path.Combine(folder,"encoding-"+label+".ini");
            byte[] original=bom.Concat(encoding.GetBytes(input)).ToArray();
            File.WriteAllBytes(path,original);
            var p=Profile.Read(path);
            Check(p.IsLegacy && p.Window==title,"decode Korean INPUT "+label);
            p.Save(path);
            Check(original.SequenceEqual(File.ReadAllBytes(path+".bak")) &&
                NativeText(path).Contains("Window="+title+"\n") && Profile.Read(path).Window==title,
                "preserve backup bytes and Korean title after UTF-8 conversion "+label);
        }
        // The first body is valid CP949, but its explicit BOM forbids falling back to CP949.
        string damaged=Path.Combine(folder,"damaged.ini");
        foreach(var bytes in new[]{new UTF8Encoding(true).GetPreamble().Concat(korean.GetBytes(input)).ToArray(),
            Encoding.ASCII.GetBytes(input.Replace(title,"Example")).Concat(new byte[]{0x81}).ToArray()})
        {
            File.WriteAllBytes(damaged,bytes);
            Reject(()=>Profile.Read(damaged),"invalid text encoding");
            Reject(()=>Profile.Empty().Save(damaged),"overwrite corrupt text");
            Check(bytes.SequenceEqual(File.ReadAllBytes(damaged)) && !File.Exists(damaged+".bak"),
                "undecodable source survives attempted conversion");
        }
        Console.WriteLine("PASS Korean UTF-16 LE/BE, UTF-8 with and without BOM, CP949 and malformed input");
    }
    static void InputCompatibility(string folder)
    {
        // Keep the simulated INPUT.ini away from both personal and other test profiles.
        string dir=Path.Combine(folder,Guid.NewGuid().ToString("N"));
        string system=Path.Combine(dir,"INPUT.ini"),source=Path.Combine(dir,"legacy.ini"),saved=Path.Combine(dir,"saved.ini");
        const string setting="[SETTING]\r\nWindow=Example\r\nKeyStart=VK_F1\r\nKeyStop01=VK_F2\r\n";
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(source,setting,Encoding.Unicode);
            foreach (int max in new[]{90,0})
            {
                File.WriteAllText(system,"[SYSTEM]\r\nKeyUpDelayMin=0\r\nKeyUpDelayMax="+max+"\r\nEnableLogOut=1\r\n",Encoding.Unicode);
                var before=File.ReadAllBytes(system);
                var p=Profile.Read(source);
                Check(p.IsLegacy && p.ImportWarning==null && p.MinPress==0 && p.MaxPress==max,"INPUT zero delay");
                p.Save(saved);
                Reject(()=>p.Save(system),"overwrite INPUT.ini");
                Check(before.SequenceEqual(File.ReadAllBytes(system)),"preserved INPUT system settings");
                var q=Profile.Read(saved);
                Check(!q.IsLegacy && q.MinPress==0 && q.MaxPress==max && q.ImportWarning==null,"native zero delay");
            }
            Console.WriteLine("PASS INPUT zero-to-90 and zero-to-zero press times round-trip without changing INPUT.ini");
            foreach (string range in new[]{"-1,90","2,1","0,10001","10001,10001"})
            {
                var pair=range.Split(',');
                File.WriteAllText(system,"[SYSTEM]\r\nKeyUpDelayMin="+pair[0]+"\r\nKeyUpDelayMax="+pair[1],Encoding.Unicode);
                Reject(()=>Profile.Read(source),"invalid INPUT delay "+range);
                File.WriteAllText(saved,setting+"[KeyWindow]\r\nFormatVersion=1\r\nMinPress="+pair[0]+"\r\nMaxPress="+pair[1],Encoding.Unicode);
                Reject(()=>Profile.Read(saved),"invalid native delay "+range);
            }
            File.Delete(system);
            File.WriteAllText(source,setting+"EnableLogOut=1\r\n",Encoding.Unicode);
            var original=File.ReadAllBytes(source);
            var log=Profile.Read(source);
            Check(log.ImportWarning!=null && log.ImportWarning.Contains("INPUT 로그 출력 설정 제외"),"log output warning");
            File.Delete(saved);
            log.Save(saved);
            NativeText(saved);
            Check(original.SequenceEqual(File.ReadAllBytes(source)) && !File.Exists(source+".bak") && !File.Exists(saved+".bak"),
                "Save As to a new file keeps the INPUT source intact without any backup");
            Profile.Empty().Save(source);
            Check(original.SequenceEqual(File.ReadAllBytes(source+".bak")) && Profile.Read(source).Window==Profile.Empty().Window,
                "Save As over another INPUT file backs up the destination, even for a new profile");
            Console.WriteLine("PASS invalid press ranges rejected, INPUT import and Save As protect the correct file");
        }
        finally
        {
            File.Delete(saved);
            File.Delete(source);
            File.Delete(source+".bak");
            File.Delete(system);
            Directory.Delete(dir);
        }
    }
    static void RoundTrip(string path)
    {
        Profile p=Profile.Empty();
        p.Save(path);
        p=Profile.Read(path);
        Check(p.Rules.Count==0 && p.Sequences.Count==0 && p.Start==Keys.F1 && p.Stops.SequenceEqual(new[]{Keys.F2}),"empty");
        p.DisabledRules.Add(new KeyRule { Slot=8, Key=Keys.F1, RandomMs=9 });
        p.Save(path);
        p=Profile.Read(path);
        Check(p.DisabledRules.Single().Slot==8 && p.Rules.Count==0,"only disabled rows");
        p.Start=Keys.F2;
        p.Stops[0]=Keys.F8;
        p.Pauses.Add(Keys.Escape);
        p.MinPress=23;
        p.MaxPress=68;
        p.RandomEnabled=false;
        var s=new KeySequence { Slot=4, Trigger=Keys.F9, Type=2 };
        s.Steps.Add(new SequenceStep { Key=Keys.A, WaitMs=200 });
        s.Steps.Add(new SequenceStep { Key=Keys.Oemcomma, WaitMs=20 });
        s.Steps.Add(new SequenceStep { Key=Keys.A, WaitMs=0 });
        p.Sequences.Add(s);
        p.Save(path);
        p=Profile.Read(path);
        Check(p.Rules.Count==0 && p.Sequences.Count==1 && p.Start==Keys.F2 && p.Stops[0]==Keys.F8,"sequence only, remap stop");
        s=p.Sequences.Single();
        Check(s.Trigger==Keys.F9 && s.Type==2 && s.Slot==4 && s.Steps.Select(step=>step.Key).SequenceEqual(new[]{Keys.A,Keys.Oemcomma,Keys.A})
            && s.Steps.Select(step=>step.WaitMs).SequenceEqual(new[]{200,20,0}),"sequence round-trip");
        p.Rules.Add(new KeyRule { Key=Keys.A, Pause=true, Interval=520, RandomMs=76, Delay=45, PressMs=35 });
        p.Rules.Add(new KeyRule { Slot=1, Key=Keys.D4, Hold=true });
        p.Save(path);
        var q=Profile.Read(path);
        KeyRule a=q.Rules.Single(r=>r.Key==Keys.A);
        Check(a.Slot==2 && a.Interval==520 && a.Pause && a.RandomMs==76 && a.Delay==45 && a.PressMs==35,"mixed rows");
        Check(!q.RandomEnabled && q.MinPress==23 && q.MaxPress==68 && q.Sequences.Single().Slot==4,"native settings");
        string setting=NativeText(path);
        Check(setting.Contains("TypeSkill8=2") && setting.Contains("KeyStart=VK_F2") && setting.Contains("SequenceType4=2") &&
            setting.Contains("Steps4=A:200,VK_OEM_COMMA:20,A:0") && !setting.Contains("KeySkill3="),"sparse native rules and sequences");
        const string v1="[SETTING]\r\nWindow=디아블로 IV\r\nKeyStart=VK_F2\r\nKeyStop01=VK_F8\r\nKeySkill2=A\r\nTimeSkill2=520\r\n"+
            "[KeyWindow]\r\nFormatVersion=1\r\nExtraStart2=VK_XBUTTON1\r\nMinPress=23\r\nMaxPress=68\r\nPressMs2=35\r\n"+
            "Trigger4=VK_F9\r\nSequenceType4=1\r\nSteps4=A:200,VK_OEM_COMMA:20,A:0\r\n";
        File.WriteAllText(path,v1,Encoding.Unicode);
        var before=File.ReadAllBytes(path);
        var old=Profile.Read(path);
        Check(!old.IsLegacy && before.SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(path+".bak"),
            "opening a v1 KeyWindow profile is read-only");
        var converted=old.Sequences.Single();
        Check(old.ConvertedSequenceHold && converted.Type==2 && converted.Trigger==Keys.F9 && converted.Steps[1].WaitMs==20,
            "retired sequence hold becomes disabled with the steps intact");
        old.Save(path);
        var upgraded=Profile.Read(path);
        Check(before.SequenceEqual(File.ReadAllBytes(path+".bak")) && NativeText(path).Contains("Window=디아블로 IV\n") &&
            !upgraded.ConvertedSequenceHold && upgraded.Sequences.Single().Type==2 && upgraded.Sequences[0].Slot==4 &&
            upgraded.Sequences[0].Steps[1].Key==Keys.Oemcomma && upgraded.ExtraStarts.Single()==Keys.XButton1 &&
            upgraded.MinPress==23 && upgraded.MaxPress==68 && upgraded.Rules.Single().PressMs==35,
            "v1 backup and UTF-8 migration preserve disabled sequence, Korean title, timings and buttons");
        Console.WriteLine("PASS v1 migration, UTF-8 Korean text and retired sequence hold saved disabled");
        var supported=Enum.GetValues(typeof(Keys)).Cast<Keys>().Where(Profile.IsSupported).Distinct().ToList();
        foreach(Keys k in supported)
        {
            Check(Profile.ParseKey(Profile.KeyName(k))==k,"compact key "+k);
            Check(Profile.ParseKey(Profile.FullKeyName(k))==k,"legacy key "+k);
            Check(Profile.KeyName(k).Length<=5,"long key "+k);
        }
        Check(Profile.KeyName(Keys.ShiftKey)=="SHFT" && Profile.KeyName(Keys.ControlKey)=="CTRL" &&
            Profile.KeyName(Keys.Menu)=="ALT" && Profile.KeyName(Keys.Next)=="PgDn" &&
            Profile.KeyName(Keys.Prior)=="PgUp","compact modifier and page labels");
        Check(Profile.ParseKey("Ctrl")==Keys.ControlKey && Profile.ParseKey("RShift")==Keys.RShiftKey &&
            Profile.ParseKey("PageDown")==Keys.Next && Profile.ParseKey("Num +")==Keys.Add,"legacy display aliases");
        Console.WriteLine("PASS "+supported.Count+" distinct keyboard and mouse labels and legacy names round-trip");
        Check(Profile.ParseKey("VK_OEM_1")==Keys.OemSemicolon && Profile.ParseKey("VK_CONVERT")==Keys.IMEConvert
            && !Profile.IsSupported(Keys.Control|Keys.A) && Profile.ParseKey("LButton")==Keys.LButton,"key aliases");
        Console.WriteLine("PASS empty, disabled-only, sequence-only, mixed INI, all key names, sparse slots, random off");
    }
    static void MultipleStarts(string path)
    {
        Profile p=Profile.Empty();
        Check(p.StartKeys.SequenceEqual(new[]{Keys.F1}),"default single start");
        p.ExtraStarts.AddRange(new[]{Keys.D7,Keys.LControlKey,Keys.RControlKey,Keys.F12});
        p.Save(path);
        string text=NativeText(path);
        Check(text.Contains("KeyStart=VK_F1") && text.Contains("ExtraStart2=7") &&
            text.Contains("ExtraStart5=VK_F12"),"native-only additional starts");
        var q=Profile.Read(path);
        Check(q.Start==Keys.F1 && q.StartKeys.SequenceEqual(p.StartKeys) && q.ExtraStarts.Count==4,"five start keys");
        Check(!Profile.Overlaps(Keys.None,Keys.None) && !Profile.Overlaps(Keys.LControlKey,Keys.RControlKey) &&
            Profile.Overlaps(Keys.ControlKey,Keys.RControlKey) && Profile.Overlaps(Keys.LShiftKey,Keys.ShiftKey) &&
            Profile.Overlaps(Keys.Menu,Keys.LMenu) && Profile.Overlaps(Keys.F1,Keys.F1),"key overlap");
        p.ExtraStarts.Add(Keys.F11);
        Reject(p.Validate,"six starts");
        foreach (Keys duplicate in new[]{Keys.F1,Keys.D7,Keys.F2,Keys.ControlKey,Keys.None})
        {
            q.ExtraStarts[3]=duplicate;
            Reject(q.Validate,"invalid extra start "+duplicate);
        }
        q.ExtraStarts[3]=Keys.F12;
        q.Pauses.Add(Keys.F12);
        Reject(q.Validate,"pause overlaps extra start");
        File.WriteAllText(path,text+"ExtraStart6=VK_F9\n",new UTF8Encoding(false));
        Reject(()=>Profile.Read(path),"invalid extra start slot");
        File.WriteAllText(path,"[SETTING]\r\nWindow=Example\r\nKeyStart=VK_F1\r\nKeyStop01=VK_F1\r\n",Encoding.Unicode);
        q=Profile.Read(path);
        Check(q.IsLegacy && q.Start==q.Stops.Single() && q.StartKeys.Count()==1,"legacy toggle");
        q.ExtraStarts.Add(q.Start);
        Reject(q.Validate,"extra start duplicates legacy toggle");
        Console.WriteLine("PASS extra start keys, native-only storage, control collisions and legacy toggle");
    }
    static void Integrity(string path)
    {
        Profile p=TestProfiles.WithRules();
        p.Pauses.Add(Keys.RButton);
        var seq=new KeySequence { Trigger=Keys.X };
        p.Sequences.Add(seq);
        Reject(p.Validate,"zero steps");
        seq.Steps.Add(new SequenceStep { Key=Keys.RButton, WaitMs=40 });
        p.Save(path);
        var shared=Profile.Read(path);
        Check(shared.Pauses.SequenceEqual(p.Pauses) && shared.Sequences.Single().Trigger==Keys.X &&
            shared.Sequences[0].Steps.Single().Key==Keys.RButton && shared.Sequences[0].Steps[0].WaitMs==40,
            "pause keys shared with a sequence trigger and mouse step survive INI reload");
        byte[] before=File.ReadAllBytes(path);
        seq.Type=3;
        Reject(()=>p.Save(path),"invalid sequence type");
        Check(before.SequenceEqual(File.ReadAllBytes(path)),"unchanged after failed validation");
        seq.Type=2;
        seq.Steps[0].Key=Keys.F2;
        seq.Trigger=Keys.D4;
        p.Rules.Add(new KeyRule { Key=Keys.D4, Interval=500 });
        p.Sequences.Add(new KeySequence { Trigger=Keys.D4, Steps={new SequenceStep{ Key=Keys.D4 }} });
        p.Save(path);
        Profile mixed=Profile.Read(path);
        Check(mixed.Sequences[0].Type==2 && mixed.Sequences[0].Steps.Single().Key==Keys.F2 &&
              mixed.Sequences[1].Type==0 && mixed.Sequences[1].Steps.Single().Key==Keys.D4 &&
              mixed.Sequences.All(s=>s.Trigger==Keys.D4) && mixed.Rules.Count(r=>r.Key==Keys.D4)==2,
              "existing INI preserves duplicate triggers, actions, own trigger steps and a disabled stop-key step");
        seq.Steps[0].Key=Keys.A;
        seq.Trigger=Keys.F9;
        while (seq.Steps.Count<32) seq.Steps.Add(new SequenceStep { Key=Keys.A, WaitMs=86400000 });
        p.Validate();
        seq.Steps.Add(new SequenceStep { Key=Keys.B });
        Reject(p.Validate,"33 steps");
        seq.Steps.Clear();
        seq.Steps.Add(new SequenceStep { Key=Keys.B, WaitMs=86400001 });
        Reject(p.Validate,"out-of-range wait");
        p.Sequences.Clear();
        p.DisabledRules.Add(new KeyRule { Slot=2, Key=Keys.B });
        Reject(p.Validate,"duplicate action slot");
        p.DisabledRules.Clear();
        string native=NativeText(path);
        foreach(string invalid in new[]{"[SETTING]\nKeySkillBoost1=F",native.Replace("FormatVersion=2","FormatVersion=3"),
            native+"[SYSTEM]\nKeyUpDelayMin=5\n",native+"[SETTING]\nWindow=Other\nKeyStart=F1\nKeyStop01=F2\n",
            native+"ExtraStart6=F6\n",native+"KeyStart=F6\n"})
        {
            File.WriteAllText(path,invalid,new UTF8Encoding(false));
            var original=File.ReadAllBytes(path);
            Reject(()=>p.Save(path),"overwrite malformed, unsupported or mixed profile");
            Check(original.SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(path+".bak"),
                "a rejected save leaves the destination untouched");
        }
        Reject(()=>p.Save(Path.Combine(Path.GetDirectoryName(path),"INPUT.ini")),"overwrite system file");
        File.WriteAllText(path,"[SETTING]\r\nWindow=Example\r\nKeyStart=VK_F1\r\nKeyStop01=VK_F2\r\n",Encoding.Unicode);
        before=File.ReadAllBytes(path);
        var locked=Profile.Read(path);
        bool failed=false;
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            try { locked.Save(path); }
            catch(IOException) { failed=true; }
            catch(UnauthorizedAccessException) { failed=true; }
        }
        Check(failed && locked.IsLegacy && before.SequenceEqual(File.ReadAllBytes(path)) &&
            Directory.GetFiles(Path.GetDirectoryName(path),".KeyWindow-*.tmp").Length==0,
            "failed replacement leaves the imported profile and source usable and no pending writes");
        Console.WriteLine("PASS shared keys, sequence types, limits, protected files and failed-save integrity");
    }
    static void Main(string[] args)
    {
        string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ProfileWork",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            if (args.Length>0) Original(args[0],Path.Combine(folder,"original.ini"));
            Fixtures(Path.Combine(folder,"fixtures.ini"));
            InputEncodings(folder);
            InputCompatibility(folder);
            MouseButtonsRoundTrip(Path.Combine(folder,"mouse.ini"));
            RoundTrip(Path.Combine(folder,"한글 프로필.ini"));
            MultipleStarts(Path.Combine(folder,"starts.ini"));
            Integrity(Path.Combine(folder,"integrity.ini"));
        }
        finally
        {
            foreach(string file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
