using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KeyWindow
{
    // Only sample simulated controls. Never search for the game or send global input.
    internal static class ActivityTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Field<T>(object obj,string name)
        {
            return (T)obj.GetType().GetField(name,Private).GetValue(obj);
        }
        static void Check(bool value,string description)
        {
            if(!value)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void Sample(MainForm form,long now,bool foreground,params Keys[] keys)
        {
            form.SampleControls(foreground,k=>keys.Contains(k),now);
            Application.DoEvents();
        }
        static Target Bind(MainForm form,ReceiverForm receiver)
        {
            var target=Target.ForTest(receiver.Handle);
            if(!target.Demo || receiver.Visible || form.Visible || form.Handle==IntPtr.Zero)
                throw new Exception("Expected a private hidden receiver");
            typeof(MainForm).GetField("target",Private).SetValue(form,target);
            typeof(MainForm).GetMethod("UpdateView",Private).Invoke(form,null);
            return target;
        }
        static bool Released(ReceiverForm receiver)
        {
            return Field<Label>(receiver,"held").Text=="—";
        }
        static bool Active(MainForm form)
        {
            var current=Field<Engine>(form,"engine");
            return current!=null && current.Running;
        }
        static void TestStatusRow()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm())
            {
                Field<Timer>(form,"timer").Stop();
                var profile=TestProfiles.WithRules();
                profile.RandomEnabled=false;
                foreach(var rule in profile.Rules)rule.PressMs=50;
                form.Display(profile,null);
                var stops=Field<KeyField[]>(form,"stops");
                Check(stops.All(k=>k.Width==stops[0].Width && string.IsNullOrEmpty(k.AccessibleDescription)),
                    "All stop fields have the same appearance and scope");
                stops[0].Value=Keys.None;
                Check(form.ReadEditor().Stops.SequenceEqual(new[]{Keys.T}),"Clearing F2 leaves T as the only stop");
                stops[0].Value=Keys.F2;
                Check(form.ReadEditor().Stops.SequenceEqual(new[]{Keys.F2,Keys.T}),"Restoring F2 preserves both stop keys");
                Bind(form,receiver);
                var state=Field<Label>(form,"state");
                var meter=Field<Label>(form,"meter");
                var modified=Field<Label>(form,"modified");
                int bottom=Field<Button>(form,"run").Bottom;
                var footer=form.Controls.OfType<Label>().Where(l=>l.Bottom>bottom).OrderBy(l=>l.Left).ToArray();
                Check(form.AutoScrollMinSize.Height==Surface.Px(708) &&
                    footer.SequenceEqual(new[]{state,meter,modified}) &&
                    footer.All(l=>l.Top==state.Top && l.Bottom<=form.AutoScrollMinSize.Height),
                    "The compact main form has only one status row below the action buttons");
                // An aiming session may display coordinates and transfer counts, not key-press counts.
                Func<bool> noPressCounts=()=>!footer.Any(l=>Regex.IsMatch(l.Text,@"누름|\b[1234E]\s+\d+\s*회"));
                const long start=1234;
                Sample(form,start-20,true);
                Check(form.TaskbarState==0,"The idle helper has no taskbar progress color");
                Sample(form,start,true,Keys.F1);
                Check(form.TaskbarState==4,"F1 sets the running taskbar color to red");
                var engine=Field<Engine>(form,"engine");
                Check(engine.Count>0 && state.Text=="실행 중" && meter.Text.Contains("테스트") && noPressCounts(),
                    "Start shows the target and run state without input counts");
                int first=engine.Count;
                Sample(form,start+100,true);
                Sample(form,start+500,true);
                Check(engine.Count>first && noPressCounts(),"Internal counts increase without appearing on the status row");
                Sample(form,start+520,true,Keys.W);
                Check(state.Text=="일시정지" && noPressCounts(),"Pause updates the status immediately");
                Check(form.TaskbarState==8,"Pressing the pause key sets the taskbar color to yellow");
                Sample(form,start+530,true,Keys.W);
                Check(form.TaskbarState==8,"Holding the pause key keeps the taskbar yellow");
                Sample(form,start+540,true);
                Sample(form,start+689,true);
                Check(state.Text=="일시정지" && form.TaskbarState==8,"Resume delay keeps the pause status and yellow taskbar");
                Sample(form,start+690,true);
                Check(state.Text=="실행 중" && noPressCounts(),"Resume updates the status after the delay");
                Check(form.TaskbarState==4,"Ending the pause delay restores the red taskbar color");
                // Simulate an existing taskbar button on the hidden test form. Only
                // inspect the scheduled refresh, without asking Explorer to flash it.
                var ready=typeof(MainForm).GetField("taskbarReady",Private);
                var due=typeof(MainForm).GetField("taskbarRefreshAt",Private);
                ready.SetValue(form,true);
                Sample(form,start+710,false);
                Check(meter.Text.Contains("비활성") && noPressCounts(),"Focus loss updates the status immediately");
                Check((long)due.GetValue(form)>0,"Switching directly from the game to another app queues both tab highlights");
                due.SetValue(form,0L);
                Sample(form,start+720,false);
                Check((long)due.GetValue(form)==0,"Stable background input does not repeatedly flash the taskbar");
                Sample(form,start+730,true);
                Check((long)due.GetValue(form)>0,"Returning to the game refreshes the inactive helper button");
                ready.SetValue(form,false);
                Check(meter.Text.Contains("활성") && !meter.Text.Contains("비활성") && noPressCounts(),
                    "Focus return updates the status immediately");
                int second=engine.Count;
                for(int t=800;t<=5800;t+=100)Sample(form,start+t,true);
                Check(engine.Count>second && noPressCounts(),"Repeating for five seconds leaves the status free of press counts");
                Sample(form,start+5820,false,Keys.F2);
                Check(form.TaskbarState==4,"A stop key outside the target leaves the taskbar red");
                Check(engine.Running && meter.Text.Contains("비활성") && !Released(receiver),
                    "F2 outside the target leaves the active status and held key intact");
                Sample(form,start+5840,true);
                Sample(form,start+5860,true,Keys.F2);
                Check(form.TaskbarState==0,"A foreground F2 stop clears the taskbar color");
                Check(!engine.Running && Released(receiver) && state.Text=="준비" &&
                    meter.Text.Contains("테스트") && !meter.Text.Contains("비활성") && noPressCounts(),
                    "A foreground stop shows the bound receiver without a final press total");
                Sample(form,start+5880,true);
                Sample(form,start+5900,true,Keys.F1);
                Sample(form,start+5920,false);
                var button=Field<Button>(form,"run");
                typeof(Button).GetMethod("OnClick",Private).Invoke(button,new object[]{EventArgs.Empty});
                Application.DoEvents();
                Check(!Active(form) && Released(receiver) && state.Text=="준비",
                    "The helper stop button still works while the target is in the background");
                Check(form.TaskbarState==0,"The helper stop button clears the taskbar color");
            }
        }
        static void TestAimStatus()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm())
            {
                Field<Timer>(form,"timer").Stop();
                form.Display(TestProfiles.WithRules(),null);
                var target=Bind(form,receiver);
                Sample(form,0,true);
                Sample(form,20,true,Keys.F1);
                if(!Active(form) || Field<AimSession>(form,"aim")!=null)
                    throw new Exception("Expected a running private receiver without aiming");
                var ctor=typeof(AimSession).GetConstructor(Private,null,
                    new[]{typeof(Target),typeof(Point),typeof(Size)},null);
                var session=(AimSession)ctor.Invoke(new object[]{target,new Point(1024,567),new Size(1920,1080)});
                typeof(AimSession).GetProperty("Updates").GetSetMethod(true).Invoke(session,new object[]{3});
                var aim=typeof(MainForm).GetField("aim",Private);
                // This is display-only. Never pump messages or tick the synthetic session.
                try{
                    aim.SetValue(form,session);
                    typeof(MainForm).GetMethod("UpdateView",Private).Invoke(form,null);
                    string text=Field<Label>(form,"meter").Text;
                    Check(text.Contains("시작 좌표 (1024, 567)") && text.Contains("좌표 전달 3회") && !text.Contains("누름"),
                        "Aim status shows the starting coordinates and transfer count without key counts");
                }finally{aim.SetValue(form,null);}
                Sample(form,40,true,Keys.F2);
            }
        }
        static void TestTransientTitle()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm())
            {
                Field<Timer>(form,"timer").Stop();
                form.Display(TestProfiles.WithRules(),null);
                // A private receiver with normal title validation but no game window positioning.
                var demo=Bind(form,receiver);
                string title=receiver.Text;
                var ctor=typeof(Target).GetConstructor(Private,null,
                    new[]{typeof(IntPtr),typeof(uint),typeof(bool),typeof(string)},null);
                var target=(Target)ctor.Invoke(new object[]{receiver.Handle,demo.Pid,false,title});
                typeof(MainForm).GetField("target",Private).SetValue(form,target);
                Sample(form,0,true);
                Sample(form,20,true,Keys.F1);
                Check(Active(form) && !Released(receiver),"Title-checked private target starts");
                receiver.Text="일시적인 제목 변경";
                Sample(form,40,true);
                Check(!Active(form) && form.TaskbarState==0,"A title validation failure immediately clears the taskbar color");
                Sample(form,500,true);
                Check(!Active(form) && Released(receiver) && Field<Target>(form,"target")==target,
                    "A transient title mismatch stops output without dropping the window during idle validation");
                Sample(form,550,true,Keys.F1);
                Check(!Active(form) && Released(receiver),"A retained target must pass validation before restart");
                receiver.Text=title;
                Sample(form,700,true,Keys.F1);
                Check(!Active(form),"Recovery does not restart automatically");
                Sample(form,750,true);
                Sample(form,780,true,Keys.F1);
                Check(Active(form) && !Released(receiver),"Matching title allows a fresh start without rebinding");
                Sample(form,800,true,Keys.F2);
                receiver.Dispose();
                Sample(form,1000,false);
                Check(Field<Target>(form,"target")==null,"An idle target is cleared when its window closes");
            }
        }
        static long LogSize(string log)
        {
            if(!Directory.Exists(log))return 0;
            return Directory.GetFiles(log,"*.log").Sum(file=>new FileInfo(file).Length);
        }
        static void Run(string state,string ini,string log,string reason)
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm(state))
            {
                Field<Timer>(form,"timer").Stop();
                var profile=TestProfiles.WithRules();
                profile.Sequences.Add(new KeySequence{Slot=1,Trigger=Keys.F5,
                    Steps={new SequenceStep{Key=Keys.A,WaitMs=100}}});
                form.Display(profile,null);
                form.WriteFile(ini);
                var target=Bind(form,receiver);
                Sample(form,0,true);
                Sample(form,20,true,Keys.F1);
                Sample(form,160,false,Keys.X,Keys.T);
                Check(Active(form) && !Released(receiver),"Focus loss retains the private receiver and input run");
                Sample(form,320,true,Keys.W);
                Sample(form,480,true,Keys.W);
                Check(Active(form) && Released(receiver),"Pause releases all keys");
                Sample(form,500,true);
                Sample(form,610,true,Keys.X);
                Sample(form,640,true);
                Sample(form,789,true);
                Check(Released(receiver),"Changing pause keys within the delay keeps the run continuously paused");
                Sample(form,800,true);
                Check(Active(form) && !Released(receiver),"Resume re-arms held input");
                Sample(form,820,true,Keys.F5);
                Sample(form,840,true);
                Sample(form,860,true,Keys.F5);
                long size=LogSize(log);
                for(int i=1;i<=200;i++)Sample(form,860+i*100,true);
                Check(Active(form) && LogSize(log)==size,"Repeated output without transitions adds no log entries");
                bool readControl=false;
                form.SampleControls(false,k=>{readControl=true;return true;},21000);
                Check(!readControl && Active(form),"Control keys including sequence triggers are not polled while another app has focus");
                Sample(form,21030,true,Keys.F2);
                Sample(form,21060,true,Keys.F2);
                Check(Active(form),"A stop held on focus return must be released first");
                Sample(form,21090,true);
                Sample(form,21120,true,Keys.F2);
                Check(!Active(form) && Released(receiver) && Field<Target>(form,"target")==target,
                    "Foreground stop releases input and keeps the binding");

                Sample(form,21200,true);
                Sample(form,21220,true,Keys.F1);
                var failed=Field<Engine>(form,"engine");
                Check(failed.Running && !Released(receiver),"Receiver is holding keys before the simulated failure");
                typeof(MainForm).GetMethod("Fail",Private).Invoke(form,
                    new object[]{new InvalidOperationException(reason)});
                typeof(MainForm).GetMethod("UpdateView",Private).Invoke(form,null);
                Application.DoEvents();
                Check(!failed.Running && !Active(form) && Released(receiver) &&
                    Field<Target>(form,"target")==target && Field<Button>(form,"run").Enabled,
                    "Failure stops input, releases held keys and retains the same live receiver");
                Check(Field<Label>(form,"meter").Text.Contains(reason),"The status row shows the original failure reason");
                Sample(form,21500,true,Keys.F1);
                Sample(form,21600,true,Keys.F1);
                Check(!Active(form) && Released(receiver),"Held start key cannot restart a failed run");
                Sample(form,21700,true);
                Sample(form,21800,true,Keys.F1);
                Check(Active(form) && !Released(receiver) && Field<Target>(form,"target")==target,
                    "A fresh start key can resume without rebinding");
                receiver.Dispose();
                Sample(form,22000,false);
                Check(!Active(form) && Field<Target>(form,"target")==null && !Field<Button>(form,"run").Enabled,
                    "Closing the receiver during a run clears the stale binding");
                form.Close();
            }
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm(state))
            {
                Field<Timer>(form,"timer").Stop();
                Check(form.Text==Path.GetFileNameWithoutExtension(ini),"Profile restored from private state file");
                Bind(form,receiver);
                Sample(form,0,true);
                Sample(form,20,true,Keys.F1);
                var current=Field<Engine>(form,"engine");
                if(!current.Running || Released(receiver))throw new Exception("Expected an active run before exit");
                form.Close();
                Application.DoEvents();
                Check(!current.Running && Released(receiver),"Closing the helper releases input");
            }
        }
        static void CheckLog(string log,string reason)
        {
            var entries=new StringBuilder();
            foreach(string file in Directory.GetFiles(log,"*.log").OrderBy(s=>s,StringComparer.Ordinal))
            {
                DateTime day;
                if(!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file),"yyyy-MM-dd",
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out day))throw new Exception("Unexpected log name");
                string text=new UTF8Encoding(false,true).GetString(File.ReadAllBytes(file));
                Check(!text.Contains('\uFEFF') && !text.Contains('\r') && text.EndsWith("\n",StringComparison.Ordinal),
                    "Daily log uses UTF-8 without BOM and LF");
                entries.Append(text);
            }
            var lines=entries.ToString().Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
            // The hexadecimal window handle can also contain the characters F2.
            Check(lines.Any(s=>s.Contains("[시작]")) && lines.Count(s=>s.Contains("[중지] F2 키로 중지했습니다."))==1 &&
                lines.Any(s=>s.Contains("[오류]") && s.Contains(reason)),"Stop key and original Korean error survive restart");
            Check(lines.Count(s=>s.Contains("[일시정지]"))==1 && lines.Count(s=>s.Contains("[재개]"))==1,
                "Pause/resume are logged only on transitions");
            Check(lines.Any(s=>s.Contains("[연속 키]") && s.Contains("시작")) &&
                lines.Any(s=>s.Contains("[연속 키]") && s.Contains("해제")),"Sequence start and release recorded");
            Check(lines.Any(s=>s.Contains("[설정 저장]")) && lines.Any(s=>s.Contains("[설정 복원]")),
                "Profile save and restore logged");
            Check(lines.Any(s=>s.Contains("[시작]") && s.Contains("자동 최소화 미적용")),
                "Start log describes the automatic minimize policy");
            Check(!Regex.IsMatch(entries.ToString(),@"누름\s*\d+회|\b[1234E]\s+\d+회"),
                "No repeated key counters in the log");
        }
        static void Test(bool blocked)
        {
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Activity-"+Guid.NewGuid().ToString("N"));
            string state=Path.Combine(dir,"KeyWindow.state"),ini=Path.Combine(dir,"동작 시험.ini");
            string log=Path.Combine(dir,"log"),reason="일시적인 오류 "+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(dir);
            try
            {
                // A file in place of the log directory fails reliably even when running as administrator.
                if(blocked)File.WriteAllText(log,"blocked");
                Run(state,ini,log,reason);
                if(blocked)Check(File.ReadAllText(log)=="blocked","Unavailable log directory does not disrupt key release or shutdown");
                else{
                    CheckLog(log,reason);
                    var shared=new ActivityLog(state);
                    System.Threading.Tasks.Parallel.For(0,40,i=>shared.Write("동시 기록",i.ToString()));
                    var entries=Directory.GetFiles(log,"*.log").SelectMany(file=>File.ReadAllLines(file))
                        .Where(line=>line.Contains("[동시 기록]")).ToArray();
                    Check(entries.Length==40 && entries.Select(line=>line.Substring(line.LastIndexOf(' ')+1)).Distinct().Count()==40,
                        "Overlapping worker and UI writes preserve every complete log line");
                }
            }
            finally
            {
                if(Directory.Exists(log)){
                    foreach(string file in Directory.GetFiles(log,"*.log"))File.Delete(file);
                    Directory.Delete(log,false);
                }else if(blocked)File.Delete(log);
                File.Delete(ini);
                File.Delete(state);
                Directory.Delete(dir,false);
            }
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{TestStatusRow();TestAimStatus();TestTransientTitle();Test(false);Test(true);return 0;}
            catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
        }
    }
}
