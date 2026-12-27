using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    // The injected finder returns only a private, hidden window owned by this test.
    internal static class StartupTests
    {
        sealed class Receiver : NativeWindow, IDisposable
        {
            internal int Downs, Ups;
            internal bool Activated;
            internal Receiver(string title=null)
            {
                CreateHandle(new CreateParams { Caption=title, Style=unchecked((int)0x80000000), ExStyle=0x08000080 });
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7 || (m.Msg==6 && (m.WParam.ToInt64()&65535)!=0))Activated=true;
                if(m.Msg==0x100 || m.Msg==0x101){
                    if(m.Msg==0x100)Downs++;else Ups++;
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}
        }

        static T Field<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
        }
        static MainForm Launch(string path,Func<string,Target> finder)
        {
            var f=new MainForm(path,finder);
            Field<Timer>(f,"timer").Stop();
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected invisible test form");
            Application.DoEvents();
            return f;
        }
        static void Check(bool value,string description)
        {
            if(!value)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void TestExample(string state,string example)
        {
            // Use different keys from the packaged example to prove the editor reads
            // this installation's file, not a built-in copy or the working directory.
            var profile=Profile.Empty();
            profile.Rules.Add(new KeyRule{Slot=2,Key=Keys.D5,Hold=true,Interval=731});
            profile.Sequences.Add(new KeySequence{Slot=3,Trigger=Keys.F9,
                Steps={new SequenceStep{Key=Keys.A,WaitMs=237}}});
            profile.Save(example);
            int calls=0;
            string requested=null;
            using(var r=new Receiver())
            using(var f=Launch(state,delegate(string title){
                requested=title;calls++;return Target.ForTest(r.Handle);
            })){
                var target=Field<Target>(f,"target");
                Check(f.ShowIcon && f.Icon!=null && f.Icon.Width==32 && f.Icon.Height==32,
                      "Embedded window icon loads without an external ICO file");
                var loaded=f.ReadEditor();
                Check(f.Text=="연속키 예제" && Field<string>(f,"path")==example &&
                      Field<string>(f,"lastIni")==example && !Field<bool>(f,"dirty") &&
                      loaded.Rules.Count==1 && loaded.Rules[0].Key==Keys.D5 && loaded.Rules[0].Hold &&
                      loaded.Sequences.Count==1 && loaded.Sequences[0].Trigger==Keys.F9 &&
                      loaded.Sequences[0].Steps[0].WaitMs==237,
                      "First launch opens the real editable example INI beside the state file");
                Check(calls==1 && requested=="디아블로 IV" && target!=null && target.Window==r.Handle &&
                      Field<Button>(f,"run").Enabled,"Startup binds the example target exactly once");
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0 && !r.Activated,
                      "Startup binding sends no keys and does not activate the target");
                f.SampleControls(true,k=>k==Keys.F1,0);
                f.SampleControls(true,k=>k==Keys.F1,140);
                f.SampleControls(true,k=>false,160);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0,
                      "Start key held across launch must be released before a new press");
                f.SampleControls(true,k=>k==Keys.F1,180);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine").Running && r.Downs>0,"Fresh start press reaches the bound test window");
                f.SampleControls(false,k=>k==Keys.F2,200);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine").Running && r.Downs>r.Ups && !r.Activated,
                      "An automatically bound target ignores F2 in another app");
                f.SampleControls(true,k=>false,220);
                f.SampleControls(true,k=>k==Keys.F2,240);
                Application.DoEvents();
                Check(!Field<Engine>(f,"engine").Running && r.Downs==r.Ups && !r.Activated,
                      "Fresh F2 in the bound window releases all keys without changing focus");
                f.Display(Profile.Empty(),null);
                f.SampleControls(true,k=>false,400);
                Check(calls==1 && Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled,
                      "Starting a new blank profile clears the test target without a new startup search");
            }
            new WindowSession{Position=new Point(40,40)}.Save(state);
            using(var f=Launch(state,null)){
                Check(Field<string>(f,"path")==example && f.ReadEditor().Sequences[0].Trigger==Keys.F9,
                      "A saved session without a last INI also opens the installed example");
                f.Close();
            }
            Check(WindowSession.Read(state).LastIni==example,
                  "Closing remembers the installed example as the last INI");
        }
        static void TestInvalidExample(string state,string example)
        {
            const string invalid="[SETTING]\r\nKeyStart=bad-key";
            File.WriteAllText(example,invalid);
            using(var r=new Receiver())
            using(var f=Launch(state,title=>Target.ForTest(r.Handle))){
                var p=f.ReadEditor();
                Check(f.Text=="새 파일" && Field<string>(f,"path")==null && !Field<bool>(f,"dirty") &&
                      p.Rules.Count==0 && p.Sequences.Count==0 && Field<bool>(f,"noticeError"),
                      "A damaged example leaves an empty new file and a warning after automatic binding");
                f.SampleControls(true,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F1,100);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0 &&
                      File.ReadAllText(example)==invalid,
                      "No default keys run and the damaged example is preserved");
            }
        }
        static void TestUnavailable(string state,bool throws)
        {
            int calls=0;
            using(var f=Launch(state,delegate(string title){
                calls++;
                if(throws)throw new InvalidOperationException("Multiple test windows");
                return null;
            })){
                f.SampleControls(true,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F1,800);
                Check(calls==1 && Field<Target>(f,"target")==null && Field<Engine>(f,"engine")==null &&
                      !Field<Button>(f,"run").Enabled && Field<Button>(f,"game").Enabled,
                      throws ? "Finder error leaves manual binding available" : "No target leaves manual binding available");
            }
        }
        static void TestRestored(string state,string ini)
        {
            var profile=TestProfiles.WithRules();
            profile.Window="Diablo IV";
            profile.Start=Keys.F8;
            profile.Save(ini);
            new WindowSession{Position=new Point(40,40),LastIni=ini}.Save(state);
            int calls=0;
            string requested=null;
            using(var r=new Receiver())
            using(var f=Launch(state,delegate(string title){
                requested=title;calls++;return Target.ForTest(r.Handle);
            })){
                Check(f.Text==Path.GetFileNameWithoutExtension(ini) && Field<string>(f,"path")==ini &&
                      f.ReadEditor().Start==Keys.F8 &&
                      calls==1 && requested=="Diablo IV" && Field<Target>(f,"target").Window==r.Handle,
                      "A saved English INI takes precedence over the installed example before target lookup");
                f.SampleControls(false,k=>false,0);
                f.SampleControls(true,k=>k==Keys.F8,120);
                Application.DoEvents();
                Check(Field<Engine>(f,"engine")==null && r.Downs==0 && r.Ups==0 && !r.Activated,
                      "Focus change with the restored start key already pressed stays idle");
            }
        }
        static Target PrivateGame(Receiver window,string title)
        {
            var owner=Target.ForTest(window.Handle);
            var ctor=typeof(Target).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,
                new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
            var game=(Target)ctor.Invoke(new object[]{window.Handle,owner.Pid,false,title});
            typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(game,new object[]{true});
            return game;
        }
        static void TestReconnect(string state,string ini)
        {
            const string title="Diablo IV", duplicate="Duplicate private game windows";
            const BindingFlags priv=BindingFlags.Instance|BindingFlags.NonPublic;
            var profile=TestProfiles.WithRules();
            profile.Window=title;
            profile.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,
                Steps={new SequenceStep{Key=Keys.A,WaitMs=200}}});
            profile.Save(ini);
            new WindowSession{LastIni=ini}.Save(state);
            int calls=0;
            bool ambiguous=false;
            string requested=null;
            Target candidate=null;
            using(var first=new Receiver(title))
            using(var second=new Receiver(title))
            using(var wrong=new Receiver("디아블로 IV"))
            using(var form=Launch(state,delegate(string name){
                calls++;
                requested=name;
                if(ambiguous)throw new InvalidOperationException(duplicate);
                return candidate;
            })){
                form.CheckGameConnection(10000);
                ambiguous=true;
                form.CheckGameConnection(11999);
                Check(calls==2 && requested==title && Field<Target>(form,"target")==null,
                    "A missing game is polled with the selected title at most once per two seconds");
                form.CheckGameConnection(12000);
                form.CheckGameConnection(14000);
                int errors=0;
                foreach(string file in Directory.GetFiles(Path.Combine(Path.GetDirectoryName(state),"log"),"*.log"))
                    foreach(string line in File.ReadLines(file))if(line.Contains(duplicate))errors++;
                Check(calls==4 && errors==1 && Field<bool>(form,"noticeError") && Field<Target>(form,"target")==null,
                    "Ambiguous windows remain unbound and duplicate lookup errors are logged once");
                ambiguous=false;
                candidate=PrivateGame(wrong,"디아블로 IV");
                form.CheckGameConnection(16000);
                Check(calls==5 && Field<Target>(form,"target")==null && wrong.Downs==0 && !wrong.Activated,
                    "Automatic connection refuses a valid window with the wrong profile title");
                var original=PrivateGame(first,title);
                candidate=original;
                form.CheckGameConnection(18000);
                Check(calls==6 && Field<Target>(form,"target")==original && !Field<bool>(form,"noticeError") &&
                    Field<Engine>(form,"engine")==null && !Field<bool>(form,"sampled") && first.Downs==0 && !first.Activated,
                    "A game that launches later is connected idle without sending input or taking focus");
                candidate=PrivateGame(second,title);
                form.CheckGameConnection(20000);
                Check(calls==6 && Field<Target>(form,"target")==original,
                    "An existing binding is never replaced by a matching second game");

                // Only the private receiver receives input. Inject its focus state without activating it.
                var engine=new Engine(original,profile,null,()=>true);
                typeof(MainForm).GetField("engine",priv).SetValue(form,engine);
                engine.Start(20010);
                engine.StartSequence(profile.Sequences[0],20010);
                engine.Tick(20020,false);
                Application.DoEvents();
                Check(engine.FourHeld && engine.SequenceCount==1 && first.Downs>0 && !first.Activated,
                    "The private original has an active hold and sequence before closing");
                first.Dispose();
                form.SampleControls(false,k=>false,20030);
                Check(!engine.Running && Field<Target>(form,"target")==null && Field<Engine>(form,"engine")==null,
                    "A closed game ends the current run before another search");
                form.CheckGameConnection(22000);
                Check(calls==7 && Field<Target>(form,"target")==candidate && Field<Engine>(form,"engine")==null &&
                    !Field<bool>(form,"sampled") && Field<Label>(form,"state").Text=="준비",
                    "A replacement game is ready without resuming the old engine");
                form.SampleControls(true,k=>k==Keys.F1 || k==Keys.F5,22010);
                form.SampleControls(true,k=>k==Keys.F1 || k==Keys.F5,22150);
                form.SampleControls(true,k=>false,22180);
                Application.DoEvents();
                Check(Field<Engine>(form,"engine")==null && !Field<bool>(form,"noticeError") &&
                    second.Downs==0 && second.Ups==0 && !second.Activated,
                    "Held start and sequence keys across reconnection are ignored until released");

                using(var demo=new ReceiverForm()){
                    var test=Target.ForTest(demo.Handle);
                    typeof(MainForm).GetField("savedGame",priv).SetValue(form,candidate);
                    typeof(MainForm).GetField("receiver",priv).SetValue(form,demo);
                    typeof(MainForm).GetField("target",priv).SetValue(form,test);
                    second.Dispose();
                    form.SampleControls(false,k=>false,23000);
                    form.CheckGameConnection(24000);
                    Check(calls==7 && Field<Target>(form,"savedGame")==null && Field<Target>(form,"target")==test,
                        "A lost saved game does not start a search or replace an open test receiver");
                }
                form.SampleControls(false,k=>false,24010);
                candidate=null;
                form.CheckGameConnection(26000);
                Check(calls==8 && Field<Target>(form,"target")==null && Field<ReceiverForm>(form,"receiver")==null,
                    "Automatic lookup resumes after the test receiver closes");
            }
        }
        static void TestProfileBinding(string state,string ini,string alternate)
        {
            const string title="Diablo IV";
            var p=TestProfiles.WithRules();
            p.Window=title;
            p.Start=Keys.F7;
            p.Save(alternate);
            new WindowSession{LastIni=ini}.Save(state);
            using(var r=new Receiver(title)){
                var game=PrivateGame(r,title);
                int calls=0;
                Func<string,Target> finder=name=>{calls++;return game;};
                using(var f=Launch(state,finder)){
                    f.SampleControls(true,k=>false,0);
                    f.Display(Profile.Read(alternate),alternate);
                    Check(Field<Target>(f,"target")==game && Field<Button>(f,"run").Enabled &&
                        f.ReadEditor().Start==Keys.F7 && calls==1 && !Field<bool>(f,"sampled"),
                        "A second INI for the same game retains the exact binding and resets hotkeys without another lookup");
                    f.SampleControls(true,k=>k==Keys.F7,100);
                    Application.DoEvents();
                    Check(Field<Engine>(f,"engine")==null && !Field<bool>(f,"noticeError") &&
                        r.Downs==0 && r.Ups==0 && !r.Activated,"Loading an INI never resumes input on a held key");
                    var blank=Profile.Empty();
                    blank.Window=title;
                    f.Display(blank,null);
                    Check(Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled,
                        "A new blank profile still detaches the game");
                }
                using(var f=Launch(state,finder)){
                    var other=Profile.Read(alternate);
                    other.Window="디아블로 IV";
                    f.Display(other,alternate);
                    Check(Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled && calls==2,
                        "A different target title detaches the previous game without another lookup");
                }
                using(var f=Launch(state,finder))
                using(var demo=new ReceiverForm()){
                    const BindingFlags priv=BindingFlags.Instance|BindingFlags.NonPublic;
                    typeof(MainForm).GetField("savedGame",priv).SetValue(f,game);
                    typeof(MainForm).GetField("receiver",priv).SetValue(f,demo);
                    typeof(MainForm).GetField("target",priv).SetValue(f,Target.ForTest(demo.Handle));
                    f.Display(Profile.Read(alternate),alternate);
                    Check(Field<Target>(f,"target")==game && Field<Target>(f,"savedGame")==null &&
                        Field<ReceiverForm>(f,"receiver")==null && Field<Engine>(f,"engine")==null && calls==3,
                        "Opening a matching profile during a test restores the saved game without sending input");
                }
                using(var f=Launch(state,finder)){
                    r.Dispose();
                    f.Display(Profile.Read(alternate),alternate);
                    Check(Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled && calls==4,
                        "A closed game is not retained or replaced on profile change");
                }
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Startup-"+Guid.NewGuid().ToString("N"));
            string state=Path.Combine(dir,"KeyWindow.state");
            string ini=Path.Combine(dir,"English.ini");
            string example=Path.Combine(dir,"ini","연속키 예제.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(example));
            try{
                TestInvalidExample(state,example);
                File.Delete(example);
                TestExample(state,example);
                TestUnavailable(state,false);
                TestUnavailable(state,true);
                TestRestored(state,ini);
                TestProfileBinding(state,ini,example);
                TestReconnect(state,ini);
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
            finally{
                if(File.Exists(ini))File.Delete(ini);
                if(File.Exists(example))File.Delete(example);
                Directory.Delete(Path.GetDirectoryName(example),false);
                if(File.Exists(state))File.Delete(state);
                string log=Path.Combine(dir,"log");
                if(Directory.Exists(log)){
                    foreach(string file in Directory.GetFiles(log,"*.log"))File.Delete(file);
                    Directory.Delete(log,false);
                }
                Directory.Delete(dir,false);
            }
        }
    }
}
