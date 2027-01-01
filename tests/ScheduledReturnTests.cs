using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class ScheduledReturnTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
        sealed class Game : Form
        {
            internal readonly List<Keys> Downs=new List<Keys>(),Ups=new List<Keys>();
            internal readonly List<Message> Buttons=new List<Message>();
            internal bool TBeforeRelease,HasFocus;
            internal Game()
            {
                Text="KeyWindow private schedule receiver";
                ShowInTaskbar=false;
                Opacity=0;
                Size=new Size(320,210);
                Show();
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { var p=base.CreateParams;p.ExStyle|=0x08000020;return p; }
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==7)HasFocus=true;
                if(m.Msg==6){m.Result=IntPtr.Zero;return;}
                if(m.Msg>=0x201 && m.Msg<=0x20c){
                    Buttons.Add(m);
                    m.Result=new IntPtr(1);
                    return;
                }
                if(m.Msg==0x100 || m.Msg==0x101){
                    Keys key=(Keys)(int)m.WParam;
                    if(m.Msg==0x100){
                        if(key==Keys.T && Downs.Count!=Ups.Count)TBeforeRelease=true;
                        Downs.Add(key);
                    }else Ups.Add(key);
                    m.Result=IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
            internal Target Bind()
            {
                var demo=Target.ForTest(Handle);
                var ctor=typeof(Target).GetConstructor(Private,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var game=(Target)ctor.Invoke(new object[]{Handle,demo.Pid,false,Text});
                typeof(Target).GetProperty("IsGame").GetSetMethod(true).Invoke(game,new object[]{true});
                return game;
            }
        }
        static T Get<T>(MainForm m,string key){return (T)typeof(MainForm).GetField(key,Private).GetValue(m);}
        static void Set(MainForm m,string key,object value){typeof(MainForm).GetField(key,Private).SetValue(m,value);}
        static void Call(MainForm m,string key,params object[] args){typeof(MainForm).GetMethod(key,Private).Invoke(m,args);}
        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        const long Due=900000;
        static void Tick(MainForm m,long now)
        {
            m.SampleControls(false,k=>false,now);
            Application.DoEvents();
        }
        static Engine Start(MainForm m,Game receiver,bool direct=false,bool sequence=false)
        {
            Get<Timer>(m,"timer").Stop();
            // Isolate one-tap delivery. ReturnConfirmationTests exercise the default check.
            m.hudSettings.VerifyReturn=false;
            var p=TestProfiles.WithRules();
            var seq=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={new SequenceStep{Key=Keys.B,WaitMs=300}}};
            p.Sequences.Add(seq);
            m.Display(p,null);
            var game=receiver.Bind();
            Set(m,"target",game);
            Func<bool> focus=null;
            if(direct)focus=()=>false;
            var engine=new Engine(game,p,null,focus);
            Set(m,"engine",engine);
            if(sequence)engine.StartSequence(seq,0);else engine.Start(0);
            Call(m,"RunStarted",0L);
            Call(m,"ScheduleAfter",15,0L);
            Call(m,"UpdateView");
            Application.DoEvents();
            return engine;
        }
        const long IdleStart=73000,IdleDue=IdleStart+Due;
        static StopSchedule ScheduleIdle(MainForm m,Game receiver,Keys key=Keys.T)
        {
            Get<Timer>(m,"timer").Stop();
            m.hudSettings.VerifyReturn=false;
            Set(m,"target",receiver.Bind());
            Set(m,"returnKey",key);
            Call(m,"UpdateView");
            Call(m,"ScheduleAfter",15,IdleStart);
            Call(m,"UpdateView");
            return Get<StopSchedule>(m,"schedule");
        }
        static void TestIdleReturn()
        {
            using(var g=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,g);
                Check(Get<Engine>(m,"engine")==null && !Get<long?>(m,"startedAt").HasValue &&
                    schedule.Armed && schedule.Describe(IdleStart+1000,DateTime.Today).Contains("00:14:59"),
                    "Binding a game alone starts the return countdown immediately, with no input engine");
                Tick(m,IdleDue-1);
                Check(schedule.Armed && Get<object>(m,"pendingReturn")==null && g.Downs.Count==0,
                    "The idle return waits for the original fifteen-minute deadline");
                Tick(m,IdleDue);Tick(m,IdleDue+349);
                Check(!schedule.Armed && Get<object>(m,"pendingReturn")!=null && g.Downs.Count==0,
                    "The idle deadline consumes the reservation and observes the full key delay");
                Tick(m,IdleDue+350);
                Check(g.Downs.SequenceEqual(new[]{Keys.T}) && g.Ups.Count==0,
                    "An idle game receives one return down after 350 ms");
                Tick(m,IdleDue+650);Tick(m,IdleDue+5000);
                Check(g.Downs.SequenceEqual(new[]{Keys.T}) && g.Ups.SequenceEqual(g.Downs) &&
                    g.Buttons.Count==0 && !g.HasFocus && Get<Engine>(m,"engine")==null &&
                    !Get<long?>(m,"startedAt").HasValue && Get<object>(m,"pendingReturn")==null && !schedule.Armed,
                    "Idle return releases once, never starts repetition and never focuses the game");
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                var engine=Start(m,g);
                Tick(m,60000);
                Call(m,"Stop","manual","중지 버튼");
                Application.DoEvents();
                int sent=g.Downs.Count;
                Tick(m,Due-1);
                Check(!engine.Running && !engine.FourHeld && g.Ups.Count==sent && !g.Downs.Contains(Keys.T) &&
                    Get<StopSchedule>(m,"schedule").Armed && Get<object>(m,"pendingReturn")==null,
                    "Manual stop releases the running keys while keeping the same game's return");
                Tick(m,Due);Tick(m,Due+350);Tick(m,Due+650);Tick(m,Due+5000);
                Check(!engine.Running && !g.HasFocus && !g.TBeforeRelease &&
                    g.Downs.Skip(sent).SequenceEqual(new[]{Keys.T}) && g.Ups.Skip(sent).SequenceEqual(new[]{Keys.T}) &&
                    !Get<StopSchedule>(m,"schedule").Armed,
                    "The original return deadline survives manual stop without restarting input");
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,g,Keys.F8);
                var game=Get<Target>(m,"target");
                ShowWindow(g.Handle,7); // SW_SHOWMINNOACTIVE on the private receiver only.
                Tick(m,IdleDue-1);
                Check(game.Minimized && schedule.Armed && g.Downs.Count==0,
                    "An idle return does not restore a minimized game early");
                Tick(m,IdleDue);Tick(m,IdleDue+350);Tick(m,IdleDue+650);
                Check(!game.Minimized && !game.Foreground && !g.HasFocus && !schedule.Armed &&
                    g.Downs.SequenceEqual(new[]{Keys.F8}) && g.Ups.SequenceEqual(g.Downs),
                    "A minimized idle window receives its chosen return key once without focus");
            }
        }
        static void TestIdleSkips()
        {
            using(var g=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,g,Keys.None);
                Tick(m,IdleDue);Tick(m,IdleDue+500);
                Check(!schedule.Armed && Get<int>(m,"pendingMinutes")==15 && g.Downs.Count==0,
                    "An idle stop-only duration still waits for input when the return key is disabled");
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                ScheduleIdle(m,g);
                Tick(m,IdleDue);
                g.Width+=20;
                Tick(m,IdleDue+350);
                Check(!g.HasFocus && g.Downs.Count==0 && Get<string>(m,"lastInputError").Contains("크기"),
                    "An idle return also checks its own client size before sending");
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,g);
                Call(m,"CancelSchedule");
                Tick(m,IdleDue);Tick(m,IdleDue+350);Tick(m,IdleDue+1000);
                Check(!schedule.Armed && Get<object>(m,"pendingReturn")==null && g.Downs.Count==0 && g.Ups.Count==0,
                    "An explicit cancellation suppresses idle return");
            }
            foreach(bool afterDeadline in new[]{false,true})
            using(var original=new Game())
            using(var replacement=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,original);
                if(afterDeadline)Tick(m,IdleDue);
                Set(m,"target",replacement.Bind());
                if(!afterDeadline)Tick(m,IdleDue);
                Tick(m,IdleDue+350);Tick(m,IdleDue+1000);
                Check(!schedule.Armed && Get<object>(m,"pendingReturn")==null &&
                    original.Downs.Count==0 && replacement.Downs.Count==0 && !original.HasFocus && !replacement.HasFocus,
                    "An idle return cannot follow a replacement game window, after deadline="+afterDeadline);
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                var schedule=ScheduleIdle(m,g,Keys.RButton);
                Tick(m,IdleDue);Tick(m,IdleDue+350);Tick(m,IdleDue+1000);
                Check(!schedule.Armed && Get<object>(m,"pendingReturn")==null && Get<Engine>(m,"engine")==null &&
                    g.Buttons.Count==0 && g.Downs.Count==0 && !g.HasFocus,
                    "An inactive game without a saved aim cannot receive an idle return click");
            }
        }
        static void TestDefault()
        {
            using(var g=new Game())
            using(var m=new MainForm()){
                var engine=Start(m,g);
                Check(engine.FourHeld && Get<Keys>(m,"returnKey")==Keys.T,"Scheduled return defaults to T, also an example stop key");
                Tick(m,Due);
                Check(!engine.Running && !engine.FourHeld && g.Downs.Count==g.Ups.Count && !g.Downs.Contains(Keys.T),
                    "Deadline releases the old actions before attempting town return");
                Tick(m,Due+350);
                Check(g.Downs.Last()==Keys.T && !g.Ups.Contains(Keys.T) && !g.TBeforeRelease,"Return key down follows all releases");
                Tick(m,Due+500);Tick(m,Due+1000);Tick(m,Due+5000);
                Check(!g.HasFocus && g.Downs.Count(k=>k==Keys.T)==1 && g.Ups.Count(k=>k==Keys.T)==1 &&
                    Get<string>(m,"lastStop").Contains("1회") && !Get<StopSchedule>(m,"schedule").Armed,
                    "Exactly one town key tap, no focus change or automatic restart");
            }
        }
        static void TestCustom()
        {
            using(var g=new Game())
            using(var m=new MainForm()){
                Set(m,"returnKey",Keys.F8);
                var engine=Start(m,g,false,true);
                Call(m,"BuildTrayMenu");Call(m,"RefreshTrayMenu",0L);
                Check(Get<ToolStripMenuItem>(m,"returnItem").Text.Contains("F8"),"Tray shows the chosen town key");
                Tick(m,Due);Tick(m,Due+500);Tick(m,Due+700);
                Check(!engine.Running && g.Ups.Last()==Keys.F8 && g.Downs.Count(k=>k==Keys.F8)==1 &&
                    !g.Downs.Contains(Keys.T),"Sequence-only timer uses the selected key and releases it");
            }
        }
        static void TestMouse()
        {
            var dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                foreach(bool resize in new[]{false,true})
                using(var g=new Game())
                using(var m=new MainForm()){
                    g.ClientSize=new Size(1280,720);
                    Get<Timer>(m,"timer").Stop();
                    m.hudSettings.VerifyReturn=false;
                    var p=Profile.Empty();
                    p.Rules.Add(new KeyRule{Key=Keys.RButton,Interval=500,PressMs=100});
                    m.Display(p,null);
                    var game=g.Bind();
                    int hudOpens=0;
                    m.OpenHud=delegate{
                        hudOpens++;
                        throw new InvalidOperationException("Background mouse input requested HUD capture");
                    };
                    Set(m,"target",game);
                    var engine=(Engine)typeof(MainForm).GetMethod("CreateEngine",Private)
                        .Invoke(m,new object[]{GameDisplay.Windowed});
                    Set(m,"engine",engine);
                    engine.Start(0);
                    Application.DoEvents();
                    Check(hudOpens==0 && engine.Running && engine.Count==0 && g.Buttons.Count==0,
                        "A background run without an aim waits instead of clicking an arbitrary point");
                    Set(m,"aim",AimSession.FromPoint(game,new Point(943,156),g.ClientSize));
                    engine.Tick(10,false);
                    Set(m,"aim",AimSession.FromPoint(game,new Point(310,204),g.ClientSize));
                    engine.Tick(110,false);
                    engine.Tick(510,false);
                    Application.DoEvents();
                    int first=(156<<16)|943,second=(204<<16)|310;
                    Check(g.Buttons.Select(b=>b.Msg).SequenceEqual(new[]{0x204,0x205,0x204}) &&
                        g.Buttons.Select(b=>b.LParam.ToInt32()).SequenceEqual(new[]{first,first,second}),
                        "An RMB release preserves the old F1 point and the next repeat uses the new point");
                    Set(m,"returnKey",Keys.XButton2);
                    if(resize){
                        Call(m,"RunStarted",0L);
                        Call(m,"ScheduleAfter",15,0L);
                        g.Width+=32;
                        Tick(m,520);Tick(m,Due);Tick(m,Due+500);
                        Check(!engine.Running && !Get<StopSchedule>(m,"schedule").Armed &&
                            g.Buttons.Count==4 && g.Buttons.Last().Msg==0x205 &&
                            g.Buttons.Last().LParam.ToInt32()==second && !g.HasFocus,
                            "A resize releases the held button at the original point and cancels the scheduled click");
                        continue;
                    }
                    Call(m,"StopAndReturn",520L);
                    g.ClientSize=new Size(1285,715);
                    Tick(m,870);Tick(m,1030);Tick(m,1800);
                    Check(!engine.Running && !game.Foreground && !g.HasFocus && g.Buttons.Count==6 &&
                        g.Buttons.Skip(3).Select(b=>b.Msg).SequenceEqual(new[]{0x205,0x20b,0x20c}) &&
                        g.Buttons.Skip(3).All(b=>b.LParam.ToInt32()==second) &&
                        g.Buttons.Skip(3).Select(b=>b.WParam.ToInt32()).SequenceEqual(new[]{0,0x20040,0x20000}),
                        "A small resize during return keeps the last aim and sends one X2 click after RMB release");
                }
                foreach(bool clipped in new[]{false,true})
                using(var g=new Game())
                using(var m=new MainForm()){
                    g.ClientSize=new Size(1280,719);
                    Set(m,"returnKey",Keys.RButton);
                    var engine=Start(m,g);
                    var target=Get<Target>(m,"target");
                    var anchor=clipped ? new Point(50,718) : new Point(50,60);
                    Set(m,"aim",AimSession.FromPoint(target,anchor,g.ClientSize));
                    g.ClientSize=new Size(1280,720);
                    Tick(m,Due);
                    Check(!engine.Running && engine.GameSize==new Size(1280,719) &&
                        Get<object>(m,"pendingReturn")!=null,"A one-pixel increase preserves the scheduled return");
                    g.ClientSize=new Size(1280,clipped ? 718 : 725);
                    Tick(m,Due+500);
                    Check(g.Buttons.Count==0 && Get<object>(m,"pendingReturn")==null &&
                        Get<string>(m,"lastInputError").Contains("크기") && !g.HasFocus,
                        clipped ? "A clipped point cancels the pending click" : "Return checks six pixels against the original run");
                }
                using(var g=new Game())
                using(var m=new MainForm()){
                    Set(m,"returnKey",Keys.LButton);
                    Start(m,g);
                    Tick(m,Due);Tick(m,Due+500);Tick(m,Due+1000);
                    Check(g.Buttons.Count==0 && Get<string>(m,"lastInputError").Contains("좌표"),
                        "A scheduled mouse return cannot click in the background without a saved aim");
                }
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        static void TestRecovery()
        {
            using(var g=new Game())
            using(var m=new MainForm()){
                Set(m,"returnKey",Keys.None);
                var engine=Start(m,g);
                var retry=new DeliveryRetry();
                for(int i=0;i<3;i++)retry.Failed("활성 알림",1460,i*2000,500);
                try{retry.Failed("활성 알림",1460,6000,500);}
                catch(TransientInputException e){engine.WaitForRecovery(6000,e);}
                Tick(m,7999);
                Check(engine.RecoveryPending && !engine.FourHeld && Get<StopSchedule>(m,"schedule").Armed,
                    "Exhausted timeouts suspend input and keep the original scheduled deadline");
                Tick(m,8000);
                Tick(m,8010);
                Check(!engine.RecoveryPending && engine.FourHeld && engine.FourCount==2,
                    "A responsive private game recovers after the two-second delay");
                string title=g.Text;
                g.Text="unavailable";
                Tick(m,Due-100);
                Check(engine.RecoveryPending && !engine.FourHeld,"A second independent fault suspends the run");
                Tick(m,Due);
                int presses=g.Downs.Count;
                g.Text=title;
                Tick(m,Due+5000);
                Check(!engine.Running && !engine.RecoveryPending && g.Downs.Count==presses && !g.HasFocus,
                    "Scheduled stop cancels any pending recovery and does not restart");
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                var engine=Start(m,g);
                g.Text="unavailable";
                Tick(m,100);
                g.Dispose();
                Tick(m,150);
                Check(!engine.Running && !engine.RecoveryPending && Get<Target>(m,"target")==null &&
                    !Get<StopSchedule>(m,"schedule").Armed,"Window loss cancels recovery and the existing schedule immediately");
            }
        }
        static void TestSkips()
        {
            foreach(bool sent in new[]{false,true})
            using(var g=new Game())
            using(var m=new MainForm()){
                Start(m,g);
                Tick(m,Due);
                if(sent)Tick(m,Due+350);
                Call(m,"Stop","manual","트레이 중지");
                Tick(m,Due+1000);
                Check(Get<string>(m,"lastStop").Contains(sent ? "누름 전송 후 해제 완료" : "미전송") &&
                    g.Downs.Count(key=>key==Keys.T)==(sent ? 1 : 0) && g.Ups.Count(key=>key==Keys.T)==(sent ? 1 : 0),
                    "The stop record distinguishes cancellation before and after return DOWN, sent="+sent);
            }
            using(var g=new Game())
            using(var m=new MainForm()){
                Start(m,g);
                Tick(m,Due);
                g.Width+=24;
                Tick(m,Due+500);
                Check(!g.Downs.Contains(Keys.T) && Get<object>(m,"pendingReturn")==null &&
                    Get<string>(m,"lastInputError").Contains("크기"),
                    "A resize during the scheduled return delay cancels the pending input");
            }
            foreach(string scenario in new[]{"disabled","direct","changed","expired","cancel","replaced"}){
                using(var g=new Game())
                using(var m=new MainForm()){
                    if(scenario=="disabled")Set(m,"returnKey",Keys.None);
                    var engine=Start(m,g,scenario=="direct");
                    Tick(m,Due);
                    if(scenario=="changed")g.Text="another title";
                    if(scenario=="cancel")Call(m,"Stop","cancel",null);
                    if(scenario=="replaced")Set(m,"target",Target.ForTest(m.Handle));
                    if(scenario!="expired")Tick(m,Due+500);
                    Tick(m,Due+3000);
                    Check(!engine.Running && !g.Downs.Contains(Keys.T) && Get<object>(m,"pendingReturn")==null &&
                        ((scenario=="disabled" || scenario=="cancel") || Get<string>(m,"lastInputError")!=null),
                        "No return on "+scenario);
                }
            }
            using(var g=new Game()){
                using(var m=new MainForm()){
                    Start(m,g);
                    Tick(m,Due);Tick(m,Due+500);
                }
                Application.DoEvents();
                Check(g.Ups.Last()==Keys.T && g.Ups.Count==g.Downs.Count,"Disposal releases a pending return key");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                TestIdleReturn();TestIdleSkips();
                TestDefault();TestCustom();TestMouse();TestRecovery();TestSkips();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
