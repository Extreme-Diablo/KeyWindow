using System;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class ReturnConfirmationTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        const long Due=900000,Released=Due+600;

        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }

        // This private receiver has its own HWND. It never takes focus and all HUD
        // samples come from TestHud, including the reading immediately before stop.
        sealed class Receiver : Form
        {
            internal int Downs,Ups;
            internal bool FocusReceived;

            internal Receiver()
            {
                Text="KeyWindow private return confirmation";
                ShowInTaskbar=false;
                Opacity=0;
                Show();
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { var p=base.CreateParams;p.ExStyle|=0x08000020;return p; }
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7)FocusReceived=true;
                if(m.Msg==6){m.Result=IntPtr.Zero;return;}
                if(m.Msg==0x100 || m.Msg==0x101){
                    if(m.WParam.ToInt32()==(int)Keys.T){
                        if(m.Msg==0x100)Downs++;
                        else Ups++;
                    }
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            internal Target Bind()
            {
                var ctor=typeof(Target).GetConstructor(Private,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var game=(Target)ctor.Invoke(new object[]{Handle,Target.ForTest(Handle).Pid,false,Text});
                typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(game,new object[]{true});
                return game;
            }
        }

        sealed class Scenario : IDisposable
        {
            internal readonly MainForm Form=new MainForm();
            internal readonly Receiver Game=new Receiver();
            internal readonly TestHud Before=new TestHud(),After=new TestHud();
            internal readonly Engine Engine;
            internal int Opens,Warnings;
            internal bool Checking { get { return Get<object>("returnCheck")!=null; } }
            internal string Stop { get { return Get<string>("lastStop"); } }
            internal bool Single { get { return Game.Downs==1 && Game.Ups==1 && !Game.FocusReceived; } }

            internal Scenario()
            {
                Get<Timer>("timer").Stop();
                var profile=TestProfiles.WithRules();
                foreach(var rule in profile.Rules)rule.Delay=1000;
                Form.Display(profile,null);
                var game=Game.Bind();
                Set("target",game);
                Engine=new Engine(game,profile,readForeground:()=>game.Window);
                Engine.OpenHud=()=>Before;
                Set("engine",Engine);
                Form.OpenHud=(window,pid)=>{
                    if(window!=game.Window || pid!=game.Pid || Engine.Running ||
                        (Get<Engine>("engine")!=null && !Before.Closed))
                        throw new Exception("Wrong binding or verification before stop");
                    Opens++;
                    return After;
                };
                Form.ProblemReported+=delegate{Warnings++;};
            }
            internal T Get<T>(string name){return (T)typeof(MainForm).GetField(name,Private).GetValue(Form);}
            internal void Set(string name,object value){typeof(MainForm).GetField(name,Private).SetValue(Form,value);}
            internal void Call(string name,params object[] args){typeof(MainForm).GetMethod(name,Private).Invoke(Form,args);}

            internal void Start(HudReading? before=null,bool cancel=false)
            {
                Before.Reading=before;
                Before.Stamp=1;
                Engine.Start(0);
                Call("RunStarted",0L);
                Call("ScheduleAfter",15,0L);
                Form.SampleControls(false,k=>false,Due);
                Form.SampleControls(false,k=>false,Due+350);
                Application.DoEvents();
                if(Opens!=0 || Game.Downs!=1 || Game.Ups!=0)throw new Exception("Expected pending key-up");
                if(cancel)Call("Stop","cancel","manual");
                else Form.SampleControls(false,k=>false,Released);
                Application.DoEvents();
            }
            internal void Frame(int elapsed,HudReading? reading,long? stamp=null)
            {
                After.Reading=reading;
                After.Stamp=stamp ?? elapsed;
                Call("TickReturnCheck",Released+elapsed);
            }
            public void Dispose(){Form.Dispose();Game.Dispose();}
        }

        static void VerifyLiveSettings()
        {
            using(var s=new Scenario()){
                var engine=s.Engine;
                s.Before.Reading=HudReading.Field;
                engine.Start(0);
                s.Call("RunStarted",0L);
                s.Call("ScheduleAfter",15,0L);
                s.Call("ApplyHudSettings",new HudSettings{ShowOsd=true,VerifyReturn=false});
                Check(engine.HudSource==s.Before && !s.Before.Closed && engine.Running,
                    "Display and return preferences preserve the current input monitor");
                s.Call("ApplyHudSettings",new HudSettings{Enabled=false});
                Check(s.Before.Closed && engine.OpenHud==null && engine.HudSource==null && engine.HudBlock==null,
                    "Disabling recognition releases the current monitor without leaving a stale block");
                var target=s.Get<Target>("target");
                TestHud latest=null;
                s.Form.OpenHud=(window,pid)=>{
                    if(target.Window!=window || target.Pid!=pid)throw new Exception("Unexpected settings target");
                    return latest=new TestHud{Block="waiting"};
                };
                s.Call("ApplyHudSettings",new HudSettings{IntervalMs=400});
                engine.Tick(1100,false);
                Check(latest!=null && engine.HudSource==latest && engine.Count==0 && engine.HudBlock=="waiting",
                    "Re-enabling recognition checks a fresh reading before input");
                var previous=latest;
                s.Call("ApplyHudSettings",new HudSettings{IntervalMs=400,PauseTown=false});
                engine.Tick(1110,false);
                Check(previous.Closed && latest!=previous && !latest.Closed && engine.HudSource==latest &&
                    engine.Running && engine==s.Get<Engine>("engine") && s.Get<StopSchedule>("schedule").Armed,
                    "Changing a pause rule replaces only the reader and preserves the run and schedule");
            }
        }

        static void VerifyTransition()
        {
            foreach(bool enabled in new[]{true,false}){
                using(var dialog=new ReturnKeyDialog(Keys.T,enabled)){
                    bool shown=false;
                    foreach(Control control in dialog.Controls)
                        shown|=control.Text.Contains("마을 도착 확인 "+(enabled ? "켜짐" : "꺼짐"));
                    Check(shown,"Return dialog reflects the effective verification setting "+enabled);
                }
            }
            using(var s=new Scenario()){
                Check(s.Form.hudSettings.Enabled && s.Form.hudSettings.VerifyReturn &&
                    s.Form.hudSettings.Confirmations==3,"Return confirmation is enabled by default");
                var editor=new HudSettingsDialog(s.Form.hudSettings,()=>null);
                s.Set("hudEditor",editor);
                s.Start(HudReading.Field);
                Check(!((Button)editor.AcceptButton).Enabled,"An open settings editor preserves the scheduled return check");
                Check(s.Checking && !s.Engine.Running && s.Opens==1 && s.Single &&
                    s.Get<object>("pendingReturn")==null && s.Get<ActionControl>("run").Enabled &&
                    s.Get<ActionControl>("load").Enabled,"One released key starts observation without locking controls");
                s.Call("ScheduleAfter",30,Released);
                s.Frame(300,HudReading.Town);
                s.Frame(310,HudReading.Town,300);
                s.Frame(320,HudReading.Town,299);
                s.Frame(600,HudReading.Town);
                Check(s.Checking && !s.After.Closed,"Repeated or older captures cannot confirm town");
                s.Frame(900,HudReading.Town);
                s.Frame(22000,null);
                Check(((Button)editor.AcceptButton).Enabled,"Settings can be applied again after town confirmation");
                Check(!s.Checking && s.After.Closed && s.Single && s.Warnings==0 &&
                    s.Get<StopSchedule>("schedule").Describe(Released+1000,DateTime.Now).Contains("00:29:59") &&
                    s.Stop.Contains("마을 화면 확인") && !s.Stop.Contains("확인 중"),
                    "Fresh pre-stop field and three town frames confirm the screen and retain the next schedule");
            }
            using(var s=new Scenario()){
                s.Form.hudSettings.Confirmations=1;
                s.Start();
                s.Frame(300,HudReading.NoHud);
                s.Frame(600,HudReading.NoHud);
                s.Frame(900,HudReading.Town);
                Check(s.Checking,"Even the lowest setting requires two independent town frames");
                s.Frame(1200,HudReading.Uncertain);
                s.Frame(1500,HudReading.Town);
                s.Frame(1800,null);
                s.Frame(2100,HudReading.Town);
                s.Frame(4200,HudReading.Town);
                Check(s.Checking,"Uncertainty, missing data and long capture gaps reset the count");
                s.Frame(4500,HudReading.Town);
                Check(!s.Checking && s.Warnings==0 && s.Single && s.After.Closed,
                    "Sustained HUD loss followed by stable town confirms without another key");
            }
            using(var s=new Scenario()){
                s.Form.hudSettings.Confirmations=5;
                s.Start();
                s.Frame(300,HudReading.Field);
                for(int i=2;i<=5;i++)s.Frame(300*i,HudReading.Town);
                Check(s.Checking,"Post-release field uses the configured five-frame threshold");
                s.Frame(1800,HudReading.Town);
                Check(!s.Checking && s.After.Closed && s.Single && s.Warnings==0,"Fifth town frame confirms");
            }
        }

        static void VerifyIdleDeadline()
        {
            using(var s=new Scenario()){
                s.Set("engine",null);
                // Simulate selecting a local time yesterday. No system clock changes.
                s.Call("ScheduleAt",DateTime.Today.AddDays(-1),new TimeSpan(3,25,0));
                s.Form.SampleControls(false,k=>false,Due);
                s.Form.SampleControls(false,k=>false,Due+350);
                Application.DoEvents();
                Check(s.Opens==0 && s.Game.Downs==1 && s.Game.Ups==0 && !s.Get<StopSchedule>("schedule").Armed,
                    "An idle clock deadline sends one return without starting input or capture");
                s.Form.SampleControls(false,k=>false,Released);
                Application.DoEvents();
                Check(s.Checking && s.Single && s.Opens==1 && s.Get<Engine>("engine")==null,
                    "An idle return starts the same town check only after key release");
                s.Frame(300,HudReading.Field);
                s.Frame(600,HudReading.Town);
                s.Frame(900,HudReading.Town);
                s.Frame(1200,HudReading.Town);
                Check(!s.Checking && s.After.Closed && s.Stop.Contains("마을 화면 확인") && s.Warnings==0 && s.Single,
                    "Town confirmation also works when repetition was never started");
            }
            foreach(string skip in new[]{"disabled","unbound","test","detach","lock","error","death"}){
                using(var s=new Scenario()){
                    s.Set("engine",null);
                    if(skip=="disabled")s.Set("returnKey",Keys.None);
                    if(skip=="test")s.Set("target",Target.ForTest(s.Game.Handle));
                    if(skip=="unbound")s.Set("target",null);
                    s.Call("ScheduleAt",DateTime.Today.AddDays(-1),new TimeSpan(3,25,0));
                    if(skip=="detach")s.Call("ResetBinding","test");
                    if(skip=="lock"){
                        var handle=s.Form.Handle;
                        s.Call("SessionChanged",null,new Microsoft.Win32.SessionSwitchEventArgs(Microsoft.Win32.SessionSwitchReason.SessionLock));
                    }
                    if(skip=="error")s.Call("Fail",new InvalidOperationException("test"));
                    if(skip=="death"){
                        s.Set("idleGame",s.Get<Target>("target"));
                        s.Set("idleHud",new TestHud{Reading=HudReading.Death,Action=HudAction.Stop});
                    }
                    s.Call("CheckScheduledStop",Due);
                    s.Form.SampleControls(false,k=>false,Due+500);
                    s.Form.SampleControls(false,k=>false,Due+900);
                    Application.DoEvents();
                    Check(!s.Get<StopSchedule>("schedule").Armed && s.Game.Downs==0 && s.Game.Ups==0 &&
                        s.Get<object>("pendingReturn")==null && !s.Checking && s.Opens==0,"No idle return on "+skip);
                }
            }
        }

        static void VerifyFailures()
        {
            using(var s=new Scenario()){
                s.Before.Reading=HudReading.Field;
                s.Engine.Start(Due-500);
                s.Call("RunStarted",Due-500);
                s.Call("ScheduleAt",DateTime.Today.AddDays(-1),new TimeSpan(3,25,0));
                s.Call("ProtectManualReturn",Due-300);
                s.Form.SampleControls(false,k=>false,Due);
                s.Form.SampleControls(false,k=>false,Due+350);
                Application.DoEvents();
                Check(!s.Engine.Running && s.Game.Downs==0 && s.Checking && s.Opens==1 &&
                    s.Get<object>("pendingReturn")==null,"A scheduled stop never interrupts a direct portal with a second key");
                for(int i=1;i<=3;i++)s.Frame(300*i,HudReading.Town);
                Check(!s.Checking && s.After.Closed && s.Warnings==0 && s.Game.Downs==0 &&
                    s.Stop.Contains("마을 화면 확인"),"The scheduled check inherits the manual field reading and confirms arrival");
            }
            using(var s=new Scenario()){
                s.Start(HudReading.Town);
                for(int i=1;i<=6;i++)s.Frame(i*300,i<=2 ? HudReading.NoHud : HudReading.Town);
                Check(s.Checking,"Pre-existing town cannot be confirmed by a brief HUD loss immediately after release");
            }
            using(var s=new Scenario()){
                s.Engine.Start(0);
                s.Call("RunStarted",0L);
                s.Call("ScheduleAfter",15,0L);
                s.Before.Action=HudAction.Stop;
                s.Before.Block="캐릭터 사망";
                s.Form.SampleControls(true,k=>false,Due);
                s.Form.SampleControls(false,k=>false,Due+350);
                Application.DoEvents();
                Check(!s.Engine.Running && s.Warnings==1 && s.Game.Downs==0 && s.Opens==0 &&
                    s.Stop.Contains("사망"),"Confirmed death takes priority over a simultaneous scheduled return");
            }
            using(var s=new Scenario()){
                s.Start(HudReading.Town);
                for(int i=1;i<=9;i++)s.Frame(i*300,i==4 || i==5 ? HudReading.NoHud : HudReading.Town);
                s.Frame(19999,HudReading.Town);
                Check(s.Checking,"Already in town or a panel over town cannot prove a transition");
                s.Frame(20000,HudReading.Town);
                Check(!s.Checking && s.Single && s.After.Closed && s.Stop.Contains("귀환 미확인") &&
                    s.Warnings==1 && s.Get<string>("lastInputError")==null,
                    "Timeout reports unconfirmed without marking delivery as failed");
            }
            using(var s=new Scenario()){
                s.Start(HudReading.Field);
                s.Frame(300,HudReading.Death);
                s.Frame(600,HudReading.Death);
                s.Frame(610,HudReading.Death,600);
                Check(s.Checking,"Duplicate death samples do not end verification early");
                s.Frame(900,HudReading.Death);
                Check(!s.Checking && s.After.Closed && s.Single && s.Stop.Contains("사망") && s.Warnings==1,
                    "Stable death ends verification without a retry");
            }
            foreach(string action in new[]{"replaced","hidden","title","restart","dispose"}){
                using(var s=new Scenario()){
                    s.Start(HudReading.Field);
                    s.Frame(300,HudReading.Town);
                    s.Frame(600,HudReading.Town);
                    if(action=="replaced")s.Set("target",s.Game.Bind());
                    if(action=="hidden")s.Game.Hide();
                    if(action=="title")s.Game.Text+=" changed";
                    if(action=="restart")s.Call("RunStarted",Released+700);
                    if(action=="dispose")s.Form.Dispose();
                    if(action!="dispose")s.Frame(900,HudReading.Town);
                    Check(!s.Checking && s.After.Closed && s.Opens==1 && s.Single &&
                        s.Warnings==(action=="restart" || action=="dispose" ? 0 : 1),
                        "No pending confirmation can cross "+action);
                }
            }
            using(var s=new Scenario()){
                s.Form.OpenHud=delegate{throw new InvalidOperationException("no capture");};
                s.Start();
                Check(!s.Checking && s.Single && s.Stop.Contains("귀환 미확인") && s.Warnings==1,
                    "Capture failure is reported once and never repeats input");
            }
            foreach(string action in new[]{"disabled","no check","cancel"}){
                using(var s=new Scenario()){
                    if(action=="disabled")s.Form.hudSettings.Enabled=false;
                    if(action=="no check")s.Form.hudSettings.VerifyReturn=false;
                    s.Start(null,action=="cancel");
                    Check(!s.Checking && s.Opens==0 && s.Single && s.Warnings==0,"No observation on "+action);
                }
            }
        }

        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                VerifyLiveSettings();
                VerifyTransition();
                VerifyIdleDeadline();
                VerifyFailures();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
