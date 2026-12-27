using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class ScheduledReturnTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        sealed class Game : Form
        {
            internal readonly List<Keys> Downs=new List<Keys>(),Ups=new List<Keys>();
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
        static void TestSkips()
        {
            foreach(string scenario in new[]{"disabled","manual","direct","changed","expired","cancel","replaced"}){
                using(var g=new Game())
                using(var m=new MainForm()){
                    if(scenario=="disabled")Set(m,"returnKey",Keys.None);
                    var engine=Start(m,g,scenario=="direct");
                    if(scenario=="manual")Call(m,"Stop","manual",null);
                    Tick(m,Due);
                    if(scenario=="changed")g.Text="another title";
                    if(scenario=="cancel")Call(m,"Stop","cancel",null);
                    if(scenario=="replaced")Set(m,"target",Target.ForTest(m.Handle));
                    if(scenario!="expired")Tick(m,Due+500);
                    Tick(m,Due+3000);
                    Check(!engine.Running && !g.Downs.Contains(Keys.T) && Get<object>(m,"pendingReturn")==null &&
                        ((scenario=="disabled" || scenario=="manual" || scenario=="cancel") || Get<string>(m,"lastInputError")!=null),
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
                TestDefault();TestCustom();TestSkips();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
