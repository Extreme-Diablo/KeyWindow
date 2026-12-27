using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class TrayTests
    {
        const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        static T Get<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,Private).GetValue(f);
        }
        static void Call(MainForm f,string name,params object[] args)
        {
            typeof(MainForm).GetMethod(name,Private).Invoke(f,args);
        }
        static void Check(bool success,string label)
        {
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Tick(MainForm f,long now,params Keys[] keys)
        {
            f.SampleControls(true,k=>keys.Contains(k),now);
            Application.DoEvents();
        }
        static void Bind(MainForm f,Target t)
        {
            Get<Timer>(f,"timer").Stop();
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected a private form");
            typeof(MainForm).GetField("target",Private).SetValue(f,t);
            Call(f,"UpdateView");
        }
        static void Commands()
        {
            using(var r=new ReceiverForm())
            using(var f=new MainForm()){
                var p=TestProfiles.WithRules();
                p.MinPress=p.MaxPress=20;
                foreach(var row in p.Rules)row.Pause=false;
                var seq=new KeySequence{Trigger=Keys.F5,Slot=1,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                p.Sequences.Add(seq);
                f.Display(p,null);
                Bind(f,Target.ForTest(r.Handle));
                Call(f,"BuildTrayMenu");
                Call(f,"RefreshTrayMenu",0L);
                var pause=Get<ToolStripMenuItem>(f,"pauseItem");
                var stop=Get<ToolStripMenuItem>(f,"stopItem");
                var files=Get<ToolStripMenuItem>(f,"filesItem");
                var recovery=Get<ToolStripMenuItem>(f,"recoverItem");
                Check(!pause.Enabled && !stop.Enabled && !recovery.Enabled && files.Enabled,
                    "Tray commands reflect idle test binding without publishing a shell icon");
                int warnings=0;
                f.ProblemReported+=delegate{warnings++;};
                Call(f,"ScheduleAfter",30,0L);
                Tick(f,0);Tick(f,20,Keys.F1,Keys.F5);Tick(f,40);
                var engine=Get<Engine>(f,"engine");
                Call(f,"RefreshTrayMenu",1020L);
                Check(engine.FourHeld && engine.IsSequenceRunning(seq) && pause.Enabled && stop.Enabled &&
                    !files.Enabled && !recovery.Enabled && Get<ToolStripMenuItem>(f,"trayStatus").Text.Contains("00:00:01") &&
                    Get<ToolStripMenuItem>(f,"scheduleItem").Text.Contains("00:29:59"),
                    "A preselected duration starts with actual input and tray elapsed time");
                Call(f,"ToggleTrayPause",60L);
                int count=engine.Count;
                Tick(f,3000,Keys.F1,Keys.F5);
                Call(f,"RefreshTrayMenu",3000L);
                Check(f.TaskbarState==8 && engine.Running && !engine.FourHeld && engine.Count==count &&
                    pause.Text=="재개" && engine.Progress(seq,3000).Value.RemainingMs==80,
                    "Tray pause suspends even exempt holds, freezes sequence waits and ignores fresh starts");
                Call(f,"ToggleTrayPause",3040L);
                Tick(f,3040);Tick(f,3119);
                Check(engine.FourHeld && engine.FourCount==2 && engine.PressCount(Keys.B)==0 && f.TaskbarState==4,
                    "Tray resume restores holds once and respects remaining sequence time");
                Tick(f,3120);
                Check(engine.PressCount(Keys.B)==1,"The next sequence step resumes at the remaining deadline");
                Call(f,"ToggleTrayPause",3200L);
                Tick(f,1800019);
                Check(engine.Running,"No scheduled stop before the deadline");
                Tick(f,1800020,Keys.F1);
                Tick(f,1800200,Keys.F1);
                Check(!engine.Running && !engine.FourHeld && !Get<StopSchedule>(f,"schedule").Armed &&
                    !Get<bool>(f,"trayPaused") && f.TaskbarState==0 && Get<Target>(f,"target").Window==r.Handle,
                    "Schedule stops during a tray pause without rearming held start keys");
                Tick(f,1800300);Tick(f,1800320,Keys.F5);
                Call(f,"ScheduleAfter",15,1800320L);
                Call(f,"RefreshTrayMenu",1800330L);
                Get<ToolStripMenuItem>(f,"cancelItem").PerformClick();
                Check(!Get<StopSchedule>(f,"schedule").Armed && f.TaskbarState==4,
                    "Cancelling a scheduled stop leaves the standalone sequence running");
                Call(f,"ScheduleAfter",30,1800320L);
                Tick(f,1800350);Tick(f,1800360,Keys.F1);
                Check(Get<long?>(f,"startedAt")==1800320 && Get<StopSchedule>(f,"schedule").Armed,
                    "Adding ordinary keys to a sequence does not restart its clock");
                Call(f,"RefreshTrayMenu",1800360L);
                stop.PerformClick();
                Check(f.TaskbarState==0 && !Get<StopSchedule>(f,"schedule").Armed && warnings==0,
                    "A manual tray stop cancels its schedule without an error notification");
                Tick(f,1800370);Tick(f,1800400,Keys.F5);
                Call(f,"ScheduleAfter",15,1800400L);
                Tick(f,1800410);Tick(f,1800420,Keys.F5);
                Check(!Get<StopSchedule>(f,"schedule").Armed && !Get<long?>(f,"startedAt").HasValue,
                    "Switching off the final sequence clears the one-shot timer");
            }
        }
        static void Problems()
        {
            using(var r=new ReceiverForm())
            using(var f=new MainForm()){
                var demo=Target.ForTest(r.Handle);
                var ctor=typeof(Target).GetConstructor(Private,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var target=(Target)ctor.Invoke(new object[]{r.Handle,demo.Pid,false,r.Text});
                f.Display(TestProfiles.WithRules(),null);
                Bind(f,target);
                int warnings=0;
                string title=null;
                f.ProblemReported+=(t,message)=>{warnings++;title=t;};
                Tick(f,0);Tick(f,10,Keys.F1);
                r.Text="changed";
                Tick(f,20);
                Check(warnings==1 && title=="입력 중지" && Get<Engine>(f,"engine")==null &&
                    Get<Target>(f,"target")==target,"Abnormal stops report a warning and retain a live window");
                r.Text=target.Name;
                Call(f,"Fail",new InvalidOperationException("창 위치 복구 실패"));
                Check(warnings==2 && title=="게임 창 복구 실패","Restore failures use a dedicated notification");
                r.Dispose();
                Tick(f,500);Tick(f,800);
                Check(warnings==3 && title=="게임 창 종료" && Get<Target>(f,"target")==null,
                    "An idle window disappears with a single notification");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Commands();
                Problems();
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
